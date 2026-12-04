using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace TributaryGit.ViewModels
{
    public class WorkingCopy : ObservableObject
    {
        public Repository Repository
        {
            get => _repo;
        }

        public bool IncludeUntracked
        {
            get => _repo.IncludeUntracked;
            set
            {
                if (_repo.IncludeUntracked != value)
                {
                    _repo.IncludeUntracked = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool HasRemotes
        {
            get => _hasRemotes;
            set => SetProperty(ref _hasRemotes, value);
        }

        public bool HasUnsolvedConflicts
        {
            get => _hasUnsolvedConflicts;
            set => SetProperty(ref _hasUnsolvedConflicts, value);
        }

        /// <summary>Number of conflicted files (shown next to "Unstaged").</summary>
        public int ConflictCount
        {
            get => _conflictCount;
            private set
            {
                if (SetProperty(ref _conflictCount, value))
                    OnPropertyChanged(nameof(ConflictCountText));
            }
        }

        public string ConflictCountText => _conflictCount == 1 ? "1 conflict" : $"{_conflictCount} conflicts";

        public bool CanSwitchBranchDirectly
        {
            get;
            set;
        } = true;

        public InProgressContext InProgressContext
        {
            get => _inProgressContext;
            private set => SetProperty(ref _inProgressContext, value);
        }

        public bool IsStaging
        {
            get => _isStaging;
            private set => SetProperty(ref _isStaging, value);
        }

        public bool IsUnstaging
        {
            get => _isUnstaging;
            private set => SetProperty(ref _isUnstaging, value);
        }

        public bool IsCommitting
        {
            get => _isCommitting;
            private set
            {
                if (SetProperty(ref _isCommitting, value))
                    _repo.NotifyIsSkippingOrAbortingMergeChanged();
            }
        }

        public bool EnableSignOff
        {
            get => _repo.UIStates.EnableSignOffForCommit;
            set => _repo.UIStates.EnableSignOffForCommit = value;
        }

        public bool IsMendix => _repo.IsMendix;

        public void NotifyMendixChanged() => OnPropertyChanged(nameof(IsMendix));

        /// <summary>
        ///     Experimental: write a Studio Pro compatible note (refs/notes/mx_metadata) for the new commit, so Team Server /
        ///     Mendix Cloud see the same metadata as for a Studio Pro commit.
        /// </summary>
        public bool WriteMendixMetadata
        {
            get => _repo.UIStates.WriteMendixMetadata;
            set
            {
                if (_repo.UIStates.WriteMendixMetadata != value)
                {
                    _repo.UIStates.WriteMendixMetadata = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool NoVerifyOnCommit
        {
            get => _repo.UIStates.NoVerifyOnCommit;
            set => _repo.UIStates.NoVerifyOnCommit = value;
        }

        public bool UseAmend
        {
            get => _useAmend;
            set
            {
                if (SetProperty(ref _useAmend, value))
                {
                    if (value)
                    {
                        var currentBranch = _repo.CurrentBranch;
                        if (currentBranch == null)
                        {
                            _repo.SendNotification("No commits to amend!!!", true);
                            _useAmend = false;
                            OnPropertyChanged();
                            return;
                        }

                        CommitMessage = new Commands.QueryCommitFullMessage(_repo.FullPath, currentBranch.Head).GetResult();
                    }
                    else
                    {
                        CommitMessage = string.Empty;
                        ResetAuthor = false;
                    }

                    Staged = GetStagedChanges(_cached);
                    VisibleStaged = GetVisibleChanges(_staged);
                    SelectedStaged = new(null);
                }
            }
        }

        public bool ResetAuthor
        {
            get => _resetAuthor;
            set => SetProperty(ref _resetAuthor, value);
        }

        public string Filter
        {
            get => _filter;
            set
            {
                if (SetProperty(ref _filter, value))
                {
                    if (_isLoadingData)
                        return;

                    VisibleUnstaged = GetVisibleChanges(_unstaged);
                    VisibleStaged = GetVisibleChanges(_staged);
                    SelectedUnstaged = new(null);
                    SelectedStaged = new(null);
                }
            }
        }

        public List<Models.Change> Unstaged
        {
            get => _unstaged;
            private set
            {
                if (SetProperty(ref _unstaged, value))
                    OnPropertyChanged(nameof(UnstagedCountInfo));
            }
        }

        public List<Models.Change> VisibleUnstaged
        {
            get => _visibleUnstaged;
            private set
            {
                if (SetProperty(ref _visibleUnstaged, value))
                    OnPropertyChanged(nameof(UnstagedCountInfo));
            }
        }

        public List<Models.Change> Staged
        {
            get => _staged;
            private set
            {
                if (SetProperty(ref _staged, value))
                    OnPropertyChanged(nameof(StagedCountInfo));
            }
        }

        public List<Models.Change> VisibleStaged
        {
            get => _visibleStaged;
            private set
            {
                if (SetProperty(ref _visibleStaged, value))
                    OnPropertyChanged(nameof(StagedCountInfo));
            }
        }

        public string UnstagedCountInfo
        {
            get => string.IsNullOrEmpty(_filter) ? $"({_unstaged.Count})" : $"({_visibleUnstaged.Count}/{_unstaged.Count})";
        }

        public string StagedCountInfo
        {
            get => string.IsNullOrEmpty(_filter) ? $"({_staged.Count})" : $"({_visibleStaged.Count}/{_staged.Count})";
        }

        public ChangeSelection SelectedUnstaged
        {
            get => _selectedUnstaged;
            set
            {
                if (SetProperty(ref _selectedUnstaged, value))
                {
                    if (value is { Count: > 0 })
                    {
                        _isLoadingData = true;
                        if (_selectedStaged is { Count: > 0 })
                            SelectedStaged = new(null);
                        _isLoadingData = false;
                    }

                    if (!_isLoadingData)
                        UpdateDetail();
                }
            }
        }

        public ChangeSelection SelectedStaged
        {
            get => _selectedStaged;
            set
            {
                if (SetProperty(ref _selectedStaged, value))
                {
                    if (value is { Count: > 0 })
                    {
                        _isLoadingData = true;
                        if (_selectedUnstaged is { Count: > 0 })
                            SelectedUnstaged = new(null);
                        _isLoadingData = false;
                    }

                    if (!_isLoadingData)
                        UpdateDetail();
                }
            }
        }

        public object DetailContext
        {
            get => _detailContext;
            private set => SetProperty(ref _detailContext, value);
        }

        public string CommitMessage
        {
            get => _commitMessage;
            set => SetProperty(ref _commitMessage, value);
        }

        public WorkingCopy(Repository repo)
        {
            _repo = repo;
        }

        public void SetData(List<Models.Change> changes)
        {
            if (!IsChanged(_cached, changes))
            {
                if (_useAmend)
                {
                    var testStaged = GetStagedChanges(_cached);
                    if (IsChanged(_staged, testStaged))
                    {
                        var visibleStagedNew = GetVisibleChanges(testStaged);
                        var selectedStagedNew = new List<Models.Change>();

                        if (_selectedStaged is { Count: > 0 })
                        {
                            var set = new HashSet<string>();
                            foreach (var c in _selectedStaged.Changes)
                                set.Add(c.Path);

                            foreach (var c in visibleStagedNew)
                            {
                                if (set.Contains(c.Path))
                                    selectedStagedNew.Add(c);
                            }
                        }

                        _isLoadingData = true;
                        Staged = testStaged;
                        VisibleStaged = visibleStagedNew;
                        SelectedStaged = new(selectedStagedNew);
                        _isLoadingData = false;
                    }
                }

                HasUnsolvedConflicts = _cached.Find(x => x.IsConflicted) != null;
                ConflictCount = _cached.Count(x => x.IsConflicted);
                ModelArtifactCount = _repo.IsMendix ? _cached.Count(Mendix.ConflictAutoResolver.IsUnitArtifact) : 0;
                UpdateInProgressState();
                UpdateDetail();
                return;
            }

            var lastSelectedUnstaged = new HashSet<string>();
            if (_selectedUnstaged is { Count: > 0 })
            {
                foreach (var c in _selectedUnstaged.Changes)
                    lastSelectedUnstaged.Add(c.Path);
            }

            var unstaged = new List<Models.Change>();
            var visibleUnstaged = new List<Models.Change>();
            var selectedUnstaged = new List<Models.Change>();
            var noFilter = string.IsNullOrEmpty(_filter);
            var conflicts = new List<Models.Change>();
            var canSwitchDirectly = true;
            foreach (var c in changes)
            {
                if (c.WorkTree != Models.ChangeState.None)
                {
                    unstaged.Add(c);

                    if (c.IsConflicted)
                        conflicts.Add(c);

                    if (noFilter || c.Path.Contains(_filter, StringComparison.OrdinalIgnoreCase))
                    {
                        visibleUnstaged.Add(c);
                        if (lastSelectedUnstaged.Contains(c.Path))
                            selectedUnstaged.Add(c);
                    }
                }

                if (!canSwitchDirectly)
                    continue;

                if (c.WorkTree == Models.ChangeState.Untracked || c.Index == Models.ChangeState.Added)
                    continue;

                canSwitchDirectly = false;
            }

            var staged = GetStagedChanges(changes);
            var visibleStaged = GetVisibleChanges(staged);
            var selectedStaged = new List<Models.Change>();
            if (_selectedStaged is { Count: > 0 })
            {
                var set = new HashSet<string>();
                foreach (var c in _selectedStaged.Changes)
                    set.Add(c.Path);

                foreach (var c in visibleStaged)
                {
                    if (set.Contains(c.Path))
                        selectedStaged.Add(c);
                }
            }

            if (selectedUnstaged.Count == 0 && selectedStaged.Count == 0 && conflicts.Count > 0)
            {
                var firstConflict = FindFirstConflict(conflicts);
                selectedUnstaged.Add(firstConflict);
            }

            _isLoadingData = true;
            _cached = changes;
            HasUnsolvedConflicts = conflicts.Count > 0;
            ConflictCount = conflicts.Count;
            ModelArtifactCount = _repo.IsMendix ? conflicts.Count(Mendix.ConflictAutoResolver.IsUnitArtifact) : 0;
            if (conflicts.Count > 0)
                TryAutoMergeModelIndex(conflicts);
            CanSwitchBranchDirectly = canSwitchDirectly;
            VisibleUnstaged = visibleUnstaged;
            VisibleStaged = visibleStaged;
            Unstaged = unstaged;
            Staged = staged;
            SelectedUnstaged = new(selectedUnstaged);
            SelectedStaged = new(selectedStaged);
            _isLoadingData = false;

            UpdateInProgressState();
            UpdateDetail();
        }

        /// <summary>Stages every visible unstaged change except the conflicted ones (they stay to be resolved).</summary>
        public Task StageAllExceptConflictsAsync() => StageChangesAsync(_visibleUnstaged.Where(c => !c.IsConflicted).ToList(), null);

        public async Task StageChangesAsync(List<Models.Change> changes, Models.Change next)
        {
            var canStaged = await GetCanStageChangesAsync(changes);
            var count = canStaged.Count;
            if (count == 0)
                return;

            IsStaging = true;

            try
            {
                using var lockWatcher = _repo.LockWatcher();

                var log = _repo.CreateLog("Stage");
                var pathSpecFile = Path.GetTempFileName();
                await using (var writer = new StreamWriter(pathSpecFile))
                {
                    foreach (var c in canStaged)
                        await writer.WriteLineAsync(c.Path);
                }

                var succ = await new Commands.Add(_repo.FullPath, pathSpecFile).Use(log).ExecAsync();
                File.Delete(pathSpecFile);
                log.Complete();

                if (succ)
                {
                    _selectedUnstaged = new(next != null ? new List<Models.Change> { next } : null);
                    _repo.MarkWorkingCopyDirtyManually();
                }
            }
            finally
            {
                IsStaging = false;
            }
        }

        public async Task UnstageChangesAsync(List<Models.Change> changes, Models.Change next)
        {
            var count = changes.Count;
            if (count == 0)
                return;

            IsUnstaging = true;

            try
            {
                using var lockWatcher = _repo.LockWatcher();

                var log = _repo.CreateLog("Unstage");
                var succ = false;
                if (_useAmend)
                {
                    log.AppendLine("$ git update-index --index-info ");
                    succ = await new Commands.UpdateIndexInfo(_repo.FullPath, changes).ExecAsync();
                }
                else
                {
                    var pathSpecFile = Path.GetTempFileName();
                    await using (var writer = new StreamWriter(pathSpecFile))
                    {
                        foreach (var c in changes)
                        {
                            await writer.WriteLineAsync(c.Path);
                            if (c.Index == Models.ChangeState.Renamed)
                                await writer.WriteLineAsync(c.OriginalPath);
                        }
                    }

                    succ = await new Commands.Reset(_repo.FullPath, pathSpecFile).Use(log).ExecAsync();
                    File.Delete(pathSpecFile);
                }
                log.Complete();

                if (succ)
                {
                    _selectedStaged = new(next != null ? new List<Models.Change> { next } : null);
                    _repo.MarkWorkingCopyDirtyManually();
                }
            }
            finally
            {
                IsUnstaging = false;
            }
        }

        public async Task SaveChangesToPatchAsync(List<Models.Change> changes, bool isUnstaged, string saveTo)
        {
            var succ = await Commands.SaveChangesAsPatch.ProcessLocalChangesAsync(_repo.FullPath, changes, isUnstaged, saveTo);
            if (succ)
                _repo.SendNotification(App.Text("SaveAsPatchSuccess"));
        }

        public void DiscardAllChanges()
        {
            if (_repo.CanCreatePopup())
                _repo.ShowPopup(new Discard(_repo));
        }

        public void Discard(List<Models.Change> changes, Models.Change next)
        {
            if (_repo.CanCreatePopup())
                _repo.ShowPopup(new Discard(_repo, changes, next));
        }

        public void ClearFilter()
        {
            Filter = string.Empty;
        }

        public async Task UseTheirsAsync(List<Models.Change> changes)
        {
            using var lockWatcher = _repo.LockWatcher();

            var files = new List<string>();
            var needStage = new List<string>();
            var log = _repo.CreateLog("Use Theirs");

            foreach (var change in changes)
            {
                if (!change.IsConflicted)
                    continue;

                if (change.ConflictReason is Models.ConflictReason.BothDeleted or Models.ConflictReason.DeletedByThem or Models.ConflictReason.AddedByUs)
                {
                    var fullpath = Path.Combine(_repo.FullPath, change.Path);
                    if (File.Exists(fullpath))
                        File.Delete(fullpath);

                    needStage.Add(change.Path);
                }
                else
                {
                    files.Add(change.Path);
                }
            }

            if (files.Count > 0)
            {
                var succ = await new Commands.Checkout(_repo.FullPath).Use(log).UseTheirsAsync(files);
                if (succ)
                    needStage.AddRange(files);
            }

            if (needStage.Count > 0)
            {
                var pathSpecFile = Path.GetTempFileName();
                await File.WriteAllLinesAsync(pathSpecFile, needStage);
                await new Commands.Add(_repo.FullPath, pathSpecFile).Use(log).ExecAsync();
                File.Delete(pathSpecFile);
            }

            log.Complete();
            _repo.MarkWorkingCopyDirtyManually();
        }

        public async Task UseMineAsync(List<Models.Change> changes)
        {
            using var lockWatcher = _repo.LockWatcher();

            var files = new List<string>();
            var needStage = new List<string>();
            var log = _repo.CreateLog("Use Mine");

            foreach (var change in changes)
            {
                if (!change.IsConflicted)
                    continue;

                if (change.ConflictReason is Models.ConflictReason.BothDeleted or Models.ConflictReason.DeletedByUs or Models.ConflictReason.AddedByThem)
                {
                    var fullpath = Path.Combine(_repo.FullPath, change.Path);
                    if (File.Exists(fullpath))
                        File.Delete(fullpath);

                    needStage.Add(change.Path);
                }
                else
                {
                    files.Add(change.Path);
                }
            }

            if (files.Count > 0)
            {
                var succ = await new Commands.Checkout(_repo.FullPath).Use(log).UseMineAsync(files);
                if (succ)
                    needStage.AddRange(files);
            }

            if (needStage.Count > 0)
            {
                var pathSpecFile = Path.GetTempFileName();
                await File.WriteAllLinesAsync(pathSpecFile, needStage);
                await new Commands.Add(_repo.FullPath, pathSpecFile).Use(log).ExecAsync();
                File.Delete(pathSpecFile);
            }

            log.Complete();
            _repo.MarkWorkingCopyDirtyManually();
        }

        /// <summary>
        ///     Mendix: merges a conflicted model index (.mpr) row by row, like Studio Pro does, and stages it.
        ///     Nothing is written when the same model element was changed on both sides.
        /// </summary>
        public async Task<Mendix.MprMergeResult> MergeModelIndexAsync(Models.Change change)
        {
            if (change is not { IsConflicted: true } || !_repo.IsMendix || !Mendix.MendixProject.IsMprPath(change.Path))
                return new Mendix.MprMergeResult { Message = "Not a conflicted Mendix model index." };

            using var lockWatcher = _repo.LockWatcher();
            var log = _repo.CreateLog("Merge Model Index");
            var repoPath = _repo.FullPath;
            var rel = change.Path;
            log.AppendLine($"$ Merging the Mendix model index {rel} row by row (like Studio Pro)\n");

            var result = await Task.Run(() => Mendix.ConflictAutoResolver.MergeModelIndex(repoPath, rel));

            log.AppendLine(result.Message);
            foreach (var id in result.ConflictingUnits.Take(20))
                log.AppendLine($"  changed on both sides: {Mendix.MendixProject.UnitRelPath(id)}");
            foreach (var id in result.MismatchedUnits.Take(20))
                log.AppendLine($"  file doesn't match the index: {Mendix.MendixProject.UnitRelPath(id)}");

            if (result.Success)
            {
                var pathSpecFile = Path.GetTempFileName();
                await File.WriteAllLinesAsync(pathSpecFile, [rel]);
                await new Commands.Add(repoPath, pathSpecFile).Use(log).ExecAsync();
                File.Delete(pathSpecFile);
            }

            log.Complete();
            _repo.MarkWorkingCopyDirtyManually();
            return result;
        }

        /// <summary>
        ///     Mendix: merges a conflicted model document (*.mxunit) element by element, keeping the changes of both sides,
        ///     and stages it (plus the updated model index). Nothing is written when changes collide.
        /// </summary>
        public async Task<Mendix.UnitMergeResult> MergeModelUnitAsync(Models.Change change, IReadOnlyDictionary<Guid, Mendix.MergeSide> choices = null, string studioProItem = null, string studioProModule = null)
        {
            if (change == null || !_repo.IsMendix || !Mendix.MendixProject.IsUnitPath(change.Path) || !(change.IsConflicted || IsModelDocumentChangedOnBothSides(change.Path)))
                return new Mendix.UnitMergeResult { Message = "Not a conflicted Mendix model document." };

            var log = _repo.CreateLog("Merge Model Document");
            var repoPath = _repo.FullPath;
            var rel = change.Path;
            var mprRel = Mendix.MendixProject.TryGet(repoPath)?.MprRelPath;
            log.AppendLine($"$ Merging the Mendix model document {rel} element by element\n");

            // Was it in Studio Pro's own conflict list (a merge started in Studio Pro)? Saving clears that mark in the .mpr.
            var mprFullPath = Mendix.MendixProject.TryGet(repoPath)?.MprFullPath;
            var markedByStudioPro = !string.IsNullOrEmpty(mprFullPath) &&
                await Task.Run(() => Mendix.StudioProConflicts.Read(mprFullPath).Contains(Mendix.MendixProject.UnitIdFromPath(rel)));

            Mendix.UnitMergeResult result;
            List<string> toStage;
            using (_repo.LockWatcher())
            {
                (result, toStage) = await Task.Run(() => Mendix.ConflictAutoResolver.MergeUnit(repoPath, rel, mprRel, choices));

                log.AppendLine(result.Message);
                foreach (var c in result.Conflicts.Take(20))
                    log.AppendLine($"  changed on both sides: {c}");

                if (result.Success && toStage.Count > 0)
                {
                    var pathSpecFile = Path.GetTempFileName();
                    await File.WriteAllLinesAsync(pathSpecFile, toStage);
                    await new Commands.Add(repoPath, pathSpecFile).Use(log).ExecAsync();
                    File.Delete(pathSpecFile);
                }
            }

            if (result.Success)
            {
                _resolvedModelDocs.Add(rel.Replace('\\', '/'));

                // Studio Pro keeps working: it reloads the saved document right away (also in the middle of a merge).
                var sync = await SyncStudioProAsync(log);

                // A merge started in Studio Pro keeps its conflict list in memory until the app is reopened.
                if (sync == SyncedText && !string.IsNullOrEmpty(studioProItem) && markedByStudioPro)
                    sync += $" If Studio Pro's Changes pane still lists {studioProItem} as conflicted: double-click it there, then Interactive Merge › Accept and Exit (or reopen the app).";

                if (!string.IsNullOrEmpty(sync))
                    result = new Mendix.UnitMergeResult { Success = true, Merged = result.Merged, Message = $"{result.Message} {sync}".TrimEnd() };
            }

            log.Complete();
            _repo.MarkWorkingCopyDirtyManually();
            return result;
        }

        private const string SyncedText = "Studio Pro is updated.";

        /// <summary>
        ///     When Studio Pro has this app open: runs its App › Synchronize App Directory now, so it shows what TributaryGit
        ///     just wrote. Returns a short result text (empty when Studio Pro does not have the app open).
        /// </summary>
        private async Task<string> SyncStudioProAsync(Models.ICommandLog log)
        {
            if (!IsAppOpenInStudioPro())
                return string.Empty;

            var mpr = Mendix.MendixProject.TryGet(_repo.FullPath)?.MprFullPath;
            if (string.IsNullOrEmpty(mpr))
                return string.Empty;

            log?.AppendLine("Studio Pro has this app open: Synchronize App Directory ...");
            var r = await Mendix.StudioProBridge.SyncAppDirectoryAsync(mpr, _repo.CurrentBranch?.Name);
            log?.AppendLine($"Studio Pro: {r}");
            return r switch
            {
                "OK" => SyncedText,
                "FAILED" => "Studio Pro's Synchronize App Directory reported an error; check Studio Pro.",
                "BUSY" => "Studio Pro was busy (a dialog is open); use App › Synchronize App Directory there.",
                "NOTOPEN" => string.Empty,
                _ => "Use App › Synchronize App Directory in Studio Pro.",
            };
        }

        /// <summary>A Studio Pro window shows this app on the current branch ("App (Branch, Git)").</summary>
        private bool IsAppOpenInStudioPro()
        {
            if (!OperatingSystem.IsWindows())
                return false;

            var branch = _repo.CurrentBranch?.Name;
            if (string.IsNullOrEmpty(branch))
                return false;

            try
            {
                foreach (var p in System.Diagnostics.Process.GetProcessesByName("studiopro"))
                {
                    using (p)
                    {
                        var title = p.MainWindowTitle ?? string.Empty;
                        if (title.Contains($"({branch},", StringComparison.Ordinal) || title.Contains($"'{branch}'", StringComparison.Ordinal))
                            return true;
                    }
                }
            }
            catch
            {
                // cannot inspect processes: don't block
            }
            return false;
        }

        private void TryAutoMergeModelIndex(List<Models.Change> conflicts)
        {
            if (!_repo.IsMendix)
                return;

            var mpr = conflicts.Find(c => c.ConflictReason == Models.ConflictReason.BothModified && Mendix.MendixProject.IsMprPath(c.Path));
            if (mpr == null)
                return;

            // Once per conflict (merge/rebase step): don't retry after it was declined.
            var key = $"{mpr.Path}|{GetConflictStamp()}";
            if (_autoMergedModelIndex == key)
                return;
            _autoMergedModelIndex = key;

            Dispatcher.UIThread.Post(async () =>
            {
                try
                {
                    LastModelIndexMerge = await MergeModelIndexAsync(mpr);
                }
                catch (Exception e)
                {
                    LastModelIndexMerge = new Mendix.MprMergeResult { Message = e.Message };
                }
            });
        }

        private string GetConflictStamp()
        {
            foreach (var name in new[] { "MERGE_HEAD", "REBASE_HEAD", "CHERRY_PICK_HEAD", "REVERT_HEAD" })
            {
                var f = Path.Combine(_repo.GitDir, name);
                if (File.Exists(f))
                {
                    try
                    { return File.ReadAllText(f).Trim(); }
                    catch { /* ignore */ }
                }
            }
            return string.Empty;
        }

        /// <summary>Result of the last automatic model index merge (shown in the conflict panel).</summary>
        public Mendix.MprMergeResult LastModelIndexMerge
        {
            get => _lastModelIndexMerge;
            private set => SetProperty(ref _lastModelIndexMerge, value);
        }

        public async Task<bool> UseExternalMergeToolAsync(Models.Change change)
        {
            return await new Commands.MergeTool(_repo.FullPath, change?.Path).OpenAsync();
        }

        public void UseExternalDiffTool(Models.Change change, bool isUnstaged)
        {
            new Commands.DiffTool(_repo.FullPath, new Models.DiffOption(change, isUnstaged)).Open();
        }

        public async Task ContinueMergeAsync()
        {
            if (_inProgressContext != null)
            {
                using var lockWatcher = _repo.LockWatcher();
                IsCommitting = true;

                var mergeMsgFile = Path.Combine(_repo.GitDir, "MERGE_MSG");
                if (File.Exists(mergeMsgFile) && !string.IsNullOrWhiteSpace(_commitMessage))
                    await File.WriteAllTextAsync(mergeMsgFile, _commitMessage);

                var log = _repo.CreateLog($"Continue {_inProgressContext.Name}");
                await _inProgressContext.ContinueAsync(log);
                log.Complete();

                CommitMessage = string.Empty;
                IsCommitting = false;
            }
            else
            {
                _repo.MarkWorkingCopyDirtyManually();
            }
        }

        public async Task SkipMergeAsync()
        {
            if (_inProgressContext != null)
            {
                using var lockWatcher = _repo.LockWatcher();
                IsCommitting = true;

                var log = _repo.CreateLog($"Skip {_inProgressContext.Name}");
                await _inProgressContext.SkipAsync(log);
                log.Complete();

                CommitMessage = string.Empty;
                IsCommitting = false;
            }
            else
            {
                _repo.MarkWorkingCopyDirtyManually();
            }
        }

        public async Task AbortMergeAsync()
        {
            if (_inProgressContext != null)
            {
                using var lockWatcher = _repo.LockWatcher();
                IsCommitting = true;

                var log = _repo.CreateLog($"Abort {_inProgressContext.Name}");
                await _inProgressContext.AbortAsync(log);
                log.Complete();

                CommitMessage = string.Empty;
                IsCommitting = false;
            }
            else
            {
                _repo.MarkWorkingCopyDirtyManually();
            }
        }

        public void ApplyCommitMessageTemplate(Models.CommitTemplate tmpl)
        {
            CommitMessage = tmpl.Apply(_repo.CurrentBranch, _staged);
        }

        public async Task ClearCommitMessageHistoryAsync()
        {
            var sure = await App.AskConfirmAsync(App.Text("WorkingCopy.ClearCommitHistories.Confirm"));
            if (sure)
                _repo.UIStates.RecentCommitMessages.Clear();
        }

        public async Task CommitAsync(bool autoStage, bool autoPush)
        {
            if (string.IsNullOrWhiteSpace(_commitMessage))
                return;

            if (!_repo.CanCreatePopup())
            {
                _repo.SendNotification("Repository has an unfinished job! Please wait!", true);
                return;
            }

            if (autoStage && HasUnsolvedConflicts)
            {
                _repo.SendNotification("Repository has unsolved conflict(s). Auto-stage and commit is disabled!", true);
                return;
            }

            if (_repo.CurrentBranch is { IsDetachedHead: true })
            {
                var msg = App.Text("WorkingCopy.ConfirmCommitWithDetachedHead");
                var sure = await App.AskConfirmAsync(msg);
                if (!sure)
                    return;
            }

            if (!string.IsNullOrEmpty(_filter) && _staged.Count > _visibleStaged.Count)
            {
                var msg = App.Text("WorkingCopy.ConfirmCommitWithFilter", _staged.Count, _visibleStaged.Count, _staged.Count - _visibleStaged.Count);
                var sure = await App.AskConfirmAsync(msg);
                if (!sure)
                    return;
            }

            if (!_useAmend)
            {
                if ((!autoStage && _staged.Count == 0) || (autoStage && _cached.Count == 0))
                {
                    var rs = await App.AskConfirmEmptyCommitAsync(_cached.Count > 0, _selectedUnstaged is { Count: > 0 });
                    if (rs == Models.ConfirmEmptyCommitResult.Cancel)
                        return;

                    if (rs == Models.ConfirmEmptyCommitResult.StageAllAndCommit)
                        autoStage = true;
                    else if (rs == Models.ConfirmEmptyCommitResult.StageSelectedAndCommit)
                        await StageChangesAsync(_selectedUnstaged.Changes, null);
                }
            }

            using var lockWatcher = _repo.LockWatcher();
            IsCommitting = true;
            _repo.UIStates.AddRecentCommitMessage(_commitMessage);

            if (autoStage && _unstaged.Count > 0)
                await StageChangesAsync(_unstaged, null);

            var log = _repo.CreateLog("Commit");

            // Mendix: compute the Studio Pro metadata for what is staged *before* committing.
            TributaryGit.Mendix.MetadataNote mendixNote = null;
            if (WriteMendixMetadata && _repo.IsMendix)
            {
                var baseRev = _useAmend ? "HEAD^" : "HEAD";
                var repoPath = _repo.FullPath;
                var branchName = _repo.CurrentBranch?.Name;
                mendixNote = await Task.Run(() => TributaryGit.Mendix.MendixService.BuildNoteForIndex(repoPath, baseRev, branchName));
            }

            var succ = await new Commands.Commit(_repo.FullPath, _commitMessage, EnableSignOff, NoVerifyOnCommit, _useAmend, _resetAuthor)
                    .Use(log)
                    .RunAsync();

            if (succ && mendixNote != null)
            {
                var head = await TributaryGit.Mendix.NotesCommand.RevParseAsync(_repo.FullPath, "HEAD");
                if (!string.IsNullOrEmpty(head) && await TributaryGit.Mendix.MendixService.WriteNoteAsync(_repo.FullPath, head, mendixNote, log))
                    _repo.SendNotification($"Mendix metadata written: {mendixNote.ModelChanges.Count} model change(s), Studio Pro {mendixNote.ModelerVersion}.");
            }

            log.Complete();

            if (succ)
            {
                UseAmend = false;
                CommitMessage = string.Empty;

                if (autoPush && _repo.Remotes.Count > 0)
                {
                    Models.Branch pushBranch = null;
                    if (_repo.CurrentBranch == null)
                    {
                        var currentBranchName = await new Commands.QueryCurrentBranch(_repo.FullPath).GetResultAsync();
                        pushBranch = new Models.Branch() { Name = currentBranchName };
                    }

                    if (_repo.CanCreatePopup())
                        await _repo.ShowAndStartPopupAsync(new Push(_repo, pushBranch));
                }
            }

            _repo.MarkBranchesDirtyManually();
            _repo.RefreshSubmodules(); // Committing will not change submodule's HEAD (stage already changes it), So we need refresh submodules here manually.
            IsCommitting = false;
        }

        private List<Models.Change> GetVisibleChanges(List<Models.Change> changes)
        {
            if (string.IsNullOrEmpty(_filter))
                return changes;

            var visible = new List<Models.Change>();

            foreach (var c in changes)
            {
                if (c.Path.Contains(_filter, StringComparison.OrdinalIgnoreCase))
                    visible.Add(c);
            }

            return visible;
        }

        private async Task<List<Models.Change>> GetCanStageChangesAsync(List<Models.Change> changes)
        {
            if (!HasUnsolvedConflicts)
                return changes;

            var outs = new List<Models.Change>();
            foreach (var c in changes)
            {
                if (c.IsConflicted)
                {
                    if (c.ConflictReason is Models.ConflictReason.BothAdded or Models.ConflictReason.BothModified)
                    {
                        var state = await new Commands.QueryConflictFileState(_repo.FullPath, c).GetResultAsync();
                        if (state != Models.ConflictFileState.Resolved)
                            continue;
                    }
                    else
                    {
                        continue;
                    }
                }

                outs.Add(c);
            }

            return outs;
        }

        private List<Models.Change> GetStagedChanges(List<Models.Change> cached)
        {
            if (_useAmend)
            {
                var changes = new Commands.QueryStagedChangesWithAmend(_repo.FullPath).GetResult();
                changes.Sort((l, r) => Models.NumericSort.Compare(l.Path, r.Path));
                return changes;
            }

            var rs = new List<Models.Change>();
            foreach (var c in cached)
            {
                if (c.Index != Models.ChangeState.None)
                    rs.Add(c);
            }
            return rs;
        }

        private void UpdateDetail()
        {
            if (_selectedUnstaged is { Count: 1, HasFolder: false })
                SetDetail(_selectedUnstaged.Changes[0], true);
            else if (_selectedStaged is { Count: 1, HasFolder: false })
                SetDetail(_selectedStaged.Changes[0], false);
            else
                SetDetail(null, false);
        }

        private void UpdateInProgressState()
        {
            var oldType = _inProgressContext != null ? _inProgressContext.GetType() : null;

            if (File.Exists(Path.Combine(_repo.GitDir, "CHERRY_PICK_HEAD")))
                InProgressContext = new CherryPickInProgress(_repo);
            else if (Directory.Exists(Path.Combine(_repo.GitDir, "rebase-merge")))
                InProgressContext = new RebaseInProgress(_repo);
            else if (Directory.Exists(Path.Combine(_repo.GitDir, "rebase-apply")) && File.Exists(Path.Combine(_repo.GitDir, "rebase-apply", "applying")))
                InProgressContext = new AmInProgress(_repo);
            else if (File.Exists(Path.Combine(_repo.GitDir, "REVERT_HEAD")))
                InProgressContext = new RevertInProgress(_repo);
            else if (File.Exists(Path.Combine(_repo.GitDir, "MERGE_HEAD")))
                InProgressContext = new MergeInProgress(_repo);
            else
                InProgressContext = null;

            if (_inProgressContext == null)
            {
                if (Directory.Exists(Path.Combine(_repo.GitDir, "rebase-apply")))
                    Directory.Delete(Path.Combine(_repo.GitDir, "rebase-apply"), true);

                if (oldType != null && IsAutoLoadedCommitMessage())
                    CommitMessage = string.Empty;
                else if (string.IsNullOrEmpty(_commitMessage))
                    LoadCommitMessageFromFile(Path.Combine(_repo.GitDir, "MERGE_MSG"));

                return;
            }

            if (_inProgressContext.GetType() == oldType && !string.IsNullOrEmpty(_commitMessage))
                return;

            if (LoadCommitMessageFromFile(Path.Combine(_repo.GitDir, "MERGE_MSG")))
                return;

            if (_inProgressContext is RebaseInProgress rebasing)
            {
                if (!LoadCommitMessageFromFile(Path.Combine(_repo.GitDir, "rebase-merge", "message")))
                {
                    var message = new Commands.QueryCommitFullMessage(_repo.FullPath, rebasing.StoppedAt?.SHA ?? "HEAD").GetResult();
                    SetAutoLoadedCommitMessage(message);
                }
            }
            else if (_inProgressContext is AmInProgress applying)
            {
                LoadCommitMessageFromFile(Path.Combine(_repo.GitDir, "rebase-apply", "final-commit"));
            }
        }

        private bool LoadCommitMessageFromFile(string file)
        {
            if (!File.Exists(file))
                return false;

            var msg = File.ReadAllText(file).Trim();
            if (string.IsNullOrEmpty(msg))
                return false;

            SetAutoLoadedCommitMessage(msg);
            return true;
        }

        private void SetAutoLoadedCommitMessage(string msg)
        {
            _autoLoadedCommitMessage = msg;
            CommitMessage = msg;
        }

        private bool IsAutoLoadedCommitMessage()
        {
            return !string.IsNullOrEmpty(_autoLoadedCommitMessage) &&
                string.Equals(_autoLoadedCommitMessage, _commitMessage, StringComparison.Ordinal);
        }

        private void SetDetail(Models.Change change, bool isUnstaged)
        {
            if (_isLoadingData)
                return;

            if (change == null)
                DetailContext = null;
            // Only open conflicts (git's, and the documents Studio Pro marks as conflicted - those are listed as
            // conflicted too) open the conflict view. A staged, already merged document shows its normal diff.
            else if (change.IsConflicted)
                DetailContext = new Conflict(_repo, this, change);
            else
                DetailContext = new DiffContext(_repo.FullPath, new Models.DiffOption(change, isUnstaged), _detailContext as DiffContext);
        }

        /// <summary>
        ///     Mendix: unmerged model documents that one side only added, or both sides deleted (git rename-detection
        ///     artifacts, shown as UA / AU / DD). They have one obvious answer; see <see cref="ResolveModelArtifactsAsync"/>.
        /// </summary>
        public int ModelArtifactCount
        {
            get => _modelArtifactCount;
            private set
            {
                if (SetProperty(ref _modelArtifactCount, value))
                    OnPropertyChanged(nameof(HasModelArtifacts));
            }
        }

        public bool HasModelArtifacts => _modelArtifactCount > 0;

        public async Task ResolveModelArtifactsAsync()
        {
            if (!_repo.IsMendix || _modelArtifactCount == 0)
                return;

            var log = _repo.CreateLog("Resolve Model Documents");
            log.AppendLine("$ Resolving model documents added by one side only or deleted on both sides\n");
            var repoPath = _repo.FullPath;
            try
            {
                HashSet<string> resolved;
                using (_repo.LockWatcher())
                    resolved = await Task.Run(() => Mendix.ConflictAutoResolver.ResolveUnitArtifacts(repoPath, log));
                log.AppendLine($"Resolved {resolved.Count} document(s).");
                if (resolved.Count > 0)
                    await SyncStudioProAsync(log);
            }
            catch (Exception e)
            {
                log.AppendLine($"Resolve all stopped: {e.Message}");
                Models.Notification.Send(repoPath, $"Resolve all stopped: {e.Message}", true);
            }
            log.Complete();
            _repo.MarkWorkingCopyDirtyManually();
        }

        /// <summary>
        ///     Mendix, during a merge / cherry-pick / revert / rebase step: a model document both sides changed. Studio Pro
        ///     keeps such conflicts in the model index instead of in git's index, so they are found from the commits.
        /// </summary>
        public bool IsModelDocumentChangedOnBothSides(string path)
        {
            if (!_repo.IsMendix || _inProgressContext == null || !Mendix.MendixProject.IsUnitPath(path))
                return false;

            var stamp = $"{_inProgressContext.GetType().Name}|{GetConflictStamp()}";
            if (_bothSidesStamp != stamp)
            {
                var list = Mendix.ModelMergeSides.DocumentsChangedOnBothSides(_repo.FullPath);
                _bothSides = list == null ? new HashSet<string>() : new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);
                _bothSidesStamp = stamp;
                _resolvedModelDocs.Clear();
            }
            var p = path.Replace('\\', '/');
            return _bothSides.Contains(p) && !_resolvedModelDocs.Contains(p);
        }

        private bool IsChanged(List<Models.Change> old, List<Models.Change> cur)
        {
            if (old.Count != cur.Count)
                return true;

            for (int idx = 0; idx < old.Count; idx++)
            {
                var o = old[idx];
                var c = cur[idx];
                if (!o.Path.Equals(c.Path, StringComparison.Ordinal) || o.Index != c.Index || o.WorkTree != c.WorkTree)
                    return true;
            }

            return false;
        }

        /// <summary>Selects the first conflicted file (the in-progress band's Resolve button).</summary>
        public void SelectFirstConflict()
        {
            var conflicts = _cached.FindAll(x => x.IsConflicted);
            if (conflicts.Count > 0)
                SelectedUnstaged = new(new List<Models.Change> { FindFirstConflict(conflicts) });
        }

        private Models.Change FindFirstConflict(List<Models.Change> conflicts)
        {
            if (conflicts.Count == 1 || Preferences.Instance.ChangeViewMode != Models.ChangeViewMode.Tree)
                return conflicts[0];

            var finder = (ChangeInTree l, ChangeInTree r) =>
            {
                var lDirs = l.PathSegments.Length - 1;
                var rDirs = r.PathSegments.Length - 1;
                if (lDirs == 0)
                {
                    if (rDirs == 0)
                        return Models.NumericSort.Compare(l.PathSegments[0], r.PathSegments[0]) <= 0 ? l : r;
                    else
                        return r;
                }
                else if (rDirs == 0)
                {
                    return l;
                }

                var min = Math.Min(lDirs, rDirs);
                for (var idx = 0; idx < min; idx++)
                {
                    var cmp = Models.NumericSort.Compare(l.PathSegments[idx], r.PathSegments[idx]);
                    if (cmp < 0)
                        return l;
                    else if (cmp > 0)
                        return r;
                }

                if (lDirs == rDirs)
                    return Models.NumericSort.Compare(l.PathSegments[^1], r.PathSegments[^1]) <= 0 ? l : r;

                return lDirs < rDirs ? r : l;
            };

            var collection = new List<ChangeInTree>();
            foreach (var c in conflicts)
                collection.Add(new ChangeInTree(c));

            var first = collection[0];
            for (var idx = 1; idx < collection.Count; idx++)
                first = finder(first, collection[idx]);

            return first.Change;
        }

        private class ChangeInTree
        {
            public Models.Change Change { get; set; }
            public string[] PathSegments { get; set; }

            public ChangeInTree(Models.Change change)
            {
                Change = change;
                PathSegments = change.Path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            }
        }

        private Repository _repo = null;
        private bool _isLoadingData = false;
        private bool _isStaging = false;
        private bool _isUnstaging = false;
        private bool _isCommitting = false;
        private bool _useAmend = false;
        private bool _resetAuthor = false;
        private bool _hasRemotes = false;
        private List<Models.Change> _cached = [];
        private string _autoMergedModelIndex = null;
        private string _bothSidesStamp = null;
        private int _modelArtifactCount = 0;
        private HashSet<string> _bothSides = new();
        private readonly HashSet<string> _resolvedModelDocs = new(StringComparer.OrdinalIgnoreCase);
        private Mendix.MprMergeResult _lastModelIndexMerge = null;
        private List<Models.Change> _unstaged = [];
        private List<Models.Change> _visibleUnstaged = [];
        private List<Models.Change> _staged = [];
        private List<Models.Change> _visibleStaged = [];
        private ChangeSelection _selectedUnstaged = new(null);
        private ChangeSelection _selectedStaged = new(null);
        private object _detailContext = null;
        private string _filter = string.Empty;
        private string _commitMessage = string.Empty;

        private bool _hasUnsolvedConflicts = false;
        private int _conflictCount = 0;
        private InProgressContext _inProgressContext = null;
        private string _autoLoadedCommitMessage = null;
    }
}
