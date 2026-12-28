using myslyandidei.Core;

namespace myslyandidei.ViewModels;

public interface INotebookDialogs
{
    bool Confirm(string message);
    string? AskName(string title, string initial);
    string? ChooseBackup();
}

public enum NoteFilter { All, Recent, Favorite, Group }

public sealed record NoteRow(Note Note, bool IsCurrent)
{
    public string Title => Note.DisplayTitle;
    public string Preview
    {
        get
        {
            var text = Note.PlainText.ReplaceLineEndings(" ").Trim();
            if (text.Length == 0)
                text = string.Join(" · ", Note.Checklist.Select(item => item.Text).Where(text => text.Length > 0));
            return text.Length == 0 ? "Пустая заметка" : text;
        }
    }
    public string DateLabel => Note.Updated.ToLocalTime().ToString("dd MMM · HH:mm");
}

public sealed class NotebookViewModel : Observable
{
    private readonly INotebookStore _store;
    private readonly INoteDraft _draft;
    private readonly INotebookDialogs _dialogs;
    private readonly Dictionary<Guid, Note> _notes;
    private List<NoteGroup> _groups;
    private NoteEditor? _editor;
    private bool _dirty;
    private bool _hasError;
    private string _search = "";
    private string _status = "";
    private NoteFilter _filter;
    private NoteGroup? _group;
    private IReadOnlyList<NoteRow> _rows = [];

    public NotebookViewModel(INotebookStore store, INoteDraft draft, INotebookDialogs dialogs)
    {
        _store = store;
        _draft = draft;
        _dialogs = dialogs;
        _notes = store.ReadNotes().ToDictionary(note => note.Id);
        _groups = SortGroups(store.ReadGroups());

        CreateNote = new(_ => Create());
        OpenNote = new(row =>
        {
            if (row is NoteRow item && Editor?.Id != item.Note.Id && Flush() &&
                _notes.TryGetValue(item.Note.Id, out var note))
                Open(note);
        });
        DeleteNote = new(_ => Delete(), _ => Editor is not null);
        Save = new(_ => Flush(), _ => Editor is not null);
        Navigate = new(destination =>
        {
            _group = destination as NoteGroup;
            _filter = destination is NoteFilter filter ? filter : NoteFilter.Group;
            NotifyNavigation();
        });
        AddGroup = new(kind => EditGroup((GroupKind)kind!, null));
        RenameGroup = new(group =>
        {
            if (group is NoteGroup current)
                EditGroup(current.Kind, current);
        });
        DeleteGroup = new(group =>
        {
            if (group is NoteGroup current)
                RemoveGroup(current);
        });
        Backup = new(_ =>
        {
            if (Flush() && _dialogs.ChooseBackup() is { } path)
                Run(() => { _store.Backup(path); ShowStatus("Резервная копия создана"); });
        });
        RefreshRows();
    }

    public event Action? DraftChanged;
    public ActionCommand CreateNote { get; }
    public ActionCommand OpenNote { get; }
    public ActionCommand DeleteNote { get; }
    public ActionCommand Save { get; }
    public ActionCommand Navigate { get; }
    public ActionCommand AddGroup { get; }
    public ActionCommand RenameGroup { get; }
    public ActionCommand DeleteGroup { get; }
    public ActionCommand Backup { get; }
    public NoteEditor? Editor => _editor;
    public IReadOnlyList<NoteGroup> Folders => _groups.Where(group => group.Kind == GroupKind.Folder).ToArray();
    public IReadOnlyList<NoteGroup> Categories => _groups.Where(group => group.Kind == GroupKind.Category).ToArray();
    public IReadOnlyList<NoteRow> Rows => _rows;
    public bool NoResults => _rows.Count == 0;
    public string CountLabel => _rows.Count.ToString("N0");
    public NoteFilter ActiveFilter => _filter;
    public NoteGroup? ActiveGroup => _group;
    public string ViewTitle => _filter switch
    {
        NoteFilter.Recent => "Недавние",
        NoteFilter.Favorite => "Избранное",
        NoteFilter.Group => _group?.Name ?? "Все заметки",
        _ => "Все заметки"
    };
    public string EmptyListMessage => string.IsNullOrWhiteSpace(Search) ? "Здесь пока нет заметок." : "Ничего не найдено.";
    public string Status => _status;
    public bool HasError => _hasError;
    public string Search
    {
        get => _search;
        set
        {
            if (Set(ref _search, value))
                RefreshRows();
        }
    }

    public void ShowStatus(string message, bool error = false)
    {
        Set(ref _status, message, nameof(Status));
        Set(ref _hasError, error, nameof(HasError));
    }

    public bool Flush()
    {
        if (!_dirty || Editor is null)
            return true;
        return Run(() =>
        {
            var note = Editor.Snapshot;
            _store.Save(note);
            _dirty = false;
            _notes[note.Id] = note;
            RefreshRows();
            ShowStatus("Сохранено");
            Run(_draft.Clear);
        });
    }

