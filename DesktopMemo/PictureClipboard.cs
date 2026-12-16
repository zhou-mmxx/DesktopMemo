using System.Text;
using System.Windows.Media.Imaging;

namespace DesktopMemo;

// Standard PNG/bitmap data for other apps, plus a bounded private format for
// selections that mix paragraphs and images. Never deserialize arbitrary objects.
internal static class PictureClipboard
{
    private const string Fragment = "DesktopMemo.NoteFragment.1";
    internal static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp" };
    internal static DataObject Create(string text, IReadOnlyDictionary<string, NotePicture> images)
    {
        var output = new DataObject();
        var selected = NotePicture.Placeholder.Matches(text).Select(m => m.Groups[1].Value)
            .Distinct().Where(images.ContainsKey).Select(id => images[id]).ToList();
        if (selected.Count == 0)
        {
            output.SetText(text);
            return output;
        }
        var first = selected[0];
        output.SetImage(first.Decode(0));
        output.SetData("PNG", new MemoryStream(first.Bytes, false), false);
        if (text != first.Token)
        {
            // When a resized picture alone is copied, other applications should
            // receive an image instead of choosing a text "[图片]" fallback.
            if (NotePicture.Placeholder.Match(text).Length != text.Length)
                output.SetText(NotePicture.Placeholder.Replace(text, "[图片]"));
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            var raw = Encoding.UTF8.GetBytes(text);
            if (raw.Length + selected.Sum(i => (long)i.Bytes.Length + 4) + 8 > 128 * 1024 * 1024)
                throw new InvalidDataException("剪贴板内容过大，请分次复制。");
            writer.Write(raw.Length);
            writer.Write(raw);
            writer.Write(selected.Count);
            foreach (var image in selected)
            {
                writer.Write(image.Bytes.Length);
                writer.Write(image.Bytes);
            }
            writer.Flush();
            output.SetData(Fragment, new MemoryStream(stream.ToArray(),false), false);
        }
        return output;
    }

    private static bool ReadFragment(Stream stream, out string text, out List<NotePicture> images)
    {
        text = "";
        images = [];
        if (!stream.CanSeek || stream.Length > 128 * 1024 * 1024) return false;
        stream.Position = 0;
        using var reader = new BinaryReader(stream, Encoding.UTF8, true);
        byte[] ReadPart()
        {
            int size = reader.ReadInt32();
            if (size <= 0 || size > NotePicture.MaxBytes || size > stream.Length - stream.Position)
                throw new InvalidDataException("剪贴板中的图文数据不完整。");
            return reader.ReadBytes(size);
        }
        text = Encoding.UTF8.GetString(ReadPart());
        int count = reader.ReadInt32();
        if (count <= 0 || count > 1024) return false;
        var references = NotePicture.Placeholder.Matches(text).Select(m => m.Groups[1].Value).ToHashSet();
        for (int i = 0; i < count; i++)
        {
            byte[] bytes = ReadPart();
            string hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
            var picture = new NotePicture(hash, () => bytes);
            if (!references.Remove(picture.Id)) return false;
            picture.Decode(192);
            images.Add(picture);
        }
        return true;
    }

    internal static (string Text, List<NotePicture> Pictures) Read(IDataObject source)
    {
        if (source.GetDataPresent(Fragment, false) && source.GetData(Fragment, false) is Stream fragment &&
            ReadFragment(fragment, out var mixed, out var images)) return (mixed, images);
        foreach (var format in new[] { "PNG", "image/png", "JFIF", "image/jpeg" })
        {
            if (!source.GetDataPresent(format, false)) continue;
            var value = source.GetData(format, false);
            using var buffer = value is byte[] bytes ? new MemoryStream(bytes, false) : null;
            if ((buffer ?? value as Stream) is Stream content)
                return ("", [NotePicture.FromStream(content)]);
        }
        if (source.GetDataPresent(DataFormats.FileDrop) && source.GetData(DataFormats.FileDrop) is string[] files)
        {
            var pictures = files.Where(f => Extensions.Contains(Path.GetExtension(f))).Select(NotePicture.FromFile).ToList();
            if (pictures.Count != 0) return ("", pictures);
        }
        if (source.GetDataPresent(DataFormats.Bitmap) && source.GetData(DataFormats.Bitmap) is BitmapSource bitmap)
        {
            // Windows CF_BITMAP has no defined alpha channel. Prefer PNG above
            // for transparent images and treat screenshots as opaque here.
            if (bitmap.Format == PixelFormats.Bgra32 || bitmap.Format == PixelFormats.Pbgra32)
                bitmap = new FormatConvertedBitmap(bitmap, PixelFormats.Bgr32, null, 0);
            return ("", [NotePicture.FromBitmap(bitmap)]);
        }
        string text = source.GetData(DataFormats.UnicodeText) as string ?? source.GetData(DataFormats.Text) as string ?? "";
        return (text, []);
    }
}
