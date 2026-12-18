using System.IO;
using System.Text;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using DesktopMemo;

internal static partial class Program
{
    private static void TestNoteFiles(App app, NotebookWindow home, MemoStore reader)
    {
        string root = Directory.CreateTempSubdirectory("MemoFileTest-").FullName;
        string FileAt(string name) => Path.Combine(root,name);
        try
        {
            home.Home();
            Pump();
            Check(Descendants<Button>(home.BottomNav).Any(b => AutomationProperties.GetName(b) == "导入与导出"),
                "Notebook sidebar exposes file transfer");
            var photo = NotePicture.FromBitmap(Coast());
            Directory.CreateDirectory(FileAt("素材"));
            File.WriteAllBytes(FileAt("素材/海 边.png"), photo.Bytes);
            string md = FileAt("随笔.md");
            File.WriteAllText(md, "# 海边随笔\n\n### 出发\n**下周六**去海边。\n* 准备野餐\n- [x] 看潮汐表\n" +
                "![黄昏](<素材/海%20边.png> \"width=340\")\n> 注意风向\n~~~\n**literal**\n~~~",Encoding.UTF8);
            string plain = FileAt("临时想法.txt");
            File.WriteAllText(plain,"第一段\n第二段",Encoding.Unicode);
            string other = FileAt("同名.markdown");
            File.WriteAllText(other,"# 海边随笔\n\n另一篇同名笔记。");
            string bad = FileAt("invalid.txt");
            File.WriteAllText(bad,"ab\0cd");
            int count = app.Pages.Count;
            var pages = app.ImportFiles([md,plain,other,bad],app.DefaultBook,out var warnings);
            Check(pages.Count == 3 && warnings.Count == 1 && app.Pages.Count == count + 3 &&
                pages.All(p=>p.Book == app.DefaultBook && !p.OnDesktop && p.Deleted == null),
                "Import mixed files into the chosen notebook, report invalid files, leave desktop untouched");
            var article = pages[0];
            Check(article.Title == "海边随笔" && pages[2].Title == article.Title && article.Id != pages[2].Id &&
                pages[1].Title == "临时想法" && pages[1].Body == "第一段\r\n第二段",
                "Markdown title, file name fallback, UTF-16 and repeated titles");
            Check(article.Pictures.Count == 1 && article.Body.Contains("?w=340") && article.Body.Contains("- 准备野餐"),
                "Resolve encoded local image paths and keep the displayed width");
            File.Delete(FileAt("素材/海 边.png"));
            Check(reader.Load().Single(p=>p.Id==article.Id).Pictures.Single().Value.Decode().PixelWidth == 1120,
                "Imported local image remains available after removing source");
            home.OpenPage(article);
            Pump();
            var box = home.Document.Body;
            var text = new TextRange(box.Document.ContentStart,box.Document.ContentEnd).Text;
            Check(text.Contains("**literal**") && !text.Contains("**下周六**") && !text.Contains("###") &&
                Descendants<CheckBox>(box).Single().IsChecked == true &&
                Descendants<PictureView>(box).Single().DisplayWidth == 340,"Imported Markdown renders headings, emphasis, checklist, image and literal code");
            CaptureLibrary(home,"imported-markdown");
            var export = FileAt("导出的 随笔.md");
            NoteFiles.Write(article,export);
            string source = File.ReadAllText(export);
            Check(!source.Contains("memo-image:") && source.Contains("![图片]") && source.Contains("**下周六**") &&
                Directory.GetFiles(FileAt("导出的 随笔.assets")).Length == 1, "Export portable Markdown and real PNG sidecar files");
            var again = NoteFiles.Read(export, app.DefaultBook, out int skipped);
            Check(skipped == 0 && again.Title == article.Title && again.Body.Contains("?w=340") &&
                again.Pictures.Single().Value.Decode().PixelWidth == 1120, "Reimport Markdown with portable image references");
            string txt = FileAt("导出的随笔.txt");
            NoteFiles.Write(article,txt);
            var readable = File.ReadAllText(txt);
            Check(!readable.Contains("memo-image:") && !readable.Contains("**下周六**") && readable.Contains("☑") &&
                readable.Contains(".assets/image-1.png"), "TXT export has readable text and image paths");
            var tasks = new Memo { IsList=true,Title="假期清单",Draft="稍后确认" };
            tasks.Tasks.Add(new Todo { Text="查路线", Done=true, Remark="北门出发\r\n\r\n到达灯塔" });
            tasks.Tasks.Add(new Todo { Text="买票" });
            NoteFiles.Write(tasks,FileAt("待办.md"));
            var restored = NoteFiles.Read(FileAt("待办.md"),app.DefaultBook,out _);
            Check(restored.IsList && restored.Tasks.Count==2 && restored.Tasks[0].Done && !restored.Tasks[1].Done &&
                restored.Tasks[0].Remark == tasks.Tasks[0].Remark && restored.Draft == tasks.Draft, "Checklist export restores order, status, multiline remarks and draft");
            string unsafeLinks = FileAt("链接.md");
            File.WriteAllText(unsafeLinks,"![a](../secret.png)\n![b](https://example.invalid/cloud.jpg)\n![c](missing.png)");
            var linked = NoteFiles.Read(unsafeLinks,"",out int misses);
            Check(misses==3 && linked.Pictures.Count==0 && linked.Body.Contains("example.invalid"),"Leave external, missing and out-of-folder image links untouched");
            string all = NoteFiles.WriteMany(pages.Append(new Memo { Deleted=DateTimeOffset.Now, Title="已删除" }),root);
            var files = Directory.GetFiles(all,"*.md",SearchOption.AllDirectories);
            Check(files.Length==3 && files.Any(p=>p.EndsWith("海边随笔 (2).md")) && files.All(p=>!p.Contains("已删除")),
                "Batch export groups notebooks, keeps duplicate titles and excludes trash");
            Check(NoteFiles.FileName("a:b?")=="a_b_" && NoteFiles.FileName("CON")=="_CON","Safe Windows file names");
            bool refused=false;
            try { NoteFiles.Write(tasks,export); } catch(IOException) { refused=true; }
            Check(refused && File.ReadAllText(export)==source,"Refuse unintended overwrite of existing files");
            home.Home();
            foreach (var p in pages) app.TrashPage(p);
            Check(app.PurgeTrash(pages,out _) && app.Pages.Count==count,"Remove only the temporary import fixtures");
        }
        finally
        {
            // This directory was just created by the test and contains no user data.
            Directory.Delete(root,true);
        }
    }
}