    private void ApplyEdit(NoteEditor editor)
    {
        if (!ReferenceEquals(Editor, editor))
            return;
        _dirty = true;
        ShowStatus("Сохранение…");
        Run(() => _draft.Write(editor.Snapshot));
        DraftChanged?.Invoke();
    }

    private void Create()
    {
        if (!Flush())
            return;
        Run(() =>
        {
            var note = Note.Create(_group?.Kind == GroupKind.Folder ? _group.Id : null,
                _group?.Kind == GroupKind.Category ? _group.Id : null);
            if (_filter == NoteFilter.Favorite)
                note = note with { IsFavorite = true };
            _store.Save(note);
            _notes.Add(note.Id, note);
            Search = "";
            Open(note);
        });
    }

    private void Delete()
    {
        if (Editor is null || !_dialogs.Confirm($"Удалить заметку «{Editor.Snapshot.DisplayTitle}»?") || !Flush())
            return;
        Run(() =>
        {
            var id = Editor.Id;
            _draft.Clear();
            _store.Delete(id);
            _notes.Remove(id);
            Open(null);
            ShowStatus("Заметка удалена");
        });
    }

    private void Open(Note? note)
    {
        _editor = note is null ? null : new(note, _groups, ApplyEdit);
        Notify(nameof(Editor));
        DeleteNote.Refresh();
        Save.Refresh();
        RefreshRows();
        ShowStatus(note is null ? "" : "Сохранено");
    }

    private void EditGroup(GroupKind kind, NoteGroup? current)
    {
        string title = (current is null, kind) switch
        {
            (true, GroupKind.Folder) => "Новая папка",
            (true, _) => "Новая категория",
            (false, GroupKind.Folder) => "Переименовать папку",
            _ => "Переименовать категорию"
        };
        var name = _dialogs.AskName(title, current?.Name ?? "")?.Trim();
        if (string.IsNullOrEmpty(name) || !Flush())
            return;
        if (_groups.Any(group => group.Kind == kind && group.Id != current?.Id &&
            string.Equals(group.Name, name, StringComparison.CurrentCultureIgnoreCase)))
        {
            ShowStatus("Это название уже используется.", true);
            return;
        }

        Run(() =>
        {
            var next = new NoteGroup(current?.Id ?? Guid.NewGuid(), name, kind);
            _store.Save(next);
            _groups = SortGroups(_groups.Where(group => group.Id != next.Id).Append(next));
            if (_group?.Id == next.Id || current is null)
            {
                _group = next;
                _filter = NoteFilter.Group;
            }
            RefreshGroups();
        });
    }

    private void RemoveGroup(NoteGroup group)
    {
        if (!_dialogs.Confirm($"Удалить «{group.Name}»? Заметки в блокноте сохранятся.") || !Flush())
            return;
        Run(() =>
        {
            _store.DeleteGroup(group.Id);
            _groups.RemoveAll(item => item.Id == group.Id);
            foreach (var note in _notes.Values.Where(note => note.FolderId == group.Id || note.CategoryId == group.Id).ToArray())
                _notes[note.Id] = note with
                {
                    FolderId = note.FolderId == group.Id ? null : note.FolderId,
                    CategoryId = note.CategoryId == group.Id ? null : note.CategoryId
                };
            if (_group?.Id == group.Id)
            {
                _group = null;
                _filter = NoteFilter.All;
            }
            RefreshGroups();
        });
    }

    private void RefreshGroups()
    {
        Notify(nameof(Folders));
        Notify(nameof(Categories));
        if (Editor is { } editor)
            Open(_notes[editor.Id]);
        NotifyNavigation();
    }

    private void NotifyNavigation()
    {
        Notify(nameof(ActiveFilter));
        Notify(nameof(ActiveGroup));
        Notify(nameof(ViewTitle));
        RefreshRows();
    }

    private void RefreshRows()
    {
        IEnumerable<Note> notes = _notes.Values;
        notes = _filter switch
        {
            NoteFilter.Recent => notes.Where(note => note.Updated >= DateTimeOffset.UtcNow.AddDays(-7)),
            NoteFilter.Favorite => notes.Where(note => note.IsFavorite),
            NoteFilter.Group => notes.Where(note => _group is not null &&
                (_group.Kind == GroupKind.Folder ? note.FolderId == _group.Id : note.CategoryId == _group.Id)),
            _ => notes
        };
        if (!string.IsNullOrWhiteSpace(Search))
            notes = notes.Where(note => note.Matches(Search.Trim()));

        _rows = notes.OrderByDescending(note => note.IsPinned).ThenByDescending(note => note.Updated)
            .Select(note => new NoteRow(note, Editor?.Id == note.Id)).ToArray();
        Notify(nameof(Rows));
        Notify(nameof(NoResults));
        Notify(nameof(CountLabel));
        Notify(nameof(EmptyListMessage));
    }

    private bool Run(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException or System.Data.Common.DbException)
        {
            ShowStatus(error.Message, true);
            return false;
        }
    }

    private static List<NoteGroup> SortGroups(IEnumerable<NoteGroup> groups) =>
        groups.OrderBy(group => group.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
}
