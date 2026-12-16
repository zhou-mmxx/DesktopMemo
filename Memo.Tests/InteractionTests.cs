using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using DesktopMemo;

internal static partial class Program
{
    private static void TestPictureControls(App app, MemoStore reader, NotebookWindow home, NoteWindow other,
        Memo note, NotePicture photo, NotePicture next)
    {
        var doc = home.Document;
        var body = doc.Body;
        string before = note.Body;
        PictureView In(DependencyObject root) => Descendants<PictureView>(root).Single();
        Check(doc.FormatBar.IsVisible && doc.ModeLabel.Text == "预览" && !doc.PageName.IsReadOnly, "Return to editing restores the toolbar");
        var image = In(body);
        var start = image.ActualWidth;
        var thumb = Descendants<Thumb>(image).Single();
        thumb.RaiseEvent(new DragStartedEventArgs(0,0) { RoutedEvent = Thumb.DragStartedEvent });
        image.DragResize(-150);
        Pump();
        Check(Math.Abs(image.ActualWidth - (start - 150)) <= 2 && note.Body == before, "Resize grip previews the requested width before saving");
        thumb.RaiseEvent(new DragCompletedEventArgs(-150,0,false) { RoutedEvent = Thumb.DragCompletedEvent });
        Pump();
        Check(In(body).DisplayWidth > 0 && note.Body != before, "Drop the resize grip to commit");
        body.Undo();
        Pump();
        image = In(body);
        image.ZoomInline(.6);
        Pump();
        var smaller = In(body);
        Check(smaller.DisplayWidth > 0 && smaller.ActualWidth < start * .68 && smaller.ActualWidth > start * .54,
            "Inline scaling changes the rendered size");
        Check(In(other.Document.Body).DisplayWidth == smaller.DisplayWidth && note.Pictures.Count == 1,
            "Separate editors share the display width without duplicating pixels");
        app.Flush();
        var loaded = reader.Load().Single(m => m.Id == note.Id);
        var saved = PicturePlacement.Split(loaded.Body, loaded).Single(p => p.Image != null).Image!;
        Check(saved.Width == smaller.DisplayWidth && saved.Photo.Bytes.SequenceEqual(photo.Bytes),
            "Reopen the resized image with its original bytes");
        var data = PictureClipboard.Create(note.Body,note.Pictures);
        Check(PictureClipboard.Read(data).Text == note.Body && !note.PlainBody.Contains("?w="),
            "Resized image survives mixed clipboard copy and hides width syntax");
        var single = PictureClipboard.Create(saved.Token,note.Pictures);
        Check(single.ContainsImage() && !single.ContainsText() && PictureClipboard.Read(single).Text == saved.Token,
            "Single resized picture exports an image and a private size, without text");
        CaptureLibrary(home, "inline-size");
        body.Undo();
        Pump();
        Check(note.Body == before && In(body).DisplayWidth == 0, "Undo a resize as a single edit");
        body.Redo();
        Pump();
        Check(In(body).DisplayWidth == saved.Width, "Redo restores the selected width");
        Click(doc.PreviewButton);
        Pump();
        var preview = In(doc.Blocks);
        Check(Math.Abs(preview.ActualWidth - smaller.ActualWidth) < 3 && preview.Gallery!().Photos.Single() == photo,
            "Reader and editor use the same inline dimensions");
        preview.ResizePicture!(300);
        Pump();
        Check(In(doc.Blocks).DisplayWidth == 300 && In(other.Document.Body).DisplayWidth == 300,
            "A resize in reading mode updates every editor");
        In(doc.Blocks).ResizePicture!(0);
        Click(doc.PreviewButton);
        Pump();
        Check(note.Body == before && In(body).DisplayWidth == 0, "Restore automatic sizing in preview");
        other.Width = other.MinWidth;
        other.Height = 492;
        CaptureVisual(other.CanvasRoot,"editor-narrow");
        Check(other.Document.MoreFormats.TranslatePoint(new Point(),other.Document.FormatBar).X > 290 &&
            In(other.Document.Body).ActualWidth <= other.Document.Body.ActualWidth, "Compact editor fits toolbar and images");
        home.Activate();
        TestFind(home, note);
        body.CaretIndex = body.Text.Length;
        body.InsertPictures([photo]);
        Pump();
        body.ResizeAt(1,258);
        Pump();
        var copies = PicturePlacement.Split(note.Body,note).Where(p => p.Image != null).Select(p=>p.Image!).ToList();
        Check(copies.Count == 2 && copies[0].Width == 0 && copies[1].Width == 258 && note.Pictures.Count == 1,
            "Two occurrences of identical pixels resize independently");
        var gallery = Descendants<PictureView>(body).Last().Gallery!();
        Check(gallery.Photos.Count == 2 && gallery.Index == 1, "Gallery opens at the selected occurrence");
        body.Undo();
        body.Undo();
        Pump();
        Check(note.Body == before, "Undo independent sizing and the second insertion");
        var viewer = new PictureViewer([photo, next],0) { Owner = home, Width = 730, Height = 460 };
        viewer.Show();
        Pump();
        try
        {
            double fit = viewer.Zoom;
            Check(fit is > 0 and < 1 && viewer.Counter.Text == "1 / 2" && !viewer.PreviousButton.IsEnabled,
                "Large viewer opens at fit with gallery position");
            CaptureVisual(viewer.Root, "picture-viewer");
            Click(viewer.Percent);
            Check(viewer.Zoom == 1, "Original size is one pixel per physical display pixel");
            Click(viewer.Plus);
            Check(viewer.Zoom > 1 && viewer.Stage.Cursor == Cursors.Hand, "Zoom allows panning oversized pictures");
            viewer.ZoomAt(100, new Point(80,130));
            Check(viewer.Zoom == 8, "Viewer bounds excessive zoom");
            Click(viewer.FitButton);
            Check(Math.Abs(viewer.Zoom-fit) < .001 && note.Body == before, "Fit does not change the saved size");
            Click(viewer.NextButton);
            Check(viewer.Index == 1 && !viewer.NextButton.IsEnabled && viewer.PreviousButton.IsEnabled, "Browse pictures within the note");
            Click(viewer.PreviousButton);
            Check(viewer.Index == 0, "Return to the first photo");
        }
        finally { viewer.Close(); }
        home.Activate();
        Pump();
    }

