using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.Data.Sqlite;

namespace DesktopMemo;

internal sealed class Todo : INotifyPropertyChanged
{
    private string text = "";
    private string remark = "";
    private bool done;
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Text
    {
        get => text;
        set { if (text == value) return; text = value; PropertyChanged?.Invoke(this, new(nameof(Text))); }
    }
    public bool Done
    {
        get => done;
        set { if (done == value) return; done = value; PropertyChanged?.Invoke(this, new(nameof(Done))); }
    }

    public string Remark
    {
        get => remark;
        set
        {
            if (remark == value) return;
            remark = value;
            PropertyChanged?.Invoke(this, new(nameof(Remark)));
            PropertyChanged?.Invoke(this, new(nameof(RemarkPreview)));
        }
    }
    public string RemarkPreview => remark.Trim().ReplaceLineEndings("  ");
    internal Todo Copy() => new() { Text = Text, Done = Done, Remark = Remark };
}

internal sealed partial class Memo
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public bool IsList { get; init; }
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string Draft { get; set; } = "";
    public ObservableCollection<Todo> Tasks { get; } = [];
    public DateTimeOffset Updated { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset? Deleted { get; set; }
    public bool Hidden { get; set; }
    public bool Pinned { get; set; }
    public bool OnDesktop { get; set; } = true;
    public bool Favorite { get; set; }
    public string Book { get; set; } = "";
    internal const string Unfiled = "未分类";
    public string BookName => Book.Length == 0 ? Unfiled : Book;
    public string PageTitle => IsRemovedTask ? Tasks.FirstOrDefault()?.Text ?? "未命名待办"
        : !string.IsNullOrWhiteSpace(Title) ? Title.Trim()
        : IsList ? "全部待办" : "无标题笔记";
    public string Monitor { get; set; } = "";
    // Offsets are logical pixels relative to the monitor's working area.
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = 360;
    public double Height { get; set; } = 158;

    internal string? SourceListId { get; set; }
    internal int SourcePosition { get; set; }
    internal bool IsRemovedTask => SourceListId != null;
    internal Dictionary<string, NotePicture> Pictures { get; } = [];
    internal HashSet<string> StoredPictures { get; } = [];
    internal string PlainBody => NotePicture.Placeholder.Replace(Body, "[图片]");
    internal string Summary => IsList
        ? $"已完成 {Tasks.Count(t => t.Done)} / {Tasks.Count} 项"
        : NotePicture.Describe(Body);

    public string Label
    {
        get
        {
            string fallback = IsList ? "全部待办" : "未命名便签";
            string? text = IsRemovedTask ? PageTitle : !string.IsNullOrWhiteSpace(Title) ? Title : IsList
                ? Tasks.FirstOrDefault(t => !t.Done)?.Text ?? Tasks.FirstOrDefault()?.Text
                : PlainBody;
            text = text?.Trim().Split(['\n', '\r'], 2)[0];
            if (string.IsNullOrWhiteSpace(text)) return fallback;
            var info = new System.Globalization.StringInfo(text);
            string shortText = info.LengthInTextElements > 18 ? info.SubstringByTextElements(0, 18) + "…" : text;
            return IsList ? "待办 · " + shortText : shortText;
        }
    }
}

internal sealed partial class MemoStore : IDisposable
{
    private readonly SqliteConnection db;
    internal static readonly string DataFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopMemo");

