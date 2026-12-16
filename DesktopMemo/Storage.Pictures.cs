using Microsoft.Data.Sqlite;

namespace DesktopMemo;

internal sealed partial class MemoStore
{
    private void LoadPictures(Dictionary<string, Memo> pages)
    {
        using var command = db.CreateCommand();
        command.CommandText = "SELECT card,hash FROM note_images";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            string id = reader.GetString(0), hash = reader.GetString(1);
            if (!pages.TryGetValue(id, out var page)) continue;
            page.StoredPictures.Add(hash);
            page.Pictures[hash] = new NotePicture(hash, () => ReadPicture(id, hash));
        }
    }

    private byte[] ReadPicture(string id, string hash)
    {
        using var command = db.CreateCommand();
        command.CommandText = "SELECT png FROM note_images WHERE card=$card AND hash=$hash";
        command.Parameters.AddWithValue("$card", id);
        command.Parameters.AddWithValue("$hash", hash);
        return command.ExecuteScalar() as byte[] ?? throw new InvalidDataException("笔记图片缺失。");
    }

    private void SavePictures(Memo page, SqliteTransaction transaction, List<Action> afterCommit)
    {
        if (page.Pictures.Count == 0 && page.StoredPictures.Count == 0) return;
        var current = NotePicture.Placeholder.Matches(page.Body).Select(m => m.Groups[1].Value).ToHashSet();
        if (current.SetEquals(page.StoredPictures) && current.Count == page.Pictures.Count) return;
        using var cmd = db.CreateCommand();
        cmd.Transaction = transaction;
        cmd.Parameters.AddWithValue("$card",page.Id);
        var hash = cmd.Parameters.Add("$hash",SqliteType.Text);
        cmd.CommandText = "DELETE FROM note_images WHERE card=$card AND hash=$hash RETURNING png";
        foreach (string id in page.StoredPictures.Except(current))
        {
            hash.Value = id;
            // The editor can still undo deletion after an autosave. Only the
            // undo history keeps this image alive once it leaves the page.
            if (cmd.ExecuteScalar() is byte[] png && page.Pictures.TryGetValue(id, out var picture))
                afterCommit.Add(() => picture.UseSource(() => png));
        }
        cmd.CommandText = "INSERT INTO note_images(card,hash,png) VALUES($card,$hash,$png)";
        var bytes = cmd.Parameters.Add("$png",SqliteType.Blob);
        foreach (string id in current.Except(page.StoredPictures))
        {
            if (!page.Pictures.TryGetValue(id, out var picture)) continue;
            hash.Value = id;
            bytes.Value = picture.Bytes;
            cmd.ExecuteNonQuery();
            var cardId = page.Id;
            afterCommit.Add(() => picture.UseSource(() => ReadPicture(cardId, id)));
        }
        afterCommit.Add(() =>
        {
            foreach (var id in page.Pictures.Keys.Except(current).ToList()) page.Pictures.Remove(id);
            page.StoredPictures.Clear();
            page.StoredPictures.UnionWith(page.Pictures.Keys);
        });
    }
}
