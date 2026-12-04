using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace TributaryGit.Mendix
{
    /// <summary>Mendix Team Server (git.api.mendix.com) conventions that Studio Pro relies on.</summary>
    public static class TeamServer
    {
        /// <summary>The app id of a Team Server URL ("https://git.api.mendix.com/&lt;app id&gt;.git/"), or Guid.Empty.</summary>
        public static Guid AppIdFromUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
                return Guid.Empty;
            var m = TeamServerUrl().Match(url.Trim());
            return m.Success && Guid.TryParse(m.Groups[1].Value, out var id) ? id : Guid.Empty;
        }

        /// <summary>
        ///     The git config Studio Pro writes into an app it downloads from Team Server: the app id (without it Studio Pro
        ///     treats the app as "private server" and writes no Portal metadata), long paths (model files have deep paths)
        ///     and keeping Studio Pro's metadata notes on rewritten commits.
        /// </summary>
        public static List<(string Key, string Value)> StudioProConfig(Guid appId)
        {
            var list = new List<(string, string)>
            {
                ("core.longpaths", "true"),
                ("notes.rewriteRef", "refs/notes/mx_metadata"),
                ("notes.rewriteMode", "overwrite"),
                ("notes.rewrite.rebase", "true"),
            };
            if (appId != Guid.Empty)
                list.Insert(0, (BranchFolder.ProjectIdKey, appId.ToString("D")));
            return list;
        }

        private static Regex TeamServerUrl() => s_url;
        private static readonly Regex s_url = new(@"^https?://(?:[^/@]+@)?git\.api\.mendix\.com/([0-9a-fA-F-]{36})(?:\.git)?/?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
