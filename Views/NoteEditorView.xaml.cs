using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using myslyandidei.ViewModels;

namespace myslyandidei.Views;

public partial class NoteEditorView : UserControl
{
    private bool _loading;

    public NoteEditorView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => LoadDocument();
        Body.TextChanged += (_, _) => CaptureDocument();
        DataObject.AddPastingHandler(Body, (_, args) =>
        {
            if (args.SourceDataObject.GetDataPresent(DataFormats.UnicodeText))
                args.FormatToApply = DataFormats.UnicodeText;
            else
                args.CancelCommand();
        });
        Body.AllowDrop = false;
    }

    private void LoadDocument()
    {
        _loading = true;
        try
        {
            Body.Document = new FlowDocument
            {
                PagePadding = new Thickness(5),
                Resources = { [typeof(Paragraph)] = FindResource("BodyParagraph") }
            };
            if (DataContext is not NoteEditor editor)
                return;

            var range = new TextRange(Body.Document.ContentStart, Body.Document.ContentEnd);
            if (editor.RichText.Length > 0)
            {
                try
                {
                    using var stream = new MemoryStream(Encoding.Latin1.GetBytes(editor.RichText));
                    range.Load(stream, DataFormats.Rtf);
                }
                catch (Exception error) when (error is ArgumentException or IOException)
                {
                    range.Text = editor.PlainText;
                    if (Window.GetWindow(this)?.DataContext is NotebookViewModel notebook)
                        notebook.ShowStatus("Не удалось прочитать форматирование заметки. Показан обычный текст.", true);
                }
            }
            else if (editor.PlainText.Length > 0)
                range.Text = editor.PlainText;

            BodyPlaceholder.Visibility = PlainText(range).Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (editor.Title.Length == 0 && editor.PlainText.Length == 0)
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () => TitleBox.Focus());
        }
        finally
        {
            _loading = false;
        }
    }

    private void CaptureDocument()
    {
        if (_loading || DataContext is not NoteEditor editor)
            return;

        var range = new TextRange(Body.Document.ContentStart, Body.Document.ContentEnd);
        var text = PlainText(range);
        using var stream = new MemoryStream();
        range.Save(stream, DataFormats.Rtf);
        editor.SetContent(Encoding.Latin1.GetString(stream.ToArray()), text);
        BodyPlaceholder.Visibility = text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void FocusNewChecklistItem(object sender, RoutedEventArgs e)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            var input = FindLastTextBox(ChecklistItems);
            if (input is not null)
            {
                input.Focus();
                input.BringIntoView();
            }
        });
    }

    private void ResizeChecklist(object sender, SizeChangedEventArgs e)
    {
        if (e.HeightChanged)
            ChecklistScroll.MaxHeight = e.NewSize.Height / 4;
    }

    private static TextBox? FindLastTextBox(DependencyObject parent)
    {
        for (var index = VisualTreeHelper.GetChildrenCount(parent) - 1; index >= 0; index--)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if ((child as TextBox ?? FindLastTextBox(child)) is { } input)
                return input;
        }
        return null;
    }

    private static string PlainText(TextRange range) => range.Text.EndsWith("\r\n", StringComparison.Ordinal)
        ? range.Text[..^2] : range.Text;
}
