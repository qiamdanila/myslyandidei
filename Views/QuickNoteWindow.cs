using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using myslyandidei.Core;
using myslyandidei.Data;
using myslyandidei.ViewModels;

namespace myslyandidei.Views;

public sealed record QuickOptions(bool Background = true, string Key = "N", bool Control = true,
    bool Alt = true, bool Shift = false, bool Topmost = true);
public sealed record QuickBounds(int Left, int Top, int Width, int Height, int LayoutVersion = 0, bool UseDefaultHeight = false);

internal sealed partial class QuickNoteWindow : Window
{
    private const int CurrentLayoutVersion = 2;
    private readonly MainWindow _main;
    private readonly SqliteNotebookStore _store;
    private readonly RecoveryDraft _draft;
    private readonly NotebookViewModel _notebook;
    private readonly double _defaultHeight;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(520) };
    private Note? _note;
    private bool _dirty;
    private bool _loading;
    private bool _exiting;
    private bool _boundsRestored;
    private double? _appliedDefaultHeight;
    private HwndSource? _source;
    private (int Width, int Height, int Diameter) _appliedRegion;

    internal QuickNoteWindow(MainWindow main, SqliteNotebookStore store, RecoveryDraft draft, NotebookViewModel notebook)
    {
        _main = main; _store = store; _draft = draft; _notebook = notebook;
        InitializeComponent();
        _defaultHeight = Height;
        Icon = main.Icon;
        Loaded += (_, _) => UpdatePin();
        InputBindings.Add(new KeyBinding(new ActionCommand(_ => SaveAndClose()), Key.Enter, ModifierKeys.Control));
        PreviewKeyDown += (_, args) =>
        {
            if (args.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.Control) return;
            args.Handled = true;
            SaveAndClose();
        };
        TitleBox.TextChanged += (_, _) => Changed();
        BodyBox.TextChanged += (_, _) => Changed();
        _timer.Tick += (_, _) => { _timer.Stop(); if (!Commit()) _timer.Start(); };
        SourceInitialized += (_, _) =>
        {
            _source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            _source?.AddHook(HitTestChrome);
            if (_source is { } source)
            {
                const uint FrameChangedWithoutMoving = 0x37;
                SetWindowPos(source.Handle, 0, 0, 0, 0, 0, FrameChangedWithoutMoving);
            }
        };
        ContentRendered += (_, _) => ApplyWindowRegion();
        SizeChanged += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, ApplyWindowRegion);
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, ApplyWindowRegion);
        Closed += (_, _) => _source?.RemoveHook(HitTestChrome);
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized) Commit(); };
        Closing += (_, args) =>
        {
            if (_exiting) return;
            args.Cancel = true;
            if (Commit()) { SaveBounds(); Hide(); }
        };
    }

    private void ApplyWindowRegion()
    {
        if (!IsVisible || _source is not { Handle: not 0 } source || !GetWindowRect(source.Handle, out var rect))
            return;
        var dpi = VisualTreeHelper.GetDpi(this);
        var size = (Width: rect.Right - rect.Left, Height: rect.Bottom - rect.Top,
            Diameter: (int)Math.Round(44 * dpi.DpiScaleX));
        if (size == _appliedRegion || size.Width <= 0 || size.Height <= 0)
            return;

        var region = CreateRoundRectRgn(0, 0, size.Width, size.Height, size.Diameter, size.Diameter);
        if (region == 0)
            return;
        _appliedRegion = size;
        // Windows takes ownership only after SetWindowRgn succeeds.
        if (SetWindowRgn(source.Handle, region, true) == 0)
        {
            _appliedRegion = default;
            DeleteObject(region);
        }
    }

    private nint HitTestChrome(nint hwnd, int message, nint wparam, nint lparam, ref bool handled)
    {
        const int WmNcCalcSize = 0x0083;
        if (message == WmNcCalcSize)
        {
            handled = true;
            return 0;
        }

        const int WmNcHitTest = 0x0084;
        if (message != WmNcHitTest || QuickSurface.ActualWidth <= 0 || !QuickSurface.IsVisible)
            return 0;
        var point = QuickSurface.PointFromScreen(new Point((short)(long)lparam, (short)((long)lparam >> 16)));
        var width = QuickSurface.ActualWidth;
        var height = QuickSurface.ActualHeight;
        if (!new Rect(0, 0, width, height).Contains(point))
            return 0;

        const double edge = 6;
        if (WindowState == WindowState.Normal)
        {
            var left = point.X < edge;
            var right = point.X > width - edge;
            var top = point.Y < edge;
            var bottom = point.Y > height - edge;
            if (left || right || top || bottom)
            {
                handled = true;
                if (top) return left ? 13 : right ? 14 : 12;
                if (bottom) return left ? 16 : right ? 17 : 15;
                return left ? 10 : 11;
            }
        }

        if (point.Y >= 53 || InButton(PinButton, point) || InButton(CloseButton, point))
            return 0;
        handled = true;
        return 2;
    }

    private bool InButton(FrameworkElement button, Point point) =>
        button.TransformToAncestor(QuickSurface).TransformBounds(new Rect(button.RenderSize)).Contains(point);

    private void CloseQuick(object sender, RoutedEventArgs e) => Close();

    private void OpenInNotebook(object sender, RoutedEventArgs e) => Transfer();

    private void SaveQuick(object sender, RoutedEventArgs e) => SaveAndClose();

    private void TogglePin(object sender, RoutedEventArgs e)
    {
        Topmost = !Topmost;
        UpdatePin();
        _main.UpdateQuickPin(Topmost);
    }

    private void UpdatePin()
    {
        var title = Topmost ? "Открепить от верхнего слоя" : "Закрепить поверх окон";
        PinButton.ToolTip = title;
        System.Windows.Automation.AutomationProperties.SetName(PinButton, title);
        if (Topmost) PinButton.SetResourceReference(BackgroundProperty, "AccentBrush");
        else PinButton.ClearValue(BackgroundProperty);
    }

    private void ShowSaveStatus(string text, bool error = false)
    {
        SaveStatus.Text = text;
        var color = error ? "ErrorBrush" : "MutedBrush";
        SaveStatus.SetResourceReference(ForegroundProperty, color);
        StatusDot.SetResourceReference(Shape.FillProperty, color);
    }

    internal void SaveAndClose()
    {
        if (Commit()) ResetEditor();
    }

    internal void Present()
    {
        Show();
        if (!_boundsRestored)
        {
            _boundsRestored = true;
            RestoreSavedBounds();
        }
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        BodyBox.Focus();
        ApplyWindowRegion();
    }

    private void Changed()
    {
        if (_loading || _note is null && string.IsNullOrWhiteSpace(TitleBox.Text) && string.IsNullOrWhiteSpace(BodyBox.Text))
            return;
        var current = _note ?? Note.Create();
        var now = DateTimeOffset.UtcNow;
        _note = current with { Title = TitleBox.Text, PlainText = BodyBox.Text,
            Updated = now > current.Updated ? now : current.Updated.AddTicks(1) };
        _dirty = true;
        TryStorage(() => { _draft.Write(_note); ShowSaveStatus("Сохранение…"); });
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
            ShowSaveStatus("Автосохранение · сохранено");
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
        TitleBox.Clear();
        BodyBox.Clear();
        ShowSaveStatus("Автосохранение включено");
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
        { ShowSaveStatus(error.Message, error: true); return false; }
    }

    private void RestoreSavedBounds()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (!GetWindowRect(handle, out var current))
            return;
        const uint WithoutActivationOrZOrder = 0x14;
        var saved = _store.ReadSetting<QuickBounds>("quick.bounds") is { Width: > 0, Height: > 0 } valid ? valid : null;
        var width = saved?.Width ?? (current.Right - current.Left);
        var currentHeight = current.Bottom - current.Top;
        var currentScreen = System.Windows.Forms.Screen.FromHandle(handle);
        var target = saved is null ? currentScreen : System.Windows.Forms.Screen.FromRectangle(
            new System.Drawing.Rectangle(saved.Left, saved.Top, saved.Width, saved.Height));
        var work = target.WorkingArea;
        width = Math.Min(width, work.Width);
        if (!Equals(currentScreen, target))
        {
            // Move onto the destination monitor before querying the window's effective DPI.
            SetWindowPos(handle, 0, work.Left, work.Top, width, Math.Min(currentHeight, work.Height), WithoutActivationOrZOrder);
        }

        var scale = WindowDpiScale(handle);
        var useDefaultHeight = saved is null || saved.LayoutVersion < CurrentLayoutVersion || saved.UseDefaultHeight;
        var desiredHeight = useDefaultHeight ? (int)Math.Round(_defaultHeight * scale) : saved!.Height;
        var height = Math.Min(desiredHeight, work.Height);
        MinHeight = Math.Min(MinHeight, Math.Floor(work.Height / scale));
        var x = Math.Clamp(saved?.Left ?? current.Left, work.Left, work.Right - width);
        var y = Math.Clamp(saved?.Top ?? (current.Top + (currentHeight - height) / 2), work.Top, work.Bottom - height);
        SetWindowPos(handle, 0, x, y, width, height, WithoutActivationOrZOrder);
        _appliedDefaultHeight = useDefaultHeight ? height / scale : null;
    }

    private double WindowDpiScale(nint handle) => GetDpiForWindow(handle) is > 0 and var dpi
        ? dpi / 96d : VisualTreeHelper.GetDpi(this).DpiScaleY;

    private void SaveBounds()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (WindowState == WindowState.Normal && handle != 0 && GetWindowRect(handle, out var r))
        {
            var height = r.Bottom - r.Top;
            var useDefaultHeight = _appliedDefaultHeight is { } applied && Math.Abs(applied - height / WindowDpiScale(handle)) < 2;
            TryStorage(() => _store.SaveSetting("quick.bounds",
                new QuickBounds(r.Left, r.Top, r.Right - r.Left, height, CurrentLayoutVersion, useDefaultHeight)));
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(nint hwnd, nint region, bool redraw);
    [DllImport("gdi32.dll")] private static extern nint CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint handle);
}
