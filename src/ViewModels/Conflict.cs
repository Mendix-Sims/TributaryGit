using System.IO;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace TributaryGit.ViewModels
{
    public class Conflict : ObservableObject
    {
        public string Marker
        {
            get => _change.ConflictMarker;
        }

        public string Description
        {
            get => _change.ConflictDesc;
        }

        public Models.ConflictFileState State
        {
            get => _state;
            private set
            {
                if (SetProperty(ref _state, value))
                {
                    OnPropertyChanged(nameof(ShowPlainPanel));
                    OnPropertyChanged(nameof(ShowModelPanel));
                }
            }
        }

        public object Theirs
        {
            get => _theirs;
            private set => SetProperty(ref _theirs, value);
        }

        public object Mine
        {
            get => _mine;
            private set => SetProperty(ref _mine, value);
        }

        /// <summary>Mendix model index (.mpr): merged row by row instead of "use mine / use theirs".</summary>
        public bool IsModelIndex
        {
            get;
        }

        public string ModelIndexMessage
        {
            get => _modelIndexMessage;
            private set => SetProperty(ref _modelIndexMessage, value);
        }

        public bool IsMergingModelIndex
        {
            get => _isMergingModelIndex;
            private set => SetProperty(ref _isMergingModelIndex, value);
        }

        /// <summary>Mendix model unit: Studio Pro-style three-way comparison (Original / Mine / Theirs). null until loaded, or when not a model unit.</summary>
        public Mendix.ModelConflict ModelView
        {
            get => _modelView;
            private set
            {
                if (SetProperty(ref _modelView, value))
                {
                    OnPropertyChanged(nameof(HasModelView));
                    OnPropertyChanged(nameof(ShowPlainPanel));
                    OnPropertyChanged(nameof(ShowModelPanel));
                }
            }
        }

        public bool HasModelView => _modelView != null;
        public bool ShowPlainPanel => _state != Models.ConflictFileState.Resolved && _modelView == null;
        public bool ShowModelPanel => _state != Models.ConflictFileState.Resolved && _modelView != null;

        public Conflict(Repository repo, WorkingCopy wc, Models.Change change)
        {
            _repo = repo;
            _wc = wc;
            _change = change;

            if (repo.IsMendix && Mendix.MendixProject.IsUnitPath(change.Path) && (change.IsConflicted || wc.IsModelDocumentChangedOnBothSides(change.Path)))
            {
                Task.Run(async () =>
                {
                    // Studio Pro's words: "Local branch" and "Server" (or the branch being merged when it is local).
                    var source = (wc.InProgressContext as MergeInProgress)?.SourceName ?? string.Empty;
                    var theirsLabel = string.IsNullOrEmpty(source) || source.StartsWith("origin/", System.StringComparison.Ordinal) || source.Contains("/") ? "Server" : source;
                    var view = await Mendix.ModelConflict.TryCreateAsync(repo.FullPath, change.Path, "Local branch", theirsLabel).ConfigureAwait(false);
                    if (view != null)
                        {
                        view.Branch = repo.CurrentBranch?.Name ?? string.Empty;
                        Dispatcher.UIThread.Post(() => ModelView = view);
                    }
                });
            }

            IsModelIndex = repo.IsMendix && change.ConflictReason == Models.ConflictReason.BothModified && Mendix.MendixProject.IsMprPath(change.Path);
            if (IsModelIndex)
            {
                ModelIndexMessage = wc.LastModelIndexMerge?.Message ?? "Merging the model index row by row, like Studio Pro...";
                wc.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(WorkingCopy.LastModelIndexMerge) && wc.LastModelIndexMerge != null)
                        ModelIndexMessage = wc.LastModelIndexMerge.Message;
                };
            }

            Task.Run(async () =>
            {
                _head = new Commands.QuerySingleCommit(repo.FullPath, "HEAD").GetResult();

                var (mine, theirs) = wc.InProgressContext switch
                {
                    CherryPickInProgress cherryPick => (_head, cherryPick.Head),
                    RebaseInProgress rebase => (rebase.Onto, rebase.StoppedAt),
                    AmInProgress applying => (_head, (object)"Patch"),
                    RevertInProgress revert => (_head, revert.Head),
                    MergeInProgress merge => (_head, merge.Source),
                    _ => (_head, (object)"Stash or Patch"),
                };

                var state = Models.ConflictFileState.Unknown;
                // Mendix model documents: their conflict state comes from the model merge (and, for a merge started in
                // Studio Pro, from Studio Pro's mark in the .mpr), not from git's file state - git may already see them
                // as merged, which would wrongly show "File Conflicts Are Resolved".
                var isModelDocument = repo.IsMendix && Mendix.MendixProject.IsUnitPath(_change.Path);
                if (!isModelDocument && (_change.ConflictReason is Models.ConflictReason.BothAdded or Models.ConflictReason.BothModified) && !Directory.Exists(Path.Combine(_repo.FullPath, _change.Path)))
                    state = await new Commands.QueryConflictFileState(repo.FullPath, change)
                        .GetResultAsync()
                        .ConfigureAwait(false);

                Dispatcher.UIThread.Post(() =>
                {
                    State = state;
                    Mine = mine;
                    Theirs = theirs;
                });
            });
        }

        /// <summary>Message after "Merge both" (why it could not merge, or what to do next).</summary>
        public string ModelMergeMessage
        {
            get => _modelMergeMessage;
            private set => SetProperty(ref _modelMergeMessage, value);
        }

        public bool IsMergingModelUnit
        {
            get => _isMergingModelUnit;
            private set => SetProperty(ref _isMergingModelUnit, value);
        }

        /// <summary>Green band "Save": writes the document merged with the chosen sides and stages it.</summary>
        public async Task SaveModelMergeAsync()
        {
            if (_modelView == null || IsMergingModelUnit || !_modelView.IsResolved)
                return;
            IsMergingModelUnit = true;
            ModelMergeMessage = "Saving...";
            try
            {
                var r = await _wc.MergeModelUnitAsync(_change, _modelView.Choices(), _modelView.ChangesPaneItem, _modelView.ChangesPaneModule);
                ModelMergeMessage = r.Success
                    ? r.Message + " Open the app in Studio Pro to check the result before committing."
                    : r.Conflicts.Count > 0
                        ? $"{r.Message} First: {r.Conflicts[0]}"
                        : r.Message;
            }
            catch (System.Exception e)
            {
                ModelMergeMessage = e.Message;
            }
            IsMergingModelUnit = false;
        }

        public void DiscardModelChoices()
        {
            _modelView?.Discard();
            ModelMergeMessage = string.Empty;
        }

        public void ResolveAllConflicts(bool mine)
        {
            _modelView?.ResolveAllConflicts(mine ? Mendix.MergeSide.Mine : Mendix.MergeSide.Theirs);
        }

        public void EnterInteractiveMerge() => _modelView?.EnterInteractive();

        public void CancelInteractiveMerge()
        {
            _modelView?.Cancel();
            ModelMergeMessage = string.Empty;
        }

        public void ResolveSelectedConflict(bool mine) => _modelView?.ResolveSelected(mine ? Mendix.MergeSide.Mine : Mendix.MergeSide.Theirs);

        public async Task UseTheirsAsync()
        {
            if (_modelView != null)
                await ResolveWholeDocumentAsync(Mendix.MergeSide.Theirs);
            else
                await _wc.UseTheirsAsync([_change]);
        }

        public async Task UseMineAsync()
        {
            if (_modelView != null)
                await ResolveWholeDocumentAsync(Mendix.MergeSide.Mine);
            else
                await _wc.UseMineAsync([_change]);
        }

        /// <summary>Mendix document: one side's whole version, taken from the commits (also when git shows no conflict).</summary>
        private async Task ResolveWholeDocumentAsync(Mendix.MergeSide side)
        {
            if (IsMergingModelUnit)
                return;
            IsMergingModelUnit = true;
            try
            {
                var r = await _wc.MergeModelUnitAsync(_change, new System.Collections.Generic.Dictionary<System.Guid, Mendix.MergeSide> { [Mendix.UnitMerge.WholeDocument] = side }, _modelView.ChangesPaneItem, _modelView.ChangesPaneModule);
                ModelMergeMessage = r.Message;
            }
            catch (System.Exception e)
            {
                ModelMergeMessage = e.Message;
            }
            IsMergingModelUnit = false;
        }

        public async Task MergeModelIndexAsync()
        {
            if (!IsModelIndex || IsMergingModelIndex)
                return;
            IsMergingModelIndex = true;
            var r = await _wc.MergeModelIndexAsync(_change);
            ModelIndexMessage = r.Message;
            IsMergingModelIndex = false;
        }

        public MergeConflictEditor CreateOpenMergeEditorRequest()
        {
            return _state == Models.ConflictFileState.UnmergedText ? new MergeConflictEditor(_repo, _head, _change.Path) : null;
        }

        public async Task MergeExternalAsync()
        {
            if (_state == Models.ConflictFileState.UnmergedText)
                await _wc.UseExternalMergeToolAsync(_change);
        }

        private Repository _repo = null;
        private WorkingCopy _wc = null;
        private Models.Change _change = null;
        private Models.Commit _head = null;
        private Models.ConflictFileState _state = Models.ConflictFileState.Unknown;
        private object _mine = null;
        private object _theirs = null;
        private string _modelIndexMessage = string.Empty;
        private bool _isMergingModelIndex = false;
        private Mendix.ModelConflict _modelView = null;
        private string _modelMergeMessage = string.Empty;
        private bool _isMergingModelUnit = false;
    }
}
