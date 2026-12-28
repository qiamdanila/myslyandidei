namespace myslyandidei.Core;

public sealed record ChecklistItem(string Text, bool IsDone = false);

public sealed record Note(Guid Id, string Title, string RichText, string PlainText,
    Guid? FolderId, Guid? CategoryId, bool IsFavorite, bool IsPinned,
    DateTimeOffset Created, DateTimeOffset Updated, ChecklistItem[] Checklist)
{
    public NoteDetails Details { get; init; } = new();
    public string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? "Без заголовка" : Title.Trim();

    public bool Matches(string query) =>
        Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
        PlainText.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
        Checklist.Any(item => item.Text.Contains(query, StringComparison.CurrentCultureIgnoreCase));

    public static Note Create(Guid? folderId = null, Guid? categoryId = null)
    {
        var now = DateTimeOffset.UtcNow;
        return new(Guid.NewGuid(), "", "", "", folderId, categoryId, false, false, now, now, []);
    }
}

public sealed record NoteDetails(string? Font = null, double? FontSize = null,
    string? Accent = null, DateOnly? CalendarDate = null);

public enum GroupKind { Folder, Category }

public sealed record NoteGroup(Guid Id, string Name, GroupKind Kind);

public interface INotebookStore
{
    IReadOnlyList<Note> ReadNotes();
    IReadOnlyList<NoteGroup> ReadGroups();
    void Save(Note note);
    void Delete(Guid id);
    void Save(NoteGroup group);
    void DeleteGroup(Guid id);
    void Backup(string path);
}

public interface INoteDraft
{
    void Write(Note note);
    void Clear();
}
