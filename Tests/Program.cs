using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using myslyandidei;
using myslyandidei.Core;
using myslyandidei.Data;
using myslyandidei.ViewModels;
using myslyandidei.Views;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Run(nameof(StorageRoundTrip), StorageRoundTrip);
        Run(nameof(DraftRecovery), DraftRecovery);
        Run(nameof(NotebookCommands), NotebookCommands);
        Run(nameof(FailedSaveRetainsEdits), FailedSaveRetainsEdits);
        Run(nameof(WindowAndEditor), folder => WindowAndEditor(folder, args.FirstOrDefault()));
    }

    private static void Run(string name, Action<string> test)
    {
        var folder = Path.Combine(Path.GetTempPath(), "myslyandidei-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            test(folder);
            Console.WriteLine($"PASS {name}");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static void StorageRoundTrip(string folder)
    {
        var path = Path.Combine(folder, "notebook.sqlite");
        var store = new SqliteNotebookStore(path);
        var group = new NoteGroup(Guid.NewGuid(), "Работа", GroupKind.Folder);
        store.Save(group);
        var note = Note.Create(group.Id) with
        {
            Title = "План «А»",
            RichText = "{\\rtf1\\b Example}",
            PlainText = "Проверка содержимого",
            IsPinned = true,
            IsFavorite = true,
            Checklist = [new("Проверить сборку", true), new("Проверить копию")]
        };
        store.Save(note);
        store.Save(note with { Title = "План «Б»", Updated = note.Created.AddMinutes(2) });
        var updated = new SqliteNotebookStore(path).ReadNotes().Single();
        Check(updated.Title == "План «Б»" && updated.RichText == note.RichText &&
              updated.IsPinned && updated.IsFavorite && updated.Checklist.SequenceEqual(note.Checklist), "SQLite round trip");
        Check(updated.Created == note.Created && updated.Updated == note.Created.AddMinutes(2), "Note dates");
        Check(updated.Matches("СОДЕРЖИМОГО") && updated.Matches("копию"), "Unicode and checklist search");
        var backup = Path.Combine(folder, "backup.sqlite");
        store.Backup(backup);
        store.DeleteGroup(group.Id);
        Check(store.ReadNotes().Single().FolderId is null, "Folder deletion preserves notes");
        store.Delete(note.Id);
        Check(store.ReadNotes().Count == 0, "Delete note");
        Check(new SqliteNotebookStore(backup).ReadNotes().Single().FolderId == group.Id, "Read usable backup");
    }

    private static void DraftRecovery(string folder)
    {
        var store = new SqliteNotebookStore(Path.Combine(folder, "notebook.sqlite"));
        var path = Path.Combine(folder, "recovery.json");
        var draft = new RecoveryDraft(path);
        var before = Note.Create();
        store.Save(before);
        var after = before with { Title = "Черновик", Updated = before.Updated.AddSeconds(1) };
        draft.Write(after);
        draft.Restore(store);
        Check(store.ReadNotes().Single().Title == "Черновик" && !File.Exists(path), "Replay newer draft");
        draft.Write(before);
        draft.Restore(store);
        Check(store.ReadNotes().Single().Title == "Черновик", "Keep newer committed data");
    }

    private static void NotebookCommands(string folder)
    {
        var store = new SqliteNotebookStore(Path.Combine(folder, "notebook.sqlite"));
        var draft = new RecoveryDraft(Path.Combine(folder, "recovery.json"));
        var dialogs = new TestDialogs { Name = "Личное" };
        var vm = new NotebookViewModel(store, draft, dialogs);
        vm.AddGroup.Execute(GroupKind.Folder);
        var personal = vm.Folders.Single();
        vm.CreateNote.Execute(null);
        var editor = vm.Editor!;
        editor.Title = "Разобрать записи";
        editor.TogglePinned.Execute(null);
        editor.ToggleFavorite.Execute(null);
        editor.AddItem.Execute(null);
        editor.Checklist[0].Text = "Отдельная задача";
        editor.Checklist[0].IsDone = true;
        Check(vm.Flush(), "Flush changes");
        Check(store.ReadNotes().Single().FolderId == personal.Id, "Create in current folder");
        vm.Navigate.Execute(NoteFilter.Favorite);
        vm.Search = "ЗАДАЧА";
        Check(vm.Rows.Single().Note.IsPinned, "Search favorites");
        vm.Search = "Нет совпадения";
        Check(vm.NoResults, "No results");
        vm.Search = "";
        vm.Navigate.Execute(NoteFilter.All);
        vm.CreateNote.Execute(null);
        Check(vm.Rows[0].Note.Id == editor.Id, "Pinned notes sort first");
        vm.OpenNote.Execute(vm.Rows[0]);
        Check(vm.Editor!.Checklist[0].IsDone, "Open existing checklist");
        dialogs.Name = "Дом";
        vm.RenameGroup.Execute(personal);
        Check(vm.Editor!.Folder.Name == "Дом", "Renaming refreshes editor choices");
        vm.DeleteGroup.Execute(vm.Folders[0]);
        Check(vm.Editor!.Folder.Id is null, "Delete only the folder");
        vm.DeleteNote.Execute(null);
        Check(store.ReadNotes().Count == 1, "Delete selected note");
    }

    private static void FailedSaveRetainsEdits(string folder)
    {
        var store = new SqliteNotebookStore(Path.Combine(folder, "notebook.sqlite"));
        var path = Path.Combine(folder, "recovery.json");
        var draft = new RecoveryDraft(path);
        var failing = new FailingStore(store);
        var vm = new NotebookViewModel(failing, draft, new TestDialogs());
        vm.CreateNote.Execute(null);
        var edited = vm.Editor!;
        edited.Title = "Сохранить после сбоя";
        failing.RejectWrites = true;
        Check(!vm.Flush() && vm.HasError && File.Exists(path), "Draft survives failed save");
        vm.CreateNote.Execute(null);
        Check(ReferenceEquals(edited, vm.Editor), "Failed save prevents switching notes");
        failing.RejectWrites = false;
        Check(vm.Flush() && !File.Exists(path), "Retry saves and clears recovery draft");
        Check(store.ReadNotes().Single().Title == edited.Title, "Save after retry");
    }

    private static void WindowAndEditor(string folder, string? screenshot)
    {
        var application = new App();
        application.InitializeComponent();
        var store = new SqliteNotebookStore(Path.Combine(folder, "notebook.sqlite"));
        var vm = new NotebookViewModel(store, new RecoveryDraft(Path.Combine(folder, "recovery.json")), new TestDialogs());
        var window = new MainWindow { Width = 1230, Height = 790, ShowInTaskbar = false };
        window.Attach(vm);
        window.Show();
        window.UpdateLayout();
        vm.CreateNote.Execute(null);
        window.UpdateLayout();
        var editor = Find<NoteEditorView>(window) ?? throw new Exception("Editor template did not load");
        var body = (RichTextBox)editor.FindName("Body");
        var checklist = (ScrollViewer)editor.FindName("ChecklistScroll");
        var emptyBodyHeight = body.ActualHeight;
        Check(checklist.ActualHeight <= 1, "An empty checklist reserves no item space");
        var title = (TextBox)editor.FindName("TitleBox");
        title.Text = "Идеи для личного проекта";
        var paragraph = new Paragraph(new Run("Записать первые мысли и собрать план на неделю.")
        {
            FontWeight = FontWeights.Bold
        });
        body.Document.Blocks.Clear();
        body.Document.Blocks.Add(paragraph);
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        body.Focus();
        body.CaretPosition = paragraph.ContentEnd;
        Check(EditingCommands.EnterParagraphBreak.CanExecute(null, body), "Paragraph command is enabled");
        EditingCommands.EnterParagraphBreak.Execute(null, body);
        var paragraphCount = body.Document.Blocks.OfType<Paragraph>().Count();
        Check(body.FontSize == 15 && paragraphCount == 2, $"Enter creates a new paragraph (count: {paragraphCount})");
        body.Selection.Text = "Второй абзац без лишних отступов.";
        CheckCompactParagraphs(body.Document);
        var list = new List(new ListItem(new Paragraph(new Run("Первый пункт списка"))))
        {
            MarkerStyle = TextMarkerStyle.Decimal
        };
        body.Document.Blocks.Add(list);
        vm.Editor!.AddItem.Execute(null);
        vm.Editor.Checklist[0].Text = "Набросать структуру";
        vm.Editor.Checklist[0].IsDone = true;
        window.UpdateLayout();
        Check(checklist.ActualHeight > 1 && checklist.ScrollableHeight <= 1 && body.ActualHeight < emptyBodyHeight,
            "One checklist item takes only its own height");
        Check(vm.Flush() && store.ReadNotes().Single().Title == title.Text, "Live editor binds and saves title");
        var id = vm.Editor.Id;
        vm.CreateNote.Execute(null);
        vm.OpenNote.Execute(vm.Rows.Single(row => row.Note.Id == id));
        window.UpdateLayout();
        editor = Find<NoteEditorView>(window)!;
        body = (RichTextBox)editor.FindName("Body");
        var range = new TextRange(body.Document.ContentStart, body.Document.ContentEnd);
        Check(range.Text.Contains("Записать первые мысли"), "Editor reloads Cyrillic RTF");
        var firstText = body.Document.ContentStart;
        while (firstText is not null && firstText.GetPointerContext(LogicalDirection.Forward) != TextPointerContext.Text)
            firstText = firstText.GetNextContextPosition(LogicalDirection.Forward);
        Check(firstText is not null &&
              Equals(new TextRange(firstText, firstText.GetPositionAtOffset(1)!).GetPropertyValue(TextElement.FontWeightProperty),
                  FontWeights.Bold), "RTF retains bold");
        CheckCompactParagraphs(body.Document);
        Check(body.Document.Blocks.OfType<List>().Single().MarkerStyle == TextMarkerStyle.Decimal,
            "RTF retains numbered list formatting");
        Check(vm.Editor!.Checklist.Single().IsDone, "Checklist completion survives reopening");
        var currentTitle = (TextBox)editor.FindName("TitleBox");
        currentTitle.SetCurrentValue(TextBox.TextProperty, "Проверка автосохранения");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var frame = new DispatcherFrame();
        var checkSave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        checkSave.Tick += (_, _) =>
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(5) || store.ReadNotes().Any(note => note.Title == currentTitle.Text))
                frame.Continue = false;
        };
        checkSave.Start();
        Dispatcher.PushFrame(frame);
        checkSave.Stop();
        Check(store.ReadNotes().Any(note => note.Title == "Проверка автосохранения"), "WPF autosave timer commits draft");
        currentTitle.SetCurrentValue(TextBox.TextProperty, "Идеи для личного проекта");
        vm.Flush();
        if (screenshot is not null)
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            var root = (FrameworkElement)window.Content;
            var bitmap = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(screenshot);
            encoder.Save(file);
        }
        CheckEditorResize(window, editor, vm.Editor!);
        CheckLegacySpacing(window, vm, id);
        window.Close();
        application.Shutdown();
    }

    private static void CheckCompactParagraphs(FlowDocument document)
    {
        var paragraphs = document.Blocks.OfType<Paragraph>().ToArray();
        Check(paragraphs.Length == 2, "Body contains two regular paragraphs");
        foreach (var paragraph in paragraphs)
        {
            var margin = paragraph.Margin;
            Check(margin.Top >= 0 && margin.Bottom >= 0 && margin.Top + margin.Bottom <= 4,
                $"Paragraph spacing is compact: {margin}");
            Check(double.IsNaN(paragraph.LineHeight), "Line height follows font metrics");
        }
    }

    private static void CheckEditorResize(MainWindow window, NoteEditorView editor, NoteEditor model)
    {
        var body = (RichTextBox)editor.FindName("Body");
        var checklist = (ScrollViewer)editor.FindName("ChecklistScroll");
        for (var index = 0; index < 19; index++)
            model.AddItem.Execute(null);

        body.BeginChange();
        try
        {
            for (var index = 0; index < 40; index++)
                body.Document.Blocks.Add(new Paragraph(new Run("Длинная заметка с собственной прокруткой.")));
        }
        finally
        {
            body.EndChange();
        }

        foreach (var (width, height) in new[] { (960, 560), (1100, 670), (1230, 790) })
        {
            window.Width = width;
            window.Height = height;
            window.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            Check(checklist.ScrollableHeight > 0 && checklist.ActualHeight > 0,
                $"Checklist scrolls at {width}×{height}: items {model.Checklist.Count}, " +
                $"height {checklist.ActualHeight}, limit {checklist.MaxHeight}, extent {checklist.ExtentHeight}, viewport {checklist.ViewportHeight}");
            Check(body.ActualHeight >= 2 * checklist.ActualHeight && body.ExtentHeight > body.ViewportHeight,
                $"Body retains most of the height and scrolls independently at {width}×{height}");
            Check(checklist.TranslatePoint(new Point(), body).Y > body.ActualHeight,
                $"Checklist stays below the body at {width}×{height}");
        }
        checklist.ScrollToEnd();
        window.UpdateLayout();
        Check(checklist.VerticalOffset > 0, "End of checklist is reachable by scrolling");
        foreach (var item in model.Checklist.ToArray())
            model.RemoveItem.Execute(item);
        window.UpdateLayout();
        Check(checklist.ActualHeight <= 1, "Removing all items restores the compact checklist");
    }

    private static void CheckLegacySpacing(MainWindow window, NotebookViewModel vm, Guid previousId)
    {
        var oldDocument = new FlowDocument { PagePadding = new Thickness(5), FontSize = 15 };
        oldDocument.Blocks.Add(new Paragraph(new Run("Первый старый абзац")));
        oldDocument.Blocks.Add(new Paragraph(new Run("Второй старый абзац")));
        oldDocument.Blocks.Add(new Paragraph(new Run("Заголовок в документе"))
        {
            FontSize = 22,
            Margin = new Thickness(0, 10, 0, 6)
        });
        var oldText = new TextRange(oldDocument.ContentStart, oldDocument.ContentEnd);
        using var rtf = new MemoryStream();
        oldText.Save(rtf, DataFormats.Rtf);
        vm.CreateNote.Execute(null);
        var legacy = vm.Editor!;
        legacy.SetContent(Encoding.Latin1.GetString(rtf.ToArray()), oldText.Text);
        Check(vm.Flush(), "Save legacy RTF sample");
        vm.OpenNote.Execute(vm.Rows.Single(row => row.Note.Id == previousId));
        vm.OpenNote.Execute(vm.Rows.Single(row => row.Note.Id == legacy.Id));
        window.UpdateLayout();
        var body = (RichTextBox)Find<NoteEditorView>(window)!.FindName("Body");
        var paragraphs = body.Document.Blocks.OfType<Paragraph>().ToArray();
        Check(paragraphs.Length == 3 && paragraphs.Take(2).All(p => p.Margin.Top + p.Margin.Bottom <= 4),
            "Previously saved ordinary paragraphs use compact spacing");
        Check(paragraphs[2].Margin.Top >= 9 && paragraphs[2].Margin.Bottom >= 5,
            "The existing heading keeps its explicit spacing");
        var heading = new TextRange(paragraphs[2].ContentStart, paragraphs[2].ContentEnd);
        Check(heading.GetPropertyValue(TextElement.FontSizeProperty) is double size && Math.Abs(size - 22) < 1,
            "The existing heading keeps its font size");
    }

    private static T? Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if ((child as T ?? Find<T>(child)) is { } match)
                return match;
        }
        return null;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private sealed class TestDialogs : INotebookDialogs
    {
        public string? Name { get; set; }
        public bool Confirm(string message) => true;
        public string? AskName(string title, string initial) => Name;
        public string? ChooseBackup() => null;
    }

    private sealed class FailingStore(INotebookStore inner) : INotebookStore
    {
        public bool RejectWrites { get; set; }
        public IReadOnlyList<Note> ReadNotes() => inner.ReadNotes();
        public IReadOnlyList<NoteGroup> ReadGroups() => inner.ReadGroups();
        public void Delete(Guid id) => inner.Delete(id);
        public void Save(NoteGroup group) => inner.Save(group);
        public void DeleteGroup(Guid id) => inner.DeleteGroup(id);
        public void Backup(string path) => inner.Backup(path);
        public void Save(Note note)
        {
            if (RejectWrites)
                throw new IOException("Test write failure");
            inner.Save(note);
        }
    }
}
