using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Text;

namespace TributaryGit.Mendix
{
    /// <summary>A git working tree recognised as a Mendix app.</summary>
    public sealed class MendixProject
    {
        public const string NotesRef = "refs/notes/mx_metadata";

        public string RepoPath { get; init; } = string.Empty;
        public string MprRelPath { get; init; } = string.Empty;
        public string MprFullPath => Path.Combine(RepoPath, MprRelPath);
        public string AppId { get; init; } = string.Empty;
        public string ProductVersion { get; init; } = string.Empty;
        public string BuildVersion { get; init; } = string.Empty;
        public bool IsV2 { get; init; }
        public string FormatVersion => IsV2 ? "Version2" : "Version1";

        public string ToolbarLabel => string.IsNullOrEmpty(ProductVersion) ? "Mendix" : $"Mendix {ProductVersion}";
        public string PortalUrl => string.IsNullOrEmpty(AppId) ? string.Empty : $"https://sprintr.home.mendix.com/link/project/{AppId}";

        public string Tooltip
        {
            get
            {
                var sb = new StringBuilder();
                sb.Append("Mendix app: ").Append(Path.GetFileNameWithoutExtension(MprRelPath)).Append('\n');
                sb.Append("Studio Pro: ").Append(string.IsNullOrEmpty(BuildVersion) ? ProductVersion : BuildVersion).Append('\n');
                sb.Append("MPR format: ").Append(FormatVersion).Append('\n');
                sb.Append("App ID: ").Append(string.IsNullOrEmpty(AppId) ? "(not set)" : AppId);
                return sb.ToString();
            }
        }

        public static MendixProject TryGet(string repoPath)
        {
            if (string.IsNullOrEmpty(repoPath))
                return null;
            return s_cache.TryGetValue(Normalize(repoPath), out var p) ? p : null;
        }

        /// <summary>Detects (or re-detects) the Mendix app in <paramref name="repoPath"/>. Returns null for non-Mendix repos.</summary>
        public static MendixProject Detect(string repoPath)
        {
            var key = Normalize(repoPath);
            try
            {
                // Note: on Windows "*.mpr" also matches ".mprx" etc. (8.3 rules), so check the extension exactly.
                var mpr = Directory.Exists(repoPath)
                    ? Directory.GetFiles(repoPath, "*.mpr", SearchOption.TopDirectoryOnly)
                        .Where(x => Path.GetExtension(x).Equals(".mpr", StringComparison.OrdinalIgnoreCase))
                        .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                        .FirstOrDefault()
                    : null;

                if (mpr == null)
                {
                    s_cache.TryRemove(key, out _);
                    return null;
                }

                var data = MprReader.Parse(MprReader.ReadShared(mpr));
                var appId = new Commands.Config(repoPath) { RaiseError = false }.Get("mendix.sprintr-project-id");

                var project = new MendixProject
                {
                    RepoPath = repoPath,
                    MprRelPath = Path.GetFileName(mpr),
                    AppId = Guid.TryParse(appId?.Trim(), out var appGuid) ? appGuid.ToString("D") : string.Empty, // only a real GUID ends up in URLs
                    ProductVersion = data?.ProductVersion ?? string.Empty,
                    BuildVersion = data?.BuildVersion ?? string.Empty,
                    IsV2 = data != null ? !data.HasContentsColumn : Directory.Exists(Path.Combine(repoPath, "mprcontents")),
                };

                s_cache[key] = project;
                return project;
            }
            catch (Exception ex)
            {
                Models.Notification.Send(repoPath, $"Mendix detection failed: {ex.Message}", true);
                s_cache.TryRemove(key, out _);
                return null;
            }
        }

        public static string UnitRelPath(Guid id)
        {
            var s = id.ToString("D");
            return $"mprcontents/{s[..2]}/{s.Substring(2, 2)}/{s}.mxunit";
        }

        public static bool IsUnitPath(string path) =>
            path.EndsWith(".mxunit", StringComparison.OrdinalIgnoreCase) && path.Replace('\\', '/').StartsWith("mprcontents/", StringComparison.OrdinalIgnoreCase);

        public static bool IsMprPath(string path) =>
            path.EndsWith(".mpr", StringComparison.OrdinalIgnoreCase) && !path.Contains('/') && !path.Contains('\\');

        public static bool IsModelPath(string path) => IsUnitPath(path) || IsMprPath(path);

        public static Guid UnitIdFromPath(string path)
        {
            var name = Path.GetFileNameWithoutExtension(path);
            return Guid.TryParse(name, out var g) ? g : Guid.Empty;
        }

        /// <summary>"Microflows$Microflow" → "Microflow", "DomainModels$DomainModel" → "Domain model".</summary>
        public static string FriendlyType(string type)
        {
            if (string.IsNullOrEmpty(type))
                return "Unit";

            var idx = type.IndexOf('$');
            var name = idx >= 0 ? type[(idx + 1)..] : type;
            if (name.EndsWith("Impl", StringComparison.Ordinal))
                name = name[..^4];

            var sb = new StringBuilder(name.Length + 4);
            for (var i = 0; i < name.Length; i++)
            {
                var c = name[i];
                if (i > 0 && char.IsUpper(c) && !char.IsUpper(name[i - 1]))
                {
                    sb.Append(' ');
                    sb.Append(char.ToLowerInvariant(c));
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        private static string Normalize(string path) => Path.GetFullPath(path).Replace('\\', '/').TrimEnd('/').ToLowerInvariant();

        private static readonly ConcurrentDictionary<string, MendixProject> s_cache = new();
    }
}
