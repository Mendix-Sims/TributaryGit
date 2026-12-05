using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;

namespace TributaryGit.Mendix
{
    /// <summary>Who changed something since the common ancestor, and whether the two sides collide.</summary>
    public enum ModelMergeVerdict
    {
        Mine,
        Theirs,
        /// <summary>Both sides made the same change.</summary>
        Same,
        /// <summary>Both sides changed the element, but different properties: both changes can be kept.</summary>
        Both,
        Conflict,
    }

    /// <summary>One property of a model element in a three-way comparison (Original / Local / Server).</summary>
    public sealed class ModelConflictProperty
    {
        public string Property { get; init; } = string.Empty;
        public string Original { get; init; } = string.Empty;
        public string Mine { get; init; } = string.Empty;
        public string Theirs { get; init; } = string.Empty;
        public bool MineChanged { get; init; }
        public bool TheirsChanged { get; init; }
        public bool IsVisualOnly { get; init; }
        public ModelMergeVerdict Verdict { get; init; }

        public bool IsConflict => Verdict == ModelMergeVerdict.Conflict;
        public Avalonia.Media.IBrush RowBackground => IsConflict ? ModelConflict.ConflictRowBrush : Avalonia.Media.Brushes.Transparent;
        public double MineOpacity => MineChanged ? 1.0 : 0.45;
        public double TheirsOpacity => TheirsChanged ? 1.0 : 0.45;

        internal ModelConflictProperty WithName(string name) => new()
        {
            Property = name,
            Original = Original,
            Mine = Mine,
            Theirs = Theirs,
            MineChanged = MineChanged,
            TheirsChanged = TheirsChanged,
            IsVisualOnly = IsVisualOnly,
            Verdict = Verdict,
        };

        /// <summary>The full values, one entry per line (real line breaks), for the comparison pane.</summary>
        public List<ModelCompareLine> OriginalLines => Lines(Original, null);
        public List<ModelCompareLine> MineLines => Lines(Mine, Original);
        public List<ModelCompareLine> TheirsLines => Lines(Theirs, Original);

        /// <summary>Lines that do not appear in the original are highlighted.</summary>
        private static List<ModelCompareLine> Lines(string value, string original)
        {
            static string[] Split(string s) => (s ?? string.Empty).Replace(" ⏎ ", "\n").Split('\n');
            var lines = Split(value);
            var originalSet = original == null ? null : new HashSet<string>(Split(original), StringComparer.Ordinal);
            return lines.Select(l => new ModelCompareLine
            {
                Text = l,
                IsChanged = originalSet != null && !originalSet.Contains(l),
            }).ToList();
        }
    }

    /// <summary>One line of a property value in the comparison pane.</summary>
    public sealed class ModelCompareLine
    {
        public string Text { get; init; } = string.Empty;
        public bool IsChanged { get; init; }
        public Avalonia.Media.IBrush Background => IsChanged ? ModelConflict.ChangedLineBrush : Avalonia.Media.Brushes.Transparent;
    }

    /// <summary>A group header in the element list: "Conflict #2 (list order)" or "Accepted changes".</summary>
    public sealed class ModelConflictGroup : ObservableObject
    {
        public string Title { get; init; } = string.Empty;
        public bool IsConflict { get; init; }

        /// <summary>The element whose choice resolves this conflict.</summary>
        public ModelConflictElement Target { get; init; }

        public bool ShowCheck => _showCheck && (!IsConflict || Target?.Choice != null);
        public string ResolutionText => IsConflict && Target?.Choice is { } c ? (c == MergeSide.Mine ? "using Local branch" : "using Server") : string.Empty;

        internal void Refresh(bool interactive)
        {
            _showCheck = interactive;
            OnPropertyChanged(nameof(ShowCheck));
            OnPropertyChanged(nameof(ResolutionText));
        }

        private bool _showCheck;
    }

    /// <summary>One model element that was changed on at least one side.</summary>
    public sealed class ModelConflictElement : ObservableObject
    {
        /// <summary>The user's resolution: null = merge automatically (keep both sides' changes).</summary>
        public MergeSide? Choice
        {
            get => _choice;
            set
            {
                if (_choice == value)
                    return;
                _choice = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(RowBackground));
                OnPropertyChanged(nameof(ShowCheck));
                ChoiceChanged?.Invoke();
            }
        }

        public Guid Id
        {
            get
            {
                var k = Key.StartsWith("new:", StringComparison.Ordinal) ? Key[4..] : Key;
                return Guid.TryParseExact(k, "N", out var g) ? g : Guid.Empty;
            }
        }

