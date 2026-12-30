using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using GTweak.Core.Base;
using GTweak.Core.Model;
using GTweak.Modules.Common;
using GTweak.Modules.Helpers;
using Ookii.Dialogs.Wpf;

namespace GTweak.Core.ViewModel
{
    internal sealed class AddonsViewModel : PropertyChangedBase
    {
        public ObservableCollection<AddonModel> Addons { get; } = new ObservableCollection<AddonModel>();

        public ICommand SelectFolderCommand { get; }
        public ICommand OpenFolderCommand { get; }
        public ICommand UpdateCommand { get; }

        private bool _isRunAsTrustedInstaller;
        private readonly object _locker = new object();
        private string _lastKnownFolderPath = string.Empty;

        public bool IsFolderUnavailable { get; private set; }
        public string DirectoryPath => GlobalOptions.AddonsPath;

        public bool IsRunAsTrustedInstaller
        {
            get => _isRunAsTrustedInstaller;
            set { _isRunAsTrustedInstaller = value; OnPropertyChanged(); }
        }

        public AddonsViewModel()
        {
            if (!DesignerProperties.GetIsInDesignMode(new DependencyObject()))
            {
                SelectFolderCommand = new RelayCommand(_ => SelectFolder());
                OpenFolderCommand = new RelayCommand(_ => OpenFolder());
                UpdateCommand = new RelayCommand(_ => ScanFolder());

                ScanFolder();
            }
        }

        private void SelectFolder()
        {
            try
            {
                VistaFolderBrowserDialog folderDialog = new VistaFolderBrowserDialog
                {
                    UseDescriptionForTitle = true,
                    SelectedPath = GlobalOptions.AddonsPath ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
                };

                if (folderDialog.ShowDialog() == true && Directory.Exists(folderDialog.SelectedPath))
                {
                    GlobalOptions.AddonsPath = folderDialog.SelectedPath;
                    OnPropertyChanged(nameof(DirectoryPath));
                    ScanFolder();
                }
            }
            catch (Exception ex) { ErrorLogger.LogDebug(ex); }
        }

        private void OpenFolder()
        {
            try
            {
                if (Directory.Exists(GlobalOptions.AddonsPath))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = GlobalOptions.AddonsPath,
                        UseShellExecute = true,
                        Verb = "open"
                    });
                }
            }
            catch (Exception ex) { ErrorLogger.LogDebug(ex); }
        }

        private void RunFile(AddonModel addon)
        {
            try
            {
                if (!File.Exists(addon.FilePath))
                {
                    ScanFolder();
                    return;
                }

                string fileName = string.Empty, arguments = string.Empty;

                switch (Path.GetExtension(addon.FilePath).ToLowerInvariant())
                {
                    case ".reg":
                        fileName = "reg.exe";
                        arguments = $"import \"{addon.FilePath}\"";
                        break;

                    case ".ps1":
                        fileName = PathTargets.Executable.PowerShell;
                        arguments = $"-ExecutionPolicy Bypass -File \"{addon.FilePath}\"";
                        break;
                    default:
                        fileName = PathTargets.Executable.CommandShell;
                        arguments = $"/k \"{addon.FilePath}\"";
                        break;
                }

                _ = Task.Run(() => CommandExecutor.InvokeRunVisibleProcess(fileName, CommandExecutor.CleanCommand(arguments), addon.RequiresElevation));
            }
            catch (Exception ex) { ErrorLogger.LogDebug(ex); }
        }

        private void SetFolderUnavailable(bool unavailable)
        {
            if (unavailable && Addons.Count != 0)
            {
                lock (_locker) { Addons.Clear(); }
            }
            if (IsFolderUnavailable != unavailable)
            {
                IsFolderUnavailable = unavailable;
                OnPropertyChanged(nameof(IsFolderUnavailable));
            }
        }

        private void ScanFolder()
        {
            try
            {
                string path = GlobalOptions.AddonsPath;

                if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
                {
                    SetFolderUnavailable(true);
                    return;
                }

                if (_lastKnownFolderPath != path)
                {
                    lock (_locker)
                    {
                        Addons.Clear();
                    }

                    _lastKnownFolderPath = path;
                }

                string[] files = Directory.EnumerateFiles(path, "*.*", SearchOption.TopDirectoryOnly)
                                          .Where(f => new[] { ".ps1", ".bat", ".cmd", ".reg" }.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                                          .OrderBy(f => Path.GetFileName(f))
                                          .ToArray();
                SetFolderUnavailable(false);

                List<string> currentFilePaths = Addons.Select(a => a.FilePath).ToList();

                bool collectionChanged = false;

                List<AddonModel> addonsToRemove = Addons.Where(a => !files.Contains(a.FilePath)).ToList();

                foreach (var addon in addonsToRemove)
                {
                    lock (_locker)
                    {
                        Addons.Remove(addon);
                    }
                    collectionChanged = true;
                }

                foreach (string file in files)
                {
                    if (currentFilePaths.Contains(file))
                    {
                        continue;
                    }

                    string iconRes = Path.GetExtension(file).ToLowerInvariant() switch
                    {
                        ".ps1" => "Img_PowerShell",
                        ".reg" => "Img_Registry",
                        ".cmd" => "Img_Cmd",
                        _ => "Img_Bat"
                    };

                    ImageSource iconImage = null;
                    try
                    {
                        if (Application.Current != null && !string.IsNullOrEmpty(iconRes) && Application.Current.Resources.Contains(iconRes))
                        {
                            iconImage = Application.Current.Resources[iconRes] as ImageSource;
                        }
                    }
                    catch (Exception ex) { ErrorLogger.LogDebug(ex); }

                    iconImage ??= Application.Current.Resources["Img_BatFile"] as ImageSource;

                    RelayCommand runCommand = new RelayCommand(_ => RunFile(new AddonModel(file, Path.GetFileName(file), iconImage, null, IsRunAsTrustedInstaller)));
                    AddonModel addonItem = new AddonModel(file, Path.GetFileName(file), iconImage, runCommand, IsRunAsTrustedInstaller);

                    lock (_locker)
                    {
                        Addons.Add(addonItem);
                    }

                    collectionChanged = true;
                }

                if (collectionChanged)
                {
                    lock (_locker)
                    {
                        var sortedAddons = Addons.OrderBy(a => a.FileName).ToList();
                        Addons.Clear();
                        foreach (var addon in sortedAddons)
                        {
                            Addons.Add(addon);
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                SetFolderUnavailable(true);
                ErrorLogger.LogDebug(ex);
            }
            catch (Exception ex) { ErrorLogger.LogDebug(ex); }
        }
    }
}