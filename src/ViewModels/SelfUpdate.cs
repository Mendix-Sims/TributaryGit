using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;

namespace TributaryGit.ViewModels
{
    public class SelfUpdate : ObservableObject
    {
        public object Data
        {
            get => _data;
            set
            {
                if (SetProperty(ref _data, value))
                    CanInstall = value is Models.Version ver && Models.SelfUpdater.CanInstall(ver);
            }
        }

        /// <summary>True when this copy can download and install the update itself (zip, .app or AppImage install).</summary>
        public bool CanInstall
        {
            get => _canInstall;
            private set => SetProperty(ref _canInstall, value);
        }

        public bool IsInstalling
        {
            get => _isInstalling;
            private set => SetProperty(ref _isInstalling, value);
        }

        public string Status
        {
            get => _status;
            private set => SetProperty(ref _status, value);
        }

        /// <summary>Downloads, verifies and installs the update, then restarts. Returns false (with Status set) on failure.</summary>
        public async Task<bool> InstallAsync()
        {
            if (_data is not Models.Version ver || IsInstalling)
                return false;

            IsInstalling = true;
            _cancel = new CancellationTokenSource();
            var progress = new Progress<string>(s => Status = s);
            try
            {
                var path = await Task.Run(() => Models.SelfUpdater.InstallAsync(ver, progress, _cancel.Token));
                Status = "Restarting ...";
                Models.SelfUpdater.StartUpdated(path);
                App.Quit(0);
                return true;
            }
            catch (OperationCanceledException)
            {
                Status = "Update cancelled. Nothing was changed.";
            }
            catch (Exception e)
            {
                Status = (e.InnerException ?? e).Message;
            }
            finally
            {
                IsInstalling = false;
                _cancel = null;
            }

            return false;
        }

        public void CancelInstall() => _cancel?.Cancel();

        private object _data = null;
        private bool _canInstall = false;
        private bool _isInstalling = false;
        private string _status = string.Empty;
        private CancellationTokenSource _cancel = null;
    }
}