        public string Key { get; init; } = string.Empty;
        public string Element { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;

        /// <summary>What Studio Pro's Edit › Find locates it by (name, activity output variable or custom caption).</summary>
        public string FindKey { get; init; } = string.Empty;
        public string Type { get; init; } = string.Empty;
        public string Location { get; init; } = string.Empty;
        public int Depth { get; init; }

        /// <summary>"Modified", "Added", "Deleted", "Moved", or empty when that side did not touch the element.</summary>
        public string MineStatus { get; init; } = string.Empty;
        public string TheirsStatus { get; init; } = string.Empty;
        public string Reason { get; internal set; } = string.Empty;
        public ModelMergeVerdict Verdict { get; internal set; }
        public List<ModelConflictProperty> AllProperties { get; init; } = new();

        /// <summary>The conflict group this row belongs to (null = accepted change).</summary>
        public ModelConflictGroup Group { get; internal set; }

        public bool IsConflict => Verdict == ModelMergeVerdict.Conflict;
        public bool ShowCheck => _interactive && (Group == null || !Group.IsConflict || Group.Target?.Choice != null);
        public Avalonia.Media.IBrush RowBackground => IsConflict ? (_choice != null ? ModelConflict.ResolvedRowBrush : ModelConflict.ConflictRowBrush) : Avalonia.Media.Brushes.Transparent;
        public string MineText => string.IsNullOrEmpty(MineStatus) ? "-" : MineStatus;
        public string TheirsText => string.IsNullOrEmpty(TheirsStatus) ? "-" : TheirsStatus;
        public Avalonia.Media.IBrush MineDot => ModelConflict.StatusBrush(MineStatus);
        public Avalonia.Media.IBrush TheirsDot => ModelConflict.StatusBrush(TheirsStatus);
        public string MineGlyph => ModelConflict.StatusGlyph(MineStatus);
        public string TheirsGlyph => ModelConflict.StatusGlyph(TheirsStatus);
        public bool HasOnlyVisualChanges => !IsConflict && AllProperties.Count > 0 && AllProperties.All(p => p.IsVisualOnly)
            && (MineStatus is "" or "Modified") && (TheirsStatus is "" or "Modified");

        internal void Refresh(bool interactive)
        {
            _interactive = interactive;
            OnPropertyChanged(nameof(ShowCheck));
            OnPropertyChanged(nameof(RowBackground));
        }

        internal Action ChoiceChanged;
        private MergeSide? _choice;
        private bool _interactive;
    }

    /// <summary>
    ///     Studio Pro-style three-way view of a model document changed on both sides: "Conflict #n" groups and "Accepted
    ///     changes", Original / Local branch / Server per property, and an interactive merge in which each conflict is
    ///     resolved using one side. The conflicts are exactly the collisions <see cref="UnitMerge"/> finds.
    /// </summary>
    public partial class ModelConflict : ObservableObject
    {
        public string Title { get; init; } = string.Empty;
        public string MineLabel { get; init; } = "Local branch";
        public string TheirsLabel { get; init; } = "Server";

        /// <summary>A side changed the file only in ways this view does not list (widget definitions, internal pointers).</summary>
        public bool MineHasTechnicalChangesOnly { get; init; }
        public bool TheirsHasTechnicalChangesOnly { get; init; }

        public byte[] BaseBytes { get; init; }
        public byte[] MineBytes { get; init; }
        public byte[] TheirsBytes { get; init; }

        public int ConflictCount => _groups.Count;
        public bool HasConflicts => ConflictCount > 0;
        public int AcceptedCount => _all.Count(e => e.Group == null || !e.Group.IsConflict);

        public string Note
        {
            get
            {
                var parts = new List<string>();
                if (MineHasTechnicalChangesOnly)
                    parts.Add($"{MineLabel} only has technical changes here (e.g. updated widget definitions); Studio Pro's \"Update all widgets\" redoes those.");
                if (TheirsHasTechnicalChangesOnly)
                    parts.Add($"{TheirsLabel} only has technical changes here (e.g. updated widget definitions); Studio Pro's \"Update all widgets\" redoes those.");
                return string.Join(" ", parts);
            }
        }

        /// <summary>The app and document, to open it (or one of its elements) in Studio Pro.</summary>
        public string RepoPath { get; set; } = string.Empty;
        public StudioProTarget Document { get; set; }
        public string DocumentAsFound { get; set; } = string.Empty;

        /// <summary>The document as Studio Pro's Changes pane lists it (name and module), to mark it resolved there.</summary>
        public string ChangesPaneItem { get; set; } = string.Empty;
        public string ChangesPaneModule { get; set; } = string.Empty;

        /// <summary>What double-clicking an element opens: the element when it has a name and exists locally, else the document.</summary>
        public StudioProTarget TargetFor(ModelConflictElement element)
        {
            if (Document == null)
                return null;
            var key = string.IsNullOrEmpty(element?.FindKey) ? element?.Name : element.FindKey;
            if (element == null || element.MineStatus == "Deleted" || string.IsNullOrEmpty(key))
                return Document;
            return Document.WithElement(key, DocumentAsFound);
        }

        /// <summary>The current branch (to find the Studio Pro window by its title when needed).</summary>
        public string Branch { get; set; } = string.Empty;

