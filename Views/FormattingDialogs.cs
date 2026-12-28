using System.Globalization;
using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace myslyandidei.Views;

internal static class FormattingDialogs
{
    internal static readonly string[] FontsByName = Fonts.SystemFontFamilies.Select(font => font.Source)
        .Distinct(StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();

    internal static ComboBox FontPicker(string current)
    {
        var picker = new ComboBox
        {
            Style = (Style)Application.Current.FindResource("EditorCombo"),
            ItemsSource = new ListCollectionView((IList)FontsByName), SelectedItem = current,
            IsEditable = true, IsTextSearchEnabled = false, StaysOpenOnEdit = true,
            MaxDropDownHeight = 370, Margin = new Thickness(0, 3, 0, 9)
        };
        var label = new FrameworkElementFactory(typeof(TextBlock));
        label.SetBinding(TextBlock.TextProperty, new Binding());
        label.SetBinding(TextBlock.FontFamilyProperty, new Binding());
        picker.ItemTemplate = new DataTemplate { VisualTree = label };
        picker.Loaded += (_, _) =>
        {
            if (picker.Template.FindName("PART_EditableTextBox", picker) is not TextBox input) return;
            var view = (ListCollectionView)picker.ItemsSource;
            var filtering = false;
            input.TextChanged += (_, _) =>
            {
                if (filtering || !input.IsKeyboardFocused || Array.IndexOf(FontsByName, input.Text) >= 0) return;
                var query = input.Text;
                var caret = input.CaretIndex;
                filtering = true;
                view.Filter = item => item is string name && name.Contains(query.Trim(), StringComparison.CurrentCultureIgnoreCase);
                picker.IsDropDownOpen = query.Length > 0;
                input.Text = query;
                input.CaretIndex = Math.Min(caret, query.Length);
                filtering = false;
            };
            picker.DropDownClosed += (_, _) => picker.Dispatcher.BeginInvoke(() =>
            {
                if (picker.IsDropDownOpen) return;
                var text = input.Text;
                filtering = true;
                view.Filter = null;
                input.Text = text;
                filtering = false;
            });
        };
        return picker;
    }

    internal static Window Dialog(Window owner, string title, Panel content, double width = 430)
    {
        var window = new Window
        {
            Owner = owner, Title = title, ShowInTaskbar = false, Width = width, Icon = owner.Icon,
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, FontSize = 14, Content = content
        };
        window.SetResourceReference(Window.FontFamilyProperty, "InterfaceFont");
        window.SetResourceReference(Window.BackgroundProperty, "SidebarBrush");
        window.SetResourceReference(Window.ForegroundProperty, "TextBrush");
        ThemedChrome.Attach(window);
        return window;
    }

    internal static Button AddActions(Panel panel, Window dialog, string submit = "Применить")
    {
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(new Button { Content = "Отмена", IsCancel = true, Margin = new Thickness(0, 0, 8, 0) });
        var accept = new Button { Content = submit, IsDefault = true, Style = (Style)Application.Current.FindResource("PrimaryButton") };
        buttons.Children.Add(accept);
        panel.Children.Add(buttons);
        return accept;
    }

    internal static (string Family, double Size, bool Default)? PickFont(Window owner, string current, double size,
        string defaultFont, double defaultSize)
    {
        var content = new StackPanel { Margin = new Thickness(22) };
        var dialog = Dialog(owner, "Шрифт заметки", content);
        content.Children.Add(new TextBlock { Text = "Шрифт Windows" });
        var fonts = FontPicker(current);
        content.Children.Add(fonts);
        content.Children.Add(new TextBlock { Text = "Размер, пт" });
        var fontSize = new TextBox { Text = (size * .75).ToString("0.##", CultureInfo.CurrentCulture), Margin = new Thickness(0, 3, 0, 9) };
        content.Children.Add(fontSize);
        var preview = new TextBlock { Text = "Мысли, идеи и заметки", TextWrapping = TextWrapping.Wrap, MinHeight = 42 };
        content.Children.Add(preview);
        var noteDefault = new CheckBox { Content = "Использовать по умолчанию для этой заметки", Margin = new Thickness(0, 8, 0, 0) };
        noteDefault.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        content.Children.Add(noteDefault);
        var apply = AddActions(content, dialog);
        double selectedSize = size;
        void Preview()
        {
            var valid = double.TryParse(fontSize.Text, out var points) && points is >= 6 and <= 72;
            if (valid)
                selectedSize = points / .75;
            var match = SelectedFont(fonts);
            apply.IsEnabled = valid && match is not null;
            preview.FontFamily = new FontFamily(match ?? defaultFont);
            preview.FontSize = valid ? Math.Min(selectedSize, 54) : defaultSize;
        }
        fonts.SelectionChanged += (_, _) => Preview();
        fonts.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler((_, _) => Preview()));
        fontSize.TextChanged += (_, _) => Preview();
        apply.Click += (_, _) => dialog.DialogResult = true;
        Preview();
        return dialog.ShowDialog() == true
            ? (SelectedFont(fonts) ?? defaultFont, selectedSize, noteDefault.IsChecked == true)
            : null;
    }

    internal static string? SelectedFont(ComboBox picker) => FontsByName.FirstOrDefault(name =>
        string.Equals(name, picker.Text.Trim(), StringComparison.CurrentCultureIgnoreCase));

    internal static SolidColorBrush? PickColor(Window owner, string title, string initial)
    {
        var content = new StackPanel { Margin = new Thickness(22) };
        var dialog = Dialog(owner, title, content);
        var swatches = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        var input = new TextBox { Text = initial, MaxLength = 7 };
        foreach (var color in new[] { "#EAE3ED", "#BEA4D9", "#F2ADC1", "#B6D7AE", "#ABCDF0", "#F0D396", "#72527B", "#4D633E", "#384F75" })
        {
            var swatch = new Button { Content = new Border { Background = ParseColor(color), Width = 17, Height = 17 },
                Padding = new Thickness(6), ToolTip = color };
            swatch.Click += (_, _) => input.Text = color;
            swatches.Children.Add(swatch);
        }
        content.Children.Add(swatches);
        content.Children.Add(new TextBlock { Text = "Цвет в формате #RRGGBB", Margin = new Thickness(0, 0, 0, 5) });
        content.Children.Add(input);
        var accept = AddActions(content, dialog);
        input.TextChanged += (_, _) => accept.IsEnabled = ParseColor(input.Text) is not null;
        accept.Click += (_, _) => dialog.DialogResult = true;
        return dialog.ShowDialog() == true ? ParseColor(input.Text) : null;
    }

    internal static SolidColorBrush? ParseColor(string? text)
    {
        if (text is null || text.Length != 7 || text[0] != '#' ||
            !uint.TryParse(text.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
            return null;
        return new SolidColorBrush(Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value));
    }
}
