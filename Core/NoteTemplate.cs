namespace myslyandidei.Core;

public sealed record NoteTemplate(Guid Id, string Name, string Title, string RichText, string PlainText,
    ChecklistItem[] Checklist, NoteDetails Details)
{
    public bool BuiltIn => Id == Guid.Empty;

    public static NoteTemplate FromNote(string name, Note note, Guid? id = null) =>
        new(id ?? Guid.NewGuid(), name, note.Title, note.RichText, note.PlainText,
            note.Checklist.Select(item => item with { IsDone = false }).ToArray(),
            note.Details with { CalendarDate = null });

    public Note Populate(Note note) => note with
    {
        Title = Title, RichText = RichText, PlainText = PlainText, Checklist = Checklist.ToArray(),
        Details = Details with { CalendarDate = note.Details.CalendarDate }
    };

    public static IReadOnlyList<NoteTemplate> BuiltIns { get; } =
    [
        Create("Пустая заметка", ""),
        Create("Мысли и идеи", "Мысль\n\nПочему это важно\n\nСледующий шаг"),
        Create("Список дел", "", "Первое дело"),
        Create("Дневник", "Что произошло\n\nЧто я почувствовал(а)\n\nЧто запомнить"),
        Create("Конспект", "Тема\n\nОсновные тезисы\n\nВопросы"),
        Create("План дня", "Главный приоритет\n\nРасписание", "Утро", "День", "Вечер"),
        Create("План проекта", "Цель\n\nРезультат\n\nСроки и ресурсы", "Определить первый этап"),
        Create("План путешествия", "Маршрут\n\nДаты\n\nБюджет", "Проверить документы", "Выбрать жильё"),
        Create("Список покупок", "", "Добавить покупку"),
        Create("Плюсы и минусы решения", "Решение\n\nПлюсы\n\nМинусы\n\nВывод")
    ];

    private static NoteTemplate Create(string name, string text, params string[] checklist) =>
        new(Guid.Empty, name, text.Length == 0 && checklist.Length == 0 ? "" : name, "", text,
            checklist.Select(item => new ChecklistItem(item)).ToArray(), new());
}
