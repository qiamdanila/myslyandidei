using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using myslyandidei.ViewModels;

namespace myslyandidei.Views;

public sealed class NotebookDialogs(Window owner) : INotebookDialogs
{
    public bool Confirm(string message) => MessageBox.Show(owner, message, "мысли and идеи", MessageBoxButton.YesNo,
        MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    public string? ChooseBackup()
    {
        var dialog = new SaveFileDialog
        {
            Title = "Сохранить резервную копию",
            FileName = $"notebook-{DateTime.Today:yyyy-MM-dd}.sqlite",
            DefaultExt = ".sqlite",
            Filter = "База SQLite (*.sqlite)|*.sqlite",
            AddExtension = true
        };
        return dialog.ShowDialog(owner) == true ? dialog.FileName : null;
    }

    public string? AskName(string title, string initial)
    {
        var dialog = new Window
        {
            Title = title, Owner = owner, ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, SizeToContent = SizeToContent.Height,
            Width = 400, FontSize = 14, FontFamily = new FontFamily("Segoe UI"),
            Background = (Brush)owner.FindResource("SidebarBrush")
        };
        var layout = new StackPanel { Margin = new Thickness(22) };
        layout.Children.Add(new TextBlock { Text = "Название", Margin = new Thickness(0, 0, 0, 8) });
        var input = new TextBox { Text = initial, MaxLength = 100, MinHeight = 38 };
        System.Windows.Automation.AutomationProperties.SetName(input, "Название");
        layout.Children.Add(input);
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 16, 0, 0)
        };
        var cancel = new Button { Content = "Отмена", IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
        var save = new Button
        {
            Content = "Сохранить", IsDefault = true, IsEnabled = !string.IsNullOrWhiteSpace(initial),
            Style = (Style)owner.FindResource("PrimaryButton")
        };
        input.TextChanged += (_, _) => save.IsEnabled = !string.IsNullOrWhiteSpace(input.Text);
        save.Click += (_, _) => dialog.DialogResult = true;
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        layout.Children.Add(buttons);
        dialog.Content = layout;
        dialog.Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
        return dialog.ShowDialog() == true ? input.Text : null;
    }
}
