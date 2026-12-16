using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DesktopMemo;
using Microsoft.Data.Sqlite;
using Com = System.Runtime.InteropServices.ComTypes;

internal static partial class Program
{
    [DllImport("kernel32.dll")] static extern nuint GlobalSize(nint memory);
    [DllImport("kernel32.dll")] static extern nint GlobalLock(nint memory);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(nint memory);
    [DllImport("ole32.dll")] static extern void ReleaseStgMedium(ref Com.STGMEDIUM medium);

    // Request native Windows clipboard bytes through OLE without modifying
    // the desktop user's clipboard, including any clipboard history.
    private static byte[] NativeBytes(DataObject source, string format)
    {
        var spec = new Com.FORMATETC
        {
            cfFormat = unchecked((short)DataFormats.GetDataFormat(format).Id), dwAspect = Com.DVASPECT.DVASPECT_CONTENT,
            lindex = -1, tymed = Com.TYMED.TYMED_HGLOBAL
        };
        ((Com.IDataObject)source).GetData(ref spec, out var medium);
        try
        {
            var result = new byte[checked((int)GlobalSize(medium.unionmember))];
            var buffer = GlobalLock(medium.unionmember);
            if (buffer == 0) throw new InvalidDataException("No native clipboard data");
            try { Marshal.Copy(buffer, result, 0, result.Length); }
            finally { GlobalUnlock(medium.unionmember); }
            return result;
        }
        finally { ReleaseStgMedium(ref medium); }
    }

    // Use only generated pixels, in-memory clipboard objects and a temporary database.
    private static BitmapSource Coast()
    {
        var canvas = new DrawingVisual();
        using (var dc = canvas.RenderOpen())
        {
            Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
            Brush B(string hex) => new SolidColorBrush(C(hex));
            dc.DrawRectangle(new LinearGradientBrush(C("#F59977"), C("#FFE3A1"), 90), null, new Rect(0,0,1120,350));
            dc.DrawEllipse(B("#FFFADE"), null, new Point(750,245), 85,85);
            dc.DrawGeometry(B("#CC8080"), null, Geometry.Parse("M0,348 L0,219 Q85,161 242,250 Q313,290 430,241 Q535,212 665,340 L900,340 Q1030,193 1120,218 L1120,348Z"));
            dc.DrawRectangle(new LinearGradientBrush(C("#FFBE8C"), C("#478A97"), 90), null, new Rect(0,334,1120,186));
            for (int i = 0; i < 15; i++)
                dc.DrawRoundedRectangle(B("#FFECBD"), null, new Rect(683 + 29*Math.Sin(i*47),339+i*9,132-i*6,4),2,2);
            dc.DrawGeometry(B("#4A5267"), null, Geometry.Parse("M0,520 L0,245 Q90,192 251,273 Q412,343 475,342 L488,355 L190,379 L297,425 L439,450 L563,520Z M1120,520 L770,520 Q806,465 964,438 L922,415 Q1032,407 1120,365Z"));
            dc.DrawGeometry(B("#FFF2CD"), null, Geometry.Parse("M199,260 L212,108 L244,108 L258,282Z"));
            dc.DrawGeometry(B("#A04441"), null, Geometry.Parse("M208,158 L248,158 L251,187 L205,187Z M196,113 L228,86 L261,113Z"));
            dc.DrawRectangle(B("#424450"), null, new Rect(199,111,58,6));
            dc.DrawGeometry(null,new Pen(B("#794752"),5),Geometry.Parse("M452,128 Q470,122 483,142 Q494,120 514,124 M535,91 Q551,89 559,103 Q570,88 584,89"));
        }
        var bitmap = new RenderTargetBitmap(1120,520,96,96,PixelFormats.Pbgra32);
        bitmap.Render(canvas);
        bitmap.Freeze();
        return bitmap;
    }