        /// <summary>How Studio Pro's change list for this document names <paramref name="element"/> (to select it there).</summary>
        public StudioProBridge.ChangesElementHint ChangesHint(ModelConflictElement element)
        {
            static string Status(string s) => string.IsNullOrEmpty(s) ? "-" : s;
            static string Kind(ModelConflictElement e)
            {
                if (e.Type.EndsWith("ActionActivity", StringComparison.Ordinal))
                    return "activity";
                var label = e.Element;
                var cut = label.IndexOfAny(['\'', '(', '"']);
                return (cut > 0 ? label[..cut] : label).Trim();
            }

            var kind = Kind(element);
            // An activity's entity ("(AdminMasterData.History → ...)"): Studio Pro's caption shows "History".
            var entity = System.Text.RegularExpressions.Regex.Match(element.Element, @"\(([A-Za-z0-9_]+)\.([A-Za-z0-9_]+)");
            var elements = _items.OfType<ModelConflictElement>().ToList();
            var same = elements.Where(e => Status(e.MineStatus) == Status(element.MineStatus) && Status(e.TheirsStatus) == Status(element.TheirsStatus) && Kind(e) == kind).ToList();

            return new StudioProBridge.ChangesElementHint
            {
                Local = Status(element.MineStatus),
                Server = Status(element.TheirsStatus),
                // The name in quotes, else the first quoted text of the label ("Data grid 'grid4'"); not for activities,
                // whose stored caption is not what Studio Pro shows.
                Quoted = !string.IsNullOrEmpty(element.Name) ? element.Name
                    : kind == "activity" ? string.Empty
                    : System.Text.RegularExpressions.Regex.Match(element.Element, "'([^']+)'").Groups[1].Value,
                Contains = entity.Success ? entity.Groups[2].Value : string.Empty,
                Kind = kind,
                Ordinal = Math.Max(0, same.IndexOf(element)),
                Open = ChangesPaneItem is "Settings" or "Security" or "Navigation",
            };
        }

        /// <summary>The property shown in full in the comparison pane.</summary>
        public ModelConflictProperty SelectedProperty
        {
            get => _selectedProperty;
            set
            {
                if (SetProperty(ref _selectedProperty, value))
                    OnPropertyChanged(nameof(HasSelectedProperty));
            }
        }

        public bool HasSelectedProperty => _selectedProperty != null;

        /// <summary>Every changed element (also the ones hidden as purely visual).</summary>
        public IReadOnlyList<ModelConflictElement> AllElements => _all;

        /// <summary>The conflict groups ("Conflict #1", ...).</summary>
        public IReadOnlyList<ModelConflictGroup> Groups => _groups;

        /// <summary>Group headers and element rows, in display order.</summary>
        public List<object> Items
        {
            get => _items;
            private set => SetProperty(ref _items, value);
        }

        /// <summary>The selected row: a group header or an element.</summary>
        public object SelectedItem
        {
            get => _selectedItem;
            set
            {
                if (!SetProperty(ref _selectedItem, value))
                    return;
                var element = value as ModelConflictElement ?? (value as ModelConflictGroup)?.Target;
                SelectedElement = element;
                OnPropertyChanged(nameof(CanResolveSelected));
            }
        }

        public ModelConflictElement SelectedElement
        {
            get => _selectedElement;
            private set
            {
                if (SetProperty(ref _selectedElement, value))
                    RefreshProperties();
            }
        }

        public List<ModelConflictProperty> Properties
        {
            get => _properties;
            private set => SetProperty(ref _properties, value);
        }

        public bool ShowVisualChanges
        {
            get => _showVisualChanges;
            set
            {
                if (SetProperty(ref _showVisualChanges, value))
                    RefreshItems();
            }
        }

        public string Summary
        {
            get => _summary;
            private set => SetProperty(ref _summary, value);
        }

        /// <summary>Interactive merge: conflicts are resolved one by one, then "Accept and Exit".</summary>
        public bool IsInteractive
        {
            get => _isInteractive;
            private set
            {
                if (!SetProperty(ref _isInteractive, value))
                    return;
                OnPropertyChanged(nameof(IsNotInteractive));
                foreach (var e in _all)
                    e.Refresh(value);
                foreach (var g in _groups)
                    g.Refresh(value);
                _accepted.Refresh(value);
            }
        }

        public bool IsNotInteractive => !_isInteractive;

        /// <summary>The selected row belongs to a conflict that can be resolved with a side.</summary>
        public bool CanResolveSelected => _isInteractive && SelectedConflict != null;

        private ModelConflictGroup SelectedConflict =>
            _selectedItem switch
            {
                ModelConflictGroup g when g.IsConflict => g,
                ModelConflictElement e when e.Group is { IsConflict: true } => e.Group,
                _ => null,
            };

