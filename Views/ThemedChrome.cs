using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace myslyandidei.Views;

internal static class ThemedChrome
{
    internal static void Attach(Window window)
    {
        var background = DependencyPropertyDescriptor.FromProperty(Window.BackgroundProperty, typeof(Window));
        var foreground = DependencyPropertyDescriptor.FromProperty(Window.ForegroundProperty, typeof(Window));
        void Update(object? sender, EventArgs e)
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == 0) return;
            int dark = 1;
            SetAttribute(hwnd, 20, ref dark, 4);
            if (window.Background is SolidColorBrush surface)
            {
                var color = ColorRef(surface.Color);
                SetAttribute(hwnd, 35, ref color, 4);
            }
            if (window.Foreground is SolidColorBrush text)
            {
                var color = ColorRef(text.Color);
                SetAttribute(hwnd, 36, ref color, 4);
            }
        }
        window.SourceInitialized += Update;
        background.AddValueChanged(window, Update);
        foreground.AddValueChanged(window, Update);
        window.Closed += (_, _) =>
        {
            background.RemoveValueChanged(window, Update);
            foreground.RemoveValueChanged(window, Update);
        };
    }

    private static int ColorRef(Color color) => color.R | color.G << 8 | color.B << 16;

    [DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute")]
    private static extern int SetAttribute(nint hwnd, int attribute, ref int value, int size);
}
