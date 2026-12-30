using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using GTweak.Animations;
using GTweak.Core.Interfaces;
using GTweak.Core.ViewModel;
using GTweak.Modules.Common;
using GTweak.Modules.Configuration;
using GTweak.Modules.Managers;

namespace GTweak.View
{
    public partial class DataSystemView : UserControl, IViewMarker
    {
        private readonly HardwareProvider _hardwareProvider = new HardwareProvider();
        private MonitorSession _session;
        private TimerControlManager _timer = default;

        public DataSystemView()
        {
            InitializeComponent();

            Loaded += delegate
            {
                App.LanguageChanged += OnLanguageChanged;
                StartMonitoringData();
                _timer.Start();
            };
            Unloaded += delegate
            {
                App.LanguageChanged -= OnLanguageChanged;
                _timer.Stop();
                _session.Stop();
            };
        }

        private void OnLanguageChanged(object sender, EventArgs e)
        {
            if (DataContext as DataSystemViewModel is var vm && vm != null)
            {
                vm.RefreshFallback();
            }
        }

        private void StartMonitoringData()
        {
            _session = new MonitorSession(
                () => Task.WhenAll(_hardwareProvider.GetTotalProcessorUsage(), _hardwareProvider.GetPhysicalAvailableMemory(),
                    _hardwareProvider.GetProcessCount(), _hardwareProvider.GetServicesCount()),
                _hardwareProvider.GetUserIpAddress,
                () =>
                {
                    if (DataContext is DataSystemViewModel vm)
                    {
                        vm.UpdateModel();
                        vm.RefreshStates();
                    }
                });
            _timer = new TimerControlManager(TimeSpan.Zero, TimerControlManager.TimerMode.CountUp, _session.Tick);
        }

        internal sealed class MonitorSession
        {
            private readonly Func<Task> _sample;
            private readonly Func<Task> _lookup;
            private readonly Action _refresh;
            private Task _sampling = Task.CompletedTask;
            // IP data is shared across page instances. Do not start a second lookup on navigation.
            private static Task _lookupTask = Task.CompletedTask;
            private bool _stopped;

            internal MonitorSession(Func<Task> sample, Func<Task> lookup, Action refresh)
            {
                _sample = sample;
                _lookup = lookup;
                _refresh = refresh;
            }

            internal void Stop() => _stopped = true;

            // Timer ticks and view model updates run on the dispatcher.
            internal void Tick(TimeSpan elapsed)
            {
                if (_stopped) { return; }

                int seconds = (int)elapsed.TotalSeconds;
                if (seconds % 2 == 0 && _sampling.IsCompleted)
                {
                    _sampling = SampleAsync();
                }
                if (seconds % 5 == 0 && _lookupTask.IsCompleted)
                {
                    _lookupTask = LookupAsync(_lookup);
                }
            }

            private async Task SampleAsync()
            {
                try
                {
                    await Task.Run(_sample);
                    if (!_stopped) { _refresh(); }
                }
                catch (Exception ex) { ErrorLogger.LogDebug(ex); }
            }

            private static async Task LookupAsync(Func<Task> lookup)
            {
                try { await Task.Run(lookup).ConfigureAwait(false); }
                catch (Exception ex) { ErrorLogger.LogDebug(ex); }
            }
        }

        private void HandleCopyingData_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            object source = e.OriginalSource;

            if (source is FrameworkContentElement { IsEnabled: false } || source is FrameworkElement { IsEnabled: false } || e?.LeftButton != MouseButtonState.Pressed)
            {
                return;
            }

            string textToProcess = string.Empty;
            TextBlock parentTextBlock = null;
            double startY = 0;

            if (source is Run runtext && runtext.Parent is TextBlock tb)
            {
                textToProcess = runtext.Text;
                parentTextBlock = tb;
                startY = runtext.ContentStart.GetCharacterRect(LogicalDirection.Forward).Y;
            }
            else if (source is TextBlock textBlock)
            {
                textToProcess = textBlock.Text;
                parentTextBlock = textBlock;
                startY = 0;
            }

            if (parentTextBlock != null && !string.IsNullOrEmpty(textToProcess))
            {
                double clickY = e.GetPosition(parentTextBlock).Y;
                string selectedLine = GetClickedLine(textToProcess, parentTextBlock, startY, clickY);

                if (!string.IsNullOrEmpty(selectedLine))
                {
                    e.Handled = true;

                    if (!PopupCopy.IsOpen)
                    {
                        PopupCopy.IsOpen = true;
                        CopyTextToastBody.BeginAnimation(OpacityProperty, AnimationFactory.CreateIn(0, 0.9, 0.27, () => { PopupCopy.IsOpen = false; }, true));
                        PopupCopy.BeginAnimation(Popup.VerticalOffsetProperty, AnimationFactory.CreateIn(-20, -50, 0.35, useCubicEase: true));
                    }

                    Thread thread = new Thread(() =>
                    {
                        try
                        {
                            Clipboard.Clear();
                            Clipboard.SetData(DataFormats.UnicodeText, selectedLine);
                        }
                        catch (Exception ex) { ErrorLogger.LogDebug(ex); }
                    });

                    thread.SetApartmentState(ApartmentState.STA);
                    thread.IsBackground = true;
                    thread.Start();
                }
            }
        }

        private string GetClickedLine(string text, TextBlock textBlock, double startY, double clickY)
        {
            double cumulativeHeight = startY;

            Typeface typeface = new Typeface(textBlock.FontFamily, textBlock.FontStyle, textBlock.FontWeight, textBlock.FontStretch);
            double pixelsPerDip = VisualTreeHelper.GetDpi(textBlock).PixelsPerDip;

            string[] lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

            foreach (string line in lines)
            {
                FormattedText formattedText = new FormattedText(line, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, textBlock.FontSize, textBlock.Foreground, pixelsPerDip);
                cumulativeHeight += formattedText.Height;

                if (cumulativeHeight >= clickY)
                {
                    return line;
                }
            }

            return string.Empty;
        }
    }
}
