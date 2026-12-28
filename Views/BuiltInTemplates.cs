using System.Windows;
using System.Windows.Documents;
using myslyandidei.Core;

namespace myslyandidei.Views;

internal static class BuiltInTemplates
{
    internal static IReadOnlyList<NoteTemplate> All { get; } = NoteTemplate.BuiltIns.Select(Structure).ToArray();

    private static NoteTemplate Structure(NoteTemplate template)
    {
        var document = new FlowDocument();
        void Heading(string label) => document.Blocks.Add(new Paragraph(new Run(label))
        {
            FontSize = 19, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 9, 0, 3)
        });
        void Section(string label)
        {
            Heading(label);
            document.Blocks.Add(new Paragraph());
        }
        void Table(string title, string[] headers, params string[][] rows)
        {
            Heading(title);
            var table = NoteTables.Create(new[] { headers }.Concat(rows), headers.Length);
            foreach (var cell in table.RowGroups[0].Rows[0].Cells)
                cell.FontWeight = FontWeights.SemiBold;
            document.Blocks.Add(table);
        }
        switch (template.Name)
        {
            case "Плюсы и минусы решения":
                Section("Решение");
                Table("Аргументы", ["Плюсы", "Минусы"], [], [], []);
                Section("Итоговое решение");
                break;
            case "План дня":
                Section("Главный приоритет");
                Table("Расписание", ["Время", "Задача", "Статус"], ["09:00"], ["12:00"], ["15:00"]);
                Section("Итоги дня");
                break;
            case "План путешествия":
                Section("Направление и даты");
                Table("Маршрут", ["День", "Место", "Транспорт"], [], [], []);
                Table("Расходы", ["Статья", "План", "Факт"], ["Дорога"], ["Жильё"], ["Питание"]);
                Section("Контакты и бронирования");
                break;
            case "Конспект":
                Section("Тема");
                Section("Основные тезисы");
                Section("Определения");
                Section("Выводы");
                break;
            case "План проекта":
                Section("Цель и результат");
                Table("Этапы", ["Этап", "Срок", "Результат"], [], [], []);
                Section("Ресурсы и риски");
                break;
            default:
                return template;
        }
        var range = new TextRange(document.ContentStart, document.ContentEnd);
        return template with { PlainText = range.Text.TrimEnd(), RichText = NoteDocumentFormat.Save(range) };
    }
}
