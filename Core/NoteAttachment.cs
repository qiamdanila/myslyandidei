namespace myslyandidei.Core;

public sealed record NoteAttachment(Guid Id, Guid NoteId, string Name, bool IsPdf, double Width, long Length)
{
    public ImagePlacement? Placement { get; init; }
    public string SizeLabel => $"{Length / 1024d:N1} КБ";
}

public sealed record ImagePlacement(double X, double Y, double Width, double Height, double Angle, int Layer)
{
    public bool IsValid => double.IsFinite(X) && double.IsFinite(Y) && X is >= 0 and <= 800 && Y is >= 0 and <= 30000 &&
        double.IsFinite(Width) && double.IsFinite(Height) && Width is >= 1 and <= 760 && Height is >= 1 and <= 3000 &&
        double.IsFinite(Angle) && Angle is >= -360 and <= 360;
}