    private static void TestMediaAndTrash(App app, string directory)
    {
        TestUpgradeFrom17();
        using var reader = new MemoStore(directory);
        var home = app.OpenNotebook();
        var note = app.CreatePage(false, app.DefaultBook);
        note.Title = "海边的黄昏";
        home.OpenPage(note);
        var body = home.Document.Body;
        const string first = "顺着海岸走到灯塔，刚好赶上日落。";
        const string last = "回程记得带上三脚架，再拍一张蓝调时刻。";
        body.Text = first + last;
        body.CaretIndex = first.Length;
        var source = Coast();
        string path = Path.Combine(directory,"evening.png");
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using (var stream = File.Create(path)) encoder.Save(stream);
        var photo = NotePicture.FromFile(path);
        string jpg = Path.Combine(directory,"evening.jpg");
        var jpeg = new JpegBitmapEncoder();
        jpeg.Frames.Add(BitmapFrame.Create(source));
        using (var stream = File.Create(jpg)) jpeg.Save(stream);
        var files = new DataObject();
        files.SetFileDropList([path, jpg]);
        var pair = PictureClipboard.Read(files).Pictures;
        File.Delete(path);
        File.Delete(jpg);
        Check(pair.Count == 2 && pair[1].Decode().PixelWidth == 1120, "PNG and JPEG file-drop data outlive the originals");
        body.InsertPictures([photo]);
        app.Flush();
        Pump(140);
        string expected = first + "\r\n" + photo.Token + "\r\n" + last;
        Check(note.Body == expected && body.Text == expected, "Inserting an image splits text at the caret");
        Check(Descendants<PictureView>(body).Single().ActualHeight > 90 && note.Summary.Contains("1 张图片") &&
              !note.PlainBody.Contains("memo-image:"), "Real inline image and readable summary");
        CaptureLibrary(home, "picture-editor");
        Click(home.Document.PreviewButton);
        Pump();
        Check(Descendants<PictureView>(home.Document.Blocks).Single().ActualHeight > 90, "Picture visible in Markdown preview");
        CaptureLibrary(home, "picture-preview");
        Check(!home.Document.FormatBar.IsVisible && !home.Document.Formats.IsVisible &&
            home.Document.ModeLabel.Text == "编辑" && home.Document.PageName.IsReadOnly,
            "Reading mode removes the entire toolbar and protects the title");
        Click(home.Document.PreviewButton);
        app.SetDesktop(note,true);
        var card = app.Windows.OfType<CardWindow>().Single(w => w.Host == note);
        var floating = app.OpenSeparate(note)!;
        Pump(100);
        Check(Descendants<PictureView>(card.Editor.NoteText).Any() && Descendants<PictureView>(floating.Document.Body).Any(),
            "Desktop and independent editor both show images");
        Snap(card, "picture-card",1.25);
        TestPictureControls(app, reader, home, floating, note, photo, pair[1]);
        body.Select(first.Length+2, photo.Token.Length);
        Check(body.SelectedText == photo.Token, "Image selection spans one inline object");
        var copy = PictureClipboard.Create(body.SelectedText, note.Pictures);
        Check(copy.ContainsImage() && copy.GetDataPresent("PNG", false) &&
            PictureClipboard.Read(copy).Pictures.Single().Decode(0).PixelHeight == 520, "Copy picture as bitmap and PNG");
        Check(NativeBytes(copy,"PNG").AsSpan().StartsWith(photo.Bytes), "Native OLE clipboard offers the original PNG bytes");
        IDataObject? clipboard = null;
        body.ReadClipboard = () => clipboard;
        body.WriteClipboard = data => clipboard = data;
        Descendants<PictureView>(body).Single().SelectPicture!();
        ApplicationCommands.Copy.Execute(null, body);
        Check(clipboard != null && clipboard.GetDataPresent("PNG", false) && !clipboard.GetDataPresent(DataFormats.UnicodeText),
            "Click selection and the WPF Copy command export an image");
        body.SelectAll();
        var mixed = PictureClipboard.Create(body.SelectedText,note.Pictures);
        var fragment = mixed.GetFormats(false).Single(s => s.StartsWith("DesktopMemo."));
        var native = new DataObject();
        native.SetData(fragment,new MemoryStream(NativeBytes(mixed,fragment)),false);
        Check(PictureClipboard.Read(native).Text == expected, "Native clipboard preserves the complete mixed selection");
        Check(!mixed.GetText().Contains("memo-image:") && PictureClipboard.Read(mixed).Text == expected,
            "Mixed selection exports safe text and an editable image fragment");
        body.CaretIndex = 0;
        home.Document.ApplyFormat("h2");
        Check(note.Body == "## " + expected && floating.Document.Body.Text == note.Body, "Markdown formatting preserves inline images");
        body.Undo();
        Check(note.Body == expected, "Undo the preceding formatting change");
        app.Flush();
        var loaded = reader.Load().Single(p => p.Id == note.Id);
        Check(loaded.Body == note.Body && loaded.Pictures.Single().Value.Decode().PixelHeight == 520,
            "Image content survives reopening the database without its source file");
        Pump();
        Descendants<PictureView>(body).Single().RemovePicture!();
        app.Flush();
        GC.Collect();
        Check(!note.Body.Contains(photo.Token) && reader.Load().Single(p => p.Id == note.Id).Pictures.Count == 0,
            "Removing the final occurrence releases the stored image");
        body.Undo();
        app.Flush();
        Pump();
        Check(note.Body == expected && reader.Load().Single(p => p.Id == note.Id).Pictures.Count == 1,
            "Undo after autosave restores the image bytes");
        body.Redo();
        Check(!note.Body.Contains(photo.Token), "Redo image removal");
        body.Undo();
        Pump();
        Check(Descendants<PictureView>(body).Single().Photo.Id == photo.Id, "Undo restores the visible, interactive picture");
        floating.Document.Body.CaretIndex = expected.Length;
        floating.Document.Body.PasteFrom(copy);
        Check(body.Text == note.Body && card.Editor.NoteText.Text == note.Body &&
              NotePicture.Placeholder.Matches(note.Body).Count == 2, "Paste in floating window updates the other two views");
        card.Editor.NoteText.SelectAll();
        card.Editor.NoteText.PasteFrom(mixed);
        Check(note.Body == expected && floating.Document.Body.Text == expected, "Desktop replaces selection with mixed content");
        floating.Close();
        app.SetDesktop(note,false);
        var second = app.CreatePage(false, app.DefaultBook);
        home.OpenPage(second);
        Check(!body.CanUndo && body.IsBlank, "Switching pages clears the previous image undo history");
        var plain = new DataObject();
        plain.SetText("第一行\n\n第二行\n");
        clipboard = plain;
        Check(!body.PastePictureFromTitle() && second.Body.Length == 0, "Text paste in a title stays in the title");
        ApplicationCommands.Paste.Execute(null, body);
        Check(second.Body == "第一行\r\n\r\n第二行\r\n", "The Paste command preserves blank and trailing lines");
        body.SelectAll();
        clipboard = mixed;
        Check(body.PastePictureFromTitle(), "Image paste from a new note's title reaches its body");
        Check(second.Body == expected && second.Pictures.Count == 1, "Paste text and picture into a different note");
        body.SelectAll();
        ApplicationCommands.Cut.Execute(null,body);
        Check(second.Body == "" && PictureClipboard.Read(clipboard!).Text == expected, "Cut a text and image selection");
        ApplicationCommands.Paste.Execute(null,body);
        Check(second.Body == expected, "Paste command restores a cut image fragment");
        body.SelectAll();
        var bitmap = new DataObject();
        bitmap.SetImage(source);
        clipboard = bitmap;
        ApplicationCommands.Paste.Execute(null,body);
        Check(NotePicture.Placeholder.Matches(second.Body).Count == 1 && !second.Body.Contains(first), "Paste screenshot bitmap over selection");
        body.SelectAll();
        body.InsertPictures(pair);
        Check(NotePicture.Placeholder.Matches(second.Body).Count == 2, "Insert several images at once");
        string multiple = second.Body;
        body.SelectAll();
        ApplicationCommands.Cut.Execute(null,body);
        app.Flush();
        ApplicationCommands.Paste.Execute(null,body);
        Check(second.Body == multiple && second.Pictures.Count == 2, "A clipboard fragment retains multiple images and final newline");
        body.SelectAll();
        body.PasteFrom(mixed);
        app.Flush();
        home.Home();
        Pump(150);
        Check(Descendants<Image>(home.Tiles).Any(i => i.Source is BitmapSource { PixelWidth: 192 }),
            "Library displays a downsampled image thumbnail");
        CaptureLibrary(home,"picture-home");
        app.TrashPage(note);
        Check(reader.Load().Single(p => p.Id == note.Id && p.Deleted != null).Pictures.Count == 1, "Recycle bin retains images");
        app.RestorePage(note);
        Check(note.Body == expected, "Restore a note with images intact");
        app.TrashPage(note);
        Check(app.PurgeTrash([note],out _) && reader.Load().Single(p => p.Id == second.Id).Pictures.Single().Value.Decode().PixelWidth == 1120,
            "Purging one note preserves another note's copy");
        app.TrashPage(second);
        using (var sql = new SqliteConnection($"Data Source={Path.Combine(directory,"memo.db")};Pooling=False"))
        {
            sql.Open();
            using var count = sql.CreateCommand();
            count.CommandText = "SELECT count(*) FROM note_images";
            Check(app.PurgeTrash([second],out _) && (long)count.ExecuteScalar()! == 0, "No orphaned image records");
        }
        TestTaskTrash(app, reader, home);
        home.Close();
    }

