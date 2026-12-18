using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using DesktopMemo;

internal static partial class Program
{
    private static void TestLiveFormatting(App app, string directory)
    {
        using var reader = new MemoStore(directory);
        var note = app.CreatePage(false, app.DefaultBook);
        note.Title = "周末散步计划";
        const string sample = "# 海边的周六\r\n沿着**南岸步道**走到灯塔，留意*沿途的光影*。\r\n" +
            "## 出发前\r\n- 带好相机和备用电池\r\n- 确认回程的末班车\r\n> 日落前半小时到达观景台。\r\n" +
            "---\r\n- [x] 下载离线地图\r\n- [ ] 选一张照片写进日记";
        note.Body = sample;
        app.EditPage(note,true);
        var stamp = note.Updated;
        var home = app.OpenNotebook(note);
        var doc = home.Document;
        var body = doc.Body;
        string Display(NoteBodyBox box) => new TextRange(box.Document.ContentStart,box.Document.ContentEnd).Text;
        Paragraph[] Lines() => body.Document.Blocks.OfType<Paragraph>().ToArray();
        bool IsBold(Paragraph p) => p.Inlines.OfType<Run>().Any(r => r.FontWeight == FontWeights.Bold && r.Text.Length != 0);
        void KeyPress(Key key) => body.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(body),
            Environment.TickCount,key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        void Type(string value)
        {
            if (!body.IsKeyboardFocused) body.Focus();
            TextCompositionManager.StartComposition(new TextComposition(InputManager.Current, body, value));
            Pump(40);
        }
        Pump();
        Check(note.Body == sample && note.Updated == stamp && body.Text == sample, "Opening existing Markdown preserves source and edit time");
        Check(doc.FormatBar.IsVisible && !Display(body).Contains('*') && !Display(body).Contains('#') &&
            !Display(body).Contains("- ") && !Display(body).Contains("---") && !Display(body).Contains("> "),
            "Live editor hides supported delimiters without requiring preview");
        Check(Lines()[0].FontSize > Lines()[2].FontSize && Lines()[2].FontSize > Lines()[1].FontSize &&
            IsBold(Lines()[1]) && Lines()[1].Inlines.OfType<Run>().Any(r => r.FontStyle == FontStyles.Italic),
            "Live title hierarchy and inline emphasis");
        Check(Lines()[5].BorderThickness.Left > 0 && Lines()[6].BorderThickness.Bottom > 0 &&
            Descendants<CheckBox>(body).Count() == 2, "Quote, rule and real checkboxes in active editor");
        CaptureLibrary(home,"live-format");
        var floating = app.OpenSeparate(note)!;
        app.SetDesktop(note,true);
        Pump();
        var card = app.Windows.OfType<CardWindow>().Single(w=>w.Card == note);
        Check(!Display(floating.Document.Body).Contains("**") && !Display(card.Editor.NoteText).Contains("##") &&
            card.Editor.NoteText.Text == sample, "Desktop and floating editors render the same source");
        var check = Descendants<CheckBox>(body).Last();
        check.IsChecked = true;
        Click(check);
        Pump();
        Check(note.Body.EndsWith("- [x] 选一张照片写进日记") && floating.Document.Body.Text == note.Body,
            "Click a live checkbox and sync");
        body.Undo();
        Pump();
        Check(note.Body == sample && Descendants<CheckBox>(body).Last().IsChecked == false,
            "Undo restores checkbox state and surrounding rich text");
        floating.Close();
        app.SetDesktop(note,false);
        home.Activate();
        Pump();
        body.Text = "3\r\n- ---\r\n- 的\r\n- 3\r\n- 4\r\n**粗体文字**\r\n- ";
        Pump();
        Check(IsBold(Lines()[5]) && Lines()[1].BorderThickness.Bottom > 0 && !Display(body).Contains('*') &&
            !Display(body).Contains('-'), "Old bullet-plus-rule, trailing empty bullet and bold placeholder render cleanly");
        CaptureLibrary(home,"live-legacy");
        body.Text = "一段没有标记的文字";
        body.Select(2,4);
        doc.ApplyFormat("bold");
        Check(body.Text == "一段**没有标记**的文字" && IsBold(Lines()[0]) && body.SelectedText == "没有标记",
            "Bold formats the selection without selecting delimiters");
        doc.ApplyFormat("italic");
        Check(body.Text.Contains("***没有标记***") && !Display(body).Contains('*'), "Bold and italic can overlap");
        doc.ApplyFormat("bold");
        Check(body.Text == "一段*没有标记*的文字", "Toggle bold off without removing italic");
        body.SelectAll();
        IDataObject? clip = null;
        body.WriteClipboard = data=>clip=data;
        body.CopyContent(false);
        Check((string)clip!.GetData(DataFormats.UnicodeText)! == "一段没有标记的文字" &&
            PictureClipboard.Read(clip).Text == body.Text, "Copy readable plain text and preserve formatted internal clipboard data");
        body.Text = "";
        body.PasteFrom(clip);
        Check(body.Text=="一段*没有标记*的文字" && !Display(body).Contains('*'), "Formatted paste round-trip");
        body.Text = "";
        body.CaretIndex = 0;
        doc.ApplyFormat("bold");
        Check(body.VisibleText == "" && !body.Text.Contains("粗体文字"),"Bold at an empty caret does not add placeholder content");
        Type("新文字");
        Check(body.Text == "**新文字**" && IsBold(Lines()[0]),"Type directly in bold");
        body.Text = "甲\r\n乙\r\n丙";
        body.Select(0,4);
        doc.ApplyFormat("bullets");
        Check(body.Text == "- 甲\r\n- 乙\r\n丙" && body.SelectedText == "甲\r\n乙", "Multi-paragraph list and selection mapping");
        doc.ApplyFormat("bullets");
        Check(body.Text == "甲\r\n乙\r\n丙", "Toggle a multi-paragraph list back to plain");
        body.Text = "清单";
        body.CaretIndex = 2;
        doc.ApplyFormat("task");
        KeyPress(Key.Enter);
        Check(body.Text == "- [ ] 清单\r\n- [ ] ", "Enter continues a checklist");
        KeyPress(Key.Enter);
        Check(body.Text == "- [ ] 清单\r\n", "Enter exits an empty checklist item");
        doc.ApplyFormat("bullets");
        KeyPress(Key.Back);
        Check(body.Text == "- [ ] 清单\r\n", "Backspace removes an empty list marker");
        body.Text = "上面\r\n- ";
        body.CaretIndex = body.VisibleText.Length;
        doc.ApplyFormat("line");
        Check(body.Text == "上面\r\n---\r\n" && !Display(body).Contains('-'), "Insert a rule in an empty bullet without stacking syntax");
        body.Text = "上一行\r\n下一行";
        body.CaretIndex = 3;
        body.SelectedText = "**重点**";
        body.CaretIndex = body.VisibleText.Length;
        Pump(120);
        Check(IsBold(Lines()[0]) && !Display(body).Contains('*') && body.Text.StartsWith("上一行**重点**"),
            "Moving to another paragraph renders typed Markdown");
        body.Text = "";
        body.CaretIndex = 0;
        Type("#");
        Type(" ");
        Type("标题");
        Check(body.Text == "# 标题" && Lines()[0].FontSize > 20 && !Display(body).Contains('#'),
            "Typing a heading shortcut renders the title without exposing its prefix");
        KeyPress(Key.Enter);
        Type("正文");
        Check(body.Text == "# 标题\r\n正文" && Lines()[1].FontSize == body.FontSize,
            "Enter leaves a heading and continues as ordinary text");
        body.Text = "";
        body.CaretIndex = 0;
        Type("-");
        Type(" ");
        Type("[ ] ");
        Type("去散步");
        Pump();
        Check(body.Text == "- [ ] 去散步" && Descendants<CheckBox>(body).Count() == 1 &&
            !Display(body).Contains('['),"Typing a checkbox after a bullet creates a live control");
        body.Text = "";
        body.CaretIndex = 0;
        Type("**");
        Type("重点");
        Type("*");
        Type("*");
        Check(IsBold(Lines()[0]) && body.VisibleText == "重点" && body.CaretIndex == 2,
            "Closing stars render typed emphasis and keep the caret after the word");
        Type("结束");
        Check(body.Text == "**重点**结束", "Typing after the closing stars resumes ordinary text");
        body.Text = "";
        body.CaretIndex = 0;
        var formatted = new DataObject();
        formatted.SetText(sample);
        body.PasteFrom(formatted);
        Pump();
        Check(body.Text == sample && IsBold(Lines()[1]) && Descendants<CheckBox>(body).Count()==2,
            "Pasting a Markdown page retains paragraphs and formatting");
        body.SelectAll();
        body.CopyContent(false);
        Check(PictureClipboard.Read(clip!).Text == sample && !((string)clip!.GetData(DataFormats.UnicodeText)!).Contains("**"),
            "Select all includes the leading heading, checkboxes and rule in the internal clipboard");
        body.Text = "预算 2 * 3 * 4，查找 *.txt，编号 #123，未完成 **";
        Check(Display(body).Contains(body.Text), "Literal operators, wildcards and unmatched marks remain readable");
        body.Text = sample;
        doc.ShowFind();
        doc.FindText.Text = "着南岸步道走";
        Check(doc.MatchCount.Text == "1 / 1" && body.SelectedText == "着南岸步道走", "Search across emphasis boundaries");
        doc.CloseFind();
        app.Flush();
        Check(reader.Load().Single(m=>m.Id==note.Id).Body == sample && !note.PlainBody.Contains("**"),
            "Persist portable source, keep syntax out of library summaries");
        TestNoteFiles(app,home,reader);
        home.Close();
        app.TrashPage(note);
        Check(app.PurgeTrash([note], out _), "Clean up the isolated formatting example");
    }
}
