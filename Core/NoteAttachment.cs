namespace myslyandidei.Core;

public sealed record NoteAttachment(Guid Id, Guid NoteId, string Name, bool IsPdf, double Width, long Length)
{
    public string SizeLabel => $"{Length / 1024d:N1} КБ";
}
