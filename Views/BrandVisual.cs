using System.Windows;
using System.Windows.Media.Imaging;

namespace myslyandidei.Views;

public static class BrandVisual
{
    internal static readonly Uri IconUri = new("pack://application:,,,/myslyandidei;component/Assets/myslyandidei.ico");
    private static BitmapFrame? _mark;
    public static BitmapFrame Mark
    {
        get
        {
            if (_mark is not null) return _mark;
            using var stream = Application.GetResourceStream(IconUri)!.Stream;
            var decoder = new IconBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            _mark = decoder.Frames.OrderBy(frame => Math.Abs(frame.PixelWidth - 64)).First();
            return _mark;
        }
    }
}
