using System;
using System.ComponentModel.DataAnnotations;
using System.IO;
using System.Threading.Tasks;

namespace TributaryGit.ViewModels
{
    /// <summary>
    ///     Mendix apps: checks a branch out into its own folder ("&lt;App&gt;-&lt;branch&gt;", a full repository),
    ///     the layout Studio Pro uses. Replaces "Checkout as worktree", which Studio Pro cannot open.
    /// </summary>
    public class CheckoutInNewFolder : Popup
    {
        public Models.Branch Branch { get; }
        public bool IsRemote => !Branch.IsLocal;

        [CustomValidation(typeof(CheckoutInNewFolder), nameof(ValidateFolder))]
        public string Folder
        {
            get => _folder;
            set => SetProperty(ref _folder, value, true);
        }

        [CustomValidation(typeof(CheckoutInNewFolder), nameof(ValidateBranchName))]
        public string BranchName
        {
            get => _branchName;
            set => SetProperty(ref _branchName, value, true);
        }

        public bool Tracking
        {
            get => _tracking;
            set => SetProperty(ref _tracking, value);
        }

        public bool OpenInStudioPro
        {
            get => _openInStudioPro;
            set => SetProperty(ref _openInStudioPro, value);
        }

        public CheckoutInNewFolder(Repository repo, Models.Branch branch)
        {
            _repo = repo;
            Branch = branch;
            _branchName = branch.Name;
            _folder = Mendix.BranchFolder.SuggestPath(repo.FullPath, repo.CurrentBranch?.Name, branch.Name);
        }

        public static ValidationResult ValidateFolder(string path, ValidationContext ctx)
        {
            if (ctx.ObjectInstance is not CheckoutInNewFolder)
                return new ValidationResult("Missing runtime context!");

            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path))
                return new ValidationResult("A full folder path is required");

            var info = new DirectoryInfo(path);
            if (info.Exists && info.GetFileSystemInfos().Length > 0)
                return new ValidationResult("This folder is not empty");

            if (File.Exists(path))
                return new ValidationResult("A file with this name exists");

            return ValidationResult.Success;
        }

        public static ValidationResult ValidateBranchName(string name, ValidationContext ctx)
        {
            if (ctx.ObjectInstance is not CheckoutInNewFolder creator || !creator.IsRemote)
                return ValidationResult.Success;

            if (!Models.RefName.IsValidBranchName(name))
                return new ValidationResult($"'{name}' is not a valid branch name");

            return ValidationResult.Success;
        }

        public override async Task<bool> Sure()
        {
            var target = Path.GetFullPath(_folder).TrimEnd('\\', '/');
            ProgressDescription = $"Checking out '{Branch.FriendlyName}' into {Path.GetFileName(target)} ...";

            var log = _repo.CreateLog("Checkout in New Folder");
            Use(log);

            bool succ;
            if (Branch.IsLocal)
            {
                var remote = "origin";
                var upstream = Branch.Upstream;
                if (!string.IsNullOrEmpty(upstream) && upstream.StartsWith("refs/remotes/", StringComparison.Ordinal))
                {
                    var rest = upstream.Substring(13);
                    var slash = rest.IndexOf('/');
                    if (slash > 0)
                        remote = rest.Substring(0, slash);
                }

                succ = await Mendix.BranchFolder.CreateAsync(_repo.FullPath, target, remote,
                    Branch.Name, upstream, null, null, false, log);
            }
            else
            {
                succ = await Mendix.BranchFolder.CreateAsync(_repo.FullPath, target, Branch.Remote,
                    null, null, Branch.FriendlyName, _branchName, _tracking, log);
            }

            log.Complete();

            if (!succ)
            {
                // Leave nothing half-made behind, so the folder can be used again.
                if (Directory.Exists(target))
                {
                    try { Directory.Delete(target, true); }
                    catch { /* best effort */ }
                }
                return false;
            }

            var node = Preferences.Instance.FindOrAddNodeByRepositoryPath(target.Replace('\\', '/'), null, true);
            await node.UpdateStatusAsync(false, null);
            Welcome.Instance.Refresh();
            App.GetLauncher().OpenRepositoryInTab(node, null);

            if (_openInStudioPro)
            {
                var mx = Mendix.MendixProject.Detect(target);
                if (mx != null)
                    Native.OS.OpenWithDefaultEditor(mx.MprFullPath);
            }

            return true;
        }

        private readonly Repository _repo;
        private string _folder;
        private string _branchName;
        private bool _tracking = true;
        private bool _openInStudioPro = true;
    }
}