        /// <summary>Every conflict is resolved (or there were none): the document can be saved (green band).</summary>
        public bool IsResolved
        {
            get => _isResolved;
            private set
            {
                if (SetProperty(ref _isResolved, value))
                    OnPropertyChanged(nameof(IsUnresolved));
            }
        }

        public bool IsUnresolved => !_isResolved && _evaluated;

        public string BandText
        {
            get => _bandText;
            private set => SetProperty(ref _bandText, value);
        }

        public int ChoiceCount => _all.Count(e => e.Choice != null);
        public bool HasChoices => ChoiceCount > 0;

        public void EnterInteractive() => IsInteractive = true;

        /// <summary>Leaves the interactive merge and forgets its resolutions.</summary>
        public void Cancel()
        {
            Discard();
            IsInteractive = false;
        }

        public void ResolveSelected(MergeSide side)
        {
            var g = SelectedConflict;
            if (g?.Target == null)
                return;
            g.Target.Choice = side;
            g.Refresh(_isInteractive);
            foreach (var e in _all.Where(e => e.Group == g))
                e.Refresh(_isInteractive);

            // Move on to the next unresolved conflict, like Studio Pro.
            var next = _groups.FirstOrDefault(x => x.Target?.Choice == null);
            if (next != null)
                SelectedItem = next;
        }

        /// <summary>The user's per-element resolutions ($ID → side).</summary>
        public Dictionary<Guid, MergeSide> Choices()
        {
            var d = new Dictionary<Guid, MergeSide>();
            foreach (var e in _all)
            {
                if (e.Choice is { } side && e.Id != Guid.Empty)
                    d[e.Id] = side;
            }
            return d;
        }

        /// <summary>Clears every resolution.</summary>
        public void Discard()
        {
            _suspend = true;
            foreach (var e in _all)
                e.Choice = null;
            _suspend = false;
            foreach (var g in _groups)
                g.Refresh(_isInteractive);
            foreach (var e in _all)
                e.Refresh(_isInteractive);
            Evaluate();
        }

        /// <summary>Resolves every conflict with one side ("resolve all").</summary>
        public void ResolveAllConflicts(MergeSide side)
        {
            _suspend = true;
            foreach (var g in _groups)
            {
                if (g.Target != null)
                    g.Target.Choice = side;
            }
            _suspend = false;
            foreach (var g in _groups)
                g.Refresh(_isInteractive);
            foreach (var e in _all)
                e.Refresh(_isInteractive);
            Evaluate();
        }

        /// <summary>Merges in memory with the current resolutions and updates the band.</summary>
        public void Evaluate()
        {
            if (_suspend)
                return;

            OnPropertyChanged(nameof(ChoiceCount));
            OnPropertyChanged(nameof(HasChoices));
            if (MineBytes == null && TheirsBytes == null)
                return;

            var r = UnitMerge.Merge(BaseBytes, MineBytes, TheirsBytes, Choices());
            _evaluated = true;
            if (r.Success)
            {
                BandText = _groups.Count == 0
                    ? "All changes in this document merge without conflicts."
                    : $"All {_groups.Count} conflict(s) in this document are resolved.";
                IsResolved = true;
            }
            else
            {
                var open = _groups.Count(g => g.Target?.Choice == null);
                BandText = open > 0
                    ? $"{open} of {_groups.Count} conflict(s) left. Use Interactive Merge to resolve them, or a whole document."
                    : $"Still colliding: {r.Details.FirstOrDefault()?.ToString() ?? r.Message}";
                IsResolved = false;
            }
            OnPropertyChanged(nameof(IsUnresolved));
        }

        public ModelConflict(List<ModelConflictElement> all, List<UnitConflict> conflicts)
        {
            _all = all;
            foreach (var e in all)
                e.ChoiceChanged = Evaluate;
            BuildGroups(conflicts ?? new());
            RefreshItems();
        }

        /// <summary>
        ///     One group per conflicting element (as found by the merge engine), holding that element and the elements its
        ///     conflicting values point to (e.g. the activities two versions of a sequence flow lead to).
        /// </summary>
        private void BuildGroups(List<UnitConflict> conflicts)
        {
            var n = 0;
            foreach (var byElement in conflicts.GroupBy(c => c.ElementId))
            {
                var target = _all.FirstOrDefault(e => e.Id == byElement.Key);
                if (target == null)
                    continue;

                var listOrder = byElement.All(c => c.Kind == "list order");
                var group = new ModelConflictGroup { Title = $"Conflict #{++n}" + (listOrder ? " (list order)" : string.Empty), IsConflict = true, Target = target };
                target.Verdict = ModelMergeVerdict.Conflict;
                target.Reason = string.Join("; ", byElement.Select(c => c.Kind switch
                {
                    "list order" => $"Both sides changed the list '{ListPropertyName(c.ArrayKey)}' (added, removed or moved items) in different ways",
                    "changed on both sides" => "Both sides changed the same property differently",
                    "added on both sides" => "Added on both sides with different values",
                    var k => char.ToUpperInvariant(k[0]) + k[1..],
                }).Distinct());
                target.Group = group;
                _groups.Add(group);

                var related = target.AllProperties.Where(p => p.IsConflict).SelectMany(p => new[] { p.Mine, p.Theirs }).ToHashSet(StringComparer.Ordinal);
                foreach (var e in _all.Where(e => e.Group == null && e != target && related.Contains(e.Element)))
                    e.Group = group;
            }

            // Collisions the view did not list as an element of its own are still collisions: never hide them.
            _unmapped = conflicts.Where(c => _all.All(e => e.Id != c.ElementId)).ToList();
            foreach (var e in _all.Where(e => e.IsConflict && e.Group == null))
                e.Verdict = ModelMergeVerdict.Both; // the merge engine resolves it (e.g. layout only)
        }

