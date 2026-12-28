using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using myslyandidei.Core;
using myslyandidei.Data;
using myslyandidei.ViewModels;

namespace myslyandidei.Views;

public partial class NoteEditorView
{
    private const int AttachmentLimit = 64 * 1024 * 1024;
    private MainWindow? AttachmentHost => Window.GetWindow(this) as MainWindow;

    private void AddFiles(IEnumerable<string> paths)
    {
        if (AttachmentHost is not { PersonalStore: { } store } main || DataContext is not NoteEditor note)
            return;
        foreach (var path in paths)
        {
            main.PersonalAction(() =>
            {
                var file = new FileInfo(path);
                if (!file.Exists || file.Length is <= 0 or > AttachmentLimit)
                    throw new IOException("Файл отсутствует, пуст или превышает 64 МБ.");
                var bytes = File.ReadAllBytes(path);
                var pdf = file.Extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase);
                if (pdf)
                {
                    if (!bytes.AsSpan(0, Math.Min(bytes.Length, 1024)).ContainsPdfHeader())
                        throw new IOException("Файл не содержит заголовок PDF.");
                }
                else DecodeAttachment(bytes, 560);
                store.AddAttachment(note.Id, file.Name, pdf, bytes);
            });
        }
        RefreshAttachments();
    }

    private void DropAttachments(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            e.Handled = true;
            AddFiles(files);
        }
    }

    private bool PasteAttachment(DataObjectPastingEventArgs args)
    {
        if (AttachmentHost is not { PersonalStore: { } store } main || DataContext is not NoteEditor note)
            return false;
        if (args.SourceDataObject.GetDataPresent(DataFormats.Bitmap) &&
            (args.SourceDataObject.GetData(DataFormats.Bitmap) as BitmapSource ?? Clipboard.GetImage()) is { } bitmap)
        {
            args.CancelCommand();
            main.PersonalAction(() =>
            {
                if ((long)bitmap.PixelWidth * bitmap.PixelHeight > 30_000_000)
                    throw new IOException("Изображение из буфера обмена слишком велико.");
                using var buffer = new MemoryStream();
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                encoder.Save(buffer);
                if (buffer.Length > AttachmentLimit)
                    throw new IOException("Вложение превышает 64 МБ.");
                store.AddAttachment(note.Id, "Из буфера обмена.png", false, buffer.ToArray());
            });
            RefreshAttachments();
            return true;
        }
        return false;
    }

    private void RefreshAttachments()
    {
        AttachmentStrip.Children.Clear();
        FloatingCanvas.Children.Clear();
        _floating.Clear();
        var host = AttachmentHost;
        var attachmentVisibility = host?.PersonalStore is null ? Visibility.Collapsed : Visibility.Visible;
        AttachmentButton.Visibility = SaveTemplateMenuItem.Visibility = attachmentVisibility;
        DeleteNoteButton.Visibility = host is null ? Visibility.Collapsed : Visibility.Visible;
        if (AttachmentHost is not { PersonalStore: { } store } main || DataContext is not NoteEditor note)
            return;
        main.PersonalAction(() =>
        {
            foreach (var item in store.ReadAttachments(note.Id))
            {
                var tile = new Button { ToolTip = item.Name, Margin = new Thickness(0, 0, 5, 0) };
                if (item.IsPdf) tile.Content = $"{item.Name} · {item.SizeLabel}";
                else
                {
                    try
                    {
                        var source = DecodeAttachment(store.ReadAttachment(item), 760);
                        if (item.Placement is not null)
                        {
                            AddFloatingTile(item, source);
                            continue;
                        }
                        tile.Content = new Image { Source = source,
                        Width = item.Width, MaxHeight = 88, Stretch = Stretch.Uniform }; }
                    catch (IOException) { tile.Content = $"{item.Name} · недоступно"; }
                }
                tile.Click += (_, _) => ShowAttachments(item.Id);
                AttachmentStrip.Children.Add(tile);
            }
        });
        PositionFloatingImages();
    }

    private void OpenAttachments(object sender, RoutedEventArgs e) => ShowAttachments(null);

    private void ShowAttachments(Guid? selected)
    {
        if (AttachmentHost is not { PersonalStore: { } store } main || DataContext is not NoteEditor note)
            return;
        main.PersonalAction(() =>
        {
            var panel = new StackPanel { Margin = new Thickness(20) };
            var window = FormattingDialogs.Dialog(main, "Вложения заметки", panel, 565);
            var picker = new ComboBox { Style = (Style)main.FindResource("EditorCombo"), DisplayMemberPath = nameof(NoteAttachment.Name) };
            panel.Children.Add(picker);
            var label = new TextBlock { Margin = new Thickness(1, 7, 0, 5) };
            panel.Children.Add(label);
            var preview = new Image { MaxHeight = 295, Stretch = Stretch.Uniform };
            panel.Children.Add(preview);
            var width = new Slider { Minimum = 64, Maximum = 500, Margin = new Thickness(0, 9, 0, 0), TickFrequency = 4 };
            var widthHost = new StackPanel();
            widthHost.Children.Add(new TextBlock { Text = "Ширина изображения в заметке" });
            widthHost.Children.Add(width);
            panel.Children.Add(widthHost);
            var controls = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            panel.Children.Add(controls);
            var add = new Button { Content = "Добавить файл…" };
            var open = new Button { Content = "Открыть PDF" };
            var copy = new Button { Content = "Сохранить копию…" };
            var remove = new Button { Content = "Удалить" };
            var place = new Button { Content = "На лист заметки" };
            var close = new Button { Content = "Готово", IsCancel = true };
            foreach (var button in new[] { add, open, copy, place, remove, close }) controls.Children.Add(button);
            bool updating = false;
            void Reload(Guid? id)
            {
                var items = store.ReadAttachments(note.Id);
                picker.ItemsSource = items;
                picker.SelectedItem = items.FirstOrDefault(item => item.Id == id) ?? items.FirstOrDefault();
            }
            picker.SelectionChanged += (_, _) =>
            {
                updating = true;
                var item = picker.SelectedItem as NoteAttachment;
                open.IsEnabled = item?.IsPdf == true;
                place.IsEnabled = item is { IsPdf: false };
                place.Content = item?.Placement is null ? "На лист заметки" : "В обычные вложения";
                copy.IsEnabled = remove.IsEnabled = item is not null;
                label.Text = item is null ? "Вложений пока нет." : $"{item.Name} · {item.SizeLabel}";
                widthHost.Visibility = item is { IsPdf: false } ? Visibility.Visible : Visibility.Collapsed;
                preview.Source = null;
                if (item is { IsPdf: false })
                {
                    width.Value = item.Width;
                    try { preview.Source = DecodeAttachment(store.ReadAttachment(item), 550); }
                    catch (IOException error) { label.Text += $" · {error.Message}"; }
                }
                updating = false;
            };
            width.ValueChanged += (_, _) =>
            {
                if (!updating && picker.SelectedItem is NoteAttachment item)
                    main.PersonalAction(() => store.ResizeAttachment(item, width.Value));
            };
            add.Click += (_, _) =>
            {
                var files = new OpenFileDialog { Multiselect = true, Filter = "Изображения и PDF|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.pdf" };
                if (files.ShowDialog(window) == true) { AddFiles(files.FileNames); Reload(null); }
            };
            place.Click += (_, _) =>
            {
                if (picker.SelectedItem is not NoteAttachment { IsPdf: false } item) return;
                main.PersonalAction(() =>
                {
                    if (item.Placement is not null) store.PlaceAttachment(item, null);
                    else
                    {
                        var image = DecodeAttachment(store.ReadAttachment(item), 500);
                        var ratio = image.PixelHeight / (double)image.PixelWidth;
                        var startWidth = Math.Clamp(Math.Min(Math.Clamp(item.Width, 70, 260), 800 / ratio), 1, 260);
                        var nextLayer = store.ReadAttachments(note.Id).Max(x => x.Placement?.Layer ?? 0) + 1;
                        store.PlaceAttachment(item, new ImagePlacement(490, Math.Clamp(Body.VerticalOffset / BoardScale + 25, 0, 30000),
                            startWidth, Math.Clamp(startWidth * ratio, 1, 3000), 0, nextLayer));
                    }
                    Reload(item.Id);
                });
            };
            open.Click += (_, _) =>
            {
                if (picker.SelectedItem is NoteAttachment { IsPdf: true } item)
                    main.PersonalAction(() =>
                    {
                        try { Process.Start(new ProcessStartInfo(store.MaterializeAttachment(item)) { UseShellExecute = true })?.Dispose(); }
                        catch (System.ComponentModel.Win32Exception error) { throw new IOException("Не удалось открыть PDF в Windows.", error); }
                    });
            };
            copy.Click += (_, _) =>
            {
                if (picker.SelectedItem is not NoteAttachment item) return;
                var destination = new SaveFileDialog { FileName = item.Name, DefaultExt = Path.GetExtension(item.Name), AddExtension = true };
                if (destination.ShowDialog(window) == true)
                    main.PersonalAction(() => File.WriteAllBytes(destination.FileName, store.ReadAttachment(item)));
            };
            remove.Click += (_, _) =>
            {
                if (picker.SelectedItem is NoteAttachment item &&
                    new NotebookDialogs(window).Confirm($"Удалить вложение «{item.Name}»?"))
                    main.PersonalAction(() => { store.DeleteAttachment(item); Reload(null); });
            };
            Reload(selected);
            if (picker.SelectedItem is null)
            {
                label.Text = "Вложений пока нет.";
                open.IsEnabled = copy.IsEnabled = remove.IsEnabled = false;
                place.IsEnabled = false;
                widthHost.Visibility = Visibility.Collapsed;
            }
            window.ShowDialog();
            RefreshAttachments();
        });
    }

    internal static BitmapImage DecodeAttachment(byte[] bytes, int width)
    {
        try
        {
            if (bytes.Length >= 12 && bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) &&
                bytes.AsSpan(8, 4).SequenceEqual("WEBP"u8))
            {
                using var codec = SkiaSharp.SKCodec.Create(new MemoryStream(bytes, writable: false));
                if (codec is null || (long)codec.Info.Width * codec.Info.Height > 30_000_000)
                    throw new IOException("Изображение WebP повреждено или превышает 30 мегапикселей.");
                using var decoded = SkiaSharp.SKBitmap.Decode(codec);
                using var png = decoded?.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
                bytes = png?.ToArray() ?? throw new IOException("Не удалось прочитать изображение WebP.");
            }
            using var stream = new MemoryStream(bytes, writable: false);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.StreamSource = stream;
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = width;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception error) when (error is FileFormatException or NotSupportedException or ArgumentException or InvalidOperationException)
        { throw new IOException("Изображение повреждено или для него недоступен кодек Windows.", error); }
    }
}

internal static class AttachmentSignatures
{
    internal static bool ContainsPdfHeader(this Span<byte> data) => data.IndexOf("%PDF-"u8) >= 0;
}
