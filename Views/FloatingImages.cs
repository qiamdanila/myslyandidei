using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using myslyandidei.Core;

namespace myslyandidei.Views;

public partial class NoteEditorView
{
    private const double BoardWidth = 800;
    private readonly Dictionary<Guid, (FrameworkElement Tile, ImagePlacement Placement)> _floating = [];
    private double BoardScale => Math.Clamp(FloatingCanvas.ActualWidth / BoardWidth, .1, 1);

    private void PositionFloatingImages()
    {
        var scale = BoardScale;
        var maxBottom = 0d;
        foreach (var (tile, placement) in _floating.Values)
        {
            PlaceTile(tile, placement);
            maxBottom = Math.Max(maxBottom, placement.Y + placement.Height / 2 +
                Math.Sqrt(placement.Width * placement.Width + placement.Height * placement.Height) / 2);
        }
        var padding = Body.Document.PagePadding;
        var baseExtent = Math.Max(0, Body.ExtentHeight - Math.Max(0, padding.Bottom - 5));
        var bottom = _floating.Count == 0 ? 5 : Math.Max(5, maxBottom * scale + 20 - baseExtent);
        if (Math.Abs(padding.Bottom - bottom) >= 1)
            Body.Document.PagePadding = new Thickness(5, 5, 5, bottom);
    }

    private void PlaceTile(FrameworkElement tile, ImagePlacement model)
    {
        var scale = BoardScale;
        Canvas.SetLeft(tile, model.X * scale);
        Canvas.SetTop(tile, model.Y * scale - Body.VerticalOffset);
        Canvas.SetZIndex(tile, model.Layer);
        tile.Width = model.Width * scale;
        tile.Height = model.Height * scale;
        ((RotateTransform)tile.RenderTransform).Angle = model.Angle;
    }

    private void AddFloatingTile(NoteAttachment item, ImageSource image)
    {
        if (item.Placement is not { } position || AttachmentHost is not { PersonalStore: { } store } main) return;
        var tile = new Grid { RenderTransformOrigin = new Point(.5, .5), RenderTransform = new RotateTransform(),
            ToolTip = item.Name };
        var picture = new Image { Source = image, Stretch = Stretch.Fill };
        tile.Children.Add(picture);
        var outline = new Border { BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        outline.SetResourceReference(Border.BorderBrushProperty, "MutedBrush");
        tile.Children.Add(outline);
        var handles = new List<Thumb>();

        void Save(ImagePlacement value)
        {
            main.PersonalAction(() => store.PlaceAttachment(item, value));
            RefreshAttachments();
        }

        Thumb DragThumb(Cursor cursor, Func<ImagePlacement, Vector, ImagePlacement> change)
        {
            var thumb = new Thumb { Cursor = cursor, Focusable = false };
            Point start = default;
            ImagePlacement original = position;
            thumb.DragStarted += (_, _) => { start = Mouse.GetPosition(FloatingCanvas); original = position; };
            thumb.DragDelta += (_, _) =>
            {
                var delta = (Mouse.GetPosition(FloatingCanvas) - start) / BoardScale;
                position = change(original, delta);
                _floating[item.Id] = (tile, position);
                PlaceTile(tile, position);
            };
            thumb.DragCompleted += (_, e) => Save(e.Canceled ? original : position);
            tile.Children.Add(thumb);
            return thumb;
        }

        var move = DragThumb(Cursors.SizeAll, (model, delta) => model with
        {
            X = Math.Clamp(model.X + delta.X, 0, BoardWidth - model.Width),
            Y = Math.Clamp(model.Y + delta.Y, 0, 30000)
        });
        var grip = new FrameworkElementFactory(typeof(Border));
        grip.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        move.Template = new ControlTemplate(typeof(Thumb)) { VisualTree = grip };
        foreach (var (left, top) in new[] { (true, true), (true, false), (false, true), (false, false) })
        {
            var thumb = DragThumb(left == top ? Cursors.SizeNWSE : Cursors.SizeNESW, (model, rawDelta) =>
            {
                var delta = new RotateTransform(-model.Angle).Transform(new Point(rawDelta.X, rawDelta.Y));
                var x = left ? -model.Width : model.Width;
                var y = top ? -model.Height : model.Height;
                var ratio = 1 + (delta.X * x + delta.Y * y) / (x * x + y * y);
                var minimum = Math.Max(1 / model.Height, 28 / model.Width);
                var maximum = Math.Min(760 / model.Width, 3000 / model.Height);
                var factor = Math.Clamp(ratio, Math.Min(minimum, maximum), maximum);
                var width = model.Width * factor;
                var height = model.Height * factor;
                return model with { Width = width, Height = height,
                    X = Math.Clamp(left ? model.X + model.Width - width : model.X, 0, BoardWidth - width),
                    Y = Math.Clamp(top ? model.Y + model.Height - height : model.Y, 0, 30000) };
            });
            thumb.Width = thumb.Height = 10;
            thumb.HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            thumb.VerticalAlignment = top ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            var dot = new FrameworkElementFactory(typeof(Border));
            dot.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
            dot.SetResourceReference(Border.BackgroundProperty, "MutedBrush");
            thumb.Template = new ControlTemplate(typeof(Thumb)) { VisualTree = dot };
            thumb.Visibility = Visibility.Collapsed;
            handles.Add(thumb);
        }
        tile.MouseEnter += (_, _) =>
        {
            outline.Visibility = Visibility.Visible;
            foreach (var handle in handles) handle.Visibility = Visibility.Visible;
        };
        tile.MouseLeave += (_, _) =>
        {
            if (Mouse.Captured is Thumb) return;
            outline.Visibility = Visibility.Collapsed;
            foreach (var handle in handles) handle.Visibility = Visibility.Collapsed;
        };
        tile.PreviewMouseWheel += (_, args) =>
        {
            Body.ScrollToVerticalOffset(Math.Max(0, Body.VerticalOffset - args.Delta / 2d));
            args.Handled = true;
        };
        var menu = new ContextMenu();
        void Option(string title, Action run)
        {
            var command = new MenuItem { Header = title };
            command.Click += (_, _) => run();
            menu.Items.Add(command);
        }
        Option("Повернуть влево на 15°", () => Save(position with { Angle = (position.Angle - 15) % 360 }));
        Option("Повернуть вправо на 15°", () => Save(position with { Angle = (position.Angle + 15) % 360 }));
        Option("Сбросить поворот", () => Save(position with { Angle = 0 }));
        Option("На передний план", () => Save(position with { Layer = _floating.Values.Max(entry => entry.Placement.Layer) + 1 }));
        Option("На задний план", () => Save(position with { Layer = _floating.Values.Min(entry => entry.Placement.Layer) - 1 }));
        menu.Items.Add(new Separator());
        Option("Вернуть в обычные вложения", () =>
        {
            main.PersonalAction(() => store.PlaceAttachment(item, null));
            RefreshAttachments();
        });
        Option("Удалить изображение", () =>
        {
            if (!new NotebookDialogs(main).Confirm($"Удалить изображение «{item.Name}»?")) return;
            main.PersonalAction(() => store.DeleteAttachment(item));
            RefreshAttachments();
        });
        tile.ContextMenu = menu;
        FloatingCanvas.Children.Add(tile);
        _floating[item.Id] = (tile, position);
    }
}
