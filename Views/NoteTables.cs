using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace myslyandidei.Views;

internal static class NoteTables
{
    internal static Table Create(IEnumerable<string[]> rows, int columns)
    {
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 5, 0, 8) };
        for (var index = 0; index < columns; index++) table.Columns.Add(new TableColumn());
        var group = new TableRowGroup();
        table.RowGroups.Add(group);
        foreach (var values in rows)
        {
            var row = new TableRow();
            for (var index = 0; index < columns; index++) row.Cells.Add(NewCell(index < values.Length ? values[index] : ""));
            group.Rows.Add(row);
        }
        return table;
    }

    internal static TableCell NewCell(string content = "") => new(new Paragraph(new Run(content)) { Margin = new Thickness(0) })
    {
        Padding = new Thickness(7, 4, 7, 4),
        BorderThickness = new Thickness(0, 0, 1, 1)
    };

    internal static T? Ancestor<T>(DependencyObject? element) where T : FrameworkContentElement
    {
        while (element is FrameworkContentElement part)
        {
            if (part is T match) return match;
            element = part.Parent;
        }
        return null;
    }

    internal static BlockCollection? Blocks(DependencyObject? parent) => parent switch
    {
        FlowDocument document => document.Blocks, Section section => section.Blocks,
        ListItem item => item.Blocks, TableCell cell => cell.Blocks, _ => null
    };
}

public partial class NoteEditorView
{
    private void EditTable(string action)
    {
        if (action != "table:insert") { ChangeTable(action); return; }
        if (Window.GetWindow(this) is not { } owner) return;
        var selected = Body.Selection.Start;
        var panel = new StackPanel { Margin = new Thickness(20) };
        var dialog = FormattingDialogs.Dialog(owner, "Вставить таблицу", panel, 360);
        panel.Children.Add(new TextBlock { Text = "Строки (1–40)" });
        var rows = new TextBox { Text = "3", Margin = new Thickness(0, 2, 0, 8) };
        panel.Children.Add(rows);
        panel.Children.Add(new TextBlock { Text = "Столбцы (1–12)" });
        var columns = new TextBox { Text = "2" };
        panel.Children.Add(columns);
        var add = FormattingDialogs.AddActions(panel, dialog, "Вставить");
        void Validate() => add.IsEnabled = int.TryParse(rows.Text, out var r) && r is >= 1 and <= 40 &&
            int.TryParse(columns.Text, out var c) && c is >= 1 and <= 12;
        rows.TextChanged += (_, _) => Validate();
        columns.TextChanged += (_, _) => Validate();
        add.Click += (_, _) => dialog.DialogResult = true;
        if (dialog.ShowDialog() != true) return;
        Body.Focus();
        Body.CaretPosition = selected;
        InsertTable(int.Parse(rows.Text), int.Parse(columns.Text));
    }

    internal void InsertTable(int rows, int columns)
    {
        var anchor = (Block?)NoteTables.Ancestor<Table>(Body.CaretPosition.Parent) ?? Body.CaretPosition.Paragraph;
        var blocks = NoteTables.Blocks(anchor?.Parent) ?? Body.Document.Blocks;
        var table = NoteTables.Create(Enumerable.Repeat(Array.Empty<string>(), rows), columns);
        Body.BeginChange();
        try
        {
            if (anchor is null) blocks.Add(table);
            else blocks.InsertAfter(anchor, table);
            if (table.NextBlock is null) blocks.Add(new Paragraph());
            Body.CaretPosition = table.RowGroups[0].Rows[0].Cells[0].ContentStart.GetInsertionPosition(LogicalDirection.Forward);
        }
        finally { Body.EndChange(); }
    }

    internal void ChangeTable(string action)
    {
        if (NoteTables.Ancestor<TableCell>(Body.Selection.Start.Parent) is not { Parent: TableRow row } cell ||
            row.Parent is not TableRowGroup group || group.Parent is not Table table) return;
        var column = row.Cells.IndexOf(cell);
        var index = group.Rows.IndexOf(row);
        var columns = row.Cells.Count;
        Body.BeginChange();
        try
        {
            if (action == "table:remove" || action == "table:row-remove" && group.Rows.Count == 1 ||
                action == "table:column-remove" && columns == 1)
            {
                var blocks = NoteTables.Blocks(table.Parent);
                var next = table.NextBlock?.ContentStart ?? table.PreviousBlock?.ContentEnd;
                blocks?.Remove(table);
                if (next is not null) Body.CaretPosition = next.GetInsertionPosition(LogicalDirection.Forward);
                return;
            }
            switch (action)
            {
                case "table:row-add":
                    if (group.Rows.Count >= 40) return;
                    var newRow = new TableRow();
                    for (int i = 0; i < columns; i++) newRow.Cells.Add(NoteTables.NewCell());
                    group.Rows.Insert(++index, newRow);
                    break;
                case "table:row-remove":
                    group.Rows.RemoveAt(index);
                    index = Math.Min(index, group.Rows.Count - 1);
                    break;
                case "table:column-add":
                    if (columns >= 12) return;
                    while (table.Columns.Count < columns) table.Columns.Add(new TableColumn());
                    table.Columns.Insert(++column, new TableColumn());
                    foreach (var item in table.RowGroups.SelectMany(part => part.Rows))
                        item.Cells.Insert(Math.Min(column, item.Cells.Count), NoteTables.NewCell());
                    break;
                case "table:column-remove":
                    if (column < table.Columns.Count) table.Columns.RemoveAt(column);
                    foreach (var item in table.RowGroups.SelectMany(part => part.Rows))
                        if (column < item.Cells.Count) item.Cells.RemoveAt(column);
                    column = Math.Min(column, columns - 2);
                    break;
            }
            Body.CaretPosition = group.Rows[index].Cells[column].ContentStart.GetInsertionPosition(LogicalDirection.Forward);
        }
        finally { Body.EndChange(); }
    }
}
