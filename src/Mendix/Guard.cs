using System.Collections.Generic;

namespace TributaryGit.Mendix
{
    /// <summary>
    ///     Warning texts shown in popups for operations that are risky on a Mendix model. They never block the
    ///     operation; they make the consequences visible before the user clicks OK.
    /// </summary>
    public static class Guard
    {
        public static string ForMerge(ViewModels.Repository repo) => repo.IsMendix
            ? "Mendix app: Git cannot merge model files (.mpr / mprcontents). Conflicting model changes must be resolved in Studio Pro, and this merge commit will have no Studio Pro metadata unless you enable it on commit. Prefer merging in Studio Pro (Version Control › Merge)."
            : null;

        public static string ForRebase(ViewModels.Repository repo) => repo.IsMendix
            ? "Mendix app: rebasing rewrites commits. Studio Pro's metadata notes follow rewritten commits (notes.rewriteRef), but model conflicts cannot be resolved here — only in Studio Pro. Never rebase commits that are already on Team Server."
            : null;

        public static string ForCherryPick(ViewModels.Repository repo) => repo.IsMendix
            ? "Mendix app: cherry-picked model changes can conflict with other model changes in ways only Studio Pro can resolve. The new commit has no Studio Pro metadata."
            : null;

        public static string ForPull(ViewModels.Repository repo) => repo.IsMendix
            ? "Mendix app: if this pull needs a merge or rebase and the model has diverged, resolve model conflicts in Studio Pro. Close Studio Pro first if the app is open."
            : null;

        public static string ForReset(ViewModels.Repository repo) => repo.IsMendix
            ? "Mendix app: resetting changes the model on disk. Close the app in Studio Pro first, or Studio Pro may overwrite the result."
            : null;

        public static string ForDiscard(ViewModels.Repository repo, IEnumerable<Models.Change> changes)
        {
            if (!repo.IsMendix)
                return null;

            if (changes == null)
                return "Mendix app: discarding all changes also reverts model changes (.mpr / mprcontents). Close the app in Studio Pro first.";

            var model = 0;
            foreach (var c in changes)
            {
                if (MendixProject.IsModelPath(c.Path))
                    model++;
            }

            return model == 0 ? null : $"Mendix app: {model} of the selected file(s) are model files. Discarding part of a model change can leave the model inconsistent — discard all model changes together, with the app closed in Studio Pro.";
        }
    }
}