    private static void TestFind(NotebookWindow home, Memo note)
    {
        var doc = home.Document;
        var before = note.Body;
        var stamp = note.Updated;
        Click(doc.FindButton);
        doc.FindText.Text = "架";
        Pump();
        Check(doc.FindBar.IsVisible && doc.MatchCount.Text == "1 / 1" && doc.Body.SelectedText == "架",
            "Find selects text after a picture and keeps the page open");
        doc.FindText.Text = "memo-image:";
        Check(doc.MatchCount.Text == "未找到" && !doc.Later.IsEnabled, "Page find never shows stored picture references");
        doc.FindText.Text = "海";
        Check(doc.MatchCount.Text == "1 / 2" && doc.PageName.SelectedText == "海","Find includes the title");
        Click(doc.Later);
        Check(doc.Body.SelectedText == "海" && doc.MatchCount.Text == "2 / 2", "Next match is in the body");
        Click(doc.Earlier);
        Check(doc.MatchCount.Text == "1 / 2" && doc.CloseFind(),"Return to previous match and dismiss find");
        Click(doc.PreviewButton);
        Pump();
        doc.ShowFind();
        doc.FindText.Text = "灯塔";
        Pump();
        Check(doc.Reader.IsVisible && doc.MatchCount.Text == "1 / 1" && !doc.Formats.IsVisible, "Find in reading mode leaves formatting controls hidden");
        CaptureLibrary(home, "find-in-reader");
        doc.CloseFind();
        Click(doc.PreviewButton);
        Pump();
        Check(note.Body == before && note.Updated == stamp,"Find and preview leave the body and timestamp untouched");
        doc.Body.Text = before + "\r\n" + string.Join("\r\n", Enumerable.Range(1,80).Select(i => $"第 {i} 段 · 沿途记录"));
        Pump();
        doc.ShowFind();
        doc.FindText.Text = "第 64 段";
        Pump(120);
        Check(doc.Body.VerticalOffset > 0 && doc.Body.SelectedText == "第 64 段", "Find scrolls a long note to the selected line");
        doc.CloseFind();
        Click(doc.PreviewButton);
        Pump(150);
        Check(doc.Reader.VerticalOffset > 0,"Preview preserves scroll position in a long note");
        Click(doc.PreviewButton);
        Pump();
        doc.Body.Text = before;
        doc.Body.ScrollToHome();
        Pump();
    }

