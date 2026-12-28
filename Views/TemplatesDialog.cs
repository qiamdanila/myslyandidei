using System.Windows;
using System.Windows.Controls;
using myslyandidei.Core;
using myslyandidei.Data;
using myslyandidei.ViewModels;

namespace myslyandidei.Views;

internal static class TemplatesDialog
{
    internal static NoteTemplate? Choose(Window owner, SqliteNotebookStore store)
    {
        var panel = new StackPanel { Margin = new Thickness(22) };
        var window = FormattingDialogs.Dialog(owner, "Шаблоны заметок", panel, 510);
        var list = new ListBox { Height = 282, DisplayMemberPath = nameof(NoteTemplate.Name),
            Background = (System.Windows.Media.Brush)owner.FindResource("PanelBrush"),
            Foreground = (System.Windows.Media.Brush)owner.FindResource("TextBrush") };
        panel.Children.Add(list);
        void Refresh() { list.ItemsSource = NoteTemplate.BuiltIns.Concat(store.ReadTemplates()).ToArray(); list.SelectedIndex = 0; }
        var controls = new WrapPanel { Margin = new Thickness(0, 7, 0, 0) };
        panel.Children.Add(controls);
        var add = new Button { Content = "Новый шаблон" };
        var edit = new Button { Content = "Изменить" };
        var remove = new Button { Content = "Удалить" };
        foreach (var button in new[] { add, edit, remove }) controls.Children.Add(button);
        void Change(Action change)
        {
            try { change(); Refresh(); }
            catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException or System.Data.Common.DbException)
            { MessageBox.Show(window, error.Message, "Шаблоны", MessageBoxButton.OK, MessageBoxImage.Error); }
        }
        add.Click += (_, _) => { if (Edit(window, null) is { } t) Change(() => store.SaveTemplate(t)); };
        edit.Click += (_, _) => { if (list.SelectedItem is NoteTemplate old && Edit(window, old) is { } t) Change(() => store.SaveTemplate(t)); };
        remove.Click += (_, _) =>
        {
            if (list.SelectedItem is NoteTemplate t &&
                MessageBox.Show(window, $"Удалить шаблон «{t.Name}»?", "Шаблоны", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                Change(() => store.DeleteTemplate(t.Id));
        };
        list.SelectionChanged += (_, _) => edit.IsEnabled = remove.IsEnabled = list.SelectedItem is NoteTemplate { BuiltIn: false };
        var create = FormattingDialogs.AddActions(panel, window, "Создать заметку");
        create.Click += (_, _) => { if (list.SelectedItem is NoteTemplate) window.DialogResult = true; };
        Refresh();
        return window.ShowDialog() == true ? list.SelectedItem as NoteTemplate : null;
    }

    private static NoteTemplate? Edit(Window owner, NoteTemplate? original)
    {
        var panel = new DockPanel { Margin = new Thickness(16) };
        var window = FormattingDialogs.Dialog(owner, "Редактор шаблона", panel, 710);
        window.SizeToContent = SizeToContent.Manual;
        window.Height = 640;
        var top = new StackPanel();
        DockPanel.SetDock(top, Dock.Top);
        top.Children.Add(new TextBlock { Text = "Название шаблона" });
        var name = new TextBox { Text = original?.Name ?? "", MaxLength = 100 };
        top.Children.Add(name);
        panel.Children.Add(top);
        var bottom = new StackPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        panel.Children.Add(bottom);
        var model = new NoteEditor(original?.Populate(Note.Create()) ?? Note.Create(), [], _ => { });
        panel.Children.Add(new NoteEditorView { DataContext = model });
        var save = FormattingDialogs.AddActions(bottom, window, "Сохранить шаблон");
        save.IsEnabled = !string.IsNullOrWhiteSpace(name.Text);
        name.TextChanged += (_, _) => save.IsEnabled = !string.IsNullOrWhiteSpace(name.Text);
        save.Click += (_, _) => window.DialogResult = true;
        return window.ShowDialog() == true ? NoteTemplate.FromNote(name.Text.Trim(), model.Snapshot, original?.Id) : null;
    }
}
