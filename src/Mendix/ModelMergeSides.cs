using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace TributaryGit.Mendix
{
    /// <summary>
    ///     The three versions of the model in a merge, cherry-pick, revert or rebase step, taken from the commits
    ///     (common ancestor, Local = HEAD, Server/incoming), not from git's index. This is how Studio Pro looks at a merge:
    ///     it identifies documents by their id (file name), so git's rename detection - which pairs unrelated documents
    ///     with similar content and leaves "deleted by both" / "added by them" entries - does not matter.
    /// </summary>
    public sealed class ModelMergeSides
    {
        public string Base { get; init; }
        public string Mine { get; init; } = "HEAD";
        public string Theirs { get; init; }
        public string Kind { get; init; } = "Merge";

        /// <summary>The operation in progress, or null when there is none (or it cannot be read).</summary>
        public static ModelMergeSides Resolve(string repo)
        {
            var gitDir = Git(repo, "rev-parse", "--git-dir")?.Trim();
            if (string.IsNullOrEmpty(gitDir))
                return null;
            if (!Path.IsPathRooted(gitDir))
                gitDir = Path.Combine(repo, gitDir);

            string Head(string name) => File.Exists(Path.Combine(gitDir, name)) ? Git(repo, "rev-parse", "--verify", "-q", name)?.Trim() : null;

            var merge = Head("MERGE_HEAD");
            if (!string.IsNullOrEmpty(merge))
            {
                var b = Git(repo, "merge-base", "HEAD", merge)?.Trim();
                return string.IsNullOrEmpty(b) ? null : new ModelMergeSides { Base = b, Theirs = merge, Kind = "Merge" };
            }

            var pick = Head("CHERRY_PICK_HEAD") ?? Head("REBASE_HEAD");
            if (!string.IsNullOrEmpty(pick))
            {
                var parent = Git(repo, "rev-parse", "--verify", "-q", pick + "^")?.Trim();
                return string.IsNullOrEmpty(parent) ? null : new ModelMergeSides { Base = parent, Theirs = pick, Kind = "Cherry-pick" };
            }

            var revert = Head("REVERT_HEAD");
            if (!string.IsNullOrEmpty(revert))
            {
                var parent = Git(repo, "rev-parse", "--verify", "-q", revert + "^")?.Trim();
                return string.IsNullOrEmpty(parent) ? null : new ModelMergeSides { Base = revert, Theirs = parent, Kind = "Revert" };
            }

            return null;
        }

        /// <summary>Model documents (mprcontents/**/*.mxunit) that both sides changed, added or deleted since the ancestor.</summary>
        public List<string> ChangedOnBothSides(string repo)
        {
            var mine = Changed(repo, Base, Mine);
            var theirs = Changed(repo, Base, Theirs);
            if (mine == null || theirs == null)
                return null;
            return mine.Intersect(theirs, StringComparer.OrdinalIgnoreCase).OrderBy(p => p, StringComparer.Ordinal).ToList();
        }

        public static List<string> DocumentsChangedOnBothSides(string repoPath) => Resolve(repoPath)?.ChangedOnBothSides(repoPath);

        /// <summary>The three versions of one document (null = does not exist on that side).</summary>
        public (byte[] Base, byte[] Mine, byte[] Theirs) Read(BlobReader reader, string relPath)
        {
            var rel = relPath.Replace('\\', '/');
            return (reader.Read($"{Base}:{rel}"), reader.Read($"{Mine}:{rel}"), reader.Read($"{Theirs}:{rel}"));
        }

        /// <summary>
        ///     The three versions of a conflicted document: from the operation's commits when one is in progress, else
        ///     from git's index stages (1 = base, 2 = mine, 3 = theirs).
        /// </summary>
        public static (byte[] Base, byte[] Mine, byte[] Theirs) ReadThree(string repo, BlobReader reader, string relPath)
        {
            var sides = Resolve(repo);
            if (sides != null)
                return sides.Read(reader, relPath);

            var rel = relPath.Replace('\\', '/');
            return (reader.Read($":1:{rel}"), reader.Read($":2:{rel}"), reader.Read($":3:{rel}"));
        }

        private static HashSet<string> Changed(string repo, string from, string to)
        {
            var output = Git(repo, "-c", "core.quotepath=off", "diff", "--no-renames", "--name-only", "-z", from, to, "--", "mprcontents");
            if (output == null)
                return null;
            return output.Split('\0', StringSplitOptions.RemoveEmptyEntries).Where(MendixProject.IsUnitPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        private static string Git(string repo, params string[] args)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = Native.OS.GitExecutable,
                    WorkingDirectory = repo,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                };
                psi.Environment["GIT_OPTIONAL_LOCKS"] = "0"; // never touch the index while Studio Pro may be using the repo
                foreach (var a in args)
                    psi.ArgumentList.Add(a);

                using var proc = Process.Start(psi)!;
                var stdout = proc.StandardOutput.ReadToEndAsync();
                proc.StandardError.ReadToEnd();
                proc.WaitForExit();
                return proc.ExitCode == 0 ? stdout.Result : null;
            }
            catch
            {
                return null;
            }
        }
    }
}
