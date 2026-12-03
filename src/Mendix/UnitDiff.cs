using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace TributaryGit.Mendix
{
    /// <summary>
    ///     Turns a binary Mendix model diff (*.mxunit or the .mpr) into a regular text diff:
    ///     both sides are rendered to readable text and compared with `git diff --no-index`, so the existing
    ///     text diff viewers (unified and side-by-side) render it. The result is read-only (no hunk staging).
    /// </summary>
    public static class UnitDiff
    {
        public static async Task<(Models.TextDiff Diff, Models.DiffOption Option)?> TryCreateAsync(string repo, Models.DiffOption option, int numLines, bool ignoreWhitespace)
        {
            try
            {
                return await TryCreateCoreAsync(repo, option, numLines, ignoreWhitespace).ConfigureAwait(false);
            }
            catch (Exception)
            {
                return null; // corrupt/unsupported model data: the caller falls back to the normal binary view
            }
        }

        private static async Task<(Models.TextDiff Diff, Models.DiffOption Option)?> TryCreateCoreAsync(string repo, Models.DiffOption option, int numLines, bool ignoreWhitespace)
        {
            var project = MendixProject.TryGet(repo);
            if (project == null || !MendixProject.IsModelPath(option.Path))
                return null;

            if (!TryResolveSides(option, out var oldRev, out var newRev, out var oldIsEmpty))
                return null;

            string oldText, newText;
            using (var reader = new BlobReader(repo))
            {
                ModelSource Src(string rev) => rev == null ? ModelSource.WorkingTree(repo) : ModelSource.Revision(reader, rev);

                var oldPath = string.IsNullOrEmpty(option.OrgPath) || option.OrgPath == "/dev/null" ? option.Path : option.OrgPath;
                if (MendixProject.IsUnitPath(option.Path))
                {
                    var mprOld = oldIsEmpty ? null : ModelSnapshot.Load(Src(oldRev), project.MprRelPath);
                    var mprNew = ModelSnapshot.Load(Src(newRev), project.MprRelPath);
                    oldText = oldIsEmpty ? string.Empty : RenderUnit(Src(oldRev).ReadFile(oldPath), mprOld, oldPath);
                    newText = RenderUnit(Src(newRev).ReadFile(option.Path), mprNew, option.Path);
                }
                else
                {
                    var oldSnap = oldIsEmpty ? null : ModelSnapshot.Load(Src(oldRev), project.MprRelPath);
                    var newSnap = ModelSnapshot.Load(Src(newRev), project.MprRelPath);
                    (oldText, newText) = RenderMprPair(oldSnap, newSnap);
                }
            }

            if (oldText == null || newText == null)
                return null;

            var dir = Path.Combine(Path.GetTempPath(), "tributarygit-mx-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var name = Path.GetFileNameWithoutExtension(option.Path);
                var oldFile = Path.Combine(dir, $"a-{name}.txt");
                var newFile = Path.Combine(dir, $"b-{name}.txt");
                await File.WriteAllTextAsync(oldFile, oldText, new UTF8Encoding(false)).ConfigureAwait(false);
                await File.WriteAllTextAsync(newFile, newText, new UTF8Encoding(false)).ConfigureAwait(false);

                var fileOption = Models.DiffOption.ForReadOnlyFiles(option.Path, oldFile, newFile);
                var result = await new Commands.Diff(repo, fileOption, numLines, ignoreWhitespace, false) { RaiseError = false }
                    .ReadAsync()
                    .ConfigureAwait(false);

                var text = result.TextDiff;
                if (text == null || text.Lines.Count == 0)
                    return null;

                return (text, fileOption);
            }
            finally
            {
                try
                { Directory.Delete(dir, true); }
                catch { /* ignore */ }
            }
        }

        /// <summary>
        ///     Studio Pro-style element/property diff for a model unit. Also carries the raw text diff for the "Raw" toggle.
        /// </summary>
        public static async Task<ModelUnitDiff> TryCreateStructuredAsync(string repo, Models.DiffOption option, int numLines, bool ignoreWhitespace)
        {
            try
            {
                return await TryCreateStructuredCoreAsync(repo, option, numLines, ignoreWhitespace).ConfigureAwait(false);
            }
            catch (Exception)
            {
                return null; // corrupt/unsupported model data: the caller falls back to the text/binary view
            }
        }

        private static async Task<ModelUnitDiff> TryCreateStructuredCoreAsync(string repo, Models.DiffOption option, int numLines, bool ignoreWhitespace)
        {
            var project = MendixProject.TryGet(repo);
            if (project == null || !MendixProject.IsUnitPath(option.Path))
                return null;

            if (!TryResolveSides(option, out var oldRev, out var newRev, out var oldIsEmpty))
                return null;

            BsonDocument oldDoc, newDoc;
            string module;
            using (var reader = new BlobReader(repo))
            {
                ModelSource Src(string rev) => rev == null ? ModelSource.WorkingTree(repo) : ModelSource.Revision(reader, rev);

                var oldPath = string.IsNullOrEmpty(option.OrgPath) || option.OrgPath == "/dev/null" ? option.Path : option.OrgPath;
                var oldBytes = oldIsEmpty ? null : Src(oldRev).ReadFile(oldPath);
                var newBytes = Src(newRev).ReadFile(option.Path);
                oldDoc = ModelSnapshot.SafeParse(oldBytes);
                newDoc = ModelSnapshot.SafeParse(newBytes);

                // A side that exists but cannot be read must not look like "added"/"deleted": fall back to the binary view.
                if ((oldBytes is { Length: > 0 } && oldDoc == null) || (newBytes is { Length: > 0 } && newDoc == null))
                    return null;
                var snap = ModelSnapshot.Load(Src(newDoc != null ? newRev : oldRev), project.MprRelPath);
                module = snap?.FindModuleName(MendixProject.UnitIdFromPath(option.Path)) ?? string.Empty;
            }

            if (oldDoc == null && newDoc == null)
                return null;

            var raw = await TryCreateAsync(repo, option, numLines, ignoreWhitespace).ConfigureAwait(false);

            var doc = newDoc ?? oldDoc;
            var title = $"{MendixProject.FriendlyType(doc.GetString("$Type"))} '{doc.GetString("Name")}'" + (string.IsNullOrEmpty(module) ? string.Empty : $" in {module}");
            string Side(string rev) => rev == null ? "Working copy" : rev.Length == 0 ? "Staged" : rev.Length >= 40 ? rev[..10] : rev;

            var diff = StructuredDiff.Compute(oldDoc, newDoc, raw?.Diff, raw?.Option, title, oldIsEmpty ? "Original" : Side(oldRev), Side(newRev));
            if (newDoc != null)
            {
                var type = newDoc.GetString("$Type");
                var name = newDoc.GetString("Name");
                diff.RepoPath = repo;
                diff.Document = StudioProTarget.ForUnit(type, name, module);
                // how Studio Pro's Find results name the document
                diff.DocumentAsFound = type == "DomainModels$DomainModel" ? "(Domain model)" : name;
            }
            return diff;
        }

        /// <summary>Maps a <see cref="Models.DiffOption"/> to (old, new) sides. null rev = working tree, "" = index.</summary>
        private static bool TryResolveSides(Models.DiffOption option, out string oldRev, out string newRev, out bool oldIsEmpty)
        {
            oldRev = newRev = null;
            oldIsEmpty = false;

            if (option.Revisions.Count == 2)
            {
                var a = option.Revisions[0];
                var b = option.Revisions[1];
                if (a.Contains(':') || b.Contains(':'))
                    return false; // file-history forms like `sha^:path` – fall back to the binary view

                oldRev = a == "-R" ? null : a;
                newRev = string.IsNullOrEmpty(b) ? null : b;
                if (oldRev != null && Models.EmptyTreeHash.Guess(oldRev).Equals(oldRev, StringComparison.Ordinal))
                    oldIsEmpty = true;
                return true;
            }

            if (option.Revisions.Count != 0)
                return false;

            if (option.IsUnstaged)
            {
                oldRev = string.Empty; // index
                newRev = null;         // working tree
                oldIsEmpty = option.OrgPath == "/dev/null";
            }
            else
            {
                oldRev = "HEAD";
                newRev = string.Empty; // index
            }
            return true;
        }

        private static string RenderUnit(byte[] data, ModelSnapshot snap, string path)
        {
            if (data == null)
                return string.Empty;

            var doc = BsonDocument.Parse(data);
            if (doc == null)
                return null;

            var sb = new StringBuilder();
            var type = doc.GetString("$Type");
            var name = doc.GetString("Name");
            var module = snap?.FindModuleName(MendixProject.UnitIdFromPath(path)) ?? string.Empty;
            sb.Append("# ").Append(MendixProject.FriendlyType(type));
            if (!string.IsNullOrEmpty(name))
                sb.Append(" \"").Append(name).Append('"');
            if (!string.IsNullOrEmpty(module))
                sb.Append(" in module ").Append(module);
            sb.Append("  (").Append(type).Append(")\n\n");
            sb.Append(doc.ToReadableText());
            return sb.ToString();
        }

        /// <summary>
        ///     For the .mpr index: list only the units that differ, one line per unit, so the text diff reads like a
        ///     change list ("Microflow ACT_X in MyModule").
        /// </summary>
        private static (string, string) RenderMprPair(ModelSnapshot oldSnap, ModelSnapshot newSnap)
        {
            var changes = ModelDiff.Compute(oldSnap, newSnap);
            var oldSb = new StringBuilder();
            var newSb = new StringBuilder();

            void Header(StringBuilder sb, ModelSnapshot s)
            {
                if (s == null)
                {
                    sb.Append("(no model)\n");
                    return;
                }
                sb.Append("Studio Pro version: ").Append(s.Mpr.BuildVersion).Append('\n');
                sb.Append("MPR format: ").Append(s.IsV2 ? "Version2" : "Version1").Append('\n');
                sb.Append("Units: ").Append(s.Mpr.Units.Count).Append("\n\n");
            }

            Header(oldSb, oldSnap);
            Header(newSb, newSnap);

            foreach (var c in changes)
            {
                var line = $"{MendixProject.FriendlyType(c.UnitType),-22} {(string.IsNullOrEmpty(c.UnitName) ? "-" : c.UnitName),-40} [{c.Module}]";
                switch (c.Status)
                {
                    case "Added":
                        newSb.Append(line).Append('\n');
                        break;
                    case "Deleted":
                        oldSb.Append(line).Append('\n');
                        break;
                    default:
                        var id = Guid.Parse(c.UnitID);
                        oldSb.Append(line).Append("  hash ").Append(Short(oldSnap?.Mpr.Units.GetValueOrDefault(id)?.ContentsHash)).Append('\n');
                        newSb.Append(line).Append("  hash ").Append(Short(newSnap?.Mpr.Units.GetValueOrDefault(id)?.ContentsHash)).Append('\n');
                        break;
                }
            }

            return (oldSb.ToString(), newSb.ToString());
        }

        private static string Short(string hash) => string.IsNullOrEmpty(hash) ? "-" : hash.Length > 12 ? hash[..12] : hash;
    }
}
