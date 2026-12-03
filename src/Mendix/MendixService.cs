using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace TributaryGit.Mendix
{
    public sealed class CommitModelInfo
    {
        public List<ModelChange> Changes { get; init; } = new();
        public string Source { get; init; } = string.Empty;
        public bool FromStudioPro { get; init; }
        public string ModelerVersion { get; init; } = string.Empty;
    }

    /// <summary>High-level Mendix operations used by the view models. All methods are safe to call from a background thread.</summary>
    public static class MendixService
    {
        // ---------------------------------------------------------------- file categories

        public static string Classify(string path)
        {
            var p = path.Replace('\\', '/');
            if (MendixProject.IsMprPath(p))
                return "Model index";
            if (p.StartsWith("mprcontents/", StringComparison.OrdinalIgnoreCase))
                return "Model";
            if (p.StartsWith("javasource/", StringComparison.OrdinalIgnoreCase))
                return "Java";
            if (p.StartsWith("javascriptsource/", StringComparison.OrdinalIgnoreCase))
                return "JavaScript action";
            if (p.StartsWith("themesource/", StringComparison.OrdinalIgnoreCase) || p.StartsWith("theme/", StringComparison.OrdinalIgnoreCase))
                return "Theme";
            if (p.StartsWith("widgets/", StringComparison.OrdinalIgnoreCase))
                return "Widget";
            if (p.StartsWith("customwidgets/", StringComparison.OrdinalIgnoreCase))
                return "Widget source";
            if (p.StartsWith("userlib/", StringComparison.OrdinalIgnoreCase) || p.StartsWith("vendorlib/", StringComparison.OrdinalIgnoreCase))
                return "Library";
            if (p.StartsWith("resources/", StringComparison.OrdinalIgnoreCase))
                return "Resource";
            if (p.StartsWith("nativemobile/", StringComparison.OrdinalIgnoreCase))
                return "Native mobile";
            if (p.StartsWith("deployment/", StringComparison.OrdinalIgnoreCase) || p.StartsWith("releases/", StringComparison.OrdinalIgnoreCase))
                return "Build output";
            return null;
        }

        /// <summary>
        ///     Sets <see cref="Models.Change.MendixLabel"/> on each change. For model units the label names the document
        ///     ("Page · Popup1 · MyFirstModule") instead of the GUID file name.
        /// </summary>
        /// <param name="newRev">null = working tree, "" = index, otherwise a revision</param>
        /// <param name="oldRev">revision used for deleted units</param>
        public static void Annotate(string repo, List<Models.Change> changes, string newRev, string oldRev)
        {
            var project = MendixProject.TryGet(repo);
            if (project == null || changes == null || changes.Count == 0)
                return;

            var needsModel = false;
            foreach (var c in changes)
            {
                if (MendixProject.IsUnitPath(c.Path))
                {
                    needsModel = true;
                    break;
                }
            }

            BlobReader reader = null;
            ModelSnapshot newSnap = null, oldSnap = null;
            try
            {
                if (needsModel)
                {
                    reader = new BlobReader(repo);
                    newSnap = ModelSnapshot.Load(newRev == null ? ModelSource.WorkingTree(repo) : ModelSource.Revision(reader, newRev), project.MprRelPath);
                    if (!string.IsNullOrEmpty(oldRev))
                        oldSnap = ModelSnapshot.Load(ModelSource.Revision(reader, oldRev), project.MprRelPath);
                }

                foreach (var c in changes)
                {
                    var category = Classify(c.Path);
                    if (category == null)
                        continue;

                    if (MendixProject.IsUnitPath(c.Path))
                    {
                        var id = MendixProject.UnitIdFromPath(c.Path);
                        UnitInfo info = null;
                        if (newSnap != null && newSnap.Mpr.Units.ContainsKey(id))
                            info = newSnap.Describe(id);
                        else if (oldSnap != null && oldSnap.Mpr.Units.ContainsKey(id))
                            info = oldSnap.Describe(id);

                        if (info != null && !string.IsNullOrEmpty(info.Type))
                        {
                            var name = string.IsNullOrEmpty(info.Name) ? string.Empty : $" · {info.Name}";
                            var module = string.IsNullOrEmpty(info.Module) ? string.Empty : $" · {info.Module}";
                            c.MendixLabel = $"{info.FriendlyType}{name}{module}";

                            var friendly = char.ToUpperInvariant(info.FriendlyType[0]) + info.FriendlyType[1..];
                            c.MendixModule = string.IsNullOrEmpty(info.Module) ? "App" : info.Module;
                            c.MendixDocument = (string.IsNullOrEmpty(info.Name) ? friendly : $"{friendly} '{info.Name}'").Replace('/', '∕');
                            if (newSnap != null && newSnap.Mpr.Units.ContainsKey(id))
                                c.StudioProTarget = StudioProTarget.ForUnit(info.Type, info.Name, info.Module);
                            continue;
                        }
                    }

                    c.MendixLabel = category;
                    if (!MendixProject.IsUnitPath(c.Path) && File.Exists(Path.Combine(repo, c.Path)))
                        c.StudioProTarget = StudioProTarget.ForFile(c.Path.Replace('\\', '/'));
                }
            }
            catch (Exception ex)
            {
                Models.Notification.Send(repo, $"Mendix: could not label changes: {ex.Message}", true);
            }
            finally
            {
                reader?.Dispose();
            }
        }

        // ---------------------------------------------------------------- commit model changes

        public static async Task<CommitModelInfo> GetCommitModelInfoAsync(string repo, string sha, string parent)
        {
            try
            {
                return await GetCommitModelInfoCoreAsync(repo, sha, parent).ConfigureAwait(false);
            }
            catch (Exception)
            {
                return null; // unreadable model data: simply no model panel for this commit
            }
        }

        private static async Task<CommitModelInfo> GetCommitModelInfoCoreAsync(string repo, string sha, string parent)
        {
            var project = MendixProject.TryGet(repo);
            if (project == null)
                return null;

            var json = await NotesCommand.ReadAsync(repo, sha).ConfigureAwait(false);
            var note = MetadataNote.TryParse(json);
            if (note != null)
            {
                return new CommitModelInfo
                {
                    Changes = note.ModelChanges ?? new(),
                    FromStudioPro = true,
                    ModelerVersion = note.ModelerVersion,
                    Source = $"Studio Pro metadata · {note.ModelerVersion}",
                };
            }

            // No note: this commit was made outside Studio Pro. Compute the list from the model itself.
            return await Task.Run(() =>
            {
                using var reader = new BlobReader(repo);
                var newSnap = ModelSnapshot.Load(ModelSource.Revision(reader, sha), project.MprRelPath);
                var oldSnap = string.IsNullOrEmpty(parent) ? null : ModelSnapshot.Load(ModelSource.Revision(reader, parent), project.MprRelPath);
                if (newSnap == null && oldSnap == null)
                    return null;

                return new CommitModelInfo
                {
                    Changes = ModelDiff.Compute(oldSnap, newSnap),
                    FromStudioPro = false,
                    ModelerVersion = newSnap?.Mpr.BuildVersion ?? string.Empty,
                    Source = "No Studio Pro metadata on this commit · computed from the model",
                };
            }).ConfigureAwait(false);
        }

        // ---------------------------------------------------------------- writing metadata like Studio Pro

        /// <summary>Builds the note for what is currently staged (index) compared with <paramref name="baseRev"/>.</summary>
        public static MetadataNote BuildNoteForIndex(string repo, string baseRev, string branchName = null)
        {
            try
            {
                var note = BuildNoteForIndexCore(repo, baseRev);
                if (note != null)
                    note.BranchName = branchName ?? string.Empty;
                return note;
            }
            catch (Exception ex)
            {
                Models.Notification.Send(repo, $"Mendix: could not build Studio Pro metadata ({ex.Message}). The commit is made without it.", true);
                return null;
            }
        }

        private static MetadataNote BuildNoteForIndexCore(string repo, string baseRev)
        {
            var project = MendixProject.TryGet(repo);
            if (project == null)
                return null;

            using var reader = new BlobReader(repo);
            var newSnap = ModelSnapshot.Load(ModelSource.Index(reader), project.MprRelPath);
            var oldSnap = string.IsNullOrEmpty(baseRev) ? null : ModelSnapshot.Load(ModelSource.Revision(reader, baseRev), project.MprRelPath);
            if (newSnap == null)
                return null;

            return new MetadataNote
            {
                BranchName = string.Empty,
                ModelerVersion = string.IsNullOrEmpty(newSnap.Mpr.BuildVersion) ? newSnap.Mpr.ProductVersion : newSnap.Mpr.BuildVersion,
                ModelChanges = ModelDiff.Compute(oldSnap, newSnap),
                SolutionVersion = string.Empty,
                // Studio Pro 9 (MPR v1) writes `isWebModelerCommit` and no format version; 10+ the opposite.
                IsWebModelerCommit = newSnap.IsV2 ? null : false,
                MPRFormatVersion = newSnap.IsV2 ? "Version2" : null,
                HasModelerVersion = true,
            };
        }

        /// <summary>
        ///     Builds the note Studio Pro would have written for an existing commit (changes against its first parent,
        ///     Studio Pro version and MPR format of the commit's own model). Null if the commit has no model.
        /// </summary>
        public static MetadataNote BuildNoteForCommit(string repo, string sha, string branchName = null)
        {
            try
            {
                var project = MendixProject.TryGet(repo);
                if (project == null || !NotesCommand.IsObjectId(sha))
                    return null;

                using var reader = new BlobReader(repo);
                var newSnap = ModelSnapshot.Load(ModelSource.Revision(reader, sha), project.MprRelPath);
                if (newSnap == null)
                    return null;

                var parent = ModelSnapshot.Load(ModelSource.Revision(reader, sha + "^"), project.MprRelPath);
                return new MetadataNote
                {
                    BranchName = branchName ?? string.Empty,
                    ModelerVersion = string.IsNullOrEmpty(newSnap.Mpr.BuildVersion) ? newSnap.Mpr.ProductVersion : newSnap.Mpr.BuildVersion,
                    ModelChanges = ModelDiff.Compute(parent, newSnap),
                    IsWebModelerCommit = newSnap.IsV2 ? null : false,
                    MPRFormatVersion = newSnap.IsV2 ? "Version2" : null,
                    SolutionVersion = string.Empty,
                    HasModelerVersion = true,
                };
            }
            catch (Exception ex)
            {
                Models.Notification.Send(repo, $"Mendix: could not build Studio Pro metadata ({ex.Message}).", true);
                return null;
            }
        }

        /// <summary>
        ///     Mendix Portal reads the Studio Pro version of a revision from its note: a pushed commit without one shows no
        ///     version and cannot be built. Adds the missing notes to the commits a push is about to publish, whatever
        ///     created them (TributaryGit commit, merge, cherry-pick, rebase, command line). Returns how many were added.
        /// </summary>
        public static async Task<int> AddMissingNotesForPushAsync(string repo, string headSha, string remote, string branchName, Models.ICommandLog log)
        {
            if (MendixProject.TryGet(repo) == null)
                return 0;

            var unpushed = await NotesCommand.ListUnpushedAsync(repo, headSha, remote).ConfigureAwait(false);
            var missing = await NotesCommand.WithoutNoteAsync(repo, unpushed).ConfigureAwait(false);
            var added = 0;
            foreach (var sha in missing)
            {
                var note = await Task.Run(() => BuildNoteForCommit(repo, sha, branchName)).ConfigureAwait(false);
                if (note != null && await WriteNoteAsync(repo, sha, note, log).ConfigureAwait(false))
                    added++;
            }
            return added;
        }

        public static async Task<bool> WriteNoteAsync(string repo, string sha, MetadataNote note, Models.ICommandLog log)
        {
            var tmp = Path.Combine(Path.GetTempPath(), $"tributarygit-mxnote-{Guid.NewGuid():N}.json");
            await File.WriteAllTextAsync(tmp, note.ToJson(), new System.Text.UTF8Encoding(false)).ConfigureAwait(false);
            try
            {
                return await NotesCommand.WriteAsync(repo, sha, tmp, log).ConfigureAwait(false);
            }
            finally
            {
                try
                { File.Delete(tmp); }
                catch { /* ignore */ }
            }
        }
    }
}
