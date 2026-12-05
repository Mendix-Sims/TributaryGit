using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using CommunityToolkit.Mvvm.ComponentModel;

namespace TributaryGit.Mendix
{
    /// <summary>One changed property of a model element (a row in the right-hand table).</summary>
    public sealed class ModelPropertyChange
    {
        public string Property { get; init; } = string.Empty;
        public string Original { get; init; } = string.Empty;
        public string New { get; init; } = string.Empty;
        public bool IsVisualOnly { get; init; }
    }

    /// <summary>One changed model element (a row in the left-hand table), e.g. "Data view 'testDataDetailView' — Modified".</summary>
    public sealed class ModelElementChange
    {
        public string Element { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;

        /// <summary>What Studio Pro's Edit › Find can locate it by: its name, else an activity's output variable or a custom caption.</summary>
        public string FindKey { get; init; } = string.Empty;
        public string Type { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public string Location { get; init; } = string.Empty;
        public int Depth { get; init; }
        public List<ModelPropertyChange> AllProperties { get; init; } = new();

        /// <summary>Identity of the element across versions ($ID, else type/name/position); lines up three-way merges.</summary>
        public string Key { get; init; } = string.Empty;

        public string StatusGlyph => Status switch
        {
            "Added" => "+",
            "Deleted" => "−",
            "Moved" => "→",
            _ => "●",
        };

        public Avalonia.Media.IBrush StatusBrush => Status switch
        {
            "Added" => s_added,
            "Deleted" => s_deleted,
            "Moved" => s_moved,
            _ => s_modified,
        };

        private static readonly Avalonia.Media.IBrush s_added = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(0x09, 0xC6, 0x26));
        private static readonly Avalonia.Media.IBrush s_deleted = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(0xFF, 0x5B, 0x6F));
        private static readonly Avalonia.Media.IBrush s_moved = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(0xB0, 0x7C, 0xF0));
        private static readonly Avalonia.Media.IBrush s_modified = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(0xFF, 0xD6, 0x00));

        public bool HasOnlyVisualChanges => Status == "Modified" && AllProperties.Count > 0 && AllProperties.All(p => p.IsVisualOnly);
    }

    /// <summary>Studio Pro-style structured diff of one model unit (*.mxunit). Shown instead of a raw text diff.</summary>
    public partial class ModelUnitDiff : ObservableObject
    {
        public string Title { get; init; } = string.Empty;
        public string OldLabel { get; init; } = "Original";

        /// <summary>Mendix app and document this diff belongs to (to open it, or one of its elements, in Studio Pro).</summary>
        public string RepoPath { get; set; } = string.Empty;
        public StudioProTarget Document { get; set; }
        public string DocumentAsFound { get; set; } = string.Empty;

        /// <summary>What double-clicking an element opens: the element itself when it has a name and still exists, else the document.</summary>
        public StudioProTarget TargetFor(ModelElementChange element)
        {
            if (Document == null)
                return null;
            var key = string.IsNullOrEmpty(element?.FindKey) ? element?.Name : element.FindKey;
            if (element == null || element.Status == "Deleted" || string.IsNullOrEmpty(key))
                return Document;
            return Document.WithElement(key, DocumentAsFound);
        }
        public string NewLabel { get; init; } = "New";

        /// <summary>The raw line diff (kept for the "Raw" toggle). Set by DiffContext on the UI thread.</summary>
        public object TextView { get; set; }
        internal Models.TextDiff RawText { get; init; }
        internal Models.DiffOption RawOption { get; init; }

        public List<ModelElementChange> Elements
        {
            get => _elements;
            private set => SetProperty(ref _elements, value);
        }

        public ModelElementChange SelectedElement
        {
            get => _selectedElement;
            set
            {
                if (SetProperty(ref _selectedElement, value))
                    RefreshProperties();
            }
        }

        public List<ModelPropertyChange> Properties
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
                    RefreshElements();
            }
        }

        public bool ShowRaw
        {
            get => _showRaw;
            set => SetProperty(ref _showRaw, value);
        }

        public string Summary
        {
            get => _summary;
            private set => SetProperty(ref _summary, value);
        }

        public ModelUnitDiff(List<ModelElementChange> all)
        {
            _all = all;
            RefreshElements();
        }

        private void RefreshElements()
        {
            var visible = _showVisualChanges ? _all : _all.Where(e => !e.HasOnlyVisualChanges).ToList();
            Elements = visible;

            var added = visible.Count(e => e.Status == "Added");
            var deleted = visible.Count(e => e.Status == "Deleted");
            var modified = visible.Count - added - deleted;
            var hidden = _all.Count - visible.Count;
            Summary = $"{visible.Count} element(s): {modified} modified, {added} added, {deleted} deleted" + (hidden > 0 ? $" · {hidden} purely visual hidden" : string.Empty);

            SelectedElement = visible.Count > 0 ? visible[0] : null;
            RefreshProperties();
        }

        private void RefreshProperties()
        {
            if (_selectedElement == null)
            {
                Properties = new();
                return;
            }

            Properties = _showVisualChanges
                ? _selectedElement.AllProperties
                : _selectedElement.AllProperties.Where(p => !p.IsVisualOnly).ToList();
        }

        private readonly List<ModelElementChange> _all;
        private List<ModelElementChange> _elements = new();
        private ModelElementChange _selectedElement;
        private List<ModelPropertyChange> _properties = new();
        private bool _showVisualChanges;
        private bool _showRaw;
        private string _summary = string.Empty;
    }

    /// <summary>Computes the element/property diff between two versions of a model unit.</summary>
    public static class StructuredDiff
    {
        // Arrays whose items are elements in their own right (shown as rows), even when they have no Name.
        private static readonly HashSet<string> s_elementArrays = new(StringComparer.Ordinal)
        {
            "Widgets", "Objects", "Flows", "Entities", "Attributes", "Associations", "CrossAssociations",
            "Parameters", "ValidationRules", "EventHandlers", "Indexes", "AccessRules", "Constants",
            "Enumerations", "Values", "Arguments", "Items", "Rules",
        };

        // Arrays of sub-objects that belong to their owner (Studio Pro shows them as part of a property path).
        private static readonly HashSet<string> s_ownedArrays = new(StringComparer.Ordinal)
        {
            "Translations", "Rows", "Columns", "DesignProperties", "Parts",
        };

        // Layout-only properties (Studio Pro: "Show purely visual changes").
        private static readonly HashSet<string> s_visualKeys = new(StringComparer.Ordinal)
        {
            "RelativeMiddlePoint", "Size", "Location", "OriginBezierVector", "DestinationBezierVector",
            "OriginConnectionIndex", "DestinationConnectionIndex", "ZoomFactor", "Expanded", "IsExpanded",
        };

        // Technical pointers that change when a widget/module is re-imported, not because the user edited anything.
        private static readonly HashSet<string> s_technicalKeys = new(StringComparer.Ordinal)
        {
            "TypePointer", "ValueTypePointer", "ObjectTypePointer", "ExportLevel",
        };

        // Studio Pro's names where they differ from the metamodel type name.
        private static readonly Dictionary<string, string> s_typeAliases = new(StringComparer.Ordinal)
        {
            ["Forms$DynamicText"] = "Text",
            ["Forms$DivContainer"] = "Container",
            ["Forms$LayoutGrid"] = "Layout grid",
            ["Forms$ActionButton"] = "Button",
            ["Forms$SnippetCallWidget"] = "Snippet call",
            ["Microflows$ExclusiveSplit"] = "Decision",
            ["Microflows$InheritanceSplit"] = "Object type decision",
            ["Microflows$SequenceFlow"] = "Sequence flow",
            ["Microflows$StartEvent"] = "Start event",
            ["Microflows$EndEvent"] = "End event",
        };

        private static readonly Dictionary<string, string> s_languages = new(StringComparer.Ordinal)
        {
            ["en_US"] = "English, United States",
            ["en_GB"] = "English, United Kingdom",
            ["nl_NL"] = "Dutch, Netherlands",
            ["de_DE"] = "German, Germany",
            ["fr_FR"] = "French, France",
            ["es_ES"] = "Spanish, Spain",
            ["pt_BR"] = "Portuguese, Brazil",
            ["it_IT"] = "Italian, Italy",
            ["ja_JP"] = "Japanese, Japan",
            ["zh_CN"] = "Chinese, China",
        };

        private sealed class Element
        {
            public Guid Id;
            public string Type = string.Empty;
            public string Name = string.Empty;
            public string FindKey = string.Empty;
            public string Label = string.Empty;
            public Element Owner;
            public string ArrayKey = string.Empty;
            public int Index;
            public int Depth;
            public readonly Dictionary<string, (string Value, bool Visual)> Props = new(StringComparer.Ordinal);
            public string MatchKey => $"{Type}|{Name}";
            public string Location
            {
                get
                {
                    var o = Owner;
                    while (o != null && string.IsNullOrEmpty(o.Name) && o.Owner != null)
                        o = o.Owner;
                    return o?.Label ?? string.Empty;
                }
            }
        }

        public static ModelUnitDiff Compute(BsonDocument oldDoc, BsonDocument newDoc, Models.TextDiff raw, Models.DiffOption rawOption, string title, string oldLabel, string newLabel)
        {
            var olds = Flatten(oldDoc);
            var news = Flatten(newDoc);

            // 1. match by $ID; 2. by type + name + owner; 3. by type + owner + position (Studio Pro regenerates some IDs).
            var pairs = new List<(Element Old, Element New)>();
            var oldById = olds.Where(e => e.Id != Guid.Empty).GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First());
            var unmatchedOld = new HashSet<Element>(olds);
            var unmatchedNew = new List<Element>();
            foreach (var n in news)
            {
                if (n.Id != Guid.Empty && oldById.TryGetValue(n.Id, out var o) && unmatchedOld.Remove(o))
                    pairs.Add((o, n));
                else
                    unmatchedNew.Add(n);
            }

            Element Find(Func<Element, bool> pred)
            {
                foreach (var o in unmatchedOld)
                {
                    if (pred(o))
                        return o;
                }
                return null;
            }

            var stillNew = new List<Element>();
            foreach (var n in unmatchedNew)
            {
                var o = !string.IsNullOrEmpty(n.Name)
                    ? Find(x => x.MatchKey == n.MatchKey && x.Location == n.Location)
                    : Find(x => x.Type == n.Type && x.Location == n.Location && x.ArrayKey == n.ArrayKey && x.Index == n.Index);
                if (o != null)
                {
                    unmatchedOld.Remove(o);
                    pairs.Add((o, n));
                }
                else
                {
                    stillNew.Add(n);
                }
            }

            var changes = new List<(int Order, ModelElementChange Change)>();
            var order = new Dictionary<Element, int>();
            for (var i = 0; i < news.Count; i++)
                order[news[i]] = i;

            foreach (var (o, n) in pairs)
            {
                var props = DiffProps(o.Props, n.Props);
                var moved = o.Location != n.Location;
                if (props.Count == 0 && !moved)
                    continue;

                changes.Add((order[n], new ModelElementChange
                {
                    Element = n.Label,
                    Name = n.Name,
                    FindKey = n.FindKey,
                    Type = n.Type,
                    Key = KeyOf(o),
                    Status = props.Count == 0 && moved ? "Moved" : "Modified",
                    Location = moved ? $"{o.Location} → {n.Location}" : n.Location,
                    Depth = n.Depth,
                    AllProperties = props,
                }));
            }

            foreach (var n in stillNew)
            {
                changes.Add((order[n], new ModelElementChange
                {
                    Element = n.Label,
                    Name = n.Name,
                    FindKey = n.FindKey,
                    Type = n.Type,
                    Key = "new:" + KeyOf(n),
                    Status = "Added",
                    Location = n.Location,
                    Depth = n.Depth,
                    AllProperties = DiffProps(new(), n.Props),
                }));
            }

            var deletedOrder = news.Count;
            foreach (var o in olds.Where(unmatchedOld.Contains))
            {
                changes.Add((deletedOrder++, new ModelElementChange
                {
                    Element = o.Label,
                    FindKey = o.FindKey,
                    Type = o.Type,
                    Key = KeyOf(o),
                    Status = "Deleted",
                    Location = o.Location,
                    Depth = o.Depth,
                    AllProperties = DiffProps(o.Props, new()),
                }));
            }

            var list = changes.OrderBy(x => x.Order).Select(x => x.Change).ToList();
            return new ModelUnitDiff(list)
            {
                Title = title,
                OldLabel = oldLabel,
                NewLabel = newLabel,
                RawText = raw,
                RawOption = rawOption,
            };
        }

        /// <summary>Studio Pro-style labels ("Sequence flow", "Enumeration 'X'") of every identified object in a document.</summary>
        public static Dictionary<Guid, string> ElementLabels(BsonDocument doc)
        {
            var names = new Dictionary<Guid, string>();
            if (doc != null)
                CollectNames(doc, names, new Dictionary<Guid, BsonDocument>());
            return names;
        }

        /// <summary>Is an item of the array <paramref name="arrayKey"/> a model element of its own (a row), or part of its owner?</summary>
        public static bool IsElementItem(string arrayKey, string itemName) =>
            !s_ownedArrays.Contains(arrayKey) && (s_elementArrays.Contains(arrayKey) || !string.IsNullOrEmpty(itemName));

        private static string KeyOf(Element e) => e.Id != Guid.Empty ? e.Id.ToString("N") : $"{e.Type}|{e.Name}|{e.Location}|{e.ArrayKey}|{e.Index}";

        private static List<ModelPropertyChange> DiffProps(Dictionary<string, (string Value, bool Visual)> a, Dictionary<string, (string Value, bool Visual)> b)
        {
            var rows = new List<ModelPropertyChange>();
            foreach (var key in a.Keys.Union(b.Keys))
            {
                a.TryGetValue(key, out var av);
                b.TryGetValue(key, out var bv);
                if (string.Equals(av.Value ?? string.Empty, bv.Value ?? string.Empty, StringComparison.Ordinal))
                    continue;

                rows.Add(new ModelPropertyChange
                {
                    Property = key,
                    Original = av.Value ?? string.Empty,
                    New = bv.Value ?? string.Empty,
                    IsVisualOnly = av.Visual || bv.Visual,
                });
            }
            return rows;
        }

        private static List<Element> Flatten(BsonDocument root)
        {
            var result = new List<Element>();
            if (root == null)
                return result;

            // Labels of every identified object, so pointers can be shown by name instead of GUID.
            var names = new Dictionary<Guid, string>();
            var docs = new Dictionary<Guid, BsonDocument>();
            CollectNames(root, names, docs);

            var top = MakeElement(root, null, string.Empty, 0, docs);
            result.Add(top);
            Walk(root, top, new List<string>(), names, docs, result);
            return result;
        }

        /// <summary>Every identified object first, then their labels - a label may use another object (a property's type, a flow's ends).</summary>
        private static void CollectNames(BsonDocument doc, Dictionary<Guid, string> names, Dictionary<Guid, BsonDocument> docs)
        {
            CollectDocs(doc, docs);
            foreach (var (id, d) in docs)
                names[id] = LabelOf(d, docs);
        }

        private static void CollectDocs(BsonDocument doc, Dictionary<Guid, BsonDocument> docs)
        {
            if (doc["$ID"] is Guid id)
                docs[id] = doc;

            foreach (var kv in doc.Elements)
            {
                if (kv.Value is BsonDocument child)
                    CollectDocs(child, docs);
                else if (kv.Value is List<object> list)
                {
                    foreach (var item in list)
                    {
                        if (item is BsonDocument d)
                            CollectDocs(d, docs);
                    }
                }
            }
        }

        private static Element MakeElement(BsonDocument doc, Element owner, string arrayKey, int index, Dictionary<Guid, BsonDocument> docs = null)
        {
            return new Element
            {
                Id = doc["$ID"] is Guid g ? g : Guid.Empty,
                Type = doc.GetString("$Type"),
                Name = doc.GetString("Name"),
                FindKey = FindKeyOf(doc),
                Label = LabelOf(doc, docs),
                Owner = owner,
                ArrayKey = arrayKey,
                Index = index,
                Depth = owner == null ? 0 : owner.Depth + 1,
            };
        }

        private static void Walk(BsonDocument doc, Element current, List<string> path, Dictionary<Guid, string> names, Dictionary<Guid, BsonDocument> docs, List<Element> result)
        {
            foreach (var (key, value) in doc.Elements)
            {
                if (key == "$ID" || key == "$Type")
                    continue;

                switch (value)
                {
                    case BsonDocument child:
                        var childType = child.GetString("$Type");

                        // The custom widget's embedded definition: only its widget ID is meaningful to a developer.
                        if (childType == "CustomWidgets$CustomWidgetType")
                        {
                            current.Props[Join(path, "Widget")] = (child.GetString("WidgetId"), false);
                            break;
                        }

                        // Containers that add nothing to the path Studio Pro shows ("Object", "Value").
                        var skipSegment = childType is "CustomWidgets$WidgetObject" or "CustomWidgets$WidgetValue";
                        if (!skipSegment)
                            path.Add(Humanize(key));
                        Walk(child, current, path, names, docs, result);
                        if (!skipSegment)
                            path.RemoveAt(path.Count - 1);
                        break;

                    case List<object> list:
                        var start = list.Count > 0 && list[0] is int ? 1 : 0;
                        var scalarIdx = 0;
                        for (var i = start; i < list.Count; i++)
                        {
                            if (list[i] is BsonDocument item)
                            {
                                // Translations: "Caption › English, United States" = text (Studio Pro style).
                                var lang = item.GetString("LanguageCode");
                                if (!string.IsNullOrEmpty(lang))
                                {
                                    current.Props[Join(path, s_languages.TryGetValue(lang, out var ln) ? ln : lang)] = (FormatScalar(item["Text"], names), false);
                                    continue;
                                }

                                var isElement = IsElementItem(key, item.GetString("Name"));
                                if (isElement)
                                {
                                    var el = MakeElement(item, current, key, i - start, docs);
                                    result.Add(el);
                                    Walk(item, el, new List<string>(), names, docs, result);
                                }
                                else
                                {
                                    path.Add(ItemLabel(key, item, i - start, docs));
                                    Walk(item, current, path, names, docs, result);
                                    path.RemoveAt(path.Count - 1);
                                }
                            }
                            else
                            {
                                current.Props[Join(path, $"{Humanize(key)} [{scalarIdx++}]")] = (FormatScalar(list[i], names), false);
                            }
                        }
                        break;

                    default:
                        if (s_technicalKeys.Contains(key))
                            break; // re-import noise; still visible in the Raw view
                        current.Props[Join(path, Humanize(key))] = (FormatScalar(value, names), s_visualKeys.Contains(key));
                        break;
                }
            }
        }

        private static string Join(List<string> path, string last) => path.Count == 0 ? last : string.Join(" › ", path) + " › " + last;

        private static string ItemLabel(string arrayKey, BsonDocument item, int index, Dictionary<Guid, BsonDocument> docs)
        {
            // Custom widget properties: use the caption from the widget definition ("Variant", "Visible peek cards").
            if (item["TypePointer"] is Guid tp && docs.TryGetValue(tp, out var def))
            {
                var caption = def.GetString("Caption");
                if (string.IsNullOrEmpty(caption))
                    caption = def.GetString("PropertyKey");
                if (!string.IsNullOrEmpty(caption))
                    return caption;
            }

            foreach (var k in new[] { "Name", "Key", "Caption", "Value" })
            {
                if (item[k] is string s && !string.IsNullOrEmpty(s))
                    return $"{Humanize(arrayKey)} '{s}'";
            }

            return $"{Humanize(arrayKey)} [{index}]";
        }

        /// <summary>"Data view 'testDataDetailView'", "Create object", "Sequence flow".</summary>
        private static string LabelOf(BsonDocument doc, Dictionary<Guid, BsonDocument> docs = null)
        {
            var type = doc.GetString("$Type");
            var name = doc.GetString("Name");

            // Microflow activities are named after their action ("Create object", "Retrieve", ...).
            if (type.EndsWith("ActionActivity", StringComparison.Ordinal) && doc["Action"] is BsonDocument action)
            {
                var caption = doc.GetString("Caption");
                var friendly = MendixProject.FriendlyType(action.GetString("$Type"));
                if (friendly.EndsWith(" action", StringComparison.Ordinal))
                    friendly = friendly[..^7];
                var activity = string.IsNullOrEmpty(caption) ? Capitalize(friendly) : $"{Capitalize(friendly)} '{caption}'";
                var detail = ActionDetail(action);
                return string.IsNullOrEmpty(detail) ? activity : $"{activity} ({detail})";
            }

            // Pluggable widgets carry their own display name ("Combo box", "Data grid 2").
            string label = null;
            if (type == "CustomWidgets$CustomWidget" && doc["Type"] is BsonDocument widgetType)
                label = widgetType.GetString("WidgetName");
            if (string.IsNullOrEmpty(label))
                label = s_typeAliases.TryGetValue(type, out var alias) ? alias : Capitalize(MendixProject.FriendlyType(type));
            var result = string.IsNullOrEmpty(name) ? label : $"{label} '{name}'";

            // Buttons: also the caption Studio Pro shows ("Grid action button 'actionButton15' "New"").
            if (type.EndsWith("Button", StringComparison.Ordinal) && ButtonCaption(doc) is { Length: > 0 } text)
                return result + $" \"{text}\"";

            // Unnamed parts: the most identifying detail there is, so "Widget property type" says which one.
            if (string.IsNullOrEmpty(name) && UnnamedDetail(doc, type, docs) is { Length: > 0 } extra)
                result += " " + extra;
            return result;
        }

        // Fields that identify an unnamed object, best first.
        private static readonly string[] s_identifyingKeys =
        [
            "Caption", "PropertyKey", "Key", "Parameter", "Attribute", "Entity", "Microflow", "Nanoflow", "Page", "Form",
            "Value", "Text", "Expression", "PrimitiveValue",
        ];

        /// <summary>"'Data source'", "(Create change 'Activity' → Commit 'Activity')", "'$currentObject/Name'".</summary>
        private static string UnnamedDetail(BsonDocument doc, string type, Dictionary<Guid, BsonDocument> docs)
        {
            static string Quote(string s)
            {
                s = s.Replace("\r", "").Replace("\n", " ").Trim();
                return s.Length == 0 ? null : $"'{(s.Length > 60 ? s[..60] + "…" : s)}'";
            }

            BsonDocument Target(string key) => doc[key] is Guid g && docs != null && docs.TryGetValue(g, out var t) ? t : null;

            switch (type)
            {
                case "CustomWidgets$WidgetPropertyType":
                    return Quote(First(doc, "Caption", "PropertyKey") ?? string.Empty);
                case "CustomWidgets$WidgetProperty":
                    return Target("TypePointer") is { } pt ? Quote(First(pt, "Caption", "PropertyKey") ?? string.Empty) : null;
            }

            // Flows: where they go from and to.
            if (type.EndsWith("Flow", StringComparison.Ordinal) && (doc["OriginPointer"] is Guid || doc["DestinationPointer"] is Guid))
            {
                var from = Target("OriginPointer") is { } o ? LabelOf(o) : "?";
                var to = Target("DestinationPointer") is { } d ? LabelOf(d) : "?";
                return $"({from} → {to})";
            }

            foreach (var key in s_identifyingKeys)
            {
                switch (doc[key])
                {
                    case string s when !string.IsNullOrWhiteSpace(s):
                        return Quote(s);
                    case BsonDocument texts when TextOf(texts) is { Length: > 0 } t:
                        return Quote(t);
                }
            }

            // Attribute references (client template parameters, columns, ...).
            if (doc["AttributeRef"] is BsonDocument attr && attr.GetString("Attribute") is { Length: > 0 } a)
                return Quote(a);
            return null;
        }

        private static string First(BsonDocument doc, params string[] keys)
        {
            foreach (var k in keys)
            {
                if (doc[k] is string s && !string.IsNullOrEmpty(s))
                    return s;
            }
            return null;
        }

        /// <summary>A translatable text (Texts$Text, or a client template with one): English first, else the first language.</summary>
        private static string TextOf(BsonDocument text)
        {
            if (text["Template"] is BsonDocument template)
                text = template;
            if (text["Items"] is not List<object> items)
                return null;
            string first = null;
            foreach (var t in items.OfType<BsonDocument>())
            {
                var value = t.GetString("Text");
                if (string.IsNullOrEmpty(value))
                    continue;
                if (t.GetString("LanguageCode") == "en_US")
                    return value;
                first ??= value;
            }
            return first;
        }

        /// <summary>A button's caption: CaptionTemplate › Template (or Caption) › Items, English first, else the first language.</summary>
        private static string ButtonCaption(BsonDocument button)
        {
            var text = (button["CaptionTemplate"] as BsonDocument)?["Template"] as BsonDocument ?? button["Caption"] as BsonDocument;
            if (text?["Items"] is not List<object> items)
                return null;

            string first = null;
            foreach (var t in items.OfType<BsonDocument>())
            {
                var value = t.GetString("Text");
                if (string.IsNullOrEmpty(value))
                    continue;
                if (t.GetString("LanguageCode") == "en_US")
                    return value.Replace("\r", "").Replace("\n", " ");
                first ??= value;
            }
            return first?.Replace("\r", "").Replace("\n", " ");
        }

        // What a microflow action works on: the entity / microflow / page it targets, and its variables.
        private static readonly string[] s_targetKeys = ["Entity", "Microflow", "JavaAction", "Form", "Page", "Nanoflow"];
        private static readonly string[] s_inputVariableKeys = ["ChangeVariableName", "CommitVariableName", "DeleteVariableName", "RollbackVariableName", "InputListVariableName", "ListVariableName", "ObjectVariableName"];
        private static readonly string[] s_outputVariableKeys = ["VariableName", "OutputVariableName", "ResultVariableName"];

        /// <summary>"AdminMasterData.History → $NewHistory", "$SpoolBOMLineItemList", "MyModule.SUB_Do → $Result".</summary>
        private static string ActionDetail(BsonDocument action)
        {
            string First(BsonDocument d, string[] keys, int depth)
            {
                foreach (var k in keys)
                {
                    if (d[k] is string s && !string.IsNullOrEmpty(s))
                        return s;
                }
                if (depth == 0)
                    return null;
                // One level down: Retrieve › RetrieveSource › Entity, Microflow call › MicroflowCall › Microflow, Show page › PageSettings › Form.
                foreach (var kv in d.Elements)
                {
                    if (kv.Value is BsonDocument child && First(child, keys, depth - 1) is { } found)
                        return found;
                }
                return null;
            }

            var target = First(action, s_targetKeys, 1);
            var input = First(action, s_inputVariableKeys, 0);
            var output = First(action, s_outputVariableKeys, 0);

            var parts = new List<string>();
            if (!string.IsNullOrEmpty(target))
                parts.Add(target);
            if (!string.IsNullOrEmpty(input))
                parts.Add("$" + input);
            var head = string.Join(" ", parts);
            if (!string.IsNullOrEmpty(output))
                return string.IsNullOrEmpty(head) ? "→ $" + output : $"{head} → ${output}";
            return head;
        }

        /// <summary>
        ///     What Studio Pro's Edit › Find locates an element by: its name; for a microflow activity the variable it
        ///     creates (unique in the microflow); else a caption someone typed (not the generated "Activity").
        /// </summary>
        private static string FindKeyOf(BsonDocument doc)
        {
            var name = doc.GetString("Name");
            if (!string.IsNullOrEmpty(name))
                return name;

            var type = doc.GetString("$Type");
            if (type.EndsWith("ActionActivity", StringComparison.Ordinal) && doc["Action"] is BsonDocument action)
            {
                foreach (var key in s_outputVariableKeys)
                {
                    if (action[key] is string v && !string.IsNullOrEmpty(v))
                        return v;
                }
            }

            if (doc["Caption"] is string caption && !string.IsNullOrWhiteSpace(caption) && caption != "Activity" && doc["AutoGenerateCaption"] is not true)
                return caption.Trim();
            return string.Empty;
        }

        private static string Humanize(string key)
        {
            var s = MendixProject.FriendlyType(key); // splits camel case, lower-cases following words
            return Capitalize(s);
        }

        private static string Capitalize(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s[1..];

        private static string FormatScalar(object v, Dictionary<Guid, string> names)
        {
            return v switch
            {
                null => string.Empty,
                string s => s.Replace("\r", "").Replace("\n", " ⏎ "),
                bool b => b ? "Yes" : "No",
                double d => d.ToString("0.###", CultureInfo.InvariantCulture),
                Guid g => names.TryGetValue(g, out var n) ? n : $"→ {g.ToString("D")[..8]}",
                byte[] bytes => $"<binary {bytes.Length} bytes>",
                DateTime dt => dt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
                _ => v.ToString(),
            };
        }
    }
}