    private static void TestTaskTrash(App app, MemoStore reader, NotebookWindow home)
    {
        var list = app.CreatePage(true,app.DefaultBook);
        list.Title = "周末出行";
        string[] labels = ["预订住宿", "确认路线", "收拾背包", "带上雨具"];
        foreach (string label in labels) list.Tasks.Add(new Todo { Text = label, Done = label == labels[1] });
        app.EditPage(list,true);
        home.OpenPage(list);
        app.SetDesktop(list,true);
        var card = app.Windows.OfType<CardWindow>().Single(w => w.Host == list);
        var other = app.OpenSeparate(list)!;
        Pump(100);
        TestRemarks(app, reader, home, list, other, card);
        void Remove(ItemsControl rows,string label)
        {
            Click(Descendants<Button>(rows).Single(b => b.DataContext is Todo t && t.Text == label));
            Pump();
        }
        Remove(home.Document.TaskRows,labels[1]);
        var done = app.LastRemoval(list)!;
        Check(done.PageTitle == labels[1] && done.Tasks[0].Done && done.Deleted != null && done.SourcePosition == 1 &&
              !done.OnDesktop && list.Tasks.Count == 3, "Delete one completed item from the notebook");
        Remove(card.Editor.Rows,labels[2]);
        var middle = app.LastRemoval(list)!;
        Remove(other.Document.TaskRows,labels[0]);
        var first = app.LastRemoval(list)!;
        Check(list.Tasks.Single().Text == labels[3] && middle.SourcePosition == 2 && first.SourcePosition == 0,
            "Desktop and floating window trash individual tasks with their original positions");
        var archived = reader.Load().Where(p => p.SourceListId == list.Id).OrderBy(p => p.SourcePosition).ToList();
        Check(archived.Count == 3 && archived.All(p => p.Deleted.HasValue) && archived[1].Tasks.Single().Done &&
            archived[1].Tasks.Single().Remark == Directions, "Removed items survive reopening, including state and remarks");
        home.Navigate(Shelf.Trash);
        home.Search.Text = list.Title;
        Pump(240);
        Check(home.Results().Count() == 3 && home.Results().Contains(done), "Trash search by source list finds individual items");
        CaptureLibrary(home,"task-trash");
        other.Document.NewItem.Text = "检查天气";
        Click(other.Document.SubmitTask);
        Check(reader.Load().Single(p => p.Id == done.Id).SourcePosition == 2, "New task shifts archived positions");
        Click(Descendants<Button>(home.Tiles).Single(b => AutomationProperties.GetName(b) == "恢复 " + done.PageTitle));
        app.Reveal(first);
        app.RestorePage(middle);
        app.RestorePage(done);
        Check(list.Tasks.Select(t => t.Text).SequenceEqual(labels.Prepend("检查天气")) && list.Tasks[2].Done &&
              list.Tasks[2].Remark == Directions && app.LastRemoval(list) == null, "Restore out of order, preserving completion and remarks");
        Check(!reader.Load().Any(p => p.SourceListId == list.Id) && reader.Load().Single(p => p.Id == list.Id).Tasks.Count == 5,
            "Restore consumes archive entries in the database");
        app.TrashTodo(list,list.Tasks[1]);
        var discard = app.LastRemoval(list)!;
        app.TrashTodo(list,list.Tasks[2]);
        var keep = app.LastRemoval(list)!;
        Check(app.PurgeTrash([discard], out _) && keep.SourcePosition == 2 &&
              reader.Load().Single(p => p.Id == keep.Id).SourcePosition == 2, "Permanent deletion adjusts remaining task positions");
        app.TrashPage(list);
        app.RestorePage(keep);
        Check(list.Deleted == null && list.Tasks[2].Text == labels[2], "Recover a task when its parent list is also in trash");
        app.TrashTodo(list,list.Tasks[1]);
        var orphan = app.LastRemoval(list)!;
        app.TrashPage(list);
        Check(app.PurgeTrash([list], out _), "Original list can be permanently deleted");
        app.RestorePage(orphan);
        Check(!orphan.IsRemovedTask && orphan.IsList && !orphan.OnDesktop && orphan.Tasks.Single().Done && orphan.Tasks.Single().Remark == Directions &&
              reader.Load().Single(p => p.Id == orphan.Id).Deleted == null, "Orphaned task restores into a new notebook list");
        app.TrashTodo(orphan,orphan.Tasks.Single());
        Check(app.LastRemoval(orphan) != null, "Removing the last task still creates a trash entry");
    }
}
