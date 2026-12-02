using System;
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
            const string tmpRef = "refs/notes/mx_metadata_remote";
            if (!IsSafeRemoteName(remote))
            {
                log?.AppendLine($"Refusing to sync notes with remote '{remote}': unexpected characters in the remote name.");
                return false;
            }

            // 1. Fetch remote notes into a temporary ref (may not exist yet on a fresh remote — that is fine).
            var fetch = new NotesCommand(repo, $"fetch {remote} +{MendixProject.NotesRef}:{tmpRef}") { Log = log, RaiseError = false };
            var fetched = await fetch.ExecAsync().ConfigureAwait(false);

            // 2. Merge them into the local notes; `ours` keeps the local note when both sides annotate the same commit.
            if (fetched)
            {
                var merge = new NotesCommand(repo, $"notes --ref={MendixProject.NotesRef} merge -s ours {tmpRef}") { Log = log };
                if (!await merge.ExecAsync().ConfigureAwait(false))
                    return false;
            }

            // 3. Push.
            var push = new NotesCommand(repo, $"push {remote} {MendixProject.NotesRef}:{MendixProject.NotesRef}") { Log = log };
            return await push.ExecAsync().ConfigureAwait(false);
        }

        public static async Task<string> RevParseAsync(string repo, string rev)
        {
            var cmd = new NotesCommand(repo, $"rev-parse --verify {rev}") { RaiseError = false };
            var rs = await cmd.ReadToEndAsync().ConfigureAwait(false);
            return rs.IsSuccess ? rs.StdOut.Trim() : null;
        }
    }
}
