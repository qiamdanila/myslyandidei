using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using myslyandidei.ViewModels;

namespace myslyandidei.Views;

public partial class NoteEditorView
{
    private (FlowDocument Document, TextPointer Start, TextPointer End)? _menuSelection;
    private (FlowDocument Document, TextPointer Start, TextPointer End) CurrentSelection() =>
        (Body.Document, Body.Selection.Start, Body.Selection.End);

    private void RestoreSelection((FlowDocument Document, TextPointer Start, TextPointer End) selection)
    {
        Body.Focus();
        if (Body.Document == selection.Document) Body.Selection.Select(selection.Start, selection.End);
    }

    private void ApplyDefaults(NoteEditor editor)
    {
        Body.Document.FontFamily = editor.Details.Font is { } family ? new FontFamily(family) : (FontFamily)FindResource("DefaultNoteFont");
        Body.Document.FontSize = editor.Details.FontSize ?? (double)FindResource("DefaultNoteSize");
    }

    private void ChooseFont(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is not { } window || DataContext is not NoteEditor editor)
            return;
        var savedSelection = CurrentSelection();
        var font = Body.Selection.GetPropertyValue(TextElement.FontFamilyProperty) as FontFamily;
        var size = Body.Selection.GetPropertyValue(TextElement.FontSizeProperty);
        var chosen = FormattingDialogs.PickFont(window, (font ?? Body.Document.FontFamily).Source,
            size is double selectedSize ? selectedSize : Body.Document.FontSize, Body.Document.FontFamily.Source, Body.Document.FontSize);
        RestoreSelection(savedSelection);
        if (chosen is not { } value)
            return;
        if (value.Default)
        {
            editor.SetDetails(editor.Details with { Font = value.Family, FontSize = value.Size });
            ApplyDefaults(editor);
        }
        Body.BeginChange();
        try
        {
            Body.Selection.ApplyPropertyValue(TextElement.FontFamilyProperty, new FontFamily(value.Family));
            Body.Selection.ApplyPropertyValue(TextElement.FontSizeProperty, value.Size);
        }
        finally { Body.EndChange(); }
    }

    private void OpenFormatMenu(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            _menuSelection = CurrentSelection();
            var inTable = NoteTables.Ancestor<TableCell>(Body.Selection.Start.Parent) is not null;
            foreach (var item in menu.Items.OfType<MenuItem>().SelectMany(group => group.Items.OfType<MenuItem>()))
                if (item.Tag is string tag && tag.StartsWith("table:", StringComparison.Ordinal) && tag != "table:insert")
                    item.IsEnabled = inTable;
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    private void Format(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string action })
            return;
        var savedSelection = _menuSelection ?? CurrentSelection();
        _menuSelection = null;
        if (action.StartsWith("table:", StringComparison.Ordinal))
        {
            RestoreSelection(savedSelection);
            EditTable(action);
            return;
        }
        if (action == "template" && DataContext is NoteEditor draft && Window.GetWindow(this) is MainWindow main &&
            main.PersonalStore is { } store)
        {
            main.PersonalAction(() =>
            {
                if (new NotebookDialogs(main).AskName("Сохранить как шаблон", draft.Snapshot.DisplayTitle) is { } name)
                    store.SaveTemplate(myslyandidei.Core.NoteTemplate.FromNote(name.Trim(), draft.Snapshot));
            });
            return;
        }
        if (action.StartsWith("accent:", StringComparison.Ordinal) && DataContext is NoteEditor model)
        {
            model.SetDetails(model.Details with { Accent = action.Length == 7 ? null : action[7..] });
            return;
        }
        Brush? color = null;
        if (action is "foreground" or "background")
        {
            if (Window.GetWindow(this) is not { } window)
                return;
            var brush = (SolidColorBrush)FindResource(action == "foreground" ? "TextBrush" : "AccentBrush");
            var initial = $"#{brush.Color.R:X2}{brush.Color.G:X2}{brush.Color.B:X2}";
            color = FormattingDialogs.PickColor(window, action == "foreground" ? "Цвет текста" : "Цвет выделения", initial);
            if (color is null)
            {
                RestoreSelection(savedSelection);
                return;
            }
        }

        RestoreSelection(savedSelection);
        if (action == "undo") { Body.Undo(); return; }
        if (action == "redo") { Body.Redo(); return; }

        var selection = Body.Selection;
        Body.BeginChange();
        try
        {
            switch (action)
            {
                case "h1" or "h2" or "h3":
                    selection.ApplyPropertyValue(TextElement.FontSizeProperty, action == "h1" ? 29d : action == "h2" ? 24d : 19d);
                    selection.ApplyPropertyValue(TextElement.FontWeightProperty, FontWeights.Bold);
                    break;
                case "strike":
                    var previous = selection.GetPropertyValue(Inline.TextDecorationsProperty) as TextDecorationCollection;
                    var decorations = previous?.CloneCurrentValue() ?? new TextDecorationCollection();
                    var strike = decorations.FirstOrDefault(item => item.Location == TextDecorationLocation.Strikethrough);
                    if (strike is null)
                        decorations.Add(TextDecorations.Strikethrough[0]);
                    else
                        decorations.Remove(strike);
                    selection.ApplyPropertyValue(Inline.TextDecorationsProperty, decorations);
                    break;
                case "foreground":
                    selection.ApplyPropertyValue(TextElement.ForegroundProperty, color!);
                    break;
                case "background":
                    selection.ApplyPropertyValue(TextElement.BackgroundProperty, color!);
                    break;
                case "left" or "center" or "right" or "justify":
                    selection.ApplyPropertyValue(Block.TextAlignmentProperty, action switch
                    {
                        "center" => TextAlignment.Center, "right" => TextAlignment.Right,
                        "justify" => TextAlignment.Justify, _ => TextAlignment.Left
                    });
                    break;
                case "natural" or "spaced" or "double":
                    var fontSize = selection.GetPropertyValue(TextElement.FontSizeProperty);
                    selection.ApplyPropertyValue(Block.LineHeightProperty, action == "natural" ? double.NaN
                        : (fontSize is double size ? size : Body.Document.FontSize) * (action == "spaced" ? 1.5 : 2));
                    break;
                case "clear":
                    selection.ClearAllProperties();
                    selection.ApplyPropertyValue(Block.TextAlignmentProperty, TextAlignment.Left);
                    selection.ApplyPropertyValue(Block.LineHeightProperty, double.NaN);
                    break;
            }
        }
        finally { Body.EndChange(); }
    }
}
