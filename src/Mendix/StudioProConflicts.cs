using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Microsoft.Data.Sqlite;

namespace TributaryGit.Mendix
{
    /// <summary>
    ///     A merge started in Studio Pro leaves its model conflicts out of git's index: git sees the documents as merged
    ///     (staged), and Studio Pro records "Conflicted" per document in the model index (Unit.ContentsConflicts). This reads
    ///     that list so TributaryGit shows the same conflicted documents as Studio Pro's Changes pane.
    /// </summary>
    public static class StudioProConflicts
    {
        /// <summary>Ids of the documents Studio Pro marks as conflicted in the working .mpr (empty when none).</summary>
        public static HashSet<Guid> Read(string mprFullPath)
        {
            var result = new HashSet<Guid>();
            var bytes = MprReader.ReadShared(mprFullPath);
            if (bytes == null || bytes.Length == 0)
                return result;

            // Never open the user's .mpr in place: Studio Pro may have it open.
            var tmp = Path.Combine(Path.GetTempPath(), $"tributarygit-mprconflicts-{Guid.NewGuid():N}.sqlite");
            File.WriteAllBytes(tmp, bytes);
            try
            {
                using var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = tmp, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
                conn.Open();
                using (var check = conn.CreateCommand())
                {
                    check.CommandText = "SELECT count(*) FROM pragma_table_info('Unit') WHERE name = 'ContentsConflicts'";
                    if (Convert.ToInt64(check.ExecuteScalar()) == 0)
                        return result;
                }

                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT UnitID FROM Unit WHERE ContentsConflicts IS NOT NULL AND length(ContentsConflicts) > 0 AND ContentsConflicts <> '{}'";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    if (r.GetValue(0) is byte[] { Length: 16 } id)
                        result.Add(new Guid(id));
                }
            }
            catch (SqliteException)
            {
                // unreadable index: show git's view only
            }
            finally
            {
                try
                { File.Delete(tmp); }
                catch { /* best effort */ }
            }
            return result;
        }

        /// <summary>
        ///     During a merge / cherry-pick / revert / rebase step in a Mendix app: marks the documents Studio Pro lists as
        ///     conflicted as conflicts in <paramref name="changes"/> (adding them when git shows no change).
        /// </summary>
        public static void Apply(string repo, string gitDir, List<Models.Change> changes)
        {
            var project = MendixProject.TryGet(repo);
            if (project == null || string.IsNullOrEmpty(gitDir))
                return;

            var inProgress = new[] { "MERGE_HEAD", "CHERRY_PICK_HEAD", "REVERT_HEAD", "REBASE_HEAD" }.Any(f => File.Exists(Path.Combine(gitDir, f)));
            if (!inProgress)
                return;

            var ids = Read(Path.Combine(repo, project.MprRelPath));
            if (ids.Count == 0)
                return;

            var byPath = changes.ToDictionary(c => c.Path.Replace('\\', '/'), StringComparer.OrdinalIgnoreCase);
            foreach (var id in ids)
            {
                var path = MendixProject.UnitRelPath(id).Replace('\\', '/');
                if (!byPath.TryGetValue(path, out var change))
                {
                    change = new Models.Change { Path = path };
                    changes.Add(change);
                    byPath[path] = change;
                }

                if (change.IsConflicted)
                    continue;

                // Shown once, as a conflict (Studio Pro: "Conflicted"), not also as a staged change.
                change.Index = Models.ChangeState.None;
                change.WorkTree = Models.ChangeState.Conflicted;
                change.ConflictReason = Models.ConflictReason.BothModified;
            }
        }
    }
}
