using System.Text;

namespace TributaryGit.Commands
{
    public class Clone : Command
    {
        public Clone(string ctx, string path, string url, string localName, string sshKey, string extraArgs)
        {
            Context = ctx;
            WorkingDirectory = path;
            SSHKey = sshKey;

            var builder = new StringBuilder(1024);
            // Mendix Team Server: clone the way Studio Pro does (app id, long paths, notes kept on rewrite), so Studio Pro
            // opens it as a Team Server app and the deep model paths can be checked out.
            var appId = Mendix.TeamServer.AppIdFromUrl(url);
            if (appId != System.Guid.Empty)
                builder.Append("-c core.longpaths=true ");

            builder.Append("clone --progress --verbose ");
            if (appId != System.Guid.Empty)
            {
                foreach (var (key, value) in Mendix.TeamServer.StudioProConfig(appId))
                    builder.Append("--config ").Append(key).Append('=').Append(value).Append(' ');
            }
            if (!string.IsNullOrEmpty(extraArgs))
                builder.Append(extraArgs).Append(' ');
            builder.Append(url.Quoted()).Append(' ');
            if (!string.IsNullOrEmpty(localName))
                builder.Append(localName.Quoted());

            Args = builder.ToString();
        }
    }
}