    static MemoStore() => SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_e_sqlite3());

    internal MemoStore(string directory)
    {
        Directory.CreateDirectory(directory);
        db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory, "memo.db"), ForeignKeys = true,
            DefaultTimeout = 1, Pooling = false
        }.ToString());
        try
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS cards (
                    id TEXT PRIMARY KEY, list INTEGER NOT NULL, title TEXT NOT NULL,
                    body TEXT NOT NULL, draft TEXT NOT NULL, modified INTEGER NOT NULL,
                    deleted INTEGER, hidden INTEGER NOT NULL, pinned INTEGER NOT NULL,
                    display TEXT NOT NULL, x REAL NOT NULL, y REAL NOT NULL,
                    width REAL NOT NULL, height REAL NOT NULL
                );
                CREATE TABLE IF NOT EXISTS todos (
                    card TEXT NOT NULL REFERENCES cards(id) ON DELETE CASCADE,
                    position INTEGER NOT NULL, text TEXT NOT NULL, done INTEGER NOT NULL,
                    PRIMARY KEY (card, position)
                );
                """;
            command.ExecuteNonQuery();
            command.CommandText = "PRAGMA user_version";
            int version = Convert.ToInt32(command.ExecuteScalar());
            if (version == 0)
            {
                using var tx = db.BeginTransaction();
                command.Transaction = tx;
                // Pair a single legacy note/list only once. A deliberate split must
                // survive the next launch. Do not guess pairings for larger sets.
                command.CommandText = """
                    ALTER TABLE cards ADD COLUMN partner TEXT;
                    ALTER TABLE cards ADD COLUMN show_partner INTEGER NOT NULL DEFAULT 0;
                    UPDATE cards SET partner=(SELECT id FROM cards WHERE list=1 AND hidden=0 AND deleted IS NULL)
                    WHERE list=0 AND hidden=0 AND deleted IS NULL
                    AND (SELECT COUNT(*) FROM cards WHERE hidden=0 AND deleted IS NULL)=2
                    AND (SELECT COUNT(*) FROM cards WHERE list=1 AND hidden=0 AND deleted IS NULL)=1;
                    PRAGMA user_version=1;
                    """;
                command.ExecuteNonQuery();
                tx.Commit();
                command.Transaction = null;
            }
            if (version <= 1)
            {
                using var tx = db.BeginTransaction();
                command.Transaction = tx;
                command.CommandText = """
                    CREATE TABLE stack_members (
                        owner TEXT NOT NULL, position INTEGER NOT NULL, page TEXT NOT NULL,
                        PRIMARY KEY(owner, position)
                    );
                    INSERT INTO stack_members(owner,position,page)
                        SELECT id,1,partner FROM cards WHERE partner IS NOT NULL;
                    ALTER TABLE cards RENAME COLUMN show_partner TO selected_index;
                    ALTER TABLE cards DROP COLUMN partner;
                    PRAGMA user_version=2;
                    """;
                command.ExecuteNonQuery();
                tx.Commit();
                command.Transaction = null;
            }
            if (version <= 2)
            {
                using var tx = db.BeginTransaction();
                command.Transaction = tx;
                command.CommandText = """
                    CREATE TABLE IF NOT EXISTS notebooks (name TEXT PRIMARY KEY COLLATE NOCASE);
                    ALTER TABLE cards ADD COLUMN notebook TEXT NOT NULL DEFAULT '';
                    ALTER TABLE cards ADD COLUMN favorite INTEGER NOT NULL DEFAULT 0;
                    ALTER TABLE cards ADD COLUMN on_desktop INTEGER NOT NULL DEFAULT 1;
                    PRAGMA user_version=3;
                    """;
                command.ExecuteNonQuery();
                tx.Commit();
                command.Transaction = null;
            }
            if (version <= 3)
            {
                using var tx = db.BeginTransaction();
                command.Transaction = tx;
                // The old empty key also occurs on archived pages. Convert all of
                // them once, then manage this book just like any user-created one.
                command.CommandText = """
                    INSERT OR IGNORE INTO notebooks(rowid,name) VALUES(0,'默认笔记本');
                    UPDATE cards SET notebook='默认笔记本' WHERE notebook='';
                    CREATE TABLE IF NOT EXISTS app_state (name TEXT PRIMARY KEY, value TEXT NOT NULL);
                    INSERT OR IGNORE INTO app_state(name,value)
                        SELECT 'initialized','1' WHERE EXISTS (SELECT 1 FROM cards);
                    PRAGMA user_version=4;
                    """;
                command.ExecuteNonQuery();
                tx.Commit();
                command.Transaction = null;
            }
            if (version <= 4)
            {
                using var tx = db.BeginTransaction();
                command.Transaction = tx;
                // Keep the origin as a value, not a cascading FK: a trashed task
                // is still recoverable after the original list is purged.
                command.CommandText = """
                    ALTER TABLE cards ADD COLUMN source_list TEXT;
                    ALTER TABLE cards ADD COLUMN source_position INTEGER NOT NULL DEFAULT 0;
                    CREATE TABLE IF NOT EXISTS note_images (
                        card TEXT NOT NULL REFERENCES cards(id) ON DELETE CASCADE,
                        hash TEXT NOT NULL, png BLOB NOT NULL, PRIMARY KEY(card, hash)
                    );
                    PRAGMA user_version=5;
                    """;
                command.ExecuteNonQuery();
                tx.Commit();
                command.Transaction = null;
            }
            if (version <= 5)
            {
                using var tx = db.BeginTransaction();
                command.Transaction = tx;
                command.CommandText = """
                    ALTER TABLE todos ADD COLUMN remark TEXT NOT NULL DEFAULT '';
                    PRAGMA user_version=6;
                    """;
                command.ExecuteNonQuery();
                tx.Commit();
            }
        }
        catch { db.Dispose(); throw; }
    }

    internal List<Memo> Load()
    {
        using var read = db.CreateCommand();
        read.CommandText = """
            SELECT id,list,title,body,draft,modified,deleted,hidden,pinned,display,x,y,width,height,selected_index,
                   notebook,favorite,on_desktop,source_list,source_position
            FROM cards ORDER BY rowid
            """;
        var cards = new Dictionary<string, Memo>();
        var selected = new Dictionary<Memo, int>();
        using (var rows = read.ExecuteReader())
        {
            while (rows.Read())
            {
                var card = new Memo
                {
                    Id = rows.GetString(0), IsList = rows.GetBoolean(1), Title = rows.GetString(2),
                    Body = rows.GetString(3), Draft = rows.GetString(4),
                    Updated = DateTimeOffset.FromUnixTimeMilliseconds(rows.GetInt64(5)),
                    Deleted = rows.IsDBNull(6) ? null : DateTimeOffset.FromUnixTimeMilliseconds(rows.GetInt64(6)),
                    Hidden = rows.GetBoolean(7), Pinned = rows.GetBoolean(8), Monitor = rows.GetString(9),
                    X = rows.GetDouble(10), Y = rows.GetDouble(11),
                    Width = rows.GetDouble(12), Height = rows.GetDouble(13),
                    Book = rows.GetString(15), Favorite = rows.GetBoolean(16), OnDesktop = rows.GetBoolean(17),
                    SourceListId = rows.IsDBNull(18) ? null : rows.GetString(18), SourcePosition = rows.GetInt32(19)
                };
                cards.Add(card.Id, card);
                selected[card] = rows.GetInt32(14);
            }
        }
        read.CommandText = "SELECT owner,page FROM stack_members ORDER BY owner,position";
        using (var rows = read.ExecuteReader())
        {
            while (rows.Read())
            {
                if (!cards.TryGetValue(rows.GetString(0), out var host) ||
                    !cards.TryGetValue(rows.GetString(1), out var page) ||
                    host == page || host.Owner != host || page.Owner != page || page.HasStack ||
                    host.Deleted != null || page.Deleted != null || !host.OnDesktop || !page.OnDesktop) continue;
                host.Append(page, false);
            }
        }
        foreach (var (host, index) in selected)
        {
            host.Select(Math.Clamp(index, 0, host.Count - 1));
            host.MembershipChanged = false;
        }
        LoadPictures(cards);
        read.CommandText = "SELECT card,text,done,remark FROM todos ORDER BY card,position";
        using var tasks = read.ExecuteReader();
        while (tasks.Read())
            cards[tasks.GetString(0)].Tasks.Add(new Todo
                { Text = tasks.GetString(1), Done = tasks.GetBoolean(2), Remark = tasks.GetString(3) });
        return cards.Values.ToList();
    }

    internal List<string> LoadBooks()
    {
        using var command = db.CreateCommand();
        command.CommandText = "SELECT name FROM notebooks ORDER BY rowid";
        using var rows = command.ExecuteReader();
        var names = new List<string>();
        while (rows.Read()) names.Add(rows.GetString(0));
        return names;
    }

    internal Appearance LoadAppearance()
    {
        using var query = db.CreateCommand();
        query.CommandText = "SELECT value FROM app_state WHERE name='appearance'";
        return query.ExecuteScalar() switch
        {
            "Light" => Appearance.Light,
            "Dark" => Appearance.Dark,
            _ => Appearance.System
        };
    }

    internal ThemeFamily LoadTheme()
    {
        using var query = db.CreateCommand();
        query.CommandText = "SELECT value FROM app_state WHERE name='theme'";
        return ThemeCatalog.Parse(query.ExecuteScalar() as string);
    }

    internal bool Initialized
    {
        get
        {
            using var command = db.CreateCommand();
            command.CommandText = "SELECT 1 FROM app_state WHERE name='initialized'";
            return command.ExecuteScalar() != null;
        }
    }

    internal void Purge(IReadOnlyCollection<Memo> pages)
    {
        using var tx = db.BeginTransaction();
        using var remove = db.CreateCommand();
        using var links = db.CreateCommand();
        remove.Transaction = links.Transaction = tx;
        // Only remove a row if it is still the exact trash entry confirmed by
        // the user. Deleting cards cascades to their ordered checklist rows.
        remove.CommandText = "DELETE FROM cards WHERE id=$id AND deleted IS NOT NULL AND deleted=$deleted";
        var id = remove.Parameters.Add("$id", SqliteType.Text);
        var deleted = remove.Parameters.Add("$deleted", SqliteType.Integer);
        links.CommandText = "DELETE FROM stack_members WHERE owner=$id OR page=$id";
        var linkId = links.Parameters.Add("$id", SqliteType.Text);
        using var compact = db.CreateCommand();
        compact.Transaction = tx;
        compact.CommandText = "UPDATE cards SET source_position=source_position-1 WHERE source_list=$source AND source_position>$position";
        var source = compact.Parameters.Add("$source", SqliteType.Text);
        var slot = compact.Parameters.Add("$position", SqliteType.Integer);
        foreach (var page in pages.OrderByDescending(p => p.SourcePosition))
        {
            id.Value = linkId.Value = page.Id;
            deleted.Value = (object?)page.Deleted?.ToUnixTimeMilliseconds() ?? DBNull.Value;
            if (remove.ExecuteNonQuery() != 1)
                throw new InvalidOperationException("回收站内容已变化，请重新确认。");
            links.ExecuteNonQuery();
            if (page.IsRemovedTask)
            {
                source.Value = page.SourceListId!;
                slot.Value = page.SourcePosition;
                compact.ExecuteNonQuery();
            }
        }
        tx.Commit();
    }

    // A book rename and all affected pages must be durable together.
    internal void Save(IEnumerable<Memo> cards, IReadOnlyList<string>? books = null, Appearance? appearance = null,
        ThemeFamily? theme = null, IEnumerable<string>? restoredItems = null)
    {
        using var tx = db.BeginTransaction();
        using (var state = db.CreateCommand())
        {
            state.Transaction = tx;
            state.CommandText = "INSERT OR IGNORE INTO app_state(name,value) VALUES ('initialized','1')";
            state.ExecuteNonQuery();
            if (appearance.HasValue)
            {
                state.CommandText = "INSERT INTO app_state(name,value) VALUES('appearance',$mode) ON CONFLICT(name) DO UPDATE SET value=$mode";
                state.Parameters.AddWithValue("$mode", appearance.Value.ToString());
                state.ExecuteNonQuery();
            }
            if (theme.HasValue)
            {
                state.CommandText = "INSERT INTO app_state(name,value) VALUES('theme',$theme) ON CONFLICT(name) DO UPDATE SET value=$theme";
                state.Parameters.AddWithValue("$theme", theme.Value.ToString());
                state.ExecuteNonQuery();
            }
        }
        if (books != null)
        {
            using var book = db.CreateCommand();
            book.Transaction = tx;
            book.CommandText = "DELETE FROM notebooks";
            book.ExecuteNonQuery();
            book.CommandText = "INSERT INTO notebooks(name) VALUES ($name)";
            var name = book.Parameters.Add("$name", SqliteType.Text);
            foreach (var item in books) { name.Value = item; book.ExecuteNonQuery(); }
        }
        using var upsert = db.CreateCommand();
        upsert.Transaction = tx;
        upsert.CommandText = """
            INSERT INTO cards(id,list,title,body,draft,modified,deleted,hidden,pinned,display,x,y,width,height,selected_index,notebook,favorite,on_desktop,source_list,source_position)
            VALUES ($id,$list,$title,$body,$draft,$modified,$deleted,$hidden,$pinned,$display,$x,$y,$w,$h,$selected,$book,$favorite,$desktop,$origin,$slot)
            ON CONFLICT(id) DO UPDATE SET title=$title,body=$body,draft=$draft,modified=$modified,
            deleted=$deleted,hidden=$hidden,pinned=$pinned,display=$display,x=$x,y=$y,width=$w,height=$h,
            selected_index=$selected,notebook=$book,favorite=$favorite,on_desktop=$desktop,
            source_list=$origin,source_position=$slot;
            DELETE FROM todos WHERE card=$id;
            """;
        using var insert = db.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = "INSERT INTO todos(card,position,text,done,remark) VALUES ($id,$position,$text,$done,$remark)";
        var id = insert.Parameters.Add("$id", SqliteType.Text);
        var position = insert.Parameters.Add("$position", SqliteType.Integer);
        var text = insert.Parameters.Add("$text", SqliteType.Text);
        var done = insert.Parameters.Add("$done", SqliteType.Integer);
        var remark = insert.Parameters.Add("$remark", SqliteType.Text);
        var updated = new List<Memo>();
        var pictureChanges = new List<Action>();
        using var membership = db.CreateCommand();
        membership.Transaction = tx;
        var owner = membership.Parameters.Add("$owner", SqliteType.Text);
        var member = membership.Parameters.Add("$page", SqliteType.Text);
        var sequence = membership.Parameters.Add("$seq", SqliteType.Integer);
        foreach (var card in cards)
        {
            var p = upsert.Parameters;
            p.Clear();
            p.AddWithValue("$id", card.Id);
            p.AddWithValue("$list", card.IsList);
            p.AddWithValue("$title", card.Title);
            p.AddWithValue("$body", card.Body);
            p.AddWithValue("$draft", card.Draft);
            p.AddWithValue("$modified", card.Updated.ToUnixTimeMilliseconds());
            p.AddWithValue("$deleted", (object?)card.Deleted?.ToUnixTimeMilliseconds() ?? DBNull.Value);
            p.AddWithValue("$hidden", card.Hidden);
            p.AddWithValue("$pinned", card.Pinned);
            p.AddWithValue("$display", card.Monitor);
            p.AddWithValue("$x", card.X);
            p.AddWithValue("$y", card.Y);
            p.AddWithValue("$w", card.Width);
            p.AddWithValue("$h", card.Height);
            p.AddWithValue("$selected", card.SelectedIndex);
            p.AddWithValue("$book", card.Book);
            p.AddWithValue("$favorite", card.Favorite);
            p.AddWithValue("$desktop", card.OnDesktop);
            p.AddWithValue("$origin", (object?)card.SourceListId ?? DBNull.Value);
            p.AddWithValue("$slot", card.SourcePosition);
            upsert.ExecuteNonQuery();
            SavePictures(card, tx, pictureChanges);
            if (card.MembershipChanged)
            {
                owner.Value = card.Id;
                membership.CommandText = "DELETE FROM stack_members WHERE owner=$owner";
                membership.ExecuteNonQuery();
                membership.CommandText = "INSERT INTO stack_members(owner,position,page) VALUES($owner,$seq,$page)";
                for (int i = 1; i < card.Count; i++)
                {
                    sequence.Value = i;
                    member.Value = card.Page(i).Id;
                    membership.ExecuteNonQuery();
                }
                updated.Add(card);
            }
            id.Value = card.Id;
            for (int i = 0; i < card.Tasks.Count; i++)
            {
                position.Value = i;
                text.Value = card.Tasks[i].Text;
                done.Value = card.Tasks[i].Done;
                remark.Value = card.Tasks[i].Remark;
                insert.ExecuteNonQuery();
            }
        }
        if (restoredItems != null)
        {
            using var consume = db.CreateCommand();
            consume.Transaction = tx;
            consume.CommandText = "DELETE FROM cards WHERE id=$id AND deleted IS NOT NULL AND source_list IS NOT NULL";
            var key = consume.Parameters.Add("$id", SqliteType.Text);
            foreach (var value in restoredItems) { key.Value = value; consume.ExecuteNonQuery(); }
        }
        tx.Commit();
        foreach (var card in updated) card.MembershipChanged = false;
        foreach (var update in pictureChanges) update();
    }

    public void Dispose() => db.Dispose();
}