        private void RefreshItems()
        {
            bool Visible(ModelConflictElement e) => _showVisualChanges || !e.HasOnlyVisualChanges || e.Group != null;

            var items = new List<object>();
            foreach (var g in _groups)
            {
                items.Add(g);
                items.Add(g.Target);
                items.AddRange(_all.Where(e => e.Group == g && e != g.Target && Visible(e)));
            }

            var accepted = _all.Where(e => e.Group == null && Visible(e)).ToList();
            if (accepted.Count > 0)
            {
                items.Add(_accepted);
                items.AddRange(accepted);
            }
            Items = items;

            var hidden = _all.Count(e => !Visible(e));
            Summary = $"{_groups.Count} conflict(s) · {AcceptedCount} accepted change(s)"
                + (_unmapped.Count > 0 ? $" · {_unmapped.Count} technical collision(s)" : string.Empty)
                + (hidden > 0 ? $" · {hidden} purely visual hidden" : string.Empty);

            SelectedItem = (object)_groups.FirstOrDefault() ?? accepted.FirstOrDefault();
            RefreshProperties();
        }

        private void RefreshProperties()
        {
            if (_selectedElement == null)
            {
                Properties = new();
                SelectedProperty = null;
                return;
            }

            IEnumerable<ModelConflictProperty> props = _selectedElement.AllProperties;
            if (!_showVisualChanges)
                props = props.Where(p => !p.IsVisualOnly || p.IsConflict);
            Properties = props.OrderBy(p => p.IsConflict ? 0 : 1).ToList();
            SelectedProperty = Properties.FirstOrDefault();
        }

        internal static string StatusGlyph(string status) => status switch
        {
            "Added" => "+",
            "Deleted" => "−",
            "" => "○",
            _ => "●",
        };

        internal static Avalonia.Media.IBrush StatusBrush(string status) => status switch
        {
            "Added" => s_added,
            "Deleted" => s_deleted,
            "" => s_none,
            _ => s_modified,
        };

