using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;

namespace GTweak.Modules.Extensions
{
    internal static class WindowExtensions
    {
        private const int WM_NCLBUTTONDOWN = 0xA1;
        private const int HTCAPTION = 0x2;
        private const int DWMWA_CLOAK = 13;

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        internal static void Drag(this Window window)
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            ReleaseCapture();
            SendMessage(hwnd, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
        }

        internal static void EnsureRendered(this Window window)
        {
            bool isClosed = false;

            void OnClosed(object s, EventArgs e)
            {
                isClosed = true;
                window.Closed -= OnClosed;
            }

            void OnSourceInitialized(object s, EventArgs e)
            {
                window.SourceInitialized -= OnSourceInitialized;
                SetDwmHidden(window, true);
            }

            async void OnContentRendered(object s, EventArgs e)
            {
                window.ContentRendered -= OnContentRendered;
                await Task.Delay(300);

                if (!isClosed)
                {
                    SetDwmHidden(window, false);
                }

                window.Closed -= OnClosed;
            }

            window.Closed += OnClosed;
            window.SourceInitialized += OnSourceInitialized;
            window.ContentRendered += OnContentRendered;
        }

        private static void SetDwmHidden(Window window, bool hidden)
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            int value = hidden ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DWMWA_CLOAK, ref value, sizeof(int));
        }
    }
}