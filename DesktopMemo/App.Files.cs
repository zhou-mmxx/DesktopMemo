using Microsoft.Win32;
using System.Text.RegularExpressions;

namespace DesktopMemo;

public partial class App
{
    private static bool FileError(Exception error) => PictureView.IsPictureError(error)
        || error is RegexMatchTimeoutException or System.Security.SecurityException;

    internal IReadOnlyList<Memo> ImportFiles(IEnumerable<string> paths, string book, out List<string> warnings)
    {
        warnings = [];
        var pages = new List<Memo>();
        foreach (string path in paths)
        {
            try
            {
                var page = NoteFiles.Read(path, book, out int skipped);
                pages.Add(page);
                if (skipped > 0) warnings.Add($"{Path.GetFileName(path)} 中有 {skipped} 张图片仅保留链接。");
            }
            catch (Exception e) when (FileError(e))
            {
                warnings.Add($"{Path.GetFileName(path)} 未导入。{e.Message}");
            }
        }
        if (pages.Count == 0) return pages;
        if (!Flush()) throw new IOException("尚有笔记未保存，请稍后重试。");
        // Commit the new pages and their images before publishing them to any
        // editor. Existing pages with identical titles are never overwritten.
        store.Save(pages);
        cards.AddRange(pages);
        return pages;
    }

    internal void ImportNotes(Window owner, string book)
    {
        string target = book.Length > 0 ? book : Memo.Unfiled;
        var dialog = new OpenFileDialog
        {
            Title = $"导入到「{target}」 · 可选择多个文件",
            Filter = "笔记文件|*.md;*.markdown;*.txt|Markdown 文档|*.md;*.markdown|纯文本|*.txt",
            Multiselect = true, CheckFileExists = true
        };
        if (dialog.ShowDialog(owner) != true) return;
        try
        {
            var pages = ImportFiles(dialog.FileNames,book,out var warnings);
            if (pages.Count > 0)
            {
                var home = OpenNotebook();
                home.Navigate(Shelf.Book,book);
                if (pages.Count == 1) home.OpenPage(pages[0]);
            }
            if (pages.Count != 1 || warnings.Count > 0)
            {
                string report = $"已向「{target}」导入 {pages.Count} 篇笔记。";
                if (warnings.Count != 0) report += "\n\n" + string.Join("\n",warnings.Take(6));
                if (warnings.Count > 6) report += $"\n另有 {warnings.Count - 6} 条提示。";
                MessageBox.Show(notebook ?? owner, report, "导入结果", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception e) when (FileError(e))
        {
            MessageBox.Show(owner,e.Message,"导入未完成",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
    }

    internal void ExportNote(Window owner, Memo page)
    {
        if (page.Deleted != null) return;
        var dialog = new SaveFileDialog
        {
            Title = "导出当前笔记", FileName = NoteFiles.FileName(page.PageTitle),
            Filter = "Markdown 文档|*.md|纯文本|*.txt", DefaultExt = ".md", AddExtension = true,
            OverwritePrompt = true
        };
        if (dialog.ShowDialog(owner) != true) return;
        try { NoteFiles.Write(page,dialog.FileName,true); }
        catch (Exception e) when (FileError(e))
        {
            MessageBox.Show(owner,e.Message,"导出未完成",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
    }

    internal void ExportNotes(Window owner, string? book)
    {
        var pages = cards.Where(p => p.Deleted == null && (book == null || p.Book == book)).ToList();
        if (pages.Count == 0) { MessageBox.Show(owner,"这里还没有可导出的笔记。","导出笔记"); return; }
        var dialog = new OpenFolderDialog { Title = $"选择保存位置 · 导出 {pages.Count} 篇 Markdown 笔记" };
        if (dialog.ShowDialog(owner) != true) return;
        try
        {
            string folder = NoteFiles.WriteMany(pages,dialog.FolderName);
            MessageBox.Show(owner,$"已导出 {pages.Count} 篇笔记。\n\n{folder}","导出完成",MessageBoxButton.OK,MessageBoxImage.Information);
        }
        catch (Exception e) when (FileError(e))
        {
            MessageBox.Show(owner,e.Message,"导出未完成",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
    }
}
