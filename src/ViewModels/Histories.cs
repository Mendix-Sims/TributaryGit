using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace TributaryGit.ViewModels
{
    public class Histories : ObservableObject
    {
        public bool IsLoading
        {
            get => _isLoading;
            set => SetProperty(ref _isLoading, value);
        }

        public bool IsSearchingCommits
        {
            get => _isSearchingCommits;
            set
            {
                if (value)
                    _repo.SelectedViewIndex = 0;
                else
                    _searchCommitContext.EndSearch();

                SetProperty(ref _isSearchingCommits, value);
            }
        }

        public SearchCommitContext SearchCommitContext
        {
            get => _searchCommitContext;
        }

        public bool EnableTopoOrder
        {
            get => _repo.UIStates.EnableTopoOrderInHistory;
            set
            {
                if (value != _repo.UIStates.EnableTopoOrderInHistory)
                {
                    _repo.UIStates.EnableTopoOrderInHistory = value;
                    _repo.RefreshCommits();
                }
            }
        }

        public bool CanToggleReflog
        {
            get => !_repo.UIStates.FocusOnCurrentBranch;
        }

        public bool IsAuthorColumnVisible
        {
            get => _repo.UIStates.IsAuthorColumnVisibleInHistory;
            set
            {
                if (_repo.UIStates.IsAuthorColumnVisibleInHistory != value)
                {
                    _repo.UIStates.IsAuthorColumnVisibleInHistory = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsSHAColumnVisible
        {
            get => _repo.UIStates.IsSHAColumnVisibleInHistory;
            set
            {
                if (_repo.UIStates.IsSHAColumnVisibleInHistory != value)
                {
                    _repo.UIStates.IsSHAColumnVisibleInHistory = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsAuthorTimeColumnVisible
        {
            get => _repo.UIStates.IsAuthorTimeColumnVisibleInHistory;
            set
            {
                if (_repo.UIStates.IsAuthorTimeColumnVisibleInHistory != value)
                {
                    _repo.UIStates.IsAuthorTimeColumnVisibleInHistory = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsCommitTimeColumnVisible
        {
            get => _repo.UIStates.IsCommitTimeColumnVisibleInHistory;
            set
            {
                if (_repo.UIStates.IsCommitTimeColumnVisibleInHistory != value)
                {
                    _repo.UIStates.IsCommitTimeColumnVisibleInHistory = value;
                    OnPropertyChanged();
                }
            }
        }

        public List<Models.Commit> Commits
        {
            get => _commits;
            set
            {
                // Keep the full list; what is shown hides the commits of collapsed merges (Fork style).
                _allCommits = value ?? [];
                _mergedCache.Clear();
                _commitIndex = null;

                var visible = ApplyCollapsedMerges(_allCommits);
                GenerateGraph(visible);
                if (SetProperty(ref _commits, visible))
                    PostCommitsChanged();
            }
        }

        public bool IsMergeCollapsed(string sha) => _collapsedMerges.Contains(sha);

        /// <summary>Collapses/expands the commits that a merge brought in (clicking the merge node in the graph).</summary>
        public void ToggleMergeCollapse(string sha)
        {
            if (!_collapsedMerges.Remove(sha))
                _collapsedMerges.Add(sha);

            var visible = ApplyCollapsedMerges(_allCommits);
            GenerateGraph(visible);
            _commits = visible;
            OnPropertyChanged(nameof(Commits));
            PostCommitsChanged();
        }

        /// <summary>
        ///     The commits a merge brought in: reachable from its 2nd+ parents but not from its 1st parent
        ///     (limited to the commits loaded in the history). Same as `git log M^1..M^2`.
        /// </summary>
        public List<Models.Commit> GetMergedCommits(Models.Commit merge)
        {
            if (merge == null || merge.Parents.Count < 2)
                return [];
            if (_mergedCache.TryGetValue(merge.SHA, out var cached))
                return cached;

            if (_commitIndex == null)
            {
                _commitIndex = new Dictionary<string, Models.Commit>(_allCommits.Count);
                foreach (var c in _allCommits)
                    _commitIndex[c.SHA] = c;
            }

            var mainline = new HashSet<string>();
            var stack = new Stack<string>();
            stack.Push(merge.Parents[0]);
            while (stack.Count > 0)
            {
                var sha = stack.Pop();
                if (!mainline.Add(sha) || !_commitIndex.TryGetValue(sha, out var c))
                    continue;
                foreach (var p in c.Parents)
                    stack.Push(p);
            }

            var merged = new HashSet<string>();
            for (var i = 1; i < merge.Parents.Count; i++)
                stack.Push(merge.Parents[i]);
            while (stack.Count > 0)
            {
                var sha = stack.Pop();
                if (mainline.Contains(sha) || !merged.Add(sha) || !_commitIndex.TryGetValue(sha, out var c))
                    continue;
                foreach (var p in c.Parents)
                    stack.Push(p);
            }

            var result = new List<Models.Commit>();
            foreach (var c in _allCommits)
            {
                if (merged.Contains(c.SHA))
                    result.Add(c);
            }

            _mergedCache[merge.SHA] = result;
            return result;
        }

        /// <summary>
        ///     Fork-style hover preview of a merge: the commits on both sides back to the merge base
        ///     (`git log M^1...M^2`), with nested merges shown collapsed (their merged-in commits left out).
        /// </summary>
        public (List<Models.Commit> Rows, HashSet<string> NestedMerges, int Total) GetMergePreview(Models.Commit merge, ISet<string> expandedNested = null)
        {
            var nested = new HashSet<string>();
            if (merge == null || merge.Parents.Count < 2)
                return ([], nested, 0);

            EnsureCommitIndex();
            var left = Ancestors(merge.Parents[0]);
            var right = new HashSet<string>();
            for (var i = 1; i < merge.Parents.Count; i++)
                right.UnionWith(Ancestors(merge.Parents[i]));

            var sym = new HashSet<string>(left);
            sym.SymmetricExceptWith(right);

            var hidden = new HashSet<string>();
            foreach (var c in _allCommits)
            {
                if (sym.Contains(c.SHA) && c.Parents.Count > 1 && !hidden.Contains(c.SHA))
                {
                    if (expandedNested != null && expandedNested.Contains(c.SHA))
                        continue; // expanded in the preview: show what it merged

                    nested.Add(c.SHA);
                    foreach (var m in GetMergedCommits(c))
                        hidden.Add(m.SHA);
                }
            }

            var rows = new List<Models.Commit>();
            foreach (var c in _allCommits)
            {
                if (sym.Contains(c.SHA) && !hidden.Contains(c.SHA))
                    rows.Add(c);
            }
            return (rows, nested, sym.Count);
        }

        private void EnsureCommitIndex()
        {
            if (_commitIndex != null)
                return;
            _commitIndex = new Dictionary<string, Models.Commit>(_allCommits.Count);
            foreach (var c in _allCommits)
                _commitIndex[c.SHA] = c;
        }

        private HashSet<string> Ancestors(string start)
        {
            var set = new HashSet<string>();
            var stack = new Stack<string>();
            stack.Push(start);
            while (stack.Count > 0)
            {
                var sha = stack.Pop();
                if (!_commitIndex.TryGetValue(sha, out var c) || !set.Add(sha))
                    continue;
                foreach (var p in c.Parents)
                    stack.Push(p);
            }
            return set;
        }

        private List<Models.Commit> ApplyCollapsedMerges(List<Models.Commit> all)
        {
            if (_collapsedMerges.Count == 0 || all.Count == 0)
                return all;

            var hidden = new HashSet<string>();
            foreach (var c in all)
            {
                if (c.Parents.Count > 1 && _collapsedMerges.Contains(c.SHA) && !hidden.Contains(c.SHA))
                {
                    foreach (var m in GetMergedCommits(c))
                        hidden.Add(m.SHA);
                }
            }

            if (hidden.Count == 0)
                return all;

            var visible = new List<Models.Commit>(all.Count - hidden.Count);
            foreach (var c in all)
            {
                if (!hidden.Contains(c.SHA))
                    visible.Add(c);
            }
            return visible;
        }

        public Models.CommitGraph Graph
        {
            get => _graph;
            set => SetProperty(ref _graph, value);
        }

        public Models.CommitGraphHighlighting GraphHighlighting
        {
            get => _repo.UIStates.GraphHighlighting;
            set
            {
                if (_repo.UIStates.GraphHighlighting != value)
                {
                    _repo.UIStates.GraphHighlighting = value;
                    GenerateGraph(_commits);
                }
            }
        }

        public List<Models.Commit> SelectedCommits
        {
            get => _selectedCommits;
            set
            {
                var oldCount = _selectedCommits.Count;
                if (SetProperty(ref _selectedCommits, value) && oldCount + value.Count > 0)
                    PostSelectedCommitsChanged();
            }
        }

        public object DetailContext
        {
            get => _detailContext;
            set
            {
                if (SetProperty(ref _detailContext, value))
                    OnPropertyChanged(nameof(IsOpenAsStandaloneVisible));
            }
        }

        public Models.Bisect Bisect
        {
            get => _bisect;
            private set => SetProperty(ref _bisect, value);
        }

        public Models.Branch CurrentBranch
        {
            get => _currentBranch;
            set => SetProperty(ref _currentBranch, value);
        }

        public bool HasSingleRemote
        {
            get => _hasSingleRemote;
            set => SetProperty(ref _hasSingleRemote, value);
        }

        public AvaloniaList<Models.IssueTracker> IssueTrackers
        {
            get => _repo.IssueTrackers;
        }

        public GridLength LeftArea
        {
            get => _leftArea;
            set => SetProperty(ref _leftArea, value);
        }

        public GridLength RightArea
        {
            get => _rightArea;
            set => SetProperty(ref _rightArea, value);
        }

        public GridLength TopArea
        {
            get => _topArea;
            set => SetProperty(ref _topArea, value);
        }

        public GridLength BottomArea
        {
            get => _isCollapseDetails ? new GridLength(28, GridUnitType.Pixel) : _bottomArea;
            set
            {
                if (!Preferences.Instance.UseTwoColumnsLayoutInHistories && !_isCollapseDetails)
                    SetProperty(ref _bottomArea, value);
            }
        }

        public double AuthorColumnWidth
        {
            get => _repo.UIStates.AuthorColumnWidth;
            set => _repo.UIStates.AuthorColumnWidth = value;
        }

        public bool IsOpenAsStandaloneVisible
        {
            get => DetailContext is CommitDetail or RevisionCompare;
        }

        public bool IsCollapseDetails
        {
            get => _isCollapseDetails;
            set
            {
                if (!Preferences.Instance.UseTwoColumnsLayoutInHistories && SetProperty(ref _isCollapseDetails, value))
                {
                    OnPropertyChanged(nameof(TopArea));
                    OnPropertyChanged(nameof(BottomArea));
                }
            }
        }

        public Histories(Repository repo)
        {
            _repo = repo;
            _commitDetailSharedData = new CommitDetailSharedData();
            _searchCommitContext = new SearchCommitContext(repo.FullPath, this);
        }

        public bool HasShowFlag(Models.HistoryShowFlags flag)
        {
            return _repo.UIStates.HistoryShowFlags.HasFlag(flag);
        }

        public void ToggleShowFlag(Models.HistoryShowFlags flag)
        {
            if (HasShowFlag(flag))
                _repo.UIStates.HistoryShowFlags -= flag;
            else
                _repo.UIStates.HistoryShowFlags |= flag;
            _repo.RefreshCommits();
        }

        public Models.BisectState UpdateBisectInfo()
        {
            var test = Path.Combine(_repo.GitDir, "BISECT_START");
            if (!File.Exists(test))
            {
                Bisect = null;
                return Models.BisectState.None;
            }

            var head = new Commands.QueryRevisionByRefName(_repo.FullPath, "HEAD").GetResult();
            var info = new Models.Bisect();
            var markedHead = false;
            var dir = Path.Combine(_repo.GitDir, "refs", "bisect");
            if (Directory.Exists(dir))
            {
                var files = new DirectoryInfo(dir).GetFiles();
                foreach (var file in files)
                {
                    var sha = File.ReadAllText(file.FullName).Trim();
                    if (!markedHead)
                        markedHead = head.Equals(sha, StringComparison.Ordinal);

                    if (file.Name.StartsWith("bad"))
                        info.Bads.Add(sha);
                    else if (file.Name.StartsWith("good"))
                        info.Goods.Add(sha);
                    else if (file.Name.StartsWith("skip"))
                        info.Skipped.Add(sha);
                }
            }

            Bisect = info;

            if (info.Bads.Count == 0)
                return Models.BisectState.WaitingForFirstBad;

            if (markedHead)
                return Models.BisectState.WaitingForCheckoutAnother;

            if (info.Goods.Count == 0)
                return Models.BisectState.WaitingForFirstGood;

            return Models.BisectState.WaitingForMark;
        }

        public void NavigateTo(string commitSHA)
        {
            var commit = _commits.Find(x => x.SHA.StartsWith(commitSHA, StringComparison.Ordinal));
            if (commit != null)
            {
                SelectedCommits = [commit];
                return;
            }

            Task.Run(async () =>
            {
                var c = await new Commands.QuerySingleCommit(_repo.FullPath, commitSHA)
                    .GetResultAsync()
                    .ConfigureAwait(false);

                Dispatcher.UIThread.Post(() =>
                {
                    _ignoreSelectionChange = true;
                    SelectedCommits = [];

                    if (_detailContext is CommitDetail detail)
                    {
                        detail.Commit = c;
                    }
                    else
                    {
                        var commitDetail = new CommitDetail(_repo, _commitDetailSharedData);
                        commitDetail.Commit = c;
                        DetailContext = commitDetail;
                    }

                    _ignoreSelectionChange = false;
                });
            });
        }

        public async Task<Models.Commit> GetCommitAsync(string sha)
        {
            return await new Commands.QuerySingleCommit(_repo.FullPath, sha)
                .GetResultAsync()
                .ConfigureAwait(false);
        }

        public void CheckoutCommitDetached(Models.Commit c)
        {
            if (!c.IsCurrentHead && _repo.CanCreatePopup())
                _repo.ShowPopup(new CheckoutDetached(_repo, c));
        }

        public async Task<bool> CheckoutBranchByDecoratorAsync(Models.Decorator decorator)
        {
            if (decorator == null)
                return false;

            if (decorator.Type == Models.DecoratorType.CurrentBranchHead ||
                decorator.Type == Models.DecoratorType.CurrentCommitHead)
                return true;

            if (decorator.Type == Models.DecoratorType.LocalBranchHead)
            {
                var b = _repo.Branches.Find(x => x.Name == decorator.Name);
                if (b == null)
                    return false;

                await _repo.CheckoutBranchAsync(b);
                return true;
            }

            if (decorator.Type == Models.DecoratorType.RemoteBranchHead)
            {
                var rb = _repo.Branches.Find(x => x.FriendlyName == decorator.Name);
                if (rb == null)
                    return false;

                var lb = _repo.Branches.Find(x => x.IsLocal && x.Upstream == rb.FullName);
                if (lb == null || lb.Ahead.Count > 0)
                {
                    if (_repo.CanCreatePopup())
                        _repo.ShowPopup(new CreateBranch(_repo, rb));
                }
                else if (lb.Behind.Count > 0)
                {
                    if (_repo.CanCreatePopup())
                        _repo.ShowPopup(new CheckoutAndFastForward(_repo, lb, rb));
                }
                else if (!lb.IsCurrent)
                {
                    await _repo.CheckoutBranchAsync(lb);
                }

                return true;
            }

            return false;
        }

        public async Task CheckoutBranchByCommitAsync(Models.Commit commit)
        {
            if (commit.IsCurrentHead)
                return;

            Models.Branch firstRemoteBranch = null;
            foreach (var d in commit.Decorators)
            {
                if (d.Type == Models.DecoratorType.LocalBranchHead)
                {
                    var b = _repo.Branches.Find(x => x.Name == d.Name);
                    if (b == null)
                        continue;

                    await _repo.CheckoutBranchAsync(b);
                    return;
                }

                if (d.Type == Models.DecoratorType.RemoteBranchHead)
                {
                    var rb = _repo.Branches.Find(x => x.FriendlyName == d.Name);
                    if (rb == null)
                        continue;

                    var lb = _repo.Branches.Find(x => x.IsLocal && x.Upstream == rb.FullName);
                    if (lb != null && lb.Behind.Count > 0 && lb.Ahead.Count == 0)
                    {
                        if (_repo.CanCreatePopup())
                            _repo.ShowPopup(new CheckoutAndFastForward(_repo, lb, rb));
                        return;
                    }

                    firstRemoteBranch ??= rb;
                }
            }

            if (_repo.CanCreatePopup())
            {
                if (firstRemoteBranch != null)
                    _repo.ShowPopup(new CreateBranch(_repo, firstRemoteBranch));
                else if (!_repo.IsBare)
                    _repo.ShowPopup(new CheckoutDetached(_repo, commit));
            }
        }

        public async Task CherryPickAsync(Models.Commit commit)
        {
            if (_repo.CanCreatePopup())
            {
                if (commit.Parents.Count <= 1)
                {
                    _repo.ShowPopup(new CherryPick(_repo, [commit]));
                }
                else
                {
                    var parents = new List<Models.Commit>();
                    foreach (var sha in commit.Parents)
                    {
                        var parent = _commits.Find(x => x.SHA.Equals(sha, StringComparison.Ordinal));
                        if (parent == null)
                            parent = await new Commands.QuerySingleCommit(_repo.FullPath, sha).GetResultAsync();

                        if (parent != null)
                            parents.Add(parent);
                    }

                    _repo.ShowPopup(new CherryPick(_repo, commit, parents));
                }
            }
        }

        public async Task<string> GetCommitFullMessageAsync(Models.Commit commit)
        {
            return await new Commands.QueryCommitFullMessage(_repo.FullPath, commit.SHA)
                .GetResultAsync()
                .ConfigureAwait(false);
        }

        public async Task<Models.Commit> CompareWithHeadAsync(Models.Commit commit)
        {
            var head = _commits.Find(x => x.IsCurrentHead);
            if (head == null)
            {
                _searchCommitContext.Selected = null;
                head = await new Commands.QuerySingleCommit(_repo.FullPath, "HEAD").GetResultAsync();
                if (head != null)
                    DetailContext = new RevisionCompare(_repo, commit, head);

                return null;
            }

            return head;
        }

        public void CompareWithWorktree(Models.Commit commit)
        {
            DetailContext = new RevisionCompare(_repo, commit, null);
        }

        private void PostCommitsChanged()
        {
            if (_selectedCommits.Count == 0)
                return;

            if (_commits.Count == 0 || _selectedCommits.Count > 20)
            {
                SelectedCommits = [];
                return;
            }

            var set = new HashSet<string>();
            foreach (var c in _selectedCommits)
                set.Add(c.SHA);

            var selected = new List<Models.Commit>();
            foreach (var c in _commits)
            {
                if (set.Contains(c.SHA))
                {
                    selected.Add(c);
                    set.Remove(c.SHA);
                    if (set.Count == 0)
                        break;
                }
            }

            SelectedCommits = selected;
        }

        private void PostSelectedCommitsChanged()
        {
            if (_ignoreSelectionChange)
                return;

            if (_selectedCommits.Count == 0)
            {
                _searchCommitContext.Selected = null;
                DetailContext = Models.Null.Instance;
            }
            else if (_selectedCommits.Count == 1)
            {
                var c = _selectedCommits[0];
                if (_isSearchingCommits)
                {
                    if (_searchCommitContext.Selected == null || !_searchCommitContext.Selected.SHA.Equals(c.SHA, StringComparison.Ordinal))
                        _searchCommitContext.Selected = _searchCommitContext.Results?.Find(x => x.SHA.Equals(c.SHA, StringComparison.Ordinal));
                }

                if (_detailContext is CommitDetail detail)
                    detail.Commit = c;
                else
                    DetailContext = new CommitDetail(_repo, _commitDetailSharedData) { Commit = c };
            }
            else if (_selectedCommits.Count == 2)
            {
                _searchCommitContext.Selected = null;

                if (_detailContext is RevisionCompare compare)
                    compare.SetTargets(_selectedCommits[1], _selectedCommits[0]);
                else
                    DetailContext = new RevisionCompare(_repo, _selectedCommits[1], _selectedCommits[0]);
            }
            else
            {
                _searchCommitContext.Selected = null;
                DetailContext = new Models.Count(_selectedCommits.Count);
            }

            if (_repo.UIStates.GraphHighlighting >= Models.CommitGraphHighlighting.SelectedCommitsOnly)
                GenerateGraph(_commits);
        }

        private void GenerateGraph(List<Models.Commit> commits)
        {
            var firstParentOnly = _repo.UIStates.HistoryShowFlags.HasFlag(Models.HistoryShowFlags.FirstParentOnly);
            var highlighting = _repo.UIStates.GraphHighlighting;
            var extraHeads = new HashSet<string>();

            if (highlighting >= Models.CommitGraphHighlighting.SelectedCommitsOnly)
            {
                foreach (var c in _selectedCommits)
                    extraHeads.Add(c.SHA);
            }

            Graph = Models.CommitGraph.Generate(commits, firstParentOnly, highlighting, extraHeads, _collapsedMerges);
        }

        private Repository _repo = null;
        private Models.Branch _currentBranch = null;
        private bool _hasSingleRemote = false;
        private CommitDetailSharedData _commitDetailSharedData = null;
        private bool _isLoading = true;
        private List<Models.Commit> _commits = [];
        private List<Models.Commit> _allCommits = [];
        private readonly HashSet<string> _collapsedMerges = new();
        private readonly Dictionary<string, List<Models.Commit>> _mergedCache = new();
        private Dictionary<string, Models.Commit> _commitIndex = null;
        private Models.CommitGraph _graph = null;
        private List<Models.Commit> _selectedCommits = [];
        private Models.Bisect _bisect = null;
        private object _detailContext = Models.Null.Instance;
        private bool _ignoreSelectionChange = false;

        private bool _isSearchingCommits = false;
        private SearchCommitContext _searchCommitContext = null;

        private GridLength _leftArea = new(1, GridUnitType.Star);
        private GridLength _rightArea = new(1, GridUnitType.Star);
        private GridLength _topArea = new(1, GridUnitType.Star);
        private GridLength _bottomArea = new(1, GridUnitType.Star);
        private bool _isCollapseDetails = false;
    }
}
