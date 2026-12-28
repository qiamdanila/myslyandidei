using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using myslyandidei.ViewModels;
using myslyandidei.Views;

namespace myslyandidei;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(520) };
    private NotebookViewModel? _notebook;

    public MainWindow()
    {
        InitializeComponent();
        ThemedChrome.Attach(this);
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

}
