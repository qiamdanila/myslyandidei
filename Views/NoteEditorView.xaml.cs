using System.IO;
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
        DataContextChanged += (_, _) => { LoadDocument(); RefreshAttachments(); };
        Loaded += (_, _) => RefreshAttachments();
        FloatingCanvas.SizeChanged += (_, _) => PositionFloatingImages();
        Body.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, args) =>
        {
            if (args.VerticalChange != 0)
                foreach (var (tile, placement) in _floating.Values) PlaceTile(tile, placement);
            if (_floating.Count != 0 && args.ExtentHeightChange != 0) PositionFloatingImages();
        }));
        Body.TextChanged += (_, _) => CaptureDocument();
        Body.SelectionChanged += (_, _) =>
        {
            void ShowFormat(Button button, bool active)
            {
                if (active) button.SetResourceReference(BackgroundProperty, "AccentBrush");
                else button.ClearValue(BackgroundProperty);
            }
            ShowFormat(BoldButton, Equals(Body.Selection.GetPropertyValue(TextElement.FontWeightProperty), FontWeights.Bold));
            ShowFormat(ItalicButton, Equals(Body.Selection.GetPropertyValue(TextElement.FontStyleProperty), FontStyles.Italic));
            ShowFormat(UnderlineButton, Body.Selection.GetPropertyValue(Inline.TextDecorationsProperty) is TextDecorationCollection marks &&
                marks.Any(mark => mark.Location == TextDecorationLocation.Underline));
        };
        DataObject.AddPastingHandler(Body, (_, args) =>
        {
            if (PasteAttachment(args))
                return;
            if (args.SourceDataObject.GetDataPresent(DataFormats.UnicodeText))
                args.FormatToApply = DataFormats.UnicodeText;
            else
                args.CancelCommand();
        });
        Body.AllowDrop = true;
        Body.AddHandler(PreviewDropEvent, new DragEventHandler(DropAttachments), handledEventsToo: true);
        Body.PreviewDragOver += (_, args) =>
        {
            if (args.Data.GetDataPresent(DataFormats.FileDrop) && AttachmentHost?.PersonalStore is not null)
            {
                args.Effects = DragDropEffects.Copy;
                args.Handled = true;
            }
        };
    }

    private void LoadDocument()
    {
        _loading = true;
        try
        {
            Body.Document = new FlowDocument
            {
                PagePadding = new Thickness(5),
                Resources =
                {
                    [typeof(Paragraph)] = FindResource("BodyParagraph"),
                    [typeof(TableCell)] = FindResource("BodyTableCell")
                }
            };
            Body.Document.SetResourceReference(TextElement.ForegroundProperty, "TextBrush");
            if (DataContext is not NoteEditor editor)
                return;
            ApplyDefaults(editor);

            var range = new TextRange(Body.Document.ContentStart, Body.Document.ContentEnd);
            if (editor.RichText.Length > 0)
            {
                try
                {
                    NoteDocumentFormat.Load(range, editor.RichText);
                }
                catch (Exception error) when (error is ArgumentException or IOException or InvalidDataException or System.Xml.XmlException or System.Windows.Markup.XamlParseException)
                {
                    range.Text = editor.PlainText;
                    if (Window.GetWindow(this)?.DataContext is NotebookViewModel notebook)
                        notebook.ShowStatus($"Показан обычный текст. {error.Message}", true);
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
        editor.SetContent(NoteDocumentFormat.Save(range), text);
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
