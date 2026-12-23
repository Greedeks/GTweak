using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using GTweak.Modules.Common;
using GTweak.Modules.Configuration;
using GTweak.Modules.Managers;
using GTweak.Windows;
using Wpf.Ui.Appearance;

namespace GTweak
{
    public partial class App : Application
    {
        internal static event EventHandler LanguageChanged;
        internal static event EventHandler ThemeChanged;
        internal static event EventHandler TweaksImported;

        private readonly HardwareProvider _hardwareProvider = new HardwareProvider();
        private readonly BackgroundQueueManager _backgroundQueue = new BackgroundQueueManager();
        internal static void UpdateImport() => TweaksImported?.Invoke(default, EventArgs.Empty);

        public App()
        {
            InitializeComponent();

            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
            _hardwareProvider.HandleDevicesEvents += OnHandleDevicesEvents;
        }

        private async void App_Startup(object sender, StartupEventArgs e)
        {
            if (e.Args != null && e.Args.Any(arg => string.Equals(arg ?? string.Empty, "uninstall", StringComparison.OrdinalIgnoreCase)))
            {
                GlobalOptions.SelfRemoval();
                return;
            }

            GlobalOptions.ConfigureApp();
            ApplicationThemeManager.Apply(string.Equals(GlobalOptions.Theme, GlobalOptions.AvailableThemes.First(), StringComparison.OrdinalIgnoreCase) ? ApplicationTheme.Dark : ApplicationTheme.Light);

            RunGuard.CheckingSingleInstance();
            await RunGuard.CheckingSystemRequirements();
            RunGuard.CheckingAdministratorPrivileges();

            await _hardwareProvider.StartDeviceMonitoring();

            new LoadingWindow().Show();
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            if (e != null)
            {
                ErrorLogger.LogWritingFile(e.Exception, true);
                e.Handled = true;
                Environment.Exit(0);
            }
        }

        private void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            if (e?.ExceptionObject is Exception ex)
            {
                ErrorLogger.LogWritingFile(ex, true);
            }

            Environment.Exit(0);
        }

        private async void OnHandleDevicesEvents(MonitoringProvider.DeviceType deviceType)
        {
            try { await _backgroundQueue.QueueTask(() => _hardwareProvider.RefreshDevicesData(deviceType)); }
            catch (Exception ex) { ErrorLogger.LogDebug(ex); }
        }

        private static Uri GetResourceUri(string folder, bool isTheme = false) => isTheme ? new Uri($"Styles/Themes/{folder}/Colors.xaml", UriKind.Relative) : new Uri($"Languages/{folder}/Localize.xaml", UriKind.Relative);

        internal static string Language
        {
            set
            {
                var (code, region) = HardwareProvider.GetCurrentSystemLang();

                value ??= $"{code}-{region}";

                ResourceDictionary dictionary = new ResourceDictionary
                {
                    Source = value switch
                    {
                        _ when string.Equals(value, "be", StringComparison.OrdinalIgnoreCase) || value.StartsWith("be-", StringComparison.OrdinalIgnoreCase) => GetResourceUri("ru"),
                        _ when GlobalOptions.AvailableLangs.Any(locale => string.Equals(locale, value, StringComparison.OrdinalIgnoreCase)) => GetResourceUri(value),
                        _ when value.Contains('-') && GlobalOptions.AvailableLangs.Any(locale => string.Equals(locale, value.Split('-')[0], StringComparison.OrdinalIgnoreCase)) => GetResourceUri(value.Split('-')[0]),
                        _ => GetResourceUri("en")
                    }
                };


                List<ResourceDictionary> oldDictionaries = Current.Resources.MergedDictionaries.Where(d => d.Source != null && d.Source.OriginalString.StartsWith("Languages/")).ToList();

                Current.Resources.MergedDictionaries.Add(dictionary);

                foreach (ResourceDictionary oldDictionary in oldDictionaries)
                {
                    Current.Resources.MergedDictionaries.Remove(oldDictionary);
                }

                LanguageChanged?.Invoke(default, EventArgs.Empty);
            }
        }

        internal static string Theme
        {
            set
            {
                value ??= GlobalOptions.AvailableThemes.First();

                ResourceDictionary dictionary = new ResourceDictionary
                {
                    Source = GetResourceUri(char.ToUpper(value[0], CultureInfo.InvariantCulture) + value.Substring(1).ToLower(CultureInfo.InvariantCulture), true)
                };

                List<ResourceDictionary> oldDictionaries = Current.Resources.MergedDictionaries.Where(d => d.Source != null && d.Source.OriginalString.StartsWith("Styles/Themes/")).ToList();

                Current.Resources.MergedDictionaries.Add(dictionary);

                foreach (ResourceDictionary oldDictionary in oldDictionaries)
                {
                    Current.Resources.MergedDictionaries.Remove(oldDictionary);
                }

                ThemeChanged?.Invoke(default, EventArgs.Empty);
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _hardwareProvider?.StopDeviceMonitoring();
            base.OnExit(e);
        }
    }
}

