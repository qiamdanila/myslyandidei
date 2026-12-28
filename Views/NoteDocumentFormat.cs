using System.IO;
using System.Text;
using System.Reflection;
using System.Windows;
using System.Windows.Documents;
using System.Xml;
using System.Xml.Linq;

namespace myslyandidei.Views;

internal static class NoteDocumentFormat
{
    private const string Prefix = "wpf:";
    private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly HashSet<string> TypographyProperties = typeof(Typography)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => field.GetValue(null)).OfType<DependencyProperty>()
        .Where(property => property.PropertyType.IsEnum || property.PropertyType == typeof(bool) || property.PropertyType == typeof(int))
        .Select(property => "Typography." + property.Name).ToHashSet(StringComparer.Ordinal);
    private static readonly HashSet<string> Elements = new(StringComparer.Ordinal)
    {
        "Section", "Paragraph", "Run", "Span", "Bold", "Italic", "Underline", "LineBreak",
        "List", "ListItem", "TextDecoration", "TextDecorationCollection", "SolidColorBrush",
        "Span.TextDecorations", "Run.TextDecorations", "Paragraph.TextDecorations",
        "Span.Foreground", "Span.Background", "Run.Foreground", "Run.Background",
        "Table", "Table.Columns", "TableColumn", "TableRowGroup", "TableRow", "TableCell"
    };
    private static readonly HashSet<string> Attributes = new(StringComparer.Ordinal)
    {
        "FontFamily", "FontSize", "FontWeight", "FontStyle", "FontStretch", "Foreground", "Background",
        "TextDecorations", "BaselineAlignment", "Text", "TextAlignment", "FlowDirection", "LineHeight",
        "LineStackingStrategy", "TextIndent", "Margin", "Padding", "BorderBrush", "BorderThickness",
        "KeepTogether", "KeepWithNext", "IsHyphenationEnabled", "BreakPageBefore", "BreakColumnBefore",
        "MarkerStyle", "MarkerOffset", "StartIndex", "Location", "PenOffset", "PenOffsetUnit",
        "PenThicknessUnit", "Color", "Opacity",
        "NumberSubstitution.CultureSource", "NumberSubstitution.Substitution",
        "CellSpacing", "Width", "ColumnSpan", "RowSpan"
    };

    internal static string Save(TextRange range)
    {
        using var stream = new MemoryStream();
        range.Save(stream, DataFormats.Xaml);
        return Prefix + Encoding.UTF8.GetString(stream.ToArray()).TrimStart('\uFEFF');
    }

    internal static void Load(TextRange range, string persisted)
    {
        if (!persisted.StartsWith(Prefix, StringComparison.Ordinal))
        {
            using var legacy = new MemoryStream(Encoding.Latin1.GetBytes(persisted));
            range.Load(legacy, DataFormats.Rtf);
            return;
        }

        var source = persisted[Prefix.Length..];
        using var reader = XmlReader.Create(new StringReader(source), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        var root = XElement.Load(reader, LoadOptions.PreserveWhitespace);
        if (root.DescendantNodes().OfType<XProcessingInstruction>().Any())
            throw new InvalidDataException("Инструкция обработки в документе заметки не поддерживается.");
        foreach (var element in root.DescendantsAndSelf())
        {
            if (element.Name.Namespace != Presentation || !Elements.Contains(element.Name.LocalName))
                throw new InvalidDataException($"Неизвестный элемент заметки: {element.Name.LocalName}.");
            foreach (var attribute in element.Attributes())
            {
                if (attribute.IsNamespaceDeclaration ||
                    attribute.Name.Namespace == XNamespace.Xml && attribute.Name.LocalName is "lang" or "space")
                    continue;
                var name = attribute.Name.LocalName;
                if (attribute.Name.Namespace != XNamespace.None || !(Attributes.Contains(name) || TypographyProperties.Contains(name)) ||
                    attribute.Value.TrimStart().StartsWith('{') &&
                        !(name == "Text" && attribute.Value.TrimStart().StartsWith("{}", StringComparison.Ordinal)) ||
                    name == "FontFamily" && attribute.Value.IndexOfAny(['/', '\\', ':', '#']) >= 0)
                    throw new InvalidDataException($"Неизвестное свойство заметки: {name}.");
            }
        }
        // The serialized root carries the old inherited foreground. Inline colors remain explicit.
        if (root.Name == Presentation + "Section") root.Attribute("Foreground")?.Remove();
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(root.ToString(SaveOptions.DisableFormatting)));
        range.Load(stream, DataFormats.Xaml);
    }
}
