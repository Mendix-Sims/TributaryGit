using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace TributaryGit.Mendix
{
    public enum MergeSide
    {
        Mine,
        Theirs,
    }

    /// <summary>One collision found by <see cref="UnitMerge"/>, attached to the nearest model element (a row in the view).</summary>
    public sealed class UnitConflict
    {
        /// <summary>The $ID of the element the user resolves this with (Mine / Theirs).</summary>
        public Guid ElementId { get; init; }
        public string Path { get; init; } = string.Empty;

        /// <summary>"changed on both sides", "deleted on one side, changed on the other", "list order", "added on both sides".</summary>
        public string Kind { get; init; } = string.Empty;

        /// <summary>For a "list order" conflict: the property that holds the list (e.g. "Widgets", "Values").</summary>
        public string ArrayKey { get; init; } = string.Empty;

        /// <summary>For a "list order" conflict: the $ID of the object that holds the list (the element, or a part of it such as a layout grid column).</summary>
        public Guid ListHolderId { get; init; }

        public override string ToString() => $"{Path} ({Kind})";
    }

    public sealed class UnitMergeResult
    {
        public bool Success { get; init; }

        /// <summary>The merged document; null together with <see cref="Success"/> means "the document is deleted".</summary>
        public byte[] Merged { get; init; }
        public List<UnitConflict> Details { get; init; } = new();
        public List<string> Conflicts => Details.Select(d => d.ToString()).ToList();
        public string Message { get; init; } = string.Empty;
    }

    /// <summary>
    ///     Three-way merge of one model document (*.mxunit, BSON) the way Studio Pro does it: element by element (matched
    ///     by $ID) and property by property, on the raw bytes, so everything that neither side changed is copied byte for
    ///     byte. Collisions - the same property changed differently, an element deleted on one side and changed on the
    ///     other, both sides changing the same ordered list ("list order") - are reported per element and written
    ///     nowhere until the user chose a side for that element. A choice decides the element's own properties and lists;
    ///     elements nested in it still merge on their own. Purely visual differences (positions, sizes, lines) keep the
    ///     Local layout.
    /// </summary>
    public static class UnitMerge
    {
        /// <summary>Choice key that resolves the whole document with one side.</summary>
        public static readonly Guid WholeDocument = Guid.Empty;

        public static UnitMergeResult Merge(byte[] baseBytes, byte[] mineBytes, byte[] theirsBytes, IReadOnlyDictionary<Guid, MergeSide> choices = null)
        {
            choices ??= new Dictionary<Guid, MergeSide>();

            // Guid.Empty = "resolve using the whole document from one side" (null = that side deleted it).
            if (choices.TryGetValue(WholeDocument, out var wholeSide))
            {
                var bytes = wholeSide == MergeSide.Mine ? mineBytes : theirsBytes;
                return new UnitMergeResult { Success = true, Merged = bytes, Message = bytes == null ? "Deleted." : "Resolved using the whole document." };
            }

            // Deletions of the whole document: Merged == null means "the document is deleted".
            if (mineBytes == null || theirsBytes == null)
            {
                var existing = mineBytes ?? theirsBytes;
                if (existing == null)
                    return new UnitMergeResult { Success = true, Message = "Deleted on both sides." };

                if (TryRootId(existing, out var rootId) && choices.TryGetValue(rootId, out var pick))
                    return new UnitMergeResult { Success = true, Merged = pick == MergeSide.Mine ? mineBytes : theirsBytes, Message = "Resolved." };
                if (baseBytes == null)
                    return Ok(existing); // added on one side only
                if (existing.AsSpan().SequenceEqual(baseBytes))
                    return new UnitMergeResult { Success = true, Message = "Deleted." };

                return new UnitMergeResult
                {
                    Details = [new UnitConflict { ElementId = rootId, Path = "Document", Kind = mineBytes == null ? "deleted in Local, changed in the other version" : "changed in Local, deleted in the other version" }],
                    Message = "The document was deleted on one side and changed on the other.",
                };
            }

            try
            {
                if (mineBytes.AsSpan().SequenceEqual(theirsBytes))
                    return Ok(mineBytes);

                // Self-check: every input must survive a full rewrite unchanged, or this format is not understood well enough.
                foreach (var side in new[] { baseBytes, mineBytes, theirsBytes })
                {
                    if (side != null && !Rewrite(side).AsSpan().SequenceEqual(side))
                        return Fail("This document uses a format TributaryGit cannot rewrite exactly. Merge it in Studio Pro.");
                }

                var b = baseBytes == null ? null : RawDoc.Parse(baseBytes);
                var m = RawDoc.Parse(mineBytes);
                var t = RawDoc.Parse(theirsBytes);
                if (m.Id != t.Id)
                    return Fail("The two versions are different documents.");

                var merger = new Merger(choices) { BaseAll = Index(b, out var pb), MineAll = Index(m, out var pm), TheirsAll = Index(t, out var pt) };
                merger.FindMoves(pb, pm, pt);
                MergeSide? rootPrefer = choices.TryGetValue(m.Id, out var whole) ? whole : null;
                var merged = merger.Docs(b, m, t, Label(m), m.Id, rootPrefer);
                if (merger.Found.Count > 0)
                    return new UnitMergeResult { Details = merger.Found, Message = $"{merger.Found.Count} change(s) collide; nothing was written." };

                var bytes = merged.ToBytes();
                var check = Verify(bytes);
                if (check != null)
                    return Fail(check);

                return Ok(bytes);
            }
            catch (FormatException e)
            {
                return Fail("The document could not be read: " + e.Message);
            }
        }

        /// <summary>Parses and re-serialises every document and array from scratch (nothing copied as a block).</summary>
        public static byte[] Rewrite(byte[] data)
        {
            var doc = RawDoc.Parse(data);
            static void MarkAll(RawDoc d)
            {
                foreach (var e in d.Elements)
                {
                    if (e.Child != null)
                    {
                        MarkAll(e.Child);
                        e.Rebuilt = true;
                    }
                }
            }
            MarkAll(doc);
            return doc.ToBytes();
        }

        /// <summary>The merged bytes must parse and must not contain an element id twice.</summary>
        private static string Verify(byte[] bytes)
        {
            var doc = BsonDocument.Parse(bytes);
            if (doc == null)
                return "The merged document could not be read back.";

            var ids = new HashSet<Guid>();
            var dup = false;
            void Walk(object v)
            {
                switch (v)
                {
                    case BsonDocument d:
                        if (d["$ID"] is Guid g && !ids.Add(g))
                            dup = true;
                        foreach (var kv in d.Elements)
                            Walk(kv.Value);
                        break;
                    case List<object> l:
                        foreach (var x in l)
                            Walk(x);
                        break;
                }
            }
            Walk(doc);
            return dup ? "Both sides added the same element in different places." : null;
        }

        private static UnitMergeResult Ok(byte[] bytes) => new() { Success = true, Merged = bytes, Message = "Merged." };
        private static UnitMergeResult Fail(string message) => new() { Message = message };

        private static readonly HashSet<string> s_visualKeys = new(StringComparer.Ordinal)
        {
            "RelativeMiddlePoint", "Size", "Location", "OriginBezierVector", "DestinationBezierVector",
            "OriginConnectionIndex", "DestinationConnectionIndex", "ZoomFactor", "Expanded", "IsExpanded",
            "Line", "OriginControlVector", "DestinationControlVector",
        };

        // Lists whose order means nothing (Studio Pro accepts additions on both sides): diagram objects, domain model
        // contents, app settings and security collections. Every other list is ordered: when both sides change its
        // sequence, that is a "list order" conflict, as in Studio Pro.
        private static readonly HashSet<string> s_unorderedArrays = new(StringComparer.Ordinal)
        {
            "Objects", "Flows", "Entities", "Associations", "CrossAssociations", "Annotations", "AnnotationFlows",
            "Configurations", "UserRoles", "ModuleRoles", "Indexes", "EventHandlers", "ValidationRules", "AccessRules",
            "Constants", "Documents", "Folders", "Modules",
        };

        private static bool TryRootId(byte[] bytes, out Guid id)
        {
            id = Guid.Empty;
            try
            {
                id = RawDoc.Parse(bytes).Id;
            }
            catch (FormatException)
            {
            }
            return id != Guid.Empty;
        }

        private static Guid? IdOf(RawElement e) => e is { Type: 0x03, Child: not null } && e.Child.Id != Guid.Empty ? e.Child.Id : null;

        private static bool SameId(RawDoc a, RawDoc b) => a != null && b != null && a.Id == b.Id;

        /// <summary>
        ///     The same object: same $ID, or - for a part held under a property name (not a list item) - the same $Type.
        ///     Studio Pro regenerates the ids of such parts (e.g. an association's DeleteBehavior) and matches them by name.
        /// </summary>
        private static bool SameObject(RawDoc a, RawDoc b) =>
            a != null && b != null && (a.Id == b.Id || a.GetString("$Type") == b.GetString("$Type") && !string.IsNullOrEmpty(a.GetString("$Type")));

        /// <summary>Equal apart from positions, sizes and lines.</summary>
        private static bool SameIgnoringVisual(RawElement a, RawElement b)
        {
            if (RawElement.Same(a, b))
                return true;
            if (a == null || b == null || a.Type != b.Type || a.Child == null || b.Child == null)
                return false;

            if (a.Type == 0x04)
            {
                var ai = a.Child.Elements;
                var bi = b.Child.Elements;
                if (ai.Count != bi.Count)
                    return false;
                for (var i = 0; i < ai.Count; i++)
                {
                    if (!SameIgnoringVisual(ai[i], bi[i]))
                        return false;
                }
                return true;
            }

            var keys = a.Child.Elements.Select(e => e.Name).Union(b.Child.Elements.Select(e => e.Name));
            foreach (var key in keys)
            {
                if (s_visualKeys.Contains(key))
                    continue;
                if (!SameIgnoringVisual(a.Child.Find(key), b.Child.Find(key)))
                    return false;
            }
            return true;
        }

        private static string Label(RawDoc d)
        {
            if (d == null)
                return string.Empty;
            var type = d.GetString("$Type");
            var name = d.GetString("Name");
            var friendly = string.IsNullOrEmpty(type) ? "Element" : MendixProject.FriendlyType(type);
            return string.IsNullOrEmpty(name) ? friendly : $"{friendly} '{name}'";
        }

        /// <summary>Every identified object of a document, wherever it sits ($ID → its element), to follow moves between lists.</summary>
        private static Dictionary<Guid, RawElement> Index(RawDoc doc, out Dictionary<Guid, Guid> parents)
        {
            var map = new Dictionary<Guid, RawElement>();
            var parentOf = new Dictionary<Guid, Guid>();
            void Walk(RawDoc d, Guid parent)
            {
                foreach (var e in d.Elements)
                {
                    if (e.Child == null)
                        continue;
                    var next = parent;
                    if (e.Type == 0x03 && e.Child.Id != Guid.Empty)
                    {
                        map.TryAdd(e.Child.Id, e);
                        parentOf.TryAdd(e.Child.Id, parent);
                        next = e.Child.Id;
                    }
                    Walk(e.Child, next);
                }
            }
            if (doc != null)
                Walk(doc, doc.Id);
            parents = parentOf;
            return map;
        }

        private sealed class Merger(IReadOnlyDictionary<Guid, MergeSide> choices)
        {
            public Dictionary<Guid, RawElement> BaseAll { get; init; } = new();
            public Dictionary<Guid, RawElement> MineAll { get; init; } = new();
            public Dictionary<Guid, RawElement> TheirsAll { get; init; } = new();

            // Objects one side moved to another parent while the other side changed them: wherever a subtree is taken
            // as a whole from the moving side, these are merged instead of copied.
            private readonly HashSet<Guid> _movedByMineChangedByTheirs = new();
            private readonly HashSet<Guid> _movedByTheirsChangedByMine = new();

            public void FindMoves(Dictionary<Guid, Guid> pb, Dictionary<Guid, Guid> pm, Dictionary<Guid, Guid> pt)
            {
                foreach (var (id, baseParent) in pb)
                {
                    if (pm.TryGetValue(id, out var mineParent) && mineParent != baseParent && TheirsAll.TryGetValue(id, out var te) && !RawElement.Same(te, BaseAll[id]))
                        _movedByMineChangedByTheirs.Add(id);
                    if (pt.TryGetValue(id, out var theirsParent) && theirsParent != baseParent && MineAll.TryGetValue(id, out var me) && !RawElement.Same(me, BaseAll[id]))
                        _movedByTheirsChangedByMine.Add(id);
                }
            }

            /// <summary>A subtree taken whole from one side, with any element that side moved in (and the other side changed) merged.</summary>
            private RawElement WithMovedMerged(RawElement e, bool fromMine)
            {
                var moved = fromMine ? _movedByMineChangedByTheirs : _movedByTheirsChangedByMine;
                if (moved.Count == 0 || e?.Child == null || !ContainsAny(e, moved))
                    return e;

                var rebuilt = new RawDoc(e.Child.IsArray);
                foreach (var child in e.Child.Elements)
                {
                    if (IdOf(child) is { } id && moved.Contains(id))
                        rebuilt.Elements.Add(Element(Get(BaseAll, id), Get(MineAll, id), Get(TheirsAll, id), $"moved › {id}", child.Name, id, null) ?? child);
                    else
                        rebuilt.Elements.Add(child.Child != null ? WithMovedMerged(child, fromMine) : child);
                }
                return RawElement.WithChild(e, rebuilt);
            }

            private static bool ContainsAny(RawElement e, HashSet<Guid> ids)
            {
                if (e?.Child == null)
                    return false;
                foreach (var c in e.Child.Elements)
                {
                    if (IdOf(c) is { } id && ids.Contains(id))
                        return true;
                    if (ContainsAny(c, ids))
                        return true;
                }
                return false;
            }

            private static RawElement Get(Dictionary<Guid, RawElement> d, Guid id) => d.TryGetValue(id, out var e) ? e : null;

            public List<UnitConflict> Found { get; } = new();

            private void Conflict(Guid elementId, string path, string kind, string arrayKey = "", Guid holderId = default) =>
                Found.Add(new UnitConflict { ElementId = elementId, Path = path, Kind = kind, ArrayKey = arrayKey, ListHolderId = holderId });

            public RawDoc Docs(RawDoc b, RawDoc m, RawDoc t, string path, Guid elementId, MergeSide? prefer)
            {
                var result = new RawDoc(false);
                var keys = m.Elements.Select(e => e.Name).ToList();
                foreach (var e in t.Elements)
                {
                    if (!keys.Contains(e.Name))
                        keys.Add(e.Name);
                }

                foreach (var key in keys)
                {
                    var merged = Element(b?.Find(key), m.Find(key), t.Find(key), $"{path} › {key}", key, elementId, prefer, m.Id);
                    if (merged != null)
                        result.Elements.Add(merged);
                }
                return result;
            }

            /// <summary>The merged element, or null when it is (correctly) absent from the result.</summary>
            public RawElement Element(RawElement b, RawElement m, RawElement t, string path, string key, Guid elementId, MergeSide? prefer, Guid holderId = default)
            {
                // A choice on this element starts (or replaces) a preference for everything that belongs to it.
                var id = IdOf(m) ?? IdOf(t) ?? IdOf(b);
                if (id.HasValue && choices.TryGetValue(id.Value, out var chosen))
                    prefer = chosen;

                if (RawElement.Same(m, t))
                    return m;

                if (prefer is { } p)
                {
                    var pe = p == MergeSide.Mine ? m : t;
                    var oe = p == MergeSide.Mine ? t : m;
                    if (pe == null || oe == null || pe.Type != oe.Type)
                        return pe;
                    if (pe.Type == 0x03 && SameObject(pe.Child, oe.Child))
                        return RawElement.WithChild(pe, Docs(b?.Type == 0x03 && SameObject(b.Child, pe.Child) ? b.Child : null, m.Child, t.Child, path, elementId, p));
                    if (pe.Type == 0x04)
                    {
                        var arr = Arrays(b?.Type == 0x04 ? b.Child : null, m.Child, t.Child, path, key, elementId, p, holderId);
                        return arr == null ? pe : RawElement.WithChild(pe, arr);
                    }
                    return pe;
                }

                // Taking one side as a whole is only right when no element inside it was resolved the other way.
                var descend = choices.Count > 0 && (ContainsChoice(m) || ContainsChoice(t));
                if (!descend && RawElement.Same(m, b))
                    return WithMovedMerged(t, fromMine: false);
                if (!descend && RawElement.Same(t, b))
                    return WithMovedMerged(m, fromMine: true);

                // Deleted on one side: accepted when the other side changed nothing but its layout.
                if ((m == null || t == null) && b != null)
                {
                    var kept = m ?? t;
                    if (SameIgnoringVisual(kept, b))
                        return null;
                    Conflict(IdOf(b) ?? elementId, path, "deleted on one side, changed on the other");
                    return m;
                }

                if (m != null && t != null && m.Type == t.Type && (b == null || b.Type == m.Type))
                {
                    if (m.Type == 0x03 && SameObject(m.Child, t.Child))
                        return RawElement.WithChild(m, Docs(b?.Type == 0x03 && SameObject(b.Child, m.Child) ? b.Child : null, m.Child, t.Child, path, elementId, null));

                    if (m.Type == 0x04)
                    {
                        var arr = Arrays(b?.Child, m.Child, t.Child, path, key, elementId, null, holderId);
                        return arr == null ? m : RawElement.WithChild(m, arr);
                    }
                }

                // Purely visual (box positions, sizes, flow lines): Studio Pro hides these by default; keep the Local layout.
                // A part matched by name keeps the Local id.
                if (s_visualKeys.Contains(key) || key == "$ID")
                    return m;

                Conflict(elementId, path, b == null ? "added on both sides" : "changed on both sides");
                return m;
            }

            private bool ContainsChoice(RawElement e)
            {
                if (e?.Child == null)
                    return false;
                foreach (var c in e.Child.Elements)
                {
                    if (IdOf(c) is { } id && choices.ContainsKey(id))
                        return true;
                    if (ContainsChoice(c))
                        return true;
                }
                return false;
            }

            /// <summary>Lists of identified items ($ID): merged by identity.</summary>
            private RawDoc Arrays(RawDoc b, RawDoc m, RawDoc t, string path, string arrayKey, Guid elementId, MergeSide? prefer, Guid holderId = default)
            {
                b ??= new RawDoc(true);
                if (!b.AllItemsIdentified || !m.AllItemsIdentified || !t.AllItemsIdentified)
                {
                    if (prefer != null)
                        return null; // caller keeps the preferred side's list as is
                    if (!s_visualKeys.Contains(arrayKey))
                        Conflict(elementId, path, "changed on both sides");
                    return null;
                }

                var result = new RawDoc(true);
                var marker = Element(b.Marker, m.Marker, t.Marker, path + " (marker)", arrayKey, elementId, prefer);
                if (marker != null)
                    result.Elements.Add(marker);

                var bi = b.Items.ToDictionary(e => e.Child.Id);
                var mi = m.Items.ToDictionary(e => e.Child.Id);
                var ti = t.Items.ToDictionary(e => e.Child.Id);

                bool IsElement(RawElement e) => StructuredDiff.IsElementItem(arrayKey, e.Child.GetString("Name"));
                Guid ItemOwner(RawElement e) => IsElement(e) ? e.Child.Id : elementId;
                MergeSide? ItemPrefer(RawElement e) => IsElement(e) ? null : prefer;
                RawElement Get(Dictionary<Guid, RawElement> d, Guid id) => d.TryGetValue(id, out var e) ? e : null;
                string ItemPath(RawElement e) => $"{path} › {Label(e.Child)}";

                var order = new List<Guid>();
                var items = new Dictionary<Guid, RawElement>();

                void InsertAfterPredecessor(List<Guid> sideOrder, int index, Guid id, RawElement e)
                {
                    var at = 0;
                    for (var j = index - 1; j >= 0; j--)
                    {
                        var k = order.IndexOf(sideOrder[j]);
                        if (k >= 0)
                        {
                            at = k + 1;
                            break;
                        }
                    }
                    order.Insert(at, id);
                    items[id] = e;
                }

                // The chosen side decides which items the list has and their order; each item still merges on its own.
                if (prefer is { } p)
                {
                    var (pd, od) = p == MergeSide.Mine ? (mi, ti) : (ti, mi);
                    var pSide = p == MergeSide.Mine ? m : t;
                    var oSide = p == MergeSide.Mine ? t : m;
                    foreach (var e in pSide.Items)
                    {
                        var id = e.Child.Id;
                        if (choices.TryGetValue(id, out var own) && own != p && !od.ContainsKey(id))
                            continue; // resolved to the side that doesn't have it
                        var merged = od.ContainsKey(id)
                            ? Element(Get(bi, id), Get(mi, id), Get(ti, id), ItemPath(e), arrayKey, ItemOwner(e), ItemPrefer(e))
                            : e;
                        if (merged == null)
                            continue;
                        order.Add(id);
                        items[id] = merged;
                    }

                    var oOrder = oSide.Items.Select(e => e.Child.Id).ToList();
                    for (var i = 0; i < oOrder.Count; i++)
                    {
                        var id = oOrder[i];
                        if (!pd.ContainsKey(id) && choices.TryGetValue(id, out var own) && own != p)
                            InsertAfterPredecessor(oOrder, i, id, od[id]);
                    }

                    foreach (var id in order)
                        result.Elements.Add(items[id]);
                    return result;
                }

                var ob = b.Items.Select(e => e.Child.Id).ToList();
                var om = m.Items.Select(e => e.Child.Id).ToList();
                var ot = t.Items.Select(e => e.Child.Id).ToList();

                // Both sides changed the sequence of an ordered list (added, removed or moved items) in different ways.
                if (!s_unorderedArrays.Contains(arrayKey) && !om.SequenceEqual(ob) && !ot.SequenceEqual(ob) && !om.SequenceEqual(ot))
                {
                    Conflict(elementId, path, "list order", arrayKey, holderId);
                    return null;
                }

                // Order of the shared items: a side that kept the original order follows the other side.
                List<Guid> Common(List<Guid> ids) => ids.Where(id => bi.ContainsKey(id) && mi.ContainsKey(id) && ti.ContainsKey(id)).ToList();
                var cb = Common(ob);
                var cm = Common(om);
                var ct = Common(ot);
                RawDoc skeleton, other;
                if (cm.SequenceEqual(cb) || cm.SequenceEqual(ct))
                    (skeleton, other) = (t, m);
                else if (ct.SequenceEqual(cb))
                    (skeleton, other) = (m, t);
                else
                {
                    Conflict(elementId, path, "list order", arrayKey, holderId);
                    return null;
                }

                var skeletonIds = skeleton == m ? mi : ti;
                var otherIds = other == m ? mi : ti;

                // Moves between lists: an item one side has here and the other side has elsewhere. The side that moved it
                // decides where it goes; its content merges from wherever each version is.
                RawElement MergedAcrossLists(RawElement e) =>
                    Element(Get(BaseAll, e.Child.Id), Get(MineAll, e.Child.Id), Get(TheirsAll, e.Child.Id), ItemPath(e), arrayKey, ItemOwner(e), ItemPrefer(e));

                // True when the item is a move and was handled (dropped here, or placed here with merged content).
                bool HandleMove(Guid id, RawElement e, bool mineHasItHere, Action<RawElement> place)
                {
                    var absentGlobal = mineHasItHere ? TheirsAll : MineAll;
                    if (!absentGlobal.ContainsKey(id))
                        return false; // really deleted on that side
                    if (bi.ContainsKey(id))
                        return true;  // the other side moved it away from here: it goes where that side put it
                    if (BaseAll.ContainsKey(id))
                    {
                        // This side moved it here from elsewhere: place it, merged with the other side's changes.
                        var merged = MergedAcrossLists(e);
                        if (merged != null)
                            place(merged);
                        return true;
                    }
                    return false;     // added on both sides in different lists: the duplicate check catches it
                }

                foreach (var e in skeleton.Items)
                {
                    var id = e.Child.Id;
                    var mHere = mi.ContainsKey(id);
                    var tHere = ti.ContainsKey(id);
                    if (mHere != tHere && HandleMove(id, e, mHere, x => { order.Add(id); items[id] = x; }))
                        continue;

                    var merged = Element(Get(bi, id), Get(mi, id), Get(ti, id), ItemPath(e), arrayKey, ItemOwner(e), ItemPrefer(e));
                    if (merged == null)
                        continue;
                    order.Add(id);
                    items[id] = merged;
                }

                // Items only the other side has: added there, or deleted by the skeleton side.
                var otherOrder = other.Items.Select(e => e.Child.Id).ToList();
                for (var i = 0; i < otherOrder.Count; i++)
                {
                    var id = otherOrder[i];
                    if (skeletonIds.ContainsKey(id))
                        continue;

                    var e = otherIds[id];
                    var eb = Get(bi, id);
                    var index = i;
                    if (HandleMove(id, e, other == m, x => InsertAfterPredecessor(otherOrder, index, id, x)))
                        continue;
                    if (choices.TryGetValue(id, out var own))
                    {
                        if ((own == MergeSide.Mine) != (other == m))
                            continue; // resolved to the side that deleted it
                    }
                    else if (eb != null)
                    {
                        // Deleted on the skeleton side: accepted when the other side changed nothing but its layout.
                        if (!SameIgnoringVisual(e, eb))
                            Conflict(ItemOwner(e), ItemPath(e), "deleted on one side, changed on the other");
                        continue;
                    }

                    // Added on the other side only: taken as is, except for elements it moved in that this side changed.
                    InsertAfterPredecessor(otherOrder, i, id, WithMovedMerged(e, fromMine: other == m));
                }

                foreach (var id in order)
                    result.Elements.Add(items[id]);
                return result;
            }
        }

        // ---------------------------------------------------------------- raw BSON

        internal sealed class RawElement
        {
            public byte Type;
            public string Name = string.Empty;
            public ReadOnlyMemory<byte> Value;   // the original value bytes (empty when the child was rebuilt)
            public RawDoc Child;                 // documents and arrays
            public bool Rebuilt;

            public static bool Same(RawElement a, RawElement b)
            {
                if (a == null || b == null)
                    return a == b;
                if (a.Type != b.Type)
                    return false;
                if (!a.Rebuilt && !b.Rebuilt)
                    return a.Value.Span.SequenceEqual(b.Value.Span);
                return a.ValueBytes().AsSpan().SequenceEqual(b.ValueBytes());
            }

            public static RawElement WithChild(RawElement source, RawDoc child) => new()
            {
                Type = source.Type,
                Name = source.Name,
                Child = child,
                Rebuilt = true,
            };

            public byte[] ValueBytes() => Rebuilt ? Child.ToBytes() : Value.ToArray();
        }

        internal sealed class RawDoc
        {
            public RawDoc(bool isArray) => IsArray = isArray;

            public bool IsArray { get; }
            public List<RawElement> Elements { get; } = new();

            public RawElement Find(string name)
            {
                foreach (var e in Elements)
                {
                    if (e.Name.Equals(name, StringComparison.Ordinal))
                        return e;
                }
                return null;
            }

            public string GetString(string key)
            {
                var e = Find(key);
                if (e == null || e.Type != 0x02 || e.Value.Length < 5)
                    return string.Empty;
                var span = e.Value.Span;
                var len = BitConverter.ToInt32(span[..4]);
                return len >= 1 && 4 + len <= span.Length ? Encoding.UTF8.GetString(span.Slice(4, len - 1)) : string.Empty;
            }

            /// <summary>The $ID of this document (binary GUID), or Guid.Empty.</summary>
            public Guid Id
            {
                get
                {
                    var e = Find("$ID");
                    if (e == null || e.Type != 0x05 || e.Value.Length != 21)
                        return Guid.Empty;
                    return new Guid(e.Value.Span.Slice(5, 16));
                }
            }

            public RawElement Marker => IsArray && Elements.Count > 0 && Elements[0].Type == 0x10 ? Elements[0] : null;
            public IEnumerable<RawElement> Items => Marker == null ? Elements : Elements.Skip(1);

            public bool AllItemsIdentified
            {
                get
                {
                    var seen = new HashSet<Guid>();
                    foreach (var e in Items)
                    {
                        if (e.Type != 0x03 || e.Child == null || e.Child.Id == Guid.Empty || !seen.Add(e.Child.Id))
                            return false;
                    }
                    return true;
                }
            }

            public static RawDoc Parse(byte[] data)
            {
                var pos = 0;
                return ParseDoc(data, ref pos, data.Length, false, 0);
            }

            private static RawDoc ParseDoc(byte[] d, ref int pos, int limit, bool isArray, int depth)
            {
                if (depth > BsonDocument.MaxDepth)
                    throw new FormatException("BSON nesting too deep");
                Need(d, pos, 4, limit);
                var start = pos;
                var size = BitConverter.ToInt32(d, pos);
                if (size < 5)
                    throw new FormatException("Invalid BSON document size");
                Need(d, start, size, limit);
                var end = start + size - 1;
                if (d[end] != 0)
                    throw new FormatException("Missing BSON terminator");
                pos += 4;

                var doc = new RawDoc(isArray);
                while (pos < end)
                {
                    var type = d[pos++];
                    var nameStart = pos;
                    while (pos < end && d[pos] != 0)
                        pos++;
                    if (pos >= end)
                        throw new FormatException("Unterminated BSON element name");
                    var name = Encoding.UTF8.GetString(d, nameStart, pos - nameStart);
                    pos++;

                    var valueStart = pos;
                    var len = ValueLength(d, pos, type, end);
                    Need(d, valueStart, len, end);
                    var element = new RawElement { Type = type, Name = name, Value = new ReadOnlyMemory<byte>(d, valueStart, len) };
                    if (type is 0x03 or 0x04)
                    {
                        var p = valueStart;
                        element.Child = ParseDoc(d, ref p, valueStart + len, type == 0x04, depth + 1);
                    }
                    doc.Elements.Add(element);
                    pos = valueStart + len;
                }
                pos = start + size;
                return doc;
            }

            private static int ValueLength(byte[] d, int pos, byte type, int limit)
            {
                switch (type)
                {
                    case 0x01: case 0x09: case 0x11: case 0x12: return 8;
                    case 0x02:
                        Need(d, pos, 4, limit);
                        return 4 + BitConverter.ToInt32(d, pos);
                    case 0x03: case 0x04:
                        Need(d, pos, 4, limit);
                        return BitConverter.ToInt32(d, pos);
                    case 0x05:
                        Need(d, pos, 4, limit);
                        return 5 + BitConverter.ToInt32(d, pos);
                    case 0x07: return 12;
                    case 0x08: return 1;
                    case 0x0A: return 0;
                    case 0x10: return 4;
                    case 0x13: return 16;
                    default: throw new FormatException($"Unsupported BSON element type 0x{type:X2}");
                }
            }

            private static void Need(byte[] d, int pos, int count, int limit)
            {
                if (count < 0 || pos < 0 || pos > limit - count || limit > d.Length)
                    throw new FormatException("Truncated or corrupt BSON data");
            }

            public byte[] ToBytes()
            {
                using var ms = new MemoryStream();
                ms.Write(new byte[4]);
                for (var i = 0; i < Elements.Count; i++)
                {
                    var e = Elements[i];
                    ms.WriteByte(e.Type);
                    ms.Write(Encoding.UTF8.GetBytes(IsArray ? i.ToString(System.Globalization.CultureInfo.InvariantCulture) : e.Name));
                    ms.WriteByte(0);
                    if (e.Rebuilt)
                        ms.Write(e.Child.ToBytes());
                    else
                        ms.Write(e.Value.Span);
                }
                ms.WriteByte(0);
                var bytes = ms.ToArray();
                BitConverter.GetBytes(bytes.Length).CopyTo(bytes, 0);
                return bytes;
            }
        }
    }
}
