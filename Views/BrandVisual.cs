using System.Windows;
using System.Windows.Media.Imaging;

namespace myslyandidei.Views;

public static class BrandVisual
{
    internal static readonly Uri IconUri = new("pack://application:,,,/myslyandidei;component/Assets/myslyandidei.ico");
    private static readonly Uri MarkUri = new("pack://application:,,,/myslyandidei;component/Assets/myslyandidei-mark.png");
    private static BitmapFrame? _mark;
    public static BitmapFrame Mark
    {
        get
        {
            if (_mark is not null) return _mark;
            using var stream = Application.GetResourceStream(MarkUri)!.Stream;
            var mark = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            mark.Freeze();
            return _mark = mark;
        }
    }

    internal static System.Drawing.Icon CreateTrayIcon()
    {
        var size = System.Windows.Forms.SystemInformation.SmallIconSize;
        using var ico = Application.GetResourceStream(IconUri)!.Stream;
        using var frame = new System.Drawing.Icon(ico, size.Width, size.Height);
        return (System.Drawing.Icon)frame.Clone();
    }
}
