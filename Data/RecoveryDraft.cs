using System.IO;
using System.Text.Json;
using myslyandidei.Core;

namespace myslyandidei.Data;

public sealed class RecoveryDraft(string path) : INoteDraft
{
    public void Write(Note note)
    {
        var temporary = path + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, note);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, path, overwrite: true);
    }

    public void Restore(INotebookStore store)
    {
        if (!File.Exists(path))
            return;

        Note note;
        using (var stream = File.OpenRead(path))
            note = JsonSerializer.Deserialize<Note>(stream)
                ?? throw new InvalidDataException("Не удалось прочитать черновик восстановления.");

        var stored = store.ReadNotes().FirstOrDefault(candidate => candidate.Id == note.Id);
        if (stored is null || stored.Updated < note.Updated)
            store.Save(note);

        Clear();
    }

    public void Clear() => File.Delete(path);
}
