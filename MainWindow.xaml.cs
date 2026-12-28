using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using myslyandidei.ViewModels;

namespace myslyandidei;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(520) };
    private NotebookViewModel? _notebook;

    public MainWindow()
    {
        InitializeComponent();
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            if (_notebook?.Flush() == false)
            {
                _saveTimer.Interval = TimeSpan.FromSeconds(4);
                _saveTimer.Start();
            }
        };
    }

    public void Attach(NotebookViewModel notebook)
    {
        _notebook = notebook;
        DataContext = notebook;
        notebook.DraftChanged += ScheduleSave;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        int dark = 1;
        DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
        int caption = 0x2C1825;
        DwmSetWindowAttribute(handle, 35, ref caption, sizeof(int));
        int text = 0xEDE3EA;
        DwmSetWindowAttribute(handle, 36, ref text, sizeof(int));
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel)
            return;
        if (_notebook?.Flush() == false)
        {
            e.Cancel = true;
            return;
        }
        if (!ClosePersonalWindow())
        {
            e.Cancel = true;
            return;
        }
        _saveTimer.Stop();
        if (_notebook is not null)
            _notebook.DraftChanged -= ScheduleSave;
    }

    private void ScheduleSave()
    {
        _saveTimer.Stop();
        _saveTimer.Interval = TimeSpan.FromMilliseconds(520);
        _saveTimer.Start();
    }

    private void OpenGroupMenu(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
}
