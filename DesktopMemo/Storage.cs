using System.Collections.ObjectModel;
using Microsoft.Data.Sqlite;

namespace DesktopMemo;

internal sealed class Todo
{
    public string Text { get; set; } = "";
    public bool Done { get; set; }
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
    public string Monitor { get; set; } = "";
    // Offsets are logical pixels relative to the monitor's working area.
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = 360;
    public double Height { get; set; } = 158;

    internal (Todo Item, int Index)? LastRemoval { get; set; }

    public string Label
    {
        get
        {
            string fallback = IsList ? "全部待办" : "未命名便签";
            string? text = IsList
                ? Tasks.FirstOrDefault(t => !t.Done)?.Text ?? Tasks.FirstOrDefault()?.Text
                : string.IsNullOrWhiteSpace(Title) ? Body : Title;
            text = text?.Trim().Split(['\n', '\r'], 2)[0];
            if (string.IsNullOrWhiteSpace(text)) return fallback;
            var info = new System.Globalization.StringInfo(text);
            string shortText = info.LengthInTextElements > 18 ? info.SubstringByTextElements(0, 18) + "…" : text;
            return IsList ? "待办 · " + shortText : shortText;
        }
    }
}

internal sealed class MemoStore : IDisposable
{
    private readonly SqliteConnection db;
    internal static readonly string DataFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopMemo");

    static MemoStore() => SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());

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
            }
        }
        catch { db.Dispose(); throw; }
    }

    internal List<Memo> Load()
    {
        using var read = db.CreateCommand();
        read.CommandText = """
            SELECT id,list,title,body,draft,modified,deleted,hidden,pinned,display,x,y,width,height,selected_index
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
                    Width = rows.GetDouble(12), Height = rows.GetDouble(13)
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
                    host.Deleted != null || page.Deleted != null) continue;
                host.Append(page, false);
            }
        }
        foreach (var (host, index) in selected)
        {
            host.Select(Math.Clamp(index, 0, host.Count - 1));
            host.MembershipChanged = false;
        }
        read.CommandText = "SELECT card,text,done FROM todos ORDER BY card,position";
        using var tasks = read.ExecuteReader();
        while (tasks.Read())
            cards[tasks.GetString(0)].Tasks.Add(new Todo { Text = tasks.GetString(1), Done = tasks.GetBoolean(2) });
        return cards.Values.ToList();
    }

    // Saving the card and its ordered tasks in the same transaction keeps them consistent after a crash.
    internal void Save(IEnumerable<Memo> cards)
    {
        using var tx = db.BeginTransaction();
        using var upsert = db.CreateCommand();
        upsert.Transaction = tx;
        upsert.CommandText = """
            INSERT INTO cards(id,list,title,body,draft,modified,deleted,hidden,pinned,display,x,y,width,height,selected_index)
            VALUES ($id,$list,$title,$body,$draft,$modified,$deleted,$hidden,$pinned,$display,$x,$y,$w,$h,$selected)
            ON CONFLICT(id) DO UPDATE SET title=$title,body=$body,draft=$draft,modified=$modified,
            deleted=$deleted,hidden=$hidden,pinned=$pinned,display=$display,x=$x,y=$y,width=$w,height=$h,
            selected_index=$selected;
            DELETE FROM todos WHERE card=$id;
            """;
        using var insert = db.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = "INSERT INTO todos(card,position,text,done) VALUES ($id,$position,$text,$done)";
        var id = insert.Parameters.Add("$id", SqliteType.Text);
        var position = insert.Parameters.Add("$position", SqliteType.Integer);
        var text = insert.Parameters.Add("$text", SqliteType.Text);
        var done = insert.Parameters.Add("$done", SqliteType.Integer);
        var updated = new List<Memo>();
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
            upsert.ExecuteNonQuery();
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
                insert.ExecuteNonQuery();
            }
        }
        tx.Commit();
        foreach (var card in updated) card.MembershipChanged = false;
    }

    public void Dispose() => db.Dispose();
}
