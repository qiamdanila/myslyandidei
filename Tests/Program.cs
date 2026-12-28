using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Input;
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
using Microsoft.Data.Sqlite;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.FirstOrDefault() == "--quick-visual")
        {
            Run("QuickVisual", folder =>
            {
                var (application, store, vm, window) = OpenTestWindow(folder);
                if (args.Contains("--legacy-bounds"))
                {
                    var work = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(window).Handle).WorkingArea;
                    var dpi = VisualTreeHelper.GetDpi(window);
                    store.SaveSetting("quick.bounds", new QuickBounds(work.Left + 10, work.Top + 10,
                        (int)Math.Round(460 * dpi.DpiScaleX), (int)Math.Round(400 * dpi.DpiScaleY), LayoutVersion: 1));
                }
                CheckQuickWindow(window, store, vm, args.Skip(1).FirstOrDefault(), waitForAutosave: false);
                Check(store.ReadSetting<QuickBounds>("quick.bounds") is { LayoutVersion: 2, UseDefaultHeight: true },
                    "The migrated or default height remains the default at the next launch");
                window.Close();
                application.Shutdown();
            });
            return;
        }
        Run(nameof(StorageRoundTrip), StorageRoundTrip);
        Run(nameof(MigrationPreservesOldNotes), MigrationPreservesOldNotes);
        Run(nameof(LayoutMigrationPreservesAttachments), LayoutMigrationPreservesAttachments);
        Run(nameof(AppearanceAndTemplates), AppearanceAndTemplates);
        Run(nameof(AttachmentsSurviveBackup), AttachmentsSurviveBackup);
        Run(nameof(CalendarFiltersDates), CalendarFiltersDates);
        Run(nameof(DraftRecovery), DraftRecovery);
        Run(nameof(NotebookCommands), NotebookCommands);
        Run(nameof(FailedSaveRetainsEdits), FailedSaveRetainsEdits);
        Run(nameof(WindowAndEditor), folder => WindowAndEditor(folder, args.FirstOrDefault(), args.Skip(1).FirstOrDefault()));
    }

    private static void LayoutMigrationPreservesAttachments(string folder)
    {
        var path = Path.Combine(folder, "notebook.sqlite");
        var store = new SqliteNotebookStore(path);
        var note = Note.Create() with { Title = "Старая заметка с вложением" };
        store.Save(note);
        var photo = store.AddAttachment(note.Id, "фото.png", false, [1, 2, 3]);
        using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "ALTER TABLE attachments DROP COLUMN placement; PRAGMA user_version=2;";
            command.ExecuteNonQuery();
        }
        store = new SqliteNotebookStore(path);
        var preserved = store.ReadAttachments(note.Id).Single();
        Check(store.ReadNotes().Single().Title == note.Title && preserved.Id == photo.Id && preserved.Placement is null,
            "Migration preserves older notes and ordinary attachments");
        var migrationCopy = Directory.GetFiles(Path.Combine(folder, "Backups")).Single();
        using var snapshot = new SqliteConnection($"Data Source={migrationCopy};Mode=ReadOnly;Pooling=False");
        snapshot.Open();
        using var version = snapshot.CreateCommand();
        version.CommandText = "PRAGMA user_version";
        Check((long)version.ExecuteScalar()! == 2, "Migration backup preserves schema 2");
    }

    private static void CalendarFiltersDates(string folder)
    {
        var store = new SqliteNotebookStore(Path.Combine(folder, "calendar.sqlite"));
        var vm = new NotebookViewModel(store, new RecoveryDraft(Path.Combine(folder, "recovery.json")), new TestDialogs());
        vm.Navigate.Execute(NoteFilter.Calendar);
        var today = vm.CalendarDays.Single(day => day.IsSelected).Date;
        vm.MoveMonth.Execute(1);
        vm.MoveYear.Execute(1);
        var selected = vm.CalendarDays.Single(day => day.IsSelected);
        Check(selected.Date == today.AddMonths(1).AddYears(1), "Calendar navigates months and years");
        vm.Create();
        var note = store.ReadNotes().Single();
        Check(note.Details.CalendarDate == selected.Date && DateOnly.FromDateTime(note.Created.LocalDateTime) == today,
            "Calendar links the selected date and preserves the actual creation time");
        Check(vm.CalendarDays.Single(day => day.IsSelected).Count == 1 && vm.Rows.Count == 1, "Calendar marks and lists notes");
        vm.CalendarByUpdated = true;
        Check(vm.Rows.Count == 0, "Modified date mode uses the actual update date");
        vm.GoToday.Execute(null);
        Check(vm.Rows.Single().Note.Id == note.Id, "Today shows the modified note");
    }

    private static void AttachmentsSurviveBackup(string folder)
    {
        var store = new SqliteNotebookStore(Path.Combine(folder, "notebook.sqlite"));
        var note = Note.Create();
        store.Save(note);
        var image = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAACklEQVR4nGNgAAAAAgAB48ci+AAAAABJRU5ErkJggg==");
        var picture = store.AddAttachment(note.Id, "пример.png", false, image);
        var pdf = store.AddAttachment(note.Id, "документ.pdf", true, "%PDF-1.7"u8.ToArray());
        store.ResizeAttachment(picture, 240);
        var placement = new ImagePlacement(420.5, 800, 192, 128, -30, 7);
        store.PlaceAttachment(picture, placement);
        var copy = store.MaterializeAttachment(picture);
        Check(File.Exists(copy), "Managed attachment copy exists");
        var backup = Path.Combine(folder, "backup.sqlite");
        store.Backup(backup);
        File.Delete(copy);
        store.DeleteAttachment(pdf);
        var restored = new SqliteNotebookStore(backup);
        var items = restored.ReadAttachments(note.Id);
        Check(items.Count == 2 && items[0].Width == 240 && items[0].Placement == placement &&
            restored.ReadAttachment(items[0]).SequenceEqual(image),
            "The backup restores attachment data and size without managed copies");
        Check(File.Exists(restored.MaterializeAttachment(items[0])), "Restore managed copy from SQLite");
        restored.PlaceAttachment(items[0], null);
        Check(restored.ReadAttachments(note.Id)[0].Placement is null, "Switch back to a normal attachment");
        restored.Delete(note.Id);
        Check(restored.ReadAttachments(note.Id).Count == 0, "Deleting a note removes linked attachment rows");
    }

    private static void AppearanceAndTemplates(string folder)
    {
        var path = Path.Combine(folder, "personal.sqlite");
        var store = new SqliteNotebookStore(path);
        var theme = AppearanceSettings.Presets[0] with { NoteFont = "Arial", Density = 0 };
        Check(AppearanceSettings.Presets.All(preset => preset.IsReadable()) &&
            !((theme with { Text = theme.Background }).IsReadable()), "Theme contrast");
        store.SaveSetting("appearance", theme);
        var template = NoteTemplate.FromNote("Мой", Note.Create() with { Title = "План", Checklist = [new("Пункт", true)] });
        store.SaveTemplate(template);
        store = new SqliteNotebookStore(path);
        Check(store.ReadSetting<AppearanceSettings>("appearance") == theme, "Appearance survives restart");
        var loaded = store.ReadTemplates().Single();
        Check(loaded.Title == "План" && !loaded.Checklist.Single().IsDone && loaded.Id == template.Id, "Read custom template");
        var generated = loaded.Populate(Note.Create());
        generated.Checklist[0] = new("Изменено");
        Check(loaded.Checklist[0].Text == "Пункт", "Template stays independent from created note");
        store.SaveTemplate(loaded with { Name = "Изменённый" });
        Check(store.ReadTemplates().Single().Name == "Изменённый", "Edit template");
        store.DeleteTemplate(loaded.Id);
        Check(store.ReadTemplates().Count == 0 && NoteTemplate.BuiltIns.Count == 10, "Delete custom template and retain presets");
        var travel = BuiltInTemplates.All.Single(item => item.Name == "План путешествия");
        var doc = new FlowDocument();
        NoteDocumentFormat.Load(new TextRange(doc.ContentStart, doc.ContentEnd), travel.RichText);
        Check(doc.Blocks.OfType<Table>().Count() == 2 && travel.Checklist.Length > 0, "Travel template has two editable tables and a checklist");
        Check(BuiltInTemplates.All.Single(item => item.Name == "Список покупок").Checklist.Length > 0, "Shopping template remains a checklist");
    }

    private static void MigrationPreservesOldNotes(string folder)
    {
        var path = Path.Combine(folder, "old.sqlite");
        var id = Guid.NewGuid();
        using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE note_groups (id TEXT PRIMARY KEY, name TEXT NOT NULL, kind INTEGER NOT NULL);
                CREATE TABLE notes (id TEXT PRIMARY KEY, title TEXT NOT NULL, rich_text TEXT NOT NULL, plain_text TEXT NOT NULL,
                    folder_id TEXT, category_id TEXT, favorite INTEGER NOT NULL, pinned INTEGER NOT NULL,
                    created TEXT NOT NULL, updated TEXT NOT NULL, checklist TEXT NOT NULL);
                INSERT INTO notes VALUES ($id, 'Старая заметка', '{\rtf1 old}', 'old', NULL, NULL, 1, 0,
                    '2026-01-01T10:00:00.0000000+00:00','2026-01-02T10:00:00.0000000+00:00','[]');
                PRAGMA user_version=1;
                """;
            command.Parameters.AddWithValue("$id", id);
            command.ExecuteNonQuery();
        }
        var store = new SqliteNotebookStore(path);
        var note = store.ReadNotes().Single();
        Check(note.Id == id && note.IsFavorite && note.Details == new NoteDetails() && note.PlainText == "old",
            "Migration preserves the old row and uses neutral defaults");
        var backup = Directory.GetFiles(Path.Combine(folder, "Backups")).Single();
        using var snapshot = new SqliteConnection($"Data Source={backup};Mode=ReadOnly;Pooling=False");
        snapshot.Open();
        using var snapshotVersion = snapshot.CreateCommand();
        snapshotVersion.CommandText = "PRAGMA user_version";
        Check((long)snapshotVersion.ExecuteScalar()! == 1, "The rollback copy contains schema 1");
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

    private static (App App, SqliteNotebookStore Store, NotebookViewModel ViewModel, MainWindow Window) OpenTestWindow(string folder)
    {
        var application = new App();
        application.InitializeComponent();
        var store = new SqliteNotebookStore(Path.Combine(folder, "notebook.sqlite"));
        var vm = new NotebookViewModel(store, new RecoveryDraft(Path.Combine(folder, "recovery.json")), new TestDialogs());
        var window = new MainWindow { Width = 1230, Height = 790, ShowInTaskbar = false };
        window.Attach(vm);
        store.SaveSetting("quick.options", new QuickOptions(Background: false, Key: "Q", Shift: true));
        window.AttachPersonal(store, new RecoveryDraft(Path.Combine(folder, "quick-recovery.json")));
        window.Show();
        window.UpdateLayout();
        return (application, store, vm, window);
    }

    private static void WindowAndEditor(string folder, string? screenshot, string? quickScreenshot)
    {
        var (application, store, vm, window) = OpenTestWindow(folder);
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
                  FontWeights.Bold), $"The document retains bold. {vm.Status}");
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
        CheckExtendedFormatting(window, vm, id);
        CheckEditableTables(window, vm, id);
        CheckDefaultForeground();
        CheckFontSearch(window);
        CheckLiveTheme(window);
        CheckAdvancedDocumentValidation();
        CheckWebPDecoding();
        CheckImagePaste(window, store, vm);
        CheckQuickWindow(window, store, vm, quickScreenshot);
        window.Close();
        application.Shutdown();
    }

    private static void CheckLiveTheme(MainWindow window)
    {
        var sage = AppearanceSettings.Presets.Single(theme => theme.Name == "Sage");
        try
        {
            sage.Apply();
            window.UpdateLayout();
            var body = (RichTextBox)Find<NoteEditorView>(window)!.FindName("Body");
            Check(window.Background is SolidColorBrush surface && surface.Color == FormattingDialogs.ParseColor(sage.Background)!.Color &&
                  body.Document.Foreground is SolidColorBrush text && text.Color == FormattingDialogs.ParseColor(sage.Text)!.Color,
                "Existing window and opened editor reflect live theme changes");
        }
        finally { AppearanceSettings.Presets[0].Apply(); }
    }

    private static void CheckFontSearch(MainWindow owner)
    {
        var picker = FormattingDialogs.FontPicker("Segoe UI");
        var panel = new StackPanel();
        panel.Children.Add(picker);
        var dialog = FormattingDialogs.Dialog(owner, "Шрифты", panel);
        dialog.Show();
        try
        {
            dialog.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var input = (TextBox)picker.Template.FindName("PART_EditableTextBox", picker);
            Check(input.Focus(), "Font search textbox takes focus");
            input.Text = "Ari";
            Check(picker.Items.Count > 0 && picker.Items.Cast<string>().All(name =>
                name.Contains("Ari", StringComparison.CurrentCultureIgnoreCase)), "Typing filters the installed font list");
        }
        finally { dialog.Close(); }
    }

    private static void CheckDefaultForeground()
    {
        var source = new FlowDocument(new Paragraph(new Run("Обычный "))) { Foreground = Brushes.White };
        ((Paragraph)source.Blocks.FirstBlock).Inlines.Add(new Run("чёрный") { Foreground = Brushes.Black });
        var serialized = NoteDocumentFormat.Save(new TextRange(source.ContentStart, source.ContentEnd));
        var current = new FlowDocument { Foreground = Brushes.Plum };
        NoteDocumentFormat.Load(new TextRange(current.ContentStart, current.ContentEnd), serialized);
        var paragraph = current.Blocks.OfType<Paragraph>().Single();
        var first = paragraph.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
        var last = paragraph.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
        Check(new TextRange(first, first.GetPositionAtOffset(1)!).GetPropertyValue(TextElement.ForegroundProperty)
                  is SolidColorBrush normal && normal.Color == Colors.Plum &&
              new TextRange(last.GetPositionAtOffset(-1)!, last).GetPropertyValue(TextElement.ForegroundProperty)
                  is SolidColorBrush explicitColor && explicitColor.Color == Colors.Black,
            "Default text follows the current theme and explicit black is preserved");
    }

    private static void CheckEditableTables(MainWindow window, NotebookViewModel vm, Guid otherId)
    {
        vm.CreateNote.Execute(null);
        window.UpdateLayout();
        var editor = Find<NoteEditorView>(window)!;
        var body = (RichTextBox)editor.FindName("Body");
        editor.InsertTable(2, 2);
        editor.ChangeTable("table:row-add");
        editor.ChangeTable("table:column-add");
        var table = body.Document.Blocks.OfType<Table>().Single();
        Check(table.RowGroups[0].Rows.Count == 3 && table.RowGroups[0].Rows[0].Cells.Count == 3, "Add table row and column");
        editor.ChangeTable("table:column-remove");
        editor.ChangeTable("table:row-remove");
        var cell = table.RowGroups[0].Rows[0].Cells[0];
        var range = new TextRange(cell.Blocks.FirstBlock!.ContentStart, cell.Blocks.FirstBlock.ContentEnd);
        range.Text = "Текст ячейки";
        range.ApplyPropertyValue(TextElement.ForegroundProperty, Brushes.CornflowerBlue);
        var id = vm.Editor!.Id;
        Check(vm.Flush(), "Save editable table");
        vm.OpenNote.Execute(vm.Rows.Single(row => row.Note.Id == otherId));
        vm.OpenNote.Execute(vm.Rows.Single(row => row.Note.Id == id));
        window.UpdateLayout();
        editor = Find<NoteEditorView>(window)!;
        body = (RichTextBox)editor.FindName("Body");
        table = body.Document.Blocks.OfType<Table>().Single();
        cell = table.RowGroups[0].Rows[0].Cells[0];
        Check(table.RowGroups[0].Rows.Count == 2 && table.RowGroups[0].Rows[0].Cells.Count == 2 &&
              new TextRange(cell.ContentStart, cell.ContentEnd).Text.Contains("Текст ячейки"), "Table shape and text survive reload");
        body.CaretPosition = cell.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
        editor.ChangeTable("table:remove");
        Check(!body.Document.Blocks.OfType<Table>().Any(), "Delete a table");
    }

    private static void CheckImagePaste(MainWindow window, SqliteNotebookStore store, NotebookViewModel vm)
    {
        var editor = Find<NoteEditorView>(window)!;
        var body = (RichTextBox)editor.FindName("Body");
        var bitmap = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 95, 40, 30, 255 }, 4);
        var packet = new DataObject(DataFormats.Bitmap, bitmap);
        body.RaiseEvent(new DataObjectPastingEventArgs(packet, false, DataFormats.Bitmap));
        var attached = store.ReadAttachments(vm.Editor!.Id).Single();
        Check(!attached.IsPdf && attached.Name.EndsWith(".png", StringComparison.Ordinal), "Image paste creates a PNG attachment");
        var placement = new ImagePlacement(390, 40, 100, 100, 30, 2);
        store.PlaceAttachment(attached, placement);
        vm.CreateNote.Execute(null);
        vm.OpenNote.Execute(vm.Rows.Single(row => row.Note.Id == attached.NoteId));
        window.UpdateLayout();
        editor = Find<NoteEditorView>(window)!;
        var layer = (Canvas)editor.FindName("FloatingCanvas");
        Check(layer.Children.Count == 1 && ((FrameworkElement)layer.Children[0]).RenderTransform is RotateTransform { Angle: 30 },
            "The editor restores a placed image on its layer");
        window.Width = 960;
        window.UpdateLayout();
        var tile = (FrameworkElement)layer.Children[0];
        Check(Canvas.GetLeft(tile) + tile.Width <= layer.ActualWidth && store.ReadAttachments(attached.NoteId)[0].Placement == placement,
            "Resizing fits the image without changing stored coordinates");
        window.Width = 1230;
    }

    private static void CheckWebPDecoding()
    {
        using var sample = new SkiaSharp.SKBitmap(2, 2);
        sample.Erase(SkiaSharp.SKColors.MediumPurple);
        using var webp = sample.Encode(SkiaSharp.SKEncodedImageFormat.Webp, 90);
        var image = NoteEditorView.DecodeAttachment(webp.ToArray(), 2);
        Check(image.PixelWidth == 2 && image.PixelHeight == 2, "WebP preview decodes locally");
    }

    private static void CheckAdvancedDocumentValidation()
    {
        var document = new FlowDocument(new Paragraph(new Run("Текст с цветом") { Foreground = Brushes.Purple }));
        var input = new TextRange(document.ContentStart, document.ContentEnd);
        var stored = NoteDocumentFormat.Save(input);
        var replacement = new FlowDocument();
        var output = new TextRange(replacement.ContentStart, replacement.ContentEnd);
        NoteDocumentFormat.Load(output, stored);
        Check(output.Text.Contains("Текст с цветом"), "Safe document round trip in a fresh document");
        var invalid = """
            wpf:<Section xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
              <Paragraph><InlineUIContainer><Button Content="Unexpected"/></InlineUIContainer></Paragraph>
            </Section>
            """;
        try { NoteDocumentFormat.Load(output, invalid); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("The document accepted an unsupported UI element.");
    }

    private static void CheckQuickWindow(MainWindow main, SqliteNotebookStore store, NotebookViewModel vm,
        string? screenshot, bool waitForAutosave = true)
    {
        // The integration run drives its own commands and must not consume input from the desktop session.
        void IgnoreDesktopInput(object sender, PreProcessInputEventArgs e)
        {
            if (e.StagingItem.Input is KeyEventArgs or MouseButtonEventArgs) e.Cancel();
        }
        InputManager.Current.PreProcessInput += IgnoreDesktopInput;
        try { CheckQuickCommands(main, store, vm, screenshot, waitForAutosave); }
        finally { InputManager.Current.PreProcessInput -= IgnoreDesktopInput; }
    }

    private static void CheckQuickCommands(MainWindow main, SqliteNotebookStore store, NotebookViewModel vm,
        string? screenshot, bool waitForAutosave)
    {
        var handle = new WindowInteropHelper(main).Handle;
        const uint modifiers = 0x4007;
        const int probeId = 0x3535;
        if (RegisterHotKeyForTest(handle, probeId, modifiers, 'Q'))
        {
            UnregisterHotKeyForTest(handle, probeId);
            throw new InvalidOperationException("The app did not reserve the global hotkey.");
        }
        var launcher = (Button)main.FindName("QuickNoteButton");
        void OpenQuick()
        {
            main.Hide();
            if (waitForAutosave)
            {
                SendMessage(handle, 0x0312, 0x4D4E, 0);
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            }
            else launcher.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        OpenQuick();
        var quick = Application.Current.Windows.OfType<QuickNoteWindow>().Single();
        Check(quick.IsVisible && quick.Topmost,
            "The quick window opens and remains pinned with the main window hidden");
        var box = (TextBox)quick.FindName("BodyBox");
        var title = (TextBox)quick.FindName("TitleBox");
        CheckQuickPlaceholder(quick, box);
        title.Text = "Идеи на сегодня";
        box.Text = "Набросать план на неделю.\n\nВернуться к заметкам после встречи и выбрать одну идею для следующего шага.";
        if (waitForAutosave)
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            var frame = new DispatcherFrame();
            var deadline = DateTime.UtcNow.AddSeconds(5);
            timer.Tick += (_, _) =>
            {
                if (store.ReadNotes().Any(note => note.PlainText == box.Text) || DateTime.UtcNow > deadline)
                    frame.Continue = false;
            };
            timer.Start();
            Dispatcher.PushFrame(frame);
            timer.Stop();
        }
        else Check(quick.Commit(), "The quick note can commit its draft");
        var note = store.ReadNotes().Single(note => note.PlainText == box.Text);
        Check(note.Title == title.Text, "The quick note saves title and body");
        CheckQuickAppearance(main, quick, screenshot);
        quick.Close();
        OpenQuick();
        Check(quick.IsVisible && store.ReadNotes().Count(item => item.Id == note.Id) == 1, "Reopening quick window preserves its note");
        var open = (Button)quick.FindName("OpenButton");
        open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(main.IsVisible && vm.Editor?.Id == note.Id, "Open the saved quick note in the main editor");
        OpenQuick();
        box.Text = "Сохранить без открытия блокнота";
        var finish = quick.InputBindings.OfType<KeyBinding>().Single(binding =>
            binding.Key == Key.Enter && binding.Modifiers == ModifierKeys.Control);
        finish.Command.Execute(null);
        Check(!main.IsVisible && !quick.IsVisible &&
              store.ReadNotes().Count(item => item.PlainText == "Сохранить без открытия блокнота") == 1,
            "Ctrl+Enter saves once and does not show the main window");
        OpenQuick();
        box.Text = "Сохранить кнопкой";
        ((Button)quick.FindName("SaveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(!main.IsVisible && !quick.IsVisible && store.ReadNotes().Count(item => item.PlainText == "Сохранить кнопкой") == 1,
            "The primary button saves once and closes only the quick window");
    }

    private static void CheckQuickPlaceholder(QuickNoteWindow window, TextBox body)
    {
        window.UpdateLayout();
        var placeholder = (TextBox)window.FindName("BodyPlaceholder");
        Check(placeholder.IsVisible, "An empty quick note displays the placeholder");
        var area = (UIElement)window.Content;
        var caret = body.TranslatePoint(body.GetRectFromCharacterIndex(0).TopLeft, area);
        var hint = placeholder.TranslatePoint(placeholder.GetRectFromCharacterIndex(0).TopLeft, area);
        Check(Math.Abs(caret.X - hint.X) < 1 && Math.Abs(caret.Y - hint.Y) < 1,
            $"The placeholder and first insertion point have the same origin ({hint} and {caret})");
        Check(body.FontFamily.Equals(placeholder.FontFamily) && body.FontSize == placeholder.FontSize &&
              body.Padding == placeholder.Padding && body.VerticalContentAlignment == placeholder.VerticalContentAlignment,
            "The placeholder inherits the editor's text layout");
    }

    private static void CheckQuickAppearance(MainWindow main, QuickNoteWindow quick, string? screenshot)
    {
        quick.UpdateLayout();
        var root = (FrameworkElement)quick.Content;
        var hwnd = new WindowInteropHelper(quick).Handle;
        var region = CreateRectRgn(0, 0, 0, 0);
        try
        {
            Check(region != 0 && GetWindowRgn(hwnd, region) != 0 && !PtInRegion(region, 0, 0) && PtInRegion(region, 100, 100),
                "The native quick window clips its outside corners");
        }
        finally { if (region != 0) DeleteObject(region); }
        var dpi = VisualTreeHelper.GetDpi(root);
        var work = System.Windows.Forms.Screen.FromHandle(hwnd).WorkingArea;
        var expectedWidth = Math.Min(460, work.Width / dpi.DpiScaleX);
        var expectedHeight = Math.Min(650, work.Height / dpi.DpiScaleY);
        Check(Math.Abs(root.ActualWidth - expectedWidth) <= 1 && Math.Abs(root.ActualHeight - expectedHeight) <= 1,
            $"The default size fits the monitor at up to 460 × 650 DIP ({root.ActualWidth:0.##} × {root.ActualHeight:0.##})");
        nint Hit(double x, double y)
        {
            var screen = root.PointToScreen(new Point(x, y));
            var coordinates = unchecked((int)((uint)(ushort)(int)screen.X | ((uint)(ushort)(int)screen.Y << 16)));
            return SendMessage(hwnd, 0x0084, 0, coordinates);
        }
        Check(Hit(200, 21) == 2, "The custom header is a native drag surface");
        Check(Hit(200, 2) == 12, "The transparent window retains a native resize edge");
        foreach (var window in new Window[] { main, quick })
        {
            var handle = new WindowInteropHelper(window).Handle;
            Check(SendMessage(handle, 0x007f, 0, 0) != 0 && SendMessage(handle, 0x007f, 1, 0) != 0,
                "The window exposes native small and large icons");
        }
        using var trayIcon = BrandVisual.CreateTrayIcon();
        Check(trayIcon.Handle != 0 && BrandVisual.Mark.PixelWidth >= 256, "The tray icon and high-resolution in-app logo load");
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX),
            (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var pixel = new byte[4];
        bitmap.CopyPixels(new Int32Rect(0, 0, 1, 1), pixel, 4, 0);
        Check(pixel[3] == 0, "The outside corner is transparent");
        if (screenshot is not null)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(screenshot);
            encoder.Save(file);
        }
        try
        {
            var selected = AppearanceSettings.Presets.Single(theme => theme.Name == "Sage");
            selected.Apply();
            quick.UpdateLayout();
            var surface = ((Grid)root).Children.OfType<Border>().First();
            Check(surface.Background is SolidColorBrush brush && brush.Color == FormattingDialogs.ParseColor(selected.Background)!.Color,
                "The quick window follows live theme changes");
        }
        finally { AppearanceSettings.Presets[0].Apply(); }
    }

    [DllImport("user32.dll", EntryPoint = "RegisterHotKey")]
    private static extern bool RegisterHotKeyForTest(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll", EntryPoint = "UnregisterHotKey")]
    private static extern bool UnregisterHotKeyForTest(nint hwnd, int id);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint hwnd, uint message, nint wparam, nint lparam);
    [DllImport("user32.dll")] private static extern int GetWindowRgn(nint hwnd, nint region);
    [DllImport("gdi32.dll")] private static extern nint CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] private static extern bool PtInRegion(nint region, int x, int y);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint handle);

    private static void CheckExtendedFormatting(MainWindow window, NotebookViewModel vm, Guid otherId)
    {
        vm.CreateNote.Execute(null);
        window.UpdateLayout();
        var editor = Find<NoteEditorView>(window)!;
        var body = (RichTextBox)editor.FindName("Body");
        var format = ((Button)editor.FindName("FormatMenuButton")).ContextMenu;
        var paragraph = new Paragraph(new Run("Оформленный текст"));
        body.Document.Blocks.Add(paragraph);
        body.Focus();
        body.Selection.Select(paragraph.ContentStart, paragraph.ContentEnd);
        foreach (var tag in new[] { "h2", "strike" })
            format.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, tag)).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        body.Selection.ApplyPropertyValue(TextElement.ForegroundProperty, Brushes.CornflowerBlue);
        body.Selection.ApplyPropertyValue(TextElement.BackgroundProperty, Brushes.Purple);
        body.Selection.ApplyPropertyValue(TextElement.FontFamilyProperty, new FontFamily("Arial"));
        body.Selection.ApplyPropertyValue(Block.LineHeightProperty, 38d);
        vm.Editor!.SetDetails(new NoteDetails("Arial", 19));
        var editedId = vm.Editor.Id;
        Check(vm.Flush(), "Save advanced formatting");
        vm.OpenNote.Execute(vm.Rows.Single(row => row.Note.Id == otherId));
        vm.OpenNote.Execute(vm.Rows.Single(row => row.Note.Id == editedId));
        window.UpdateLayout();
        body = (RichTextBox)Find<NoteEditorView>(window)!.FindName("Body");
        var text = body.Document.ContentStart;
        while (text is not null && text.GetPointerContext(LogicalDirection.Forward) != TextPointerContext.Text)
            text = text.GetNextContextPosition(LogicalDirection.Forward);
        Check(text is not null, "Advanced text reloads");
        var selection = new TextRange(text!, text!.GetPositionAtOffset(1)!);
        Check(Equals(selection.GetPropertyValue(TextElement.FontSizeProperty), 24d) &&
            selection.GetPropertyValue(TextElement.FontFamilyProperty) is FontFamily font && font.Source == "Arial",
            "RTF retains heading size and chosen font");
        Check(selection.GetPropertyValue(Inline.TextDecorationsProperty) is TextDecorationCollection marks &&
            marks.Any(item => item.Location == TextDecorationLocation.Strikethrough), "RTF retains strikethrough");
        Check(selection.GetPropertyValue(TextElement.BackgroundProperty) is SolidColorBrush fill && fill.Color == Colors.Purple,
            "RTF retains highlighting");
        Check(selection.GetPropertyValue(TextElement.ForegroundProperty) is SolidColorBrush foreground &&
            foreground.Color == Colors.CornflowerBlue, "RTF retains foreground");
        Check(body.Document.Blocks.OfType<Paragraph>().Any(p => Math.Abs(p.LineHeight - 38) < 1) &&
            vm.Editor!.Details.FontSize == 19, "RTF retains paragraph spacing and note defaults");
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
