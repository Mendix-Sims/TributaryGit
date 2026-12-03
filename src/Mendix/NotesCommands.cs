using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace TributaryGit.Mendix
{
    /// <summary>git commands for Studio Pro's metadata notes (refs/notes/mx_metadata).</summary>
    public class NotesCommand : Commands.Command
    {
        private NotesCommand(string repo, string args)
        {
            WorkingDirectory = repo;
            Context = repo;
            Args = args;
        }

        /// <summary>Commit ids passed to git must be plain hex object names (no options, no revision syntax).</summary>
        public static bool IsObjectId(string sha) => !string.IsNullOrEmpty(sha) && sha.Length is >= 7 and <= 64 && sha.All(Uri.IsHexDigit);

        /// <summary>
        ///     Remote names come from .git/config. Reject anything that git could read as an option
        ///     (e.g. "--upload-pack=...") or that contains whitespace/control characters.
        /// </summary>
        public static bool IsSafeRemoteName(string remote) =>
            !string.IsNullOrEmpty(remote) && remote[0] != '-' && remote.All(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '-' or '/');

        public static async Task<string> ReadAsync(string repo, string sha)
        {
            if (!IsObjectId(sha))
                return null;

            var cmd = new NotesCommand(repo, $"notes --ref={MendixProject.NotesRef} show {sha}") { RaiseError = false };
            var rs = await cmd.ReadToEndAsync().ConfigureAwait(false);
            return rs.IsSuccess ? rs.StdOut : null;
        }

        public static Task<bool> WriteAsync(string repo, string sha, string noteFile, Models.ICommandLog log)
        {
            if (!IsObjectId(sha))
                return Task.FromResult(false);

            var cmd = new NotesCommand(repo, $"notes --ref={MendixProject.NotesRef} add -f -F {noteFile.Quoted()} {sha}") { Log = log };
            return cmd.ExecAsync();
        }

        /// <summary>
        ///     Like Studio Pro: fetch the remote notes, merge them into ours (keeping ours on conflict) and push.
        /// </summary>
        public static async Task<bool> SyncToRemoteAsync(string repo, string remote, Models.ICommandLog log)
        {
            return await FetchAndMergeAsync(repo, remote, log).ConfigureAwait(false)
                && await PushNotesAsync(repo, remote, log).ConfigureAwait(false);
        }

        /// <summary>Fetches the remote notes and merges them into the local ones (local wins on conflict).</summary>
        public static async Task<bool> FetchAndMergeAsync(string repo, string remote, Models.ICommandLog log)
        {
            const string tmpRef = "refs/notes/mx_metadata_remote";
            if (!IsSafeRemoteName(remote))
            {
                log?.AppendLine($"Refusing to sync notes with remote '{remote}': unexpected characters in the remote name.");
                return false;
            }

            // Fetch remote notes into a temporary ref (may not exist yet on a fresh remote — that is fine).
            var fetch = new NotesCommand(repo, $"fetch {remote} +{MendixProject.NotesRef}:{tmpRef}") { Log = log, RaiseError = false };
            if (!await fetch.ExecAsync().ConfigureAwait(false))
                return true;

            // `ours` keeps the local note when both sides annotate the same commit.
            var merge = new NotesCommand(repo, $"notes --ref={MendixProject.NotesRef} merge -s ours {tmpRef}") { Log = log };
            return await merge.ExecAsync().ConfigureAwait(false);
        }

        public static Task<bool> PushNotesAsync(string repo, string remote, Models.ICommandLog log)
        {
            if (!IsSafeRemoteName(remote))
                return Task.FromResult(false);

            var push = new NotesCommand(repo, $"push {remote} {MendixProject.NotesRef}:{MendixProject.NotesRef}") { Log = log };
            return push.ExecAsync();
        }

        /// <summary>
        ///     Commits reachable from <paramref name="headSha"/> that are on no branch of <paramref name="remote"/> yet
        ///     (the commits a push will publish), newest first.
        /// </summary>
        public static async Task<List<string>> ListUnpushedAsync(string repo, string headSha, string remote, int max = 500)
        {
            var list = new List<string>();
            if (!IsObjectId(headSha) || !IsSafeRemoteName(remote))
                return list;

            var cmd = new NotesCommand(repo, $"rev-list --max-count={max} {headSha} --not --remotes={remote}") { RaiseError = false };
            var rs = await cmd.ReadToEndAsync().ConfigureAwait(false);
            if (!rs.IsSuccess)
                return list;

            foreach (var line in rs.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (IsObjectId(line))
                    list.Add(line);
            }
            return list;
        }

        /// <summary>The subset of <paramref name="shas"/> that has no metadata note.</summary>
        public static async Task<List<string>> WithoutNoteAsync(string repo, List<string> shas)
        {
            var missing = new List<string>();
            if (shas.Count == 0)
                return missing;

            // `git notes list` prints "<note blob> <annotated commit>" for every note.
            var cmd = new NotesCommand(repo, $"notes --ref={MendixProject.NotesRef} list") { RaiseError = false };
            var rs = await cmd.ReadToEndAsync().ConfigureAwait(false);
            var annotated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (rs.IsSuccess)
            {
                foreach (var line in rs.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var parts = line.Trim().Split(' ');
                    if (parts.Length == 2)
                        annotated.Add(parts[1]);
                }
            }

            foreach (var sha in shas)
            {
                if (!annotated.Contains(sha))
                    missing.Add(sha);
            }
            return missing;
        }

        public static async Task<string> RevParseAsync(string repo, string rev)
        {
            var cmd = new NotesCommand(repo, $"rev-parse --verify {rev}") { RaiseError = false };
            var rs = await cmd.ReadToEndAsync().ConfigureAwait(false);
            return rs.IsSuccess ? rs.StdOut.Trim() : null;
        }
    }
}
