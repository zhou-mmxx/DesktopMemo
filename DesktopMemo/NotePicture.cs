using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace DesktopMemo;

// A display width belongs to an occurrence in the text. Reusing the same
// pixels elsewhere must not resize the earlier copy or duplicate its blob.
internal sealed record PicturePlacement(NotePicture Photo, int Width = 0)
{
    internal string Token => Width == 0 ? Photo.Token : $"![图片](memo-image:{Photo.Id}?w={Width})";

    internal static IEnumerable<(string Text, PicturePlacement? Image)> Split(string value, Memo? page)
    {
        int index = 0;
        foreach (Match m in NotePicture.Placeholder.Matches(value))
        {
            if (page == null || !page.Pictures.TryGetValue(m.Groups[1].Value, out var image)) continue;
            if (m.Index > index) yield return (value[index..m.Index], null);
            int.TryParse(m.Groups[2].Value, out int width);
            yield return ("", new PicturePlacement(image, width));
            index = m.Index + m.Length;
        }
        if (index < value.Length) yield return (value[index..], null);
    }
}

// The body stores only a local, content-addressed reference. Loading a note never
// opens a file or a remote URL supplied in its text.
internal sealed class NotePicture
{
    internal static readonly Regex Placeholder = new(@"!\[图片\]\(memo-image:([a-f0-9]{64})(?:\?w=([0-9]{1,4}))?\)", RegexOptions.Compiled);
    internal const int MaxBytes = 64 * 1024 * 1024;
    internal const string FileFilter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.webp|所有文件|*.*";
    internal string Id { get; }
    internal string Token => $"![图片](memo-image:{Id})";
    private Func<byte[]> load;
    private WeakReference<byte[]>? buffer;
    internal byte[] Bytes
    {
        get
        {
            if (buffer != null && buffer.TryGetTarget(out var cached)) return cached;
            var bytes = load();
            buffer = new(bytes);
            return bytes;
        }
    }
    private WeakReference<BitmapSource>? thumbnail, display;

    internal NotePicture(string id, Func<byte[]> read)
    {
        Id = id;
        load = read;
    }

    // Once committed, the database owns the full-size image. Holding a library
    // thumbnail must not keep the original bytes alive for the entire session.
    internal void UseSource(Func<byte[]> read) => load = read;

    internal static string Describe(string text)
    {
        int count = 0;
        var plain = NoteMarkup.Plain(Placeholder.Replace(text, _ => { count++; return ""; }), false);
        return $"{plain.Count(c => !char.IsWhiteSpace(c))} 字" + (count > 0 ? $" · {count} 张图片" : "");
    }

    internal static NotePicture FromFile(string path)
    {
        using var file = File.OpenRead(path);
        return FromStream(file);
    }

    internal static NotePicture FromStream(Stream input)
    {
        if (input.CanSeek)
        {
            if (input.Length > MaxBytes) throw new InvalidDataException("单张图片不能超过 64 MB。");
            input.Position = 0;
        }
        var frame = BitmapDecoder.Create(input, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
        return FromBitmap(frame);
    }

    internal static NotePicture FromBitmap(BitmapSource bitmap)
    {
        if (bitmap.PixelWidth < 1 || bitmap.PixelHeight < 1 || (long)bitmap.PixelWidth * bitmap.PixelHeight > 48_000_000)
            throw new InvalidDataException("请将图片缩小到 4800 万像素以内。");
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        if (stream.Length > MaxBytes) throw new InvalidDataException("转换后的图片过大，请先缩小图片。");
        var png = stream.ToArray();
        return new NotePicture(Convert.ToHexStringLower(SHA256.HashData(png)), () => png);
    }

    internal BitmapSource Decode(int maxEdge = 1500)
    {
        var cache = maxEdge <= 192 ? thumbnail : display;
        if (maxEdge != 0 && cache != null && cache.TryGetTarget(out var cached)) return cached;
        using var stream = new MemoryStream(Bytes, false);
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
        int width = frame.PixelWidth, height = frame.PixelHeight;
        if ((long)width * height > 48_000_000) throw new InvalidDataException("图片尺寸过大。");
        stream.Position = 0;
        var image = new BitmapImage();
        image.BeginInit();
        image.StreamSource = stream;
        image.CacheOption = BitmapCacheOption.OnLoad;
        if (maxEdge > 0 && Math.Max(width, height) > maxEdge)
        {
            if (width > height) image.DecodePixelWidth = maxEdge;
            else image.DecodePixelHeight = maxEdge;
        }
        image.EndInit();
        image.Freeze();
        if (maxEdge is > 0 and <= 192)
        {
            // BitmapImage retains StreamSource even after the stream is closed.
            var small = new WriteableBitmap(image);
            small.Freeze();
            thumbnail = new(small);
            return small;
        }
        else if (maxEdge > 0) display = new(image);
        return image;
    }
}
