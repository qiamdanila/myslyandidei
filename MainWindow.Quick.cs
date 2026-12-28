using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using myslyandidei.Data;
using myslyandidei.Views;
using Forms = System.Windows.Forms;

namespace myslyandidei;

public partial class MainWindow
{
    private const int HotkeyId = 0x4D4E;
    private HwndSource? _quickSource;
    private QuickNoteWindow? _quick;
    private QuickOptions _quickOptions = new();
    private RecoveryDraft? _quickDraft;
    private Forms.NotifyIcon? _tray;
    private System.Drawing.Icon? _trayIcon;
    private bool _hotkeyRegistered;
    private bool _quit;

    private void StartQuickServices()
    {
        _quickSource = PresentationSource.FromVisual(this) as HwndSource;
        _quickSource?.AddHook(QuickMessage);
        if (!RegisterQuick(_quickOptions))
            _notebook?.ShowStatus("Горячая клавиша быстрой заметки занята. Измените её в меню «Быстрая заметка».", true);
        SetTray();
    }

    private void SetTray()
    {
        if (!_quickOptions.Background)
        {
            _tray?.ContextMenuStrip?.Dispose();
            _tray?.Dispose();
            _tray = null;
            return;
        }
        if (_tray is not null) return;
        var uri = new Uri("pack://application:,,,/myslyandidei;component/Assets/myslyandidei.ico");
        using var ico = Application.GetResourceStream(uri)!.Stream;
        using var source = new System.Drawing.Icon(ico, 32, 32);
        _trayIcon ??= (System.Drawing.Icon)source.Clone();
        var menu = new Forms.ContextMenuStrip();
        void Dispatch(Action action) => Dispatcher.BeginInvoke(action);
        menu.Items.Add("Открыть блокнот", null, (_, _) => Dispatch(ShowNotebook));
        menu.Items.Add("Быстрая заметка", null, (_, _) => Dispatch(PresentQuick));
        menu.Items.Add("Завершить приложение", null, (_, _) => Dispatch(Quit));
        _tray = new Forms.NotifyIcon { Icon = _trayIcon, Text = "мысли and идеи", ContextMenuStrip = menu, Visible = true };
        _tray.DoubleClick += (_, _) => Dispatch(ShowNotebook);
    }

    private nint QuickMessage(nint hwnd, int message, nint wparam, nint lparam, ref bool handled)
    {
        if (message == 0x0312 && wparam == HotkeyId)
        {
            handled = true;
            Dispatcher.BeginInvoke(PresentQuick);
        }
        return 0;
    }

    private bool RegisterQuick(QuickOptions options)
    {
        if (_quickSource is null || !Enum.TryParse<Key>(options.Key, out var key)) return false;
        var modifiers = 0x4000u | (options.Alt ? 1u : 0u) | (options.Control ? 2u : 0u) | (options.Shift ? 4u : 0u);
        _hotkeyRegistered = RegisterHotKey(_quickSource.Handle, HotkeyId, modifiers, (uint)KeyInterop.VirtualKeyFromKey(key));
        return _hotkeyRegistered;
    }

    private void ReleaseHotkey()
    {
        if (_hotkeyRegistered && _quickSource is { } source) UnregisterHotKey(source.Handle, HotkeyId);
        _hotkeyRegistered = false;
    }

    private void StopQuickServices()
    {
        ReleaseHotkey();
        _quickSource?.RemoveHook(QuickMessage);
        _tray?.ContextMenuStrip?.Dispose();
        _tray?.Dispose();
        _trayIcon?.Dispose();
    }

    private void OpenQuick(object sender, RoutedEventArgs e) => PresentQuick();

    private void PresentQuick()
    {
        if (PersonalStore is not { } store || _notebook is not { } notebook || _quickDraft is not { } draft) return;
        _quick ??= new QuickNoteWindow(this, store, draft, notebook) { Topmost = _quickOptions.Topmost };
        _quick.Present();
    }

    internal bool CommitQuick() => _quick?.Commit() != false;

    internal void ShowNotebook()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    internal void UpdateQuickPin(bool topmost)
    {
        _quickOptions = _quickOptions with { Topmost = topmost };
        PersonalAction(() => PersonalStore?.SaveSetting("quick.options", _quickOptions));
    }

    private bool ClosePersonalWindow()
    {
        if (PersonalStore is not null && _quickOptions.Background && !_quit)
        {
            if (CommitQuick()) Hide();
            return false;
        }
        return _quick?.Finish() != false;
    }

    private void QuitPersonal(object sender, RoutedEventArgs e) => Quit();
    private void Quit()
    {
        _quit = true;
        Close();
        _quit = false;
    }

    private void EditQuickSettings(object sender, RoutedEventArgs e)
    {
        if (PersonalStore is not { } store) return;
        var panel = new StackPanel { Margin = new Thickness(22) };
        var dialog = FormattingDialogs.Dialog(this, "Быстрые заметки", panel);
        panel.Children.Add(new TextBlock { Text = "Глобальная горячая клавиша" });
        var keys = new ComboBox { Style = (Style)FindResource("EditorCombo"),
            ItemsSource = Enumerable.Range('A', 26).Select(n => ((char)n).ToString()), SelectedItem = _quickOptions.Key };
        panel.Children.Add(keys);
        CheckBox AddCheck(string name, bool enabled)
        {
            var box = new CheckBox { Content = name, IsChecked = enabled,
                Foreground = (System.Windows.Media.Brush)FindResource("TextBrush"), Margin = new Thickness(0, 7, 0, 0) };
            panel.Children.Add(box);
            return box;
        }
        var control = AddCheck("Ctrl", _quickOptions.Control);
        var alt = AddCheck("Alt", _quickOptions.Alt);
        var shift = AddCheck("Shift", _quickOptions.Shift);
        var background = AddCheck("Продолжать работу в системном трее после закрытия окна", _quickOptions.Background);
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = (System.Windows.Media.Brush)FindResource("ErrorBrush") };
        panel.Children.Add(error);
        var save = FormattingDialogs.AddActions(panel, dialog, "Сохранить");
        save.Click += (_, _) =>
        {
            var next = _quickOptions with { Key = keys.SelectedItem as string ?? "N", Control = control.IsChecked == true,
                Alt = alt.IsChecked == true, Shift = shift.IsChecked == true, Background = background.IsChecked == true };
            if (!next.Control && !next.Alt)
            {
                error.Text = "Добавьте Ctrl или Alt к сочетанию.";
                return;
            }
            ReleaseHotkey();
            if (!RegisterQuick(next))
            {
                RegisterQuick(_quickOptions);
                error.Text = "Windows не приняла сочетание. Возможно, оно уже занято.";
                return;
            }
            try { store.SaveSetting("quick.options", next); }
            catch (Exception failure) when (failure is System.IO.IOException or System.Data.Common.DbException or UnauthorizedAccessException)
            {
                ReleaseHotkey();
                RegisterQuick(_quickOptions);
                error.Text = failure.Message;
                return;
            }
            _quickOptions = next;
            SetTray();
            dialog.DialogResult = true;
        };
        dialog.ShowDialog();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint hwnd, int id);
}
