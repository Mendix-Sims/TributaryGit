using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace TributaryGit.Mendix
{
    /// <summary>
    ///     Checks a branch out into its own folder the way Studio Pro does ("&lt;App&gt;-&lt;branch&gt;" next to the
    ///     other checkouts, each with a real .git directory). Studio Pro does not support git worktrees: it opens a
    ///     worktree as "not a version controlled app" because its .git is a file.
    /// </summary>
    public static class BranchFolder
    {
        /// <summary>
        ///     Suggested folder for <paramref name="branch"/>: the app name taken from the current folder
        ///     ("App-main", "App-FABS-1975_2" -> "App"), then "-branch", then "_2", "_3", ... if it already exists.
        /// </summary>
        public static string SuggestPath(string repoPath, string currentBranch, string branch)
        {
            var full = Path.GetFullPath(repoPath).TrimEnd('\\', '/');
            var parent = Path.GetDirectoryName(full) ?? full;
            var appName = AppNameFromFolder(Path.GetFileName(full), currentBranch);
            var baseName = $"{appName}-{SafeName(branch)}";

            var candidate = Path.Combine(parent, baseName);
            for (var i = 2; Directory.Exists(candidate) || File.Exists(candidate); i++)
                candidate = Path.Combine(parent, $"{baseName}_{i}");
            return candidate;
        }

        public static string AppNameFromFolder(string folderName, string currentBranch)
        {
            if (!string.IsNullOrEmpty(currentBranch))
            {
                var m = Regex.Match(folderName, $"^(.+)-{Regex.Escape(SafeName(currentBranch))}(_\\d+)?$", RegexOptions.IgnoreCase);
                if (m.Success)
                    return m.Groups[1].Value;
            }

            return folderName;
        }

        public static string SafeName(string branch)
        {
            var chars = branch.ToCharArray();
            var invalid = Path.GetInvalidFileNameChars();
            for (var i = 0; i < chars.Length; i++)
            {
                if (chars[i] is '/' or '\\' || Array.IndexOf(invalid, chars[i]) >= 0)
                    chars[i] = '-';
            }
            return new string(chars);
        }

        /// <summary>
        ///     Creates <paramref name="target"/> as a new repository that has the same remote as <paramref name="source"/>,
        ///     copies the objects (hardlinked), remote branches, tags and notes (incl. Studio Pro's mx_metadata) from the local
        ///     repository (no network needed), then checks out the branch.
        /// </summary>
        /// <param name="localBranch">Local branch to check out, or null when checking out a remote branch.</param>
        /// <param name="remoteBranch">"remote/name" to start the new local branch from (when localBranch is null).</param>
        public static async Task<bool> CreateAsync(
            string source, string target, string remote,
            string localBranch, string localUpstream,
            string remoteBranch, string newBranchName, bool track,
            Models.ICommandLog log)
        {
            if (!NotesCommand.IsSafeRemoteName(remote))
            {
                log?.AppendLine($"Unexpected remote name '{remote}'.");
                return false;
            }

            var sourceUrl = await new Git(source, $"remote get-url {remote}", null) { RaiseError = false }.OutputAsync().ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(sourceUrl))
            {
                log?.AppendLine($"Remote '{remote}' has no URL.");
                return false;
            }

            var sourceGit = Path.GetFullPath(source).Replace('\\', '/');
            var parent = Path.GetDirectoryName(Path.GetFullPath(target));
            Directory.CreateDirectory(parent!);

            // A local clone hardlinks the object files: seconds instead of re-packing gigabytes like a fetch would.
            // Its refs go to a temporary remote that is removed again, so only the real remote's branches remain.
            if (!await Run(parent, $"-c core.longpaths=true clone --local --no-checkout --progress --origin {CloneRemote} {sourceGit.Quoted()} {target.Quoted()}", log))
                return false;

            // Unborn HEAD on a name no one uses, and drop the branch(es) the clone created.
            await Run(target, $"symbolic-ref HEAD {UnbornRef}", log);
            var heads = await new Git(target, "for-each-ref --format=%(refname) refs/heads", null) { RaiseError = false }.OutputAsync().ConfigureAwait(false) ?? string.Empty;
            foreach (var head in heads.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
                await Run(target, $"update-ref -d {head.Trim().Quoted()}", log);

            bool ok = await Run(target, "config core.longpaths true", log)
                && await Run(target, $"remote remove {CloneRemote}", log)
                && await Run(target, $"remote add {remote} {sourceUrl.Trim().Quoted()}", log);
            if (!ok)
                return false;

            // Studio Pro reads the Team Server app id from git config; without it the app shows as "private server"
            // (no Portal link, no Team Server features).
            var projectId = await ProjectIdAsync(source).ConfigureAwait(false);
            var config = TeamServer.StudioProConfig(Guid.TryParse(projectId, out var appId) ? appId : Guid.Empty);
            foreach (var (key, value) in config)
            {
                if (key != "core.longpaths")
                    await Run(target, $"config {key} {value}", log);
            }

            var refspecs = $"+refs/remotes/{remote}/*:refs/remotes/{remote}/* +refs/tags/*:refs/tags/* +refs/notes/*:refs/notes/*";
            if (!string.IsNullOrEmpty(localBranch))
                refspecs += $" {$"+refs/heads/{localBranch}:{TempRef}".Quoted()}";

            if (!await Run(target, $"fetch --progress {sourceGit.Quoted()} {refspecs}", log))
                return false;

            // The local fetch also wrote refs/remotes/<remote>/HEAD as a plain ref; leave it to git to recreate.
            await new Git(target, $"update-ref -d refs/remotes/{remote}/HEAD", null) { RaiseError = false }.ExecAsync().ConfigureAwait(false);

            if (!string.IsNullOrEmpty(localBranch))
            {
                // Via a temporary ref + "checkout -b": works even when the new repo's unborn HEAD has the same name.
                var created = await Run(target, $"checkout -b {localBranch.Quoted()} {TempRef}", log);
                await new Git(target, $"update-ref -d {TempRef}", null) { RaiseError = false }.ExecAsync().ConfigureAwait(false);
                if (!created)
                    return false;

                if (!string.IsNullOrEmpty(localUpstream))
                {
                    var upstream = localUpstream.StartsWith("refs/remotes/", StringComparison.Ordinal) ? localUpstream.Substring(13) : localUpstream;
                    await Run(target, $"branch --set-upstream-to={upstream.Quoted()} {localBranch.Quoted()}", log);
                }
            }
            else
            {
                var trackArg = track ? "--track" : "--no-track";
                if (!await Run(target, $"checkout {trackArg} -b {newBranchName.Quoted()} {remoteBranch.Quoted()}", log))
                    return false;
            }

            return true;
        }

        private const string TempRef = "refs/tributarygit/branch-folder";
        private const string CloneRemote = "tributarygit-source";
        private const string UnbornRef = "refs/heads/tributarygit-unborn";

        public const string ProjectIdKey = "mendix.sprintr-project-id";

        /// <summary>The source's Team Server app id (git config, else the App ID in the .mpr); null if none is a GUID.</summary>
        public static async Task<string> ProjectIdAsync(string repo)
        {
            var fromConfig = (await new Git(repo, $"config --get {ProjectIdKey}", null) { RaiseError = false }.OutputAsync().ConfigureAwait(false))?.Trim();
            if (Guid.TryParse(fromConfig, out var id))
                return id.ToString("D");

            var fromModel = MendixProject.Detect(repo)?.AppId;
            return Guid.TryParse(fromModel, out id) ? id.ToString("D") : null;
        }

        private static Task<bool> Run(string repo, string args, Models.ICommandLog log) => new Git(repo, args, log).ExecAsync();

        private sealed class Git : Commands.Command
        {
            public Git(string repo, string args, Models.ICommandLog log)
            {
                WorkingDirectory = repo;
                Context = repo;
                Args = args;
                Log = log;
            }

            public async Task<string> OutputAsync()
            {
                var rs = await ReadToEndAsync().ConfigureAwait(false);
                return rs.IsSuccess ? rs.StdOut : null;
            }
        }
    }
}
