using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using myslyandidei.Data;

namespace myslyandidei.Views;

public sealed record AppearanceSettings(string Name, string Background, string Sidebar, string Editor, string Accent,
    string Text, string InterfaceFont = "Segoe UI", string NoteFont = "Segoe UI", double NotePoints = 11.25, int Density = 1)
{
    public static readonly AppearanceSettings[] Presets =
    [
        new("Original Lavender", "#25182C", "#2D2133", "#342D38", "#574461", "#EAE3ED"),
        new("Graphite", "#1D2023", "#272B2F", "#303438", "#505B65", "#E9EDF0"),
        new("Midnight Lavender", "#1C132A", "#271B37", "#322641", "#594478", "#F0E7F6"),
        new("Soft Rose", "#2C2029", "#372831", "#42323B", "#674956", "#F5E7EB"),
        new("Sage", "#202923", "#27352D", "#334138", "#495F50", "#E3EEE4")
    ];

    public void Apply()
    {
        var resources = Application.Current.Resources;
        var original = this == Presets[0];
        var text = FormattingDialogs.ParseColor(Text)!.Color;
        var editor = FormattingDialogs.ParseColor(Editor)!.Color;
        var accent = FormattingDialogs.ParseColor(Accent)!.Color;
        resources["BackgroundBrush"] = FormattingDialogs.ParseColor(Background)!;
        resources["SidebarBrush"] = FormattingDialogs.ParseColor(Sidebar)!;
        resources["PanelBrush"] = FormattingDialogs.ParseColor(Editor)!;
        resources["AccentBrush"] = FormattingDialogs.ParseColor(Accent)!;
        resources["TextBrush"] = new SolidColorBrush(text);
        resources["MutedBrush"] = original ? FormattingDialogs.ParseColor("#A995B5")! : new SolidColorBrush(Mix(text, editor, .18));
        resources["LineBrush"] = original ? FormattingDialogs.ParseColor("#4A3A51")! : new SolidColorBrush(Mix(editor, text, .16));
        resources["PrimaryBrush"] = original ? FormattingDialogs.ParseColor("#735783")! : new SolidColorBrush(accent);
        resources["ErrorBrush"] = FormattingDialogs.ParseColor(Luminance(editor) > .40 ? "#8A2432" : "#F3A5AE")!;
        resources["PanelShadowColor"] = original ? Color.FromRgb(33, 20, 38) :
            Mix(FormattingDialogs.ParseColor(Background)!.Color, Colors.Black, .35);
        resources["InterfaceFont"] = new FontFamily(InterfaceFont);
        resources["DefaultNoteFont"] = new FontFamily(NoteFont);
        resources["DefaultNoteSize"] = NotePoints / .75;
        var vertical = Density switch { 0 => 6, 2 => 16, _ => 11 };
        resources["NoteCardPadding"] = new Thickness(13, vertical, 13, vertical);
    }

    public bool IsReadable()
    {
        if (FormattingDialogs.ParseColor(Text) is not { } text || NotePoints is < 6 or > 72 || !double.IsFinite(NotePoints))
            return false;
        var foreground = Luminance(text.Color);
        return new[] { Background, Sidebar, Editor, Accent }.All(hex =>
        {
            if (FormattingDialogs.ParseColor(hex) is not { } brush)
                return false;
            var surface = Luminance(brush.Color);
            return (Math.Max(surface, foreground) + .05) / (Math.Min(surface, foreground) + .05) >= 4.5;
        });
    }

    private static Color Mix(Color a, Color b, double amount) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * amount), (byte)(a.G + (b.G - a.G) * amount), (byte)(a.B + (b.B - a.B) * amount));

    private static double Luminance(Color color)
    {
        static double Channel(byte value)
        {
            var x = value / 255d;
            return x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4);
        }
        return .2126 * Channel(color.R) + .7152 * Channel(color.G) + .0722 * Channel(color.B);
    }
}

