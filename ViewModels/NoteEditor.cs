using System.Collections.ObjectModel;
using myslyandidei.Core;

namespace myslyandidei.ViewModels;

public sealed class ChecklistEntry(ChecklistItem item, Action changed) : Observable
{
    private string _text = item.Text;
    private bool _isDone = item.IsDone;
    public string Text
    {
        get => _text;
        set { if (Set(ref _text, value)) changed(); }
    }
    public bool IsDone
    {
        get => _isDone;
        set { if (Set(ref _isDone, value)) changed(); }
    }
}

public sealed record GroupOption(Guid? Id, string Name);

public sealed class NoteEditor : Observable
{
    private Note _note;
    private readonly Action<NoteEditor> _onChange;
    private readonly ObservableCollection<ChecklistEntry> _checklist;
    public ReadOnlyObservableCollection<ChecklistEntry> Checklist { get; }
    public ActionCommand AddItem { get; }
    public ActionCommand RemoveItem { get; }
    public ActionCommand ToggleFavorite { get; }
    public ActionCommand TogglePinned { get; }
    public IReadOnlyList<GroupOption> FolderOptions { get; }
    public IReadOnlyList<GroupOption> CategoryOptions { get; }

    public NoteEditor(Note note, IReadOnlyList<NoteGroup> groups, Action<NoteEditor> onChange)
    {
        _note = note;
        _onChange = onChange;
        _checklist = new(note.Checklist.Select(item => new ChecklistEntry(item, SignalChange)));
        Checklist = new(_checklist);
        FolderOptions = Options(groups, GroupKind.Folder, "Без папки");
        CategoryOptions = Options(groups, GroupKind.Category, "Без категории");
        AddItem = new(_ =>
        {
            _checklist.Add(new ChecklistEntry(new(""), SignalChange));
            SignalChange();
        });
        RemoveItem = new(item =>
        {
            if (item is ChecklistEntry entry && _checklist.Remove(entry))
                SignalChange();
        });
        ToggleFavorite = new(_ => Update(_note with { IsFavorite = !_note.IsFavorite }, nameof(IsFavorite)));
        TogglePinned = new(_ => Update(_note with { IsPinned = !_note.IsPinned }, nameof(IsPinned)));
    }

    public Note Snapshot => _note with
    {
        Checklist = _checklist.Select(item => new ChecklistItem(item.Text, item.IsDone)).ToArray()
    };

    public Guid Id => _note.Id;
    public string RichText => _note.RichText;
    public string PlainText => _note.PlainText;
    public NoteDetails Details => _note.Details;
    public void SetDetails(NoteDetails details) => Update(_note with { Details = details }, nameof(Details));
    public string Title
    {
        get => _note.Title;
        set => Update(_note with { Title = value }, nameof(Title));
    }
    public GroupOption Folder
    {
        get => FolderOptions.FirstOrDefault(option => option.Id == _note.FolderId) ?? FolderOptions[0];
        set { if (value is not null) Update(_note with { FolderId = value.Id }, nameof(Folder)); }
    }
    public GroupOption Category
    {
        get => CategoryOptions.FirstOrDefault(option => option.Id == _note.CategoryId) ?? CategoryOptions[0];
        set { if (value is not null) Update(_note with { CategoryId = value.Id }, nameof(Category)); }
    }
    public bool IsFavorite => _note.IsFavorite;
    public bool IsPinned => _note.IsPinned;
    public string CreatedLabel => _note.Created.ToLocalTime().ToString("dd.MM.yyyy HH:mm");
    public string UpdatedLabel => _note.Updated.ToLocalTime().ToString("dd.MM.yyyy HH:mm");

    public void SetContent(string richText, string plainText) =>
        Update(_note with { RichText = richText, PlainText = plainText }, nameof(RichText));

    private void Update(Note next, string property)
    {
        if (_note == next)
            return;
        _note = next;
        Notify(property);
        SignalChange();
    }

    private void SignalChange()
    {
        var now = DateTimeOffset.UtcNow;
        _note = _note with { Updated = now > _note.Updated ? now : _note.Updated.AddTicks(1) };
        Notify(nameof(UpdatedLabel));
        _onChange(this);
    }

    private static IReadOnlyList<GroupOption> Options(IEnumerable<NoteGroup> groups, GroupKind kind, string empty) =>
        new[] { new GroupOption(null, empty) }.Concat(groups.Where(group => group.Kind == kind)
            .Select(group => new GroupOption(group.Id, group.Name))).ToArray();
}
