using System;
using System.Net.Http;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using GTweak.Core.Services;
using GTweak.Modules.Common;
using GTweak.Modules.Configuration;
using GTweak.Modules.Managers;
using Wpf.Ui.Controls;

namespace GTweak.Windows
{
    public partial class UpdateWindow : FluentWindow
    {
        public string DownloadVersion { get; set; } = NetworkProvider.DownloadVersion;

        public UpdateWindow()
        {
            InitializeComponent();
            DataContext = this;
        }

        private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e?.LeftButton == MouseButtonState.Pressed)
            {
                DragMove();
            }
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            void CancelDownload(object _, EventArgs args) => cancellation.Cancel();
            Closed += CancelDownload;
            try
            {
                using var client = new HttpClient();
                using HttpResponseMessage response = await client.GetAsync(PathTargets.Links.LatestUpdate.Resolved,
                    HttpCompletionOption.ResponseHeadersRead, cancellation.Token);
                using var registration = cancellation.Token.Register(response.Dispose);
                await UpdateInstaller.InstallAsync(response, GlobalOptions.CurrentLocation, DownloadVersion,
                    ReportProgress, RunGuard.StartUpdatedInstance, cancellation.Token);
                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                ErrorLogger.LogDebug(ex);
                if (IsVisible)
                {
                    Close();
                    NotificationManager.Warn("warn_update_noty").Perform();
                }
            }
            finally { Closed -= CancelDownload; }
        }

        private void ReportProgress(long received, long total)
        {
            ProgressDownload.Value = 100.0 * received / total;
            SizeByte.Text = $"{received / 1048576.0:F1} MB / {total / 1048576.0:F1} MB";
        }
    }
}