internal static class AppearanceDialog
{
    internal static void Show(Window owner, SqliteNotebookStore store)
    {
        var original = store.ReadSetting<AppearanceSettings>("appearance") ?? AppearanceSettings.Presets[0];
        var content = new StackPanel { Margin = new Thickness(22) };
        var dialog = FormattingDialogs.Dialog(owner, "Оформление", content, 475);
        var theme = new ComboBox
        {
            Style = (Style)owner.FindResource("EditorCombo"), ItemsSource = AppearanceSettings.Presets.Select(x => x.Name).Append("Своя тема"),
            SelectedItem = original.Name
        };
        content.Children.Add(theme);
        var colorFields = new List<TextBox>();
        foreach (var label in new[] { "Фон", "Боковая панель", "Редактор", "Акцент", "Текст" })
        {
            var row = new DockPanel { Margin = new Thickness(0, 5, 0, 0) };
            var input = new TextBox { MaxLength = 7, Width = 90 };
            DockPanel.SetDock(input, Dock.Right);
            row.Children.Add(input);
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            content.Children.Add(row);
            colorFields.Add(input);
        }
        content.Children.Add(new TextBlock { Text = "Шрифт интерфейса", Margin = new Thickness(0, 9, 0, 0) });
        var uiFont = FormattingDialogs.FontPicker(original.InterfaceFont);
        content.Children.Add(uiFont);
        content.Children.Add(new TextBlock { Text = "Шрифт заметок по умолчанию" });
        var noteFont = FormattingDialogs.FontPicker(original.NoteFont);
        content.Children.Add(noteFont);
        content.Children.Add(new TextBlock { Text = "Размер текста, пт" });
        var size = new TextBox();
        content.Children.Add(size);
        content.Children.Add(new TextBlock { Text = "Плотность списка", Margin = new Thickness(0, 6, 0, 2) });
        var density = new ComboBox
        {
            Style = (Style)owner.FindResource("EditorCombo"), ItemsSource = new[] { "Компактная", "Обычная", "Свободная" },
            SelectedIndex = original.Density
        };
        content.Children.Add(density);
        var reset = new Button { Content = "Восстановить оригинальную тему", HorizontalAlignment = HorizontalAlignment.Left };
        content.Children.Add(reset);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        status.SetResourceReference(TextBlock.ForegroundProperty, "ErrorBrush");
        content.Children.Add(status);
        var save = FormattingDialogs.AddActions(content, dialog, "Сохранить");
        var updating = false;
        AppearanceSettings? pending = null;
        void Preview()
        {
            if (updating) return;
            var validSize = double.TryParse(size.Text, out var points);
            var custom = new AppearanceSettings(theme.SelectedItem as string ?? "Своя тема",
                colorFields[0].Text, colorFields[1].Text, colorFields[2].Text, colorFields[3].Text, colorFields[4].Text,
                FormattingDialogs.SelectedFont(uiFont) ?? original.InterfaceFont,
                FormattingDialogs.SelectedFont(noteFont) ?? original.NoteFont, points, density.SelectedIndex);
            pending = validSize && custom.IsReadable() ? custom : null;
            save.IsEnabled = pending is not null;
            status.Text = pending is null ? "Введите цвета #RRGGBB, размер 6–72 пт и обеспечьте контраст текста не менее 4,5:1." : "";
            pending?.Apply();
        }
        void Fill(AppearanceSettings value)
        {
            updating = true;
            theme.SelectedItem = value.Name;
            var colors = new[] { value.Background, value.Sidebar, value.Editor, value.Accent, value.Text };
            for (var index = 0; index < colors.Length; index++) colorFields[index].Text = colors[index];
            uiFont.SelectedItem = value.InterfaceFont;
            noteFont.SelectedItem = value.NoteFont;
            size.Text = value.NotePoints.ToString();
            density.SelectedIndex = value.Density;
            updating = false;
            Preview();
        }
        foreach (var field in colorFields)
            field.TextChanged += (_, _) =>
            {
                if (updating) return;
                theme.SelectedItem = "Своя тема";
                Preview();
            };
        theme.SelectionChanged += (_, _) =>
        {
            if (!updating && AppearanceSettings.Presets.FirstOrDefault(x => x.Name == theme.SelectedItem as string) is { } preset)
                Fill(preset with { InterfaceFont = uiFont.SelectedItem as string ?? "Segoe UI", NoteFont = noteFont.SelectedItem as string ?? "Segoe UI",
                    NotePoints = double.TryParse(size.Text, out var points) ? points : 11.25, Density = density.SelectedIndex });
        };
        uiFont.SelectionChanged += (_, _) => Preview();
        noteFont.SelectionChanged += (_, _) => Preview();
        size.TextChanged += (_, _) => Preview();
        density.SelectionChanged += (_, _) => Preview();
        reset.Click += (_, _) => Fill(AppearanceSettings.Presets[0]);
        save.Click += (_, _) =>
        {
            if (pending is null) return;
            try { store.SaveSetting("appearance", pending); dialog.DialogResult = true; }
            catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException or System.Data.Common.DbException)
            { status.Text = error.Message; }
        };
        Fill(original);
        if (dialog.ShowDialog() != true)
            original.Apply();
    }
}
