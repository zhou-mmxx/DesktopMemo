using System.Text;
using System.Text.RegularExpressions;

namespace DesktopMemo;

internal static class NoteFiles
{
    private const string Checklist = "<!-- DesktopMemo:checklist -->";
    private const string Draft = "<!-- DesktopMemo:draft -->";
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly Regex ImageLink = new(
        @"!\[(?<alt>[^\]\r\n]*)\]\(\s*(?:<(?<url>[^>\r\n]+)>|(?<url>[^)\r\n]+?))(?:\s+""(?<title>[^""\r\n]*)"")?\s*\)",
        RegexOptions.Compiled, TimeSpan.FromSeconds(1));
    private static readonly Regex Device = new(@"^(?:con|prn|aux|nul|com[1-9]|lpt[1-9])(?:\.|$)", RegexOptions.IgnoreCase);

    internal static string FileName(string label)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var name = string.Concat(label.Select(c => invalid.Contains(c) ? '_' : c)).Trim();
        if (name.Length > 80) name = name[..(char.IsHighSurrogate(name[79]) ? 79 : 80)];
        name = name.TrimEnd(' ','.');
        if (name.Length == 0) return "无标题笔记";
        return Device.IsMatch(name) ? "_" + name : name;
    }

    private static bool IsMarkdown(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".md" or ".markdown" => true,
        ".txt" => false,
        _ => throw new InvalidDataException("请选择 .md、.markdown 或 .txt 文件。")
    };

    private static string ReadText(string file)
    {
        string text;
        try { text = File.ReadAllText(file, Utf8); }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            text = File.ReadAllText(file, Encoding.GetEncoding(54936,
                EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback));
        }
        if (text.Contains('\0')) throw new InvalidDataException("文件含有二进制数据，请选择文本文件。");
        return text.ReplaceLineEndings("\r\n");
    }

    // Only use local image files inside the chosen note's directory. A document
    // cannot trigger downloads or read files through junctions or parent paths.
    private static string? LocalImage(string directory, string url)
    {
        string relative = Uri.UnescapeDataString(url.Trim()).Replace('/','\\');
        if (relative.Contains(':') || Path.IsPathRooted(relative) ||
            !PictureClipboard.Extensions.Contains(Path.GetExtension(relative))) return null;
        string file = directory;
        foreach (string segment in relative.Split('\\'))
        {
            if (segment == ".") continue;
            if (segment.Length == 0 || segment.EndsWith('.') || segment.EndsWith(' ') ||
                Device.IsMatch(segment) || segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
            file = Path.Combine(file,segment);
            if (File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint)) return null;
        }
        return File.Exists(file) ? file : null;
    }

    internal static Memo Read(string file, string book, out int skippedImages)
    {
        bool markdown = IsMarkdown(file);
        string raw = ReadText(file);
        var page = new Memo { OnDesktop = false, Book = book, Title = Path.GetFileNameWithoutExtension(file) };
        skippedImages = 0;
        if (!markdown) { page.Body = raw; return page; }
        string directory = Path.GetDirectoryName(Path.GetFullPath(file))!;
        var lines = raw.Split("\r\n");
        int start = 0;
        if (lines[0].StartsWith("# ") && lines[0].Trim().Length > 1 && lines[0].Length <= 152 &&
            !lines[0].Contains("!["))
        {
            page.Title = NoteMarkup.Plain(lines[0][2..].Trim());
            start++;
            if (start < lines.Length && lines[start].Length == 0) start++;
        }
        if (start < lines.Length && lines[start] == Checklist)
        {
            var list = new Memo { IsList = true, OnDesktop = false, Book = book, Title = page.Title };
            Todo? current = null;
            for (int i = start + 1; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line == Draft) { list.Draft = string.Join("\r\n", lines.Skip(i+1)); break; }
                if (line.StartsWith("  > ") && current != null)
                    current.Remark += (current.Remark.Length == 0 ? "" : "\r\n") + line[4..];
                else if (line.StartsWith("- [ ] ") || line.StartsWith("- [x] ") || line.StartsWith("- [X] "))
                    list.Tasks.Add(current = new Todo { Done = line[3] != ' ', Text = line[6..] });
                else if (line.Length != 0) throw new InvalidDataException("待办清单中有无法识别的行，原文件已保留。");
            }
            return list;
        }

        int missing = 0;
        var images = new Dictionary<string,NotePicture>(StringComparer.OrdinalIgnoreCase);
        string Embed(Match link)
        {
            try
            {
                string? path = LocalImage(directory, link.Groups["url"].Value);
                if (path != null)
                {
                    if (!images.TryGetValue(path, out var picture))
                        images[path] = picture = NotePicture.FromFile(path);
                    page.Pictures.TryAdd(picture.Id,picture);
                    var title = link.Groups["title"].Value;
                    if (title.StartsWith("width=") && int.TryParse(title.AsSpan(6), out int width) && width is > 0 and <= 8192)
                        return new PicturePlacement(picture,width).Token;
                    return picture.Token;
                }
            }
            catch (Exception e) when (PictureView.IsPictureError(e)) { }
            missing++;
            return link.Value;
        }

        string? fence = null;
        for (int i = start; i < lines.Length; i++)
        {
            string line = lines[i];
            if (fence != null)
            {
                if (line.TrimEnd() == fence) { fence = null; lines[i] = ""; }
                else lines[i] = NoteMarkup.Code + line;
                continue;
            }
            if (line.StartsWith("~~~") || line.StartsWith("```"))
            {
                fence = new string(line[0], line.TakeWhile(c => c == line[0]).Count());
                lines[i] = "";
                continue;
            }
            if (line.StartsWith(NoteMarkup.Code)) continue;
            if (line.StartsWith("* ") || line.StartsWith("+ ")) line = "- " + line[2..];
            if (line.TrimEnd() is "***" or "___") line = "---";
            lines[i] = ImageLink.Replace(line,Embed);
        }
        page.Body = string.Join("\r\n",lines.Skip(start));
        skippedImages = missing;
        return page;
    }

    private static string Available(string parent, string name, string extension = "")
    {
        string path = Path.Combine(parent, name + extension);
        for (int n = 2; File.Exists(path) || Directory.Exists(path); n++)
            path = Path.Combine(parent, $"{name} ({n}){extension}");
        return path;
    }

    private static string ListText(Memo page, bool markdown)
    {
        var lines = new List<string>();
        if (markdown) lines.Add(Checklist);
        foreach (var task in page.Tasks)
        {
            lines.Add((markdown ? task.Done ? "- [x] " : "- [ ] " : task.Done ? "☑ " : "☐ ") + task.Text);
            if (task.Remark.Length != 0)
                foreach (string line in task.Remark.ReplaceLineEndings("\n").Split('\n'))
                    lines.Add((markdown ? "  > " : "    ") + line);
        }
        if (page.Draft.Length != 0)
        {
            lines.Add(markdown ? Draft : "草稿");
            lines.Add(page.Draft);
        }
        return string.Join("\r\n", lines);
    }

    internal static void Write(Memo page, string path, bool replace = false)
    {
        bool markdown = IsMarkdown(path);
        string folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        if (!replace && File.Exists(path)) throw new IOException("同名文件已存在。");
        string? assets = null;
        var images = new Dictionary<string,string>();
        string Picture(Match token)
        {
            string hash = token.Groups[1].Value;
            if (!page.Pictures.TryGetValue(hash,out var photo)) return "[图片缺失]";
            if (assets == null)
            {
                assets = Available(folder, FileName(Path.GetFileNameWithoutExtension(path)) + ".assets");
                Directory.CreateDirectory(assets);
            }
            if (!images.TryGetValue(hash,out var image))
            {
                images[hash] = image = $"image-{images.Count + 1}.png";
                using var file = new FileStream(Path.Combine(assets,image), FileMode.CreateNew, FileAccess.Write);
                file.Write(photo.Bytes);
            }
            string relative = Path.GetFileName(assets);
            if (!markdown) return $"[图片 {relative}/{image}]";
            string width = token.Groups[2].Success ? $" \"width={token.Groups[2].Value}\"" : "";
            return $"![图片](<{Uri.EscapeDataString(relative)}/{image}>{width})";
        }
        string body = page.IsList ? ListText(page,markdown) : NotePicture.Placeholder.Replace(page.Body,Picture);
        if (!markdown && !page.IsList) body = NoteMarkup.Plain(body);
        string data = (markdown ? "# " : "") + page.PageTitle + "\r\n\r\n" + body;
        string temp = Path.Combine(folder,$".memo-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temp,data,Utf8);
            File.Move(temp,path,replace);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal static string WriteMany(IEnumerable<Memo> pages, string folder)
    {
        string root = Available(folder, $"备忘录导出 {DateTime.Now:yyyyMMdd-HHmmss}");
        Directory.CreateDirectory(root);
        foreach (var group in pages.Where(p => p.Deleted == null).GroupBy(p => p.BookName))
        {
            var book = Available(root,FileName(group.Key));
            Directory.CreateDirectory(book);
            foreach (var page in group)
                Write(page, Available(book,FileName(page.PageTitle),".md"));
        }
        return root;
    }
}
