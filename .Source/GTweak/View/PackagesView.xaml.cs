using System;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using GTweak.Core.Interfaces;
using GTweak.Modules.Common;
using GTweak.Modules.Managers;
using GTweak.Modules.Storage;
using GTweak.Modules.Tweaks;

namespace GTweak.View
{
    public partial class PackagesView : UserControl, IViewMarker
    {
        private TimerControlManager _timer = default;
        private readonly BackgroundQueueManager _backgroundQueue = new BackgroundQueueManager();
        private readonly BackgroundWorker backgroundWorker = new BackgroundWorker();
        private readonly AppxPackageHandler _packageHandler = new AppxPackageHandler();

        public PackagesView()
        {
            InitializeComponent();

            backgroundWorker.DoWork += delegate { _packageHandler.GetInstalledPackages(); };
            backgroundWorker.RunWorkerCompleted += delegate { Dispatcher.Invoke(() => { AppxPackageHandler.OnPackagesChanged(); }); };

            Loaded += delegate
            {
                _timer = new TimerControlManager(TimeSpan.Zero, TimerControlManager.TimerMode.CountUp, time =>
                {
                    if ((int)time.TotalSeconds % 3 == 0)
                    {
                        if (!backgroundWorker.IsBusy)
                        {
                            backgroundWorker.RunWorkerAsync();
                        }
                    }
                });

                _timer.Start();
            };
            Unloaded += delegate
            {
                _timer.Stop();
                OverlayDialogManager.Close();
            };
        }

        private void Package_MouseEnter(object sender, MouseEventArgs e) => DescBlock.ContentSource = sender;
        private void Package_MouseLeave(object sender, MouseEventArgs e) => DescBlock.ContentSource = null;

        private async void ToggleButton_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            ToggleButton toggleButton = (ToggleButton)sender;
            string packageName = toggleButton.Name;

            if (toggleButton.IsChecked == false && packageName == "OneDrive")
            {
                if (string.IsNullOrWhiteSpace(PathTargets.Executable.OneDriveSetup))
                {
                    NotificationManager.Warn("error_onedrive_noty").Perform();
                    return;
                }

                NotificationManager.Info("success_onedrive_noty").Perform();
                JsonConfigManager.Write(JsonConfigManager.Section.Packages, packageName, false);

                AppxPackageHandler.HandleAvailabilityStatus(packageName, true);

                Task restoreTask = _backgroundQueue.QueueTask(async () =>
                {
                    await AppxPackageHandler.RestoreOneDriveFolder();
                });

                await restoreTask;
                await Task.Run(() => _packageHandler.GetInstalledPackages());
                AppxPackageHandler.HandleAvailabilityStatus(packageName, false);
            }
            else if (toggleButton.IsChecked == false)
            {
                e.Handled = true;
            }
            else if (toggleButton.IsChecked == true)
            {
                bool removeWebView = false;

                if (packageName.Equals("Edge"))
                {
                    bool? choice = await OverlayDialogManager.Show("title_over_pkg", "text_over_pkg", "question_over_pkg", "btn_delete_all", "btn_keep_webview");

                    if (choice == null)
                    {
                        return;
                    }

                    removeWebView = choice.Value;

                    if (removeWebView)
                    {
                        JsonConfigManager.Write(JsonConfigManager.Section.Packages, "EdgeWebView", true);
                    }
                }

                JsonConfigManager.Write(JsonConfigManager.Section.Packages, packageName, true);

                AppxPackageHandler.HandleAvailabilityStatus(packageName, true);

                Task removeTask = _backgroundQueue.QueueTask(async () =>
                {
                    await AppxPackageHandler.RemoveAppxPackage(packageName, removeWebView);

                    await Dispatcher.BeginInvoke(new Action(() =>
                    {
                        ExplorerManager.Handle(PackageStorage.PackagesDetails[packageName].ShellType);
                    }), DispatcherPriority.ApplicationIdle);
                });

                try { await removeTask; }
                catch (Exception ex) { ErrorLogger.LogDebug(ex); }
                finally
                {
                    await Task.Run(() => _packageHandler.GetInstalledPackages());
                    AppxPackageHandler.HandleAvailabilityStatus(packageName, false);

                    if (_backgroundQueue.WaitForCompletion() == removeTask)
                    {
                        await _backgroundQueue.QueueTask(() => AppxPackageHandler.RemoveBrokenAssociations());
                    }
                }
            }
        }
    }
}
