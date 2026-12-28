using System.Globalization;
using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using myslyandidei.Core;

namespace myslyandidei.Data;

public sealed partial class SqliteNotebookStore : INotebookStore
{
    private readonly string _connectionString;
    private readonly string _path;

    public SqliteNotebookStore(string path)
    {
        _path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _path,
            ForeignKeys = true,
            Pooling = false,
            DefaultTimeout = 2
        }.ToString();

        var existing = File.Exists(_path) && new FileInfo(_path).Length > 0;
        using var connection = Open();
        using var version = connection.CreateCommand();
        version.CommandText = "PRAGMA user_version";
        long schema = (long)version.ExecuteScalar()!;
        if (schema > 3)
            throw new InvalidDataException("Блокнот создан более новой версией приложения.");
        if (schema == 3)
            return;
        if (existing)
        {
            var backupFolder = Path.Combine(Path.GetDirectoryName(_path)!, "Backups");
            Directory.CreateDirectory(backupFolder);
            var backup = Path.Combine(backupFolder,
                $"before-v{schema}-to-v3-{Path.GetFileNameWithoutExtension(_path)}-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}-{Guid.NewGuid():N}.sqlite");
            Backup(backup);
            if (string.Equals(Path.GetFileName(_path), "notebook.sqlite", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var draftName in new[] { "recovery.json", "quick-recovery.json" })
                {
                    var draftPath = Path.Combine(Path.GetDirectoryName(_path)!, draftName);
                    if (File.Exists(draftPath))
                        File.Copy(draftPath, Path.ChangeExtension(backup, draftName));
                }
            }
        }

        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        if (schema == 0)
        {
            command.CommandText = """
            CREATE TABLE IF NOT EXISTS note_groups (
                id TEXT PRIMARY KEY, name TEXT NOT NULL, kind INTEGER NOT NULL CHECK(kind IN (0, 1))
            );
            CREATE TABLE IF NOT EXISTS notes (
                id TEXT PRIMARY KEY, title TEXT NOT NULL, rich_text TEXT NOT NULL, plain_text TEXT NOT NULL,
                folder_id TEXT REFERENCES note_groups(id) ON DELETE SET NULL,
                category_id TEXT REFERENCES note_groups(id) ON DELETE SET NULL,
                favorite INTEGER NOT NULL, pinned INTEGER NOT NULL,
                created TEXT NOT NULL, updated TEXT NOT NULL, checklist TEXT NOT NULL
            );
            """;
            command.ExecuteNonQuery();
        }
        if (schema < 2)
        {
            command.CommandText = """
            ALTER TABLE notes ADD COLUMN details TEXT NOT NULL DEFAULT '{}';
            CREATE TABLE settings (key TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE templates (id TEXT PRIMARY KEY, name TEXT NOT NULL, content TEXT NOT NULL);
            CREATE TABLE attachments (
                id TEXT PRIMARY KEY, note_id TEXT NOT NULL REFERENCES notes(id) ON DELETE CASCADE,
                name TEXT NOT NULL, kind INTEGER NOT NULL CHECK(kind IN (0, 1)),
                width REAL NOT NULL, content BLOB NOT NULL
            );
            CREATE INDEX attachments_note ON attachments(note_id);
            """;
            command.ExecuteNonQuery();
        }
        command.CommandText = "ALTER TABLE attachments ADD COLUMN placement TEXT; PRAGMA user_version = 3;";
        command.ExecuteNonQuery();
        transaction.Commit();
    }

    public IReadOnlyList<Note> ReadNotes()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, title, rich_text, plain_text, folder_id, category_id, favorite, pinned, created, updated, checklist, details
            FROM notes
            """;
        using var reader = command.ExecuteReader();
        var notes = new List<Note>();
        while (reader.Read())
        {
            notes.Add(new Note(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetGuid(4), reader.IsDBNull(5) ? null : reader.GetGuid(5),
                reader.GetBoolean(6), reader.GetBoolean(7),
                DateTimeOffset.ParseExact(reader.GetString(8), "O", CultureInfo.InvariantCulture),
                DateTimeOffset.ParseExact(reader.GetString(9), "O", CultureInfo.InvariantCulture),
                JsonSerializer.Deserialize<ChecklistItem[]>(reader.GetString(10)) ?? [])
            {
                Details = JsonSerializer.Deserialize<NoteDetails>(reader.GetString(11)) ?? new()
            });
        }
        return notes;
    }

    public IReadOnlyList<NoteGroup> ReadGroups()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, name, kind FROM note_groups";
        using var reader = command.ExecuteReader();
        var groups = new List<NoteGroup>();
        while (reader.Read())
            groups.Add(new(reader.GetGuid(0), reader.GetString(1), (GroupKind)reader.GetInt32(2)));
        return groups;
    }

    public void Save(Note note) => Execute("""
        INSERT INTO notes (id, title, rich_text, plain_text, folder_id, category_id, favorite, pinned, created, updated, checklist, details)
        VALUES ($id, $title, $rich, $plain, $folder, $category, $favorite, $pinned, $created, $updated, $checklist, $details)
        ON CONFLICT(id) DO UPDATE SET title = excluded.title, rich_text = excluded.rich_text,
            plain_text = excluded.plain_text, folder_id = excluded.folder_id, category_id = excluded.category_id,
            favorite = excluded.favorite, pinned = excluded.pinned, updated = excluded.updated,
            checklist = excluded.checklist, details = excluded.details
        """, ("$id", note.Id), ("$title", note.Title), ("$rich", note.RichText), ("$plain", note.PlainText),
        ("$folder", note.FolderId), ("$category", note.CategoryId), ("$favorite", note.IsFavorite),
        ("$pinned", note.IsPinned), ("$created", note.Created.ToString("O", CultureInfo.InvariantCulture)),
        ("$updated", note.Updated.ToString("O", CultureInfo.InvariantCulture)),
        ("$checklist", JsonSerializer.Serialize(note.Checklist)), ("$details", JsonSerializer.Serialize(note.Details)));

    public void Delete(Guid id)
    {
        var attachments = ReadAttachments(id);
        Execute("DELETE FROM notes WHERE id = $id", ("$id", id));
        foreach (var attachment in attachments)
            RemoveAttachmentCopy(attachment);
    }

    public void Save(NoteGroup group) => Execute("""
        INSERT INTO note_groups (id, name, kind) VALUES ($id, $name, $kind)
        ON CONFLICT(id) DO UPDATE SET name = excluded.name
        """, ("$id", group.Id), ("$name", group.Name), ("$kind", (int)group.Kind));

    public void DeleteGroup(Guid id) => Execute("DELETE FROM note_groups WHERE id = $id", ("$id", id));

    public void Backup(string path)
    {
        path = Path.GetFullPath(path);
        if (string.Equals(path, _path, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Выберите отдельный файл для резервной копии.");

        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var source = Open())
            using (var target = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = temporary,
                Pooling = false
            }.ToString()))
            {
                target.Open();
                source.BackupDatabase(target);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private void Execute(string sql, params (string Name, object? Value)[] parameters)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        command.ExecuteNonQuery();
    }
}