    private const string Directions = "从北门出发，沿海岸步道前往灯塔。\r\n提前下载离线地图，回程坐 18 路车。";
    private static void TestRemarks(App app, MemoStore reader, NotebookWindow home, Memo list, NoteWindow other, CardWindow card)
    {
        var doc = home.Document;
        var item = list.Tasks[1];
        TextBox Field(PageEditor editor, string name) => Descendants<TextBox>(editor.TaskRows)
            .Single(t => t.DataContext == item && t.Name == name);
        void DoubleClick(TextBox box) => box.RaiseEvent(new MouseButtonEventArgs(
            Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = Control.PreviewMouseDoubleClickEvent });
        home.Activate();
        Pump();
        Check(!doc.PreviewButton.IsVisible && !doc.FormatBar.IsVisible && doc.TaskCount.Text == "已完成 1 / 4",
            "Checklist shows progress without note controls");
        DoubleClick(Field(doc,"Description"));
        Pump(130);
        var field = Field(doc,"RemarkBox");
        Check(field.IsVisible && field.IsKeyboardFocusWithin, "Double-click a notebook task to open and focus its remark");
        field.Text = Directions;
        Pump(500);
        Check(item.Remark == Directions && Field(other.Document, "RemarkBox").Text == Directions &&
            reader.Load().Single(m => m.Id == list.Id).Tasks[1].Remark == Directions,
            "Multiline remarks synchronize and autosave");
        CaptureLibrary(home, "task-remark");
        Check(doc.CloseFocusedRemark() && !field.IsVisible && Field(doc, "Description").IsKeyboardFocused,
            "Close a remark without leaving the checklist");
        Click(doc.FilterTasks);
        Pump();
        Check(!Field(doc,"Description").IsVisible && Field(other.Document,"Description").IsVisible &&
            list.Tasks.Count == 4, "Hide completed items in this window only");
        Click(doc.FilterTasks);
        Pump();
        Check(Field(doc, "Description").IsVisible && Field(doc, "Description").Text == item.Text,
            "Show completed items in their original order");
        doc.ShowFind();
        doc.FindText.Text = "离线地图";
        Pump();
        Check(Field(doc,"RemarkBox").SelectedText == "离线地图" && Field(doc,"RemarkBox").IsVisible &&
            doc.FindText.IsKeyboardFocused, "Find in a checklist opens the matching remark without losing search focus");
        doc.CloseFind();
        home.Home();
        home.Search.Text = "离线地图";
        Pump(240);
        Check(home.Results().Single() == list && Descendants<TextBlock>(home.Tiles).Any(b => b.Text.Contains("离线地图")),
            "Search finds the remark and displays its context");
        home.OpenPage(list);
        Pump();
        Check(Field(doc,"RemarkBox").IsVisible, "Open a search result at the matching remark");
        DoubleClick(Descendants<TextBox>(card.Editor.Rows).Single(t => t.DataContext == item));
        Pump(140);
        Check(Field(other.Document,"RemarkBox").IsVisible && Field(other.Document,"RemarkBox").Text == Directions,
            "Double-click a desktop task to reach the same remark");
        home.Home();
        home.OpenPage(list);
        Pump();
    }

    private static void TestUpgradeFrom17()
    {
        var temp = System.IO.Directory.CreateTempSubdirectory("MemoUpgrade-");
        var file = System.IO.Path.Combine(temp.FullName, "memo.db");
        var picture = NotePicture.FromBitmap(Coast());
        var page = new Memo { Title = "灯塔", Body = "晚霞\r\n" + picture.Token };
        var list = new Memo { Title = "周六出行", IsList = true };
        var entry = new Memo { IsList = true, Deleted = DateTimeOffset.Now, SourceListId = list.Id, SourcePosition = 1, OnDesktop = false };
        list.Tasks.Add(new Todo { Text = "查车次", Done = true });
        list.Tasks.Add(new Todo { Text = "带相机" });
        entry.Tasks.Add(new Todo { Text = "准备零钱" });
        page.Pictures[picture.Id] = picture;
        var pixels = picture.Bytes;
        using (var db = new MemoStore(temp.FullName)) db.Save([page,list,entry]);
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={file};Pooling=False"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "ALTER TABLE todos DROP COLUMN remark; PRAGMA user_version=5;";
            command.ExecuteNonQuery();
        }
        using (var db = new MemoStore(temp.FullName))
        {
            var reloaded = db.Load();
            var old = reloaded.Single(x => x.Id == list.Id);
            var restored = reloaded.Single(x => x.Id == page.Id);
            Check(restored.Body == page.Body && restored.Pictures[picture.Id].Bytes.SequenceEqual(pixels),
                "1.7 database upgrade keeps unsized pictures and text intact");
            Check(old.Tasks[0].Done && old.Tasks[1].Text == "带相机" && old.Tasks.All(t => t.Remark == "") &&
                reloaded.Single(x => x.IsRemovedTask).SourcePosition == 1, "Upgrade keeps task order, completion and archive slots");
            old.Tasks[1].Remark = Directions;
            db.Save([old]);
        }
        using (var db = new MemoStore(temp.FullName))
            Check(db.Load().Single(x => x.Id == list.Id).Tasks[1].Remark == Directions,
                "Upgraded database reopens with the new remark");
        System.IO.File.Delete(file);
        temp.Delete();
    }
}
