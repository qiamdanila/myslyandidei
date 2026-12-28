using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Shell;
using System.Windows.Threading;
using myslyandidei.Core;
using myslyandidei.Data;
using myslyandidei.ViewModels;

namespace myslyandidei.Views;

public sealed record QuickOptions(bool Background = true, string Key = "N", bool Control = true,
    bool Alt = true, bool Shift = false, bool Topmost = true);
public sealed record QuickBounds(int Left, int Top, int Width, int Height);

internal sealed class QuickNoteWindow : Window
{
    private readonly MainWindow _main;
    private readonly SqliteNotebookStore _store;
    private readonly RecoveryDraft _draft;
    private readonly NotebookViewModel _notebook;
    private readonly TextBox _title = new() { MaxLength = 240, Margin = new Thickness(0, 0, 0, 10) };
    private readonly TextBox _body = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalContentAlignment = VerticalAlignment.Top,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MinHeight = 75 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Text = "Черновик" };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(520) };
    private Note? _note;
    private bool _dirty;
    private bool _loading;
    private bool _exiting;

    internal QuickNoteWindow(MainWindow main, SqliteNotebookStore store, RecoveryDraft draft, NotebookViewModel notebook)
    {
        _main = main; _store = store; _draft = draft; _notebook = notebook;
        Title = "Быстрая заметка";
        Width = 460; Height = 345; MinWidth = 410; MinHeight = 260;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 45, ResizeBorderThickness = new Thickness(6),
            CornerRadius = new CornerRadius(10), GlassFrameThickness = new Thickness(0)
        });
        Icon = main.Icon;
        SetResourceReference(BackgroundProperty, "BackgroundBrush");
        SetResourceReference(ForegroundProperty, "TextBrush");
        SetResourceReference(FontFamilyProperty, "InterfaceFont");
        var root = new DockPanel();
        Content = root;
        var header = new DockPanel { Height = 45, Margin = new Thickness(10, 4, 8, 0), LastChildFill = true };
        header.SetResourceReference(Panel.BackgroundProperty, "SidebarBrush");
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        Button HeaderButton(string glyph, string name, Action action)
        {
            var button = new Button { Content = glyph, ToolTip = name, Style = (Style)main.FindResource("IconButton"),
                VerticalAlignment = VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(button, name);
            WindowChrome.SetIsHitTestVisibleInChrome(button, true);
            button.Click += (_, _) => action();
            DockPanel.SetDock(button, Dock.Right);
            header.Children.Add(button);
            return button;
        }
        HeaderButton("\uE711", "Закрыть", Close);
        var pin = HeaderButton("\uE718", "Поверх окон", () => { Topmost = !Topmost; main.UpdateQuickPin(Topmost); });
        void PinState()
        {
            pin.ToolTip = Topmost ? "Открепить от верхнего слоя" : "Закрепить поверх окон";
            if (Topmost) pin.SetResourceReference(BackgroundProperty, "AccentBrush");
            else pin.ClearValue(BackgroundProperty);
        }
        pin.Click += (_, _) => PinState();
        Loaded += (_, _) => PinState();
        var brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(7, 0, 0, 0) };
        brand.Children.Add(new Image { Source = BrandVisual.Mark, Width = 23, Height = 23, Margin = new Thickness(0, 0, 8, 0) });
        brand.Children.Add(new TextBlock { Text = Title, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        header.Children.Add(brand);
        var top = new StackPanel { Margin = new Thickness(15, 11, 15, 0) };
        DockPanel.SetDock(top, Dock.Top);
        top.Children.Add(new TextBlock { Text = "Заголовок" });
        top.Children.Add(_title);
        top.Children.Add(new TextBlock { Text = "Текст заметки", Margin = new Thickness(0, 0, 0, 4) });
        root.Children.Add(top);
        var bottom = new StackPanel { Margin = new Thickness(15, 9, 15, 13) };
        DockPanel.SetDock(bottom, Dock.Bottom);
        bottom.Children.Add(_status);
        _status.Margin = new Thickness(1, 0, 0, 5);
        _status.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        var open = new Button { Content = "Открыть в блокноте" };
        open.Click += (_, _) => Transfer();
        actions.Children.Add(open);
        var save = new Button { Content = "Сохранить и закрыть", Style = (Style)main.FindResource("PrimaryButton"),
            ToolTip = "Ctrl+Enter", Margin = new Thickness(5, 0, 0, 0) };
        save.Click += (_, _) => SaveAndClose();
        actions.Children.Add(save);
        bottom.Children.Add(actions);
        root.Children.Add(bottom);
        _body.Margin = new Thickness(15, 0, 15, 0);
        root.Children.Add(_body);
        InputBindings.Add(new KeyBinding(new ActionCommand(_ => SaveAndClose()), Key.Enter, ModifierKeys.Control));
        PreviewKeyDown += (_, args) =>
        {
            if (args.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.Control) return;
            args.Handled = true;
            SaveAndClose();
        };
        _title.TextChanged += (_, _) => Changed();
        _body.TextChanged += (_, _) => Changed();
        _timer.Tick += (_, _) => { _timer.Stop(); if (!Commit()) _timer.Start(); };
        SourceInitialized += (_, _) => RestoreSavedBounds();
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized) Commit(); };
        Closing += (_, args) =>
        {
            if (_exiting) return;
            args.Cancel = true;
            if (Commit()) { SaveBounds(); Hide(); }
        };
    }

    internal void SaveAndClose()
    {
        if (Commit()) ResetEditor();
    }

    internal void Present()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        _body.Focus();
    }

    private void Changed()
    {
        if (_loading || _note is null && string.IsNullOrWhiteSpace(_title.Text) && string.IsNullOrWhiteSpace(_body.Text))
            return;
        var current = _note ?? Note.Create();
        var now = DateTimeOffset.UtcNow;
        _note = current with { Title = _title.Text, PlainText = _body.Text,
            Updated = now > current.Updated ? now : current.Updated.AddTicks(1) };
        _dirty = true;
        TryStorage(() => { _draft.Write(_note); _status.Text = "Сохранение…"; });
        _timer.Stop();
        _timer.Start();
    }

    internal bool Commit()
    {
        if (!_dirty || _note is null) return true;
        return TryStorage(() =>
        {
            _store.Save(_note);
            _draft.Clear();
            _dirty = false;
            _notebook.ReceiveQuickNote(_note, open: false);
            _status.Text = "Сохранено";
        });
    }

    private void Transfer()
    {
        if (_note is null || !Commit() || !_notebook.ReceiveQuickNote(_note, open: true)) return;
        ResetEditor();
        _main.ShowNotebook();
    }

    internal bool ReleaseForMainEditor(Guid id)
    {
        if (_note?.Id != id) return true;
        if (!Commit()) return false;
        ResetEditor();
        return true;
    }

    private void ResetEditor()
    {
        _loading = true;
        _note = null;
        _title.Clear();
        _body.Clear();
        _status.Text = "Черновик";
        _loading = false;
        SaveBounds();
        Hide();
    }

    internal bool Finish()
    {
        if (!Commit()) return false;
        _timer.Stop();
        SaveBounds();
        _exiting = true;
        Close();
        return true;
    }

    private bool TryStorage(Action operation)
    {
        try { operation(); return true; }
        catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException or System.Data.Common.DbException)
        { _status.Text = error.Message; return false; }
    }

    private void RestoreSavedBounds()
    {
        if (_store.ReadSetting<QuickBounds>("quick.bounds") is not { Width: > 0, Height: > 0 } saved)
            return;
        var rect = new System.Drawing.Rectangle(saved.Left, saved.Top, saved.Width, saved.Height);
        var work = System.Windows.Forms.Screen.FromRectangle(rect).WorkingArea;
        var width = Math.Clamp(rect.Width, Math.Min(350, work.Width), work.Width);
        var height = Math.Clamp(rect.Height, Math.Min(230, work.Height), work.Height);
        var x = Math.Clamp(rect.X, work.Left, work.Right - width);
        var y = Math.Clamp(rect.Y, work.Top, work.Bottom - height);
        SetWindowPos(new WindowInteropHelper(this).Handle, 0, x, y, width, height, 0x14);
    }

    private void SaveBounds()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (WindowState == WindowState.Normal && handle != 0 && GetWindowRect(handle, out var r))
            TryStorage(() => _store.SaveSetting("quick.bounds", new QuickBounds(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top)));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
}
