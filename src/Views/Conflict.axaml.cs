using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace TributaryGit.Views
{
    public partial class Conflict : UserControl
    {
        public Conflict()
        {
            InitializeComponent();
        }

        private void OnPressedSHA(object sender, PointerPressedEventArgs e)
        {
            var repoView = this.FindAncestorOfType<Repository>();
            if (repoView is { DataContext: ViewModels.Repository repo } && sender is TextBlock text)
                repo.NavigateToCommit(text.Text);

            e.Handled = true;
        }

        private async void OnModelElementDoubleTapped(object sender, TappedEventArgs e)
        {
            if (DataContext is not ViewModels.Conflict { ModelView: { } view } || !Mendix.StudioProBridge.IsSupported)
                return;

            var element = (e.Source as Control)?.DataContext switch
            {
                Mendix.ModelConflictElement el => el,
                Mendix.ModelConflictGroup g => g.Target,
                _ => null,
            };
            if (element == null)
                return;

            e.Handled = true;
            var target = view.TargetFor(element);
            if (target == null || string.IsNullOrEmpty(view.RepoPath))
                return;

            Models.Notification.Send(view.RepoPath, $"Opening {target.Label} in Studio Pro…");
            var error = await Mendix.StudioProBridge.OpenForRepositoryAsync(view.RepoPath, target);
            if (error != null)
                Models.Notification.Send(view.RepoPath, error, true);
        }

        private async void OnUseTheirs(object _, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Conflict vm)
                await vm.UseTheirsAsync();

            e.Handled = true;
        }

        private async void OnMergeModelIndex(object _, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Conflict vm)
                await vm.MergeModelIndexAsync();

            e.Handled = true;
        }

        private async void OnSaveModelMerge(object _, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Conflict vm)
                await vm.SaveModelMergeAsync();

            e.Handled = true;
        }

        private void OnDiscardModelChoices(object _, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Conflict vm)
                vm.DiscardModelChoices();

            e.Handled = true;
        }

        private void OnInteractiveMerge(object _, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Conflict vm)
                vm.EnterInteractiveMerge();
            e.Handled = true;
        }

        private void OnCancelInteractive(object _, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Conflict vm)
                vm.CancelInteractiveMerge();
            e.Handled = true;
        }

        private void OnResolveSelectedMine(object _, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Conflict vm)
                vm.ResolveSelectedConflict(true);
            e.Handled = true;
        }

        private void OnResolveSelectedTheirs(object _, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Conflict vm)
                vm.ResolveSelectedConflict(false);
            e.Handled = true;
        }

        private void OnResolveAllMine(object _, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Conflict vm)
                vm.ResolveAllConflicts(true);

            e.Handled = true;
        }

        private void OnResolveAllTheirs(object _, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Conflict vm)
                vm.ResolveAllConflicts(false);

            e.Handled = true;
        }

        private async void OnUseMine(object _, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Conflict vm)
                await vm.UseMineAsync();

            e.Handled = true;
        }

        private void OnMerge(object _, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Conflict vm)
            {
                var request = vm.CreateOpenMergeEditorRequest();
                this.ShowWindow(request);
            }

            e.Handled = true;
        }

        private async void OnMergeExternal(object _, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Conflict vm)
                await vm.MergeExternalAsync();

            e.Handled = true;
        }
    }
}
