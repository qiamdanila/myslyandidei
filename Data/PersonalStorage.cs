using System.Text.Json;
using System.IO;
using myslyandidei.Core;

namespace myslyandidei.Data;

public sealed partial class SqliteNotebookStore
{
    public T? ReadSetting<T>(string key)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM settings WHERE key=$key";
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteScalar() is string content ? JsonSerializer.Deserialize<T>(content) : default;
    }

    public void SaveSetting<T>(string key, T value) => Execute("""
        INSERT INTO settings VALUES ($key,$value) ON CONFLICT(key) DO UPDATE SET value=excluded.value
        """, ("$key", key), ("$value", JsonSerializer.Serialize(value)));

    public IReadOnlyList<NoteTemplate> ReadTemplates()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT content FROM templates ORDER BY name";
        using var reader = command.ExecuteReader();
        var templates = new List<NoteTemplate>();
        while (reader.Read())
            if (JsonSerializer.Deserialize<NoteTemplate>(reader.GetString(0)) is { } template)
                templates.Add(template);
        return templates;
    }

    public void SaveTemplate(NoteTemplate template) => Execute("""
        INSERT INTO templates VALUES ($id,$name,$content)
        ON CONFLICT(id) DO UPDATE SET name=excluded.name, content=excluded.content
        """, ("$id", template.Id), ("$name", template.Name), ("$content", JsonSerializer.Serialize(template)));

    public void DeleteTemplate(Guid id) => Execute("DELETE FROM templates WHERE id=$id", ("$id", id));

    public IReadOnlyList<NoteAttachment> ReadAttachments(Guid note)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id,name,kind,width,length(content),placement FROM attachments WHERE note_id=$note ORDER BY rowid";
        command.Parameters.AddWithValue("$note", note);
        using var reader = command.ExecuteReader();
        var attachments = new List<NoteAttachment>();
        while (reader.Read())
        {
            ImagePlacement? placement = null;
            if (!reader.IsDBNull(5))
            {
                try { placement = JsonSerializer.Deserialize<ImagePlacement>(reader.GetString(5)); }
                catch (JsonException) { }
            }
            attachments.Add(new NoteAttachment(reader.GetGuid(0), note, reader.GetString(1), reader.GetBoolean(2), reader.GetDouble(3), reader.GetInt64(4))
            {
                Placement = placement is { IsValid: true } && !reader.GetBoolean(2) ? placement : null
            });
        }
        return attachments;
    }

    public NoteAttachment AddAttachment(Guid note, string name, bool pdf, byte[] bytes)
    {
        var extension = Path.GetExtension(name).ToLowerInvariant();
        if (pdf ? extension != ".pdf" : extension is not (".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp"))
            throw new IOException("Этот тип вложения не поддерживается.");
        var attachment = new NoteAttachment(Guid.NewGuid(), note, Path.GetFileName(name), pdf, 180, bytes.LongLength);
        var copy = AttachmentPath(attachment);
        WriteAtomic(copy, bytes);
        try
        {
            Execute("INSERT INTO attachments (id,note_id,name,kind,width,content) VALUES ($id,$note,$name,$kind,$width,$bytes)", ("$id", attachment.Id),
                ("$note", note), ("$name", attachment.Name), ("$kind", pdf), ("$width", attachment.Width), ("$bytes", bytes));
        }
        catch { File.Delete(copy); throw; }
        return attachment;
    }

    public byte[] ReadAttachment(NoteAttachment attachment)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT content FROM attachments WHERE id=$id AND note_id=$note";
        command.Parameters.AddWithValue("$id", attachment.Id);
        command.Parameters.AddWithValue("$note", attachment.NoteId);
        return command.ExecuteScalar() as byte[] ?? throw new FileNotFoundException("Вложение отсутствует в базе.");
    }

    public string MaterializeAttachment(NoteAttachment attachment)
    {
        var path = AttachmentPath(attachment);
        WriteAtomic(path, ReadAttachment(attachment));
        return path;
    }

    public void ResizeAttachment(NoteAttachment attachment, double width) =>
        Execute("UPDATE attachments SET width=$width WHERE id=$id", ("$id", attachment.Id), ("$width", Math.Clamp(width, 64, 500)));

    public void PlaceAttachment(NoteAttachment attachment, ImagePlacement? placement)
    {
        if (attachment.IsPdf || placement is { IsValid: false })
            throw new IOException("Недопустимое положение изображения.");
        Execute("UPDATE attachments SET placement=$placement WHERE id=$id AND note_id=$note AND kind=0",
            ("$placement", placement is null ? null : JsonSerializer.Serialize(placement)),
            ("$id", attachment.Id), ("$note", attachment.NoteId));
    }

    public void DeleteAttachment(NoteAttachment attachment)
    {
        Execute("DELETE FROM attachments WHERE id=$id", ("$id", attachment.Id));
        RemoveAttachmentCopy(attachment);
    }

    private void RemoveAttachmentCopy(NoteAttachment attachment)
    {
        try { File.Delete(AttachmentPath(attachment)); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private string AttachmentPath(NoteAttachment attachment)
    {
        var directory = Path.Combine(Path.GetDirectoryName(_path)!, "Attachments");
        Directory.CreateDirectory(directory);
        var extension = Path.GetExtension(attachment.Name).ToLowerInvariant();
        if (extension is not (".pdf" or ".png" or ".jpg" or ".jpeg" or ".bmp" or ".webp"))
            throw new IOException("Некорректное расширение вложения.");
        return Path.Combine(directory, attachment.Id.ToString("N") + extension);
    }

    private static void WriteAtomic(string path, byte[] bytes)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllBytes(temporary, bytes); File.Move(temporary, path, overwrite: true); }
        finally { File.Delete(temporary); }
    }
}