        internal static readonly Avalonia.Media.IBrush ChangedLineBrush = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromArgb(0x45, 0xE8, 0xB9, 0x1E));
        internal static readonly Avalonia.Media.IBrush ResolvedRowBrush = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromArgb(0x30, 0x09, 0xC6, 0x26));
        internal static readonly Avalonia.Media.IBrush ConflictRowBrush = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromArgb(0x30, 0xFF, 0x3B, 0x4F));
        private static readonly Avalonia.Media.IBrush s_added = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(0x2E, 0xC4, 0x4B));
        private static readonly Avalonia.Media.IBrush s_deleted = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(0xF0, 0x4F, 0x4F));
        private static readonly Avalonia.Media.IBrush s_modified = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(0xE8, 0xB9, 0x1E));
        private static readonly Avalonia.Media.IBrush s_none = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(0x80, 0x80, 0x80));

        private readonly List<ModelConflictElement> _all;
        private readonly List<ModelConflictGroup> _groups = new();
        private readonly ModelConflictGroup _accepted = new() { Title = "Accepted changes" };
        private List<UnitConflict> _unmapped = new();
        private List<object> _items = new();
        private object _selectedItem;
        private ModelConflictElement _selectedElement;
        private ModelConflictProperty _selectedProperty;
        private List<ModelConflictProperty> _properties = new();
        private bool _showVisualChanges;
        private string _summary = string.Empty;
        private bool _isInteractive;
        private bool _isResolved;
        private bool _evaluated;
        private bool _suspend;
        private string _bandText = string.Empty;

        /// <summary>
        ///     Three-way view of the conflicted unit at <paramref name="path"/>, read from the index stages
        ///     (1 = common ancestor, 2 = mine, 3 = theirs). null when it is not a readable model unit.
        /// </summary>
        public static Task<ModelConflict> TryCreateAsync(string repo, string path, string mineLabel, string theirsLabel)
        {
            return Task.Run(() =>
            {
                try
                {
                    return Create(repo, path, mineLabel, theirsLabel);
                }
                catch (Exception)
                {
                    return null; // unreadable model data: the plain conflict panel stays
                }
            });
        }

        /// <summary>Like <see cref="TryCreateAsync"/>, but synchronous and throws on unreadable data.</summary>
        public static ModelConflict Create(string repo, string path, string mineLabel, string theirsLabel)
        {
            var project = MendixProject.TryGet(repo) ?? MendixProject.Detect(repo);
            if (project == null || !MendixProject.IsUnitPath(path))
                return null;

            byte[] baseBytes, mineBytes, theirsBytes;
            string module;
            using (var reader = new BlobReader(repo))
            {
                (baseBytes, mineBytes, theirsBytes) = ModelMergeSides.ReadThree(repo, reader, path);
                var snap = ModelSnapshot.Load(ModelSource.Revision(reader, "HEAD"), project.MprRelPath);
                module = snap?.FindModuleName(MendixProject.UnitIdFromPath(path)) ?? string.Empty;
            }

            var baseDoc = ModelSnapshot.SafeParse(baseBytes);
            var mineDoc = ModelSnapshot.SafeParse(mineBytes);
            var theirsDoc = ModelSnapshot.SafeParse(theirsBytes);
            if ((baseBytes is { Length: > 0 } && baseDoc == null) || (mineBytes is { Length: > 0 } && mineDoc == null) || (theirsBytes is { Length: > 0 } && theirsDoc == null))
                return null;

            var doc = mineDoc ?? theirsDoc ?? baseDoc;
            if (doc == null)
                return null;

            var title = $"{MendixProject.FriendlyType(doc.GetString("$Type"))} '{doc.GetString("Name")}'" + (string.IsNullOrEmpty(module) ? string.Empty : $" in {module}");
            var view = Compute(baseDoc, mineDoc, theirsDoc, title, mineLabel, theirsLabel, baseBytes, mineBytes, theirsBytes);

            // Double-click opens the document / element in Studio Pro (same targets as the commit diff).
            var type = doc.GetString("$Type");
            var name = doc.GetString("Name");
            view.RepoPath = repo;
            view.Document = StudioProTarget.ForUnit(type, name, module);
            view.DocumentAsFound = type == "DomainModels$DomainModel" ? "(Domain model)" : name;
            view.ChangesPaneItem = StudioProBridge.ChangesPaneName(type, name);
            view.ChangesPaneModule = module;
            return view;
        }

        /// <summary>Lines up "ancestor → mine" and "ancestor → theirs" per element and per property.</summary>
        public static ModelConflict Compute(BsonDocument baseDoc, BsonDocument mineDoc, BsonDocument theirsDoc,
            string title, string mineLabel, string theirsLabel,
            byte[] baseBytes = null, byte[] mineBytes = null, byte[] theirsBytes = null)
        {
            var mine = StructuredDiff.Compute(baseDoc, mineDoc, null, null, title, "Original", mineLabel);
            var theirs = StructuredDiff.Compute(baseDoc, theirsDoc, null, null, title, "Original", theirsLabel);
            mine.ShowVisualChanges = true;
            theirs.ShowVisualChanges = true;
            var mineChanges = mine.Elements;
            var theirsChanges = theirs.Elements;

            var theirsByKey = new Dictionary<string, ModelElementChange>();
            foreach (var t in theirsChanges)
                theirsByKey.TryAdd(t.Key, t);

            var result = new List<ModelConflictElement>();
            var used = new HashSet<string>();
            foreach (var m in mineChanges)
            {
                theirsByKey.TryGetValue(m.Key, out var t);
                if (t != null)
                    used.Add(t.Key);
                result.Add(Combine(m, t));
            }
            foreach (var t in theirsChanges)
            {
                if (!used.Contains(t.Key))
                    result.Add(Combine(null, t));
            }

            static bool Differs(byte[] a, byte[] b) => a != null && b != null && !a.AsSpan().SequenceEqual(b);

            // The merge engine decides what collides; elements it names that the view did not list get a row of their own.
            var engine = mineBytes != null || theirsBytes != null ? UnitMerge.Merge(baseBytes, mineBytes, theirsBytes) : null;
            var conflicts = engine?.Details ?? new List<UnitConflict>();
            if (conflicts.Count > 0)
            {
                var labels = new Dictionary<Guid, string>();
                foreach (var d in new[] { theirsDoc, baseDoc, mineDoc })
                {
                    foreach (var (id, label) in StructuredDiff.ElementLabels(d))
                        labels[id] = label;
                }
                foreach (var id in conflicts.Select(c => c.ElementId).Distinct())
                {
                    if (result.Any(e => e.Id == id))
                        continue;
                    result.Insert(0, new ModelConflictElement
                    {
                        Key = id.ToString("N"),
                        Element = labels.TryGetValue(id, out var l) ? l : "Document",
                        MineStatus = mineBytes == null ? "Deleted" : "Modified",
                        TheirsStatus = theirsBytes == null ? "Deleted" : "Modified",
                    });
                }

                // A list-order conflict shows the list itself, numbered by the original positions (Studio Pro style).
                foreach (var c in conflicts.Where(c => c.Kind == "list order" && !string.IsNullOrEmpty(c.ArrayKey)))
                {
                    var target = result.FirstOrDefault(e => e.Id == c.ElementId);
                    if (target == null)
                        continue;
                    var property = ListProperty(c, baseDoc, mineDoc, theirsDoc, labels);
                    var name = property.Property;
                    for (var n = 2; target.AllProperties.Any(p => p.Property == name); n++)
                        name = $"{property.Property} #{n}";
                    target.AllProperties.Insert(0, name == property.Property ? property : property.WithName(name));
                }
            }

            var view = new ModelConflict(result, conflicts)
            {
                Title = title,
                MineLabel = mineLabel,
                TheirsLabel = theirsLabel,
                MineHasTechnicalChangesOnly = mineChanges.Count == 0 && Differs(baseBytes, mineBytes),
                TheirsHasTechnicalChangesOnly = theirsChanges.Count == 0 && Differs(baseBytes, theirsBytes),
                BaseBytes = baseBytes,
                MineBytes = mineBytes,
                TheirsBytes = theirsBytes,
            };
            view.Evaluate();
            return view;
        }

        private static string ListPropertyName(string arrayKey)
        {
            var s = MendixProject.FriendlyType(arrayKey);
            return string.IsNullOrEmpty(s) ? arrayKey : char.ToUpperInvariant(s[0]) + s[1..];
        }

        /// <summary>
        ///     "1. Container 'container1'", "3. Container 'container5'", "+. Container 'container13'", "−. Text 'text2'":
        ///     each item numbered by its position in the original list; + = added, − = removed on that side.
        /// </summary>
        private static ModelConflictProperty ListProperty(UnitConflict c, BsonDocument b, BsonDocument m, BsonDocument t, Dictionary<Guid, string> labels)
        {
            // The object that holds the list: recorded by the merge engine, else searched in the element's parts.
            BsonDocument Holder(BsonDocument root) =>
                (c.ListHolderId != Guid.Empty ? FindById(root, c.ListHolderId) : null) ?? ListHolder(FindById(root, c.ElementId), c.ArrayKey);

            List<Guid> Items(BsonDocument root)
            {
                if (Holder(root)?[c.ArrayKey] is List<object> list)
                    return list.OfType<BsonDocument>().Select(d => d["$ID"] is Guid g ? g : Guid.Empty).ToList();
                return new List<Guid>();
            }

            var ib = Items(b);
            string Label(Guid id) => labels.TryGetValue(id, out var l) ? l : "Element";
            string Render(List<Guid> ids, bool isOriginal)
            {
                var lines = ids.Select((id, i) =>
                {
                    var pos = ib.IndexOf(id);
                    var n = isOriginal ? (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) : pos >= 0 ? (pos + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) : "+";
                    return $"{n}. {Label(id)}";
                }).ToList();
                if (!isOriginal)
                    lines.AddRange(ib.Where(id => !ids.Contains(id)).Select(id => $"−. {Label(id)} (removed)"));
                return string.Join("\n", lines);
            }

            // "Widgets" on the element itself; "Layout grid column › Widgets" when a part of it holds the list.
            var propertyName = ListPropertyName(c.ArrayKey);
            if (c.ListHolderId != Guid.Empty && c.ListHolderId != c.ElementId && labels.TryGetValue(c.ListHolderId, out var holderLabel))
                propertyName = $"{holderLabel} › {propertyName}";

            return new ModelConflictProperty
            {
                Property = propertyName,
                Original = Render(ib, true),
                Mine = Render(Items(m), false),
                Theirs = Render(Items(t), false),
                MineChanged = true,
                TheirsChanged = true,
                Verdict = ModelMergeVerdict.Conflict,
            };
        }

        /// <summary>
        ///     The document that holds the list: the element itself, or one of its parts held under a property name
        ///     ("Data grid › Control bar › New buttons"). Lists inside nested elements belong to those elements.
        /// </summary>
        private static BsonDocument ListHolder(BsonDocument element, string arrayKey)
        {
            if (element == null)
                return null;
            if (element[arrayKey] is List<object>)
                return element;
            foreach (var kv in element.Elements)
            {
                if (kv.Value is BsonDocument part && ListHolder(part, arrayKey) is { } holder)
                    return holder;
            }
            return null;
        }

        private static BsonDocument FindById(BsonDocument doc, Guid id)
        {
            if (doc == null)
                return null;
            if (doc["$ID"] is Guid g && g == id)
                return doc;
            foreach (var kv in doc.Elements)
            {
                switch (kv.Value)
                {
                    case BsonDocument child:
                        if (FindById(child, id) is { } found)
                            return found;
                        break;
                    case List<object> list:
                        foreach (var item in list)
                        {
                            if (item is BsonDocument d && FindById(d, id) is { } f)
                                return f;
                        }
                        break;
                }
            }
            return null;
        }

        private static ModelConflictElement Combine(ModelElementChange m, ModelElementChange t)
        {
            var any = m ?? t;

            // Changed on one side only: that side's change applies as is.
            if (m == null || t == null)
            {
                var side = m != null ? ModelMergeVerdict.Mine : ModelMergeVerdict.Theirs;
                return new ModelConflictElement
                {
                    Key = any.Key,
                    Element = any.Element,
                    Name = any.Name,
                    FindKey = any.FindKey,
                    Type = any.Type,
                    Location = any.Location,
                    Depth = any.Depth,
                    MineStatus = m?.Status ?? string.Empty,
                    TheirsStatus = t?.Status ?? string.Empty,
                    Reason = m != null ? "Changed only in Mine: kept as is" : "Changed only in Theirs: kept as is",
                    Verdict = side,
                    AllProperties = any.AllProperties.Select(p => new ModelConflictProperty
                    {
                        Property = p.Property,
                        Original = p.Original,
                        Mine = m != null ? p.New : p.Original,
                        Theirs = t != null ? p.New : p.Original,
                        MineChanged = m != null,
                        TheirsChanged = t != null,
                        IsVisualOnly = p.IsVisualOnly,
                        Verdict = side,
                    }).ToList(),
                };
            }

            // Changed on both sides: compare property by property.
            var mineProps = m.AllProperties.GroupBy(p => p.Property).ToDictionary(g => g.Key, g => g.First());
            var theirsProps = t.AllProperties.GroupBy(p => p.Property).ToDictionary(g => g.Key, g => g.First());
            var props = new List<ModelConflictProperty>();
            foreach (var key in m.AllProperties.Select(p => p.Property).Concat(t.AllProperties.Select(p => p.Property)).Distinct())
            {
                mineProps.TryGetValue(key, out var mp);
                theirsProps.TryGetValue(key, out var tp);
                var original = (mp ?? tp).Original;
                var mineValue = mp != null ? mp.New : original;
                var theirsValue = tp != null ? tp.New : original;

                var verdict = mp != null && tp != null
                    ? (string.Equals(mineValue, theirsValue, StringComparison.Ordinal) ? ModelMergeVerdict.Same : ModelMergeVerdict.Conflict)
                    : mp != null ? ModelMergeVerdict.Mine : ModelMergeVerdict.Theirs;

                props.Add(new ModelConflictProperty
                {
                    Property = key,
                    Original = original,
                    Mine = mineValue,
                    Theirs = theirsValue,
                    MineChanged = mp != null,
                    TheirsChanged = tp != null,
                    IsVisualOnly = (mp?.IsVisualOnly ?? false) || (tp?.IsVisualOnly ?? false),
                    Verdict = verdict,
                });
            }

            string reason;
            ModelMergeVerdict elementVerdict;
            if (m.Status == "Deleted" && t.Status == "Deleted")
            {
                (elementVerdict, reason) = (ModelMergeVerdict.Same, "Deleted on both sides");
                props.Clear();
            }
            else if (m.Status == "Deleted" || t.Status == "Deleted")
            {
                (elementVerdict, reason) = (ModelMergeVerdict.Conflict, m.Status == "Deleted" ? "Deleted in Mine, changed in Theirs" : "Changed in Mine, deleted in Theirs");
            }
            else
            {
                var mineMoved = m.Status == "Moved" || m.Location.Contains('→');
                var theirsMoved = t.Status == "Moved" || t.Location.Contains('→');
                if (mineMoved && theirsMoved && m.Location != t.Location)
                    (elementVerdict, reason) = (ModelMergeVerdict.Conflict, "Moved to different places");
                else if (props.Any(p => p.IsConflict))
                    (elementVerdict, reason) = (ModelMergeVerdict.Conflict, m.Status == "Added" ? "Added on both sides with different values" : "Same property changed differently");
                else if (mineMoved == theirsMoved && props.All(p => p.Verdict == ModelMergeVerdict.Same))
                    (elementVerdict, reason) = (ModelMergeVerdict.Same, "Changed the same way on both sides");
                else
                    (elementVerdict, reason) = (ModelMergeVerdict.Both, "Changed on both sides, no overlap");
            }

            return new ModelConflictElement
            {
                Key = m.Key,
                Element = m.Status == "Deleted" ? t.Element : m.Element,
                Name = string.IsNullOrEmpty(m.Name) ? t.Name : m.Name,
                FindKey = string.IsNullOrEmpty(m.FindKey) || m.Status == "Deleted" ? t.FindKey : m.FindKey,
                Type = m.Type,
                Location = m.Status == "Deleted" ? t.Location : m.Location,
                Depth = m.Depth,
                MineStatus = m.Status,
                TheirsStatus = t.Status,
                Reason = reason,
                Verdict = elementVerdict,
                AllProperties = props,
            };
        }
    }
}
