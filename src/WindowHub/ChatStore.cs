// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;

namespace WindowHub;

// V1 local, unencrypted SQLite data. OAuth tokens remain in their separate DPAPI store.
internal sealed class ChatStore
{
    private readonly string _file;
    public string Location => _file;

    // Explore has its own database; never read or mutate the normal chat store.
    public ChatStore(string fileName = "explore.db")
    {
        if (fileName != "explore.db")
            throw new ArgumentException("Unknown chat database.", nameof(fileName));
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WindowHubExplore");
        Directory.CreateDirectory(directory);
        _file = Path.Combine(directory, fileName);
        if (File.Exists(_file)) ExploreMigration.ValidateExisting(_file);
        using var db = Open();
        using var schema = db.CreateCommand();
        schema.CommandText = @"
PRAGMA journal_mode=WAL;
PRAGMA busy_timeout=5000;
CREATE TABLE IF NOT EXISTS settings (key TEXT PRIMARY KEY, value TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS sessions (
    id TEXT PRIMARY KEY, number INTEGER NOT NULL, nickname TEXT NOT NULL,
    model_slug TEXT NOT NULL, draft TEXT NOT NULL,
    is_visible INTEGER NOT NULL, position INTEGER NOT NULL, pending INTEGER NOT NULL
);
CREATE TABLE IF NOT EXISTS messages (
    id TEXT PRIMARY KEY, session_id TEXT NOT NULL, position INTEGER NOT NULL,
    role TEXT NOT NULL, body TEXT NOT NULL,
    FOREIGN KEY(session_id) REFERENCES sessions(id) ON DELETE CASCADE
);
CREATE INDEX IF NOT EXISTS ix_messages_session ON messages(session_id,position);
PRAGMA user_version=1;";
        using (var version = db.CreateCommand())
        {
            version.CommandText = "PRAGMA user_version";
            var schemaVersion = Convert.ToInt32(version.ExecuteScalar());
            if (schemaVersion > 1)
                throw new InvalidOperationException("Veritabanı daha yeni bir WindowHub sürümüyle oluşturulmuş.");
        }
        schema.ExecuteNonQuery();
        using var integrity = db.CreateCommand();
        integrity.CommandText = "PRAGMA quick_check";
        if ((string?)integrity.ExecuteScalar() != "ok")
            throw new InvalidOperationException("Veritabanının bütünlük kontrolü başarısız. Mevcut kayıt silinmedi.");
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _file,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private
        }.ToString());
        db.Open();
        using var pragma = db.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000;";
        pragma.ExecuteNonQuery();
        return db;
    }

    public SavedWorkspace Load()
    {
        var result = new SavedWorkspace();
        using var db = Open();
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = "SELECT key,value FROM settings";
            using var rows = cmd.ExecuteReader();
            while (rows.Read())
            {
                var key = rows.GetString(0);
                if (key == "layout" && int.TryParse(rows.GetString(1), out var layout))
                    result.Layout = Math.Clamp(layout, 1, 4);
                else if (key == "next_number" && int.TryParse(rows.GetString(1), out var next))
                    result.NextNumber = Math.Max(1, next);
                else if (key.StartsWith("continuity:", StringComparison.Ordinal)) result.Continuity[key] = rows.GetString(1);
                else if (key == "theme") result.Theme = rows.GetString(1);
                else if (key == "ui_language") result.UiLanguage = rows.GetString(1);
                else if (key == "last_workspace")
                    result.LastWorkspace = rows.GetString(1) == "explore" ? "explore" : "normal";
                else if (key == "show_minimized")
                    result.ShowMinimized = rows.GetString(1) == "1";
            }
        }
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = "SELECT id,number,nickname,model_slug,draft,is_visible,position,pending FROM sessions ORDER BY position";
            using var rows = cmd.ExecuteReader();
            while (rows.Read())
                result.Sessions.Add(new SavedSession
                {
                    Id=rows.GetString(0), Number=rows.GetInt32(1),
                    Nickname=rows.GetString(2), Model=rows.GetString(3),
                    Draft=rows.GetString(4), Visible=rows.GetInt32(5)==1,
                    Position=rows.GetInt32(6), Pending=rows.GetInt32(7)==1
                });
        }
        var byId = new Dictionary<string,SavedSession>();
        foreach (var s in result.Sessions) byId[s.Id] = s;
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = "SELECT id,session_id,role,body FROM messages ORDER BY session_id,position";
            using var rows = cmd.ExecuteReader();
            while (rows.Read())
                if (byId.TryGetValue(rows.GetString(1), out var session))
                    session.Messages.Add(new SavedMessage(rows.GetString(0), rows.GetString(2), rows.GetString(3)));
        }
        return result;
    }

    // Persist streamed response fragments without deleting and re-inserting the entire history.
    public void UpdateMessageBody(string id, string body)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE messages SET body=$body WHERE id=$id";
        cmd.Parameters.AddWithValue("$body", body);
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public void Save(SavedWorkspace workspace)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using (var clear = db.CreateCommand())
        {
            clear.Transaction = transaction;
            clear.CommandText = "DELETE FROM messages; DELETE FROM sessions; DELETE FROM settings WHERE key IN ('layout','next_number','show_minimized','theme','last_workspace','ui_language') OR key LIKE 'continuity:%'";
            clear.ExecuteNonQuery();
        }
        using (var set = db.CreateCommand())
        {
            set.Transaction = transaction;
            set.CommandText = "INSERT INTO settings(key,value) VALUES($k,$v)";
            var k=set.Parameters.Add("$k",SqliteType.Text);
            var v=set.Parameters.Add("$v",SqliteType.Text);
            foreach (var pair in new[] {
                ("layout",workspace.Layout.ToString()),
                ("next_number",workspace.NextNumber.ToString()),
                ("show_minimized",workspace.ShowMinimized?"1":"0"),
                ("theme",workspace.Theme),
                ("ui_language",workspace.UiLanguage),
                ("last_workspace",workspace.LastWorkspace == "explore" ? "explore" : "normal")
            })
            {
                k.Value=pair.Item1; v.Value=pair.Item2; set.ExecuteNonQuery();
            }
            foreach (var item in workspace.Continuity)
            {
                k.Value = item.Key; v.Value = item.Value; set.ExecuteNonQuery();
            }
        }
        using var saveSession = db.CreateCommand();
        saveSession.Transaction=transaction;
        saveSession.CommandText = @"INSERT INTO sessions
(id,number,nickname,model_slug,draft,is_visible,position,pending)
VALUES($id,$number,$nickname,$model,$draft,$visible,$position,$pending)";
        var id=saveSession.Parameters.Add("$id",SqliteType.Text);
        var num=saveSession.Parameters.Add("$number",SqliteType.Integer);
        var name=saveSession.Parameters.Add("$nickname",SqliteType.Text);
        var model=saveSession.Parameters.Add("$model",SqliteType.Text);
        var draft=saveSession.Parameters.Add("$draft",SqliteType.Text);
        var vis=saveSession.Parameters.Add("$visible",SqliteType.Integer);
        var pos=saveSession.Parameters.Add("$position",SqliteType.Integer);
        var pending=saveSession.Parameters.Add("$pending",SqliteType.Integer);

        using var saveMessage = db.CreateCommand();
        saveMessage.Transaction=transaction;
        saveMessage.CommandText = @"INSERT INTO messages(id,session_id,position,role,body)
VALUES($mid,$sid,$mposition,$role,$body)";
        var mid=saveMessage.Parameters.Add("$mid",SqliteType.Text);
        var sid=saveMessage.Parameters.Add("$sid",SqliteType.Text);
        var mp=saveMessage.Parameters.Add("$mposition",SqliteType.Integer);
        var role=saveMessage.Parameters.Add("$role",SqliteType.Text);
        var body=saveMessage.Parameters.Add("$body",SqliteType.Text);
        foreach (var s in workspace.Sessions)
        {
            id.Value=s.Id;num.Value=s.Number;name.Value=s.Nickname;
            model.Value=s.Model;draft.Value=s.Draft;
            vis.Value=s.Visible?1:0;pos.Value=s.Position;pending.Value=s.Pending?1:0;
            saveSession.ExecuteNonQuery();
            for(var i=0;i<s.Messages.Count;i++)
            {
                var m=s.Messages[i];
                mid.Value=m.Id;sid.Value=s.Id;mp.Value=i;role.Value=m.Role;body.Value=m.Text;
                saveMessage.ExecuteNonQuery();
            }
        }
        transaction.Commit();
    }
}

internal sealed class SavedWorkspace
{
    public int Layout { get; set; } = 1;
    public int NextNumber { get; set; } = 1;
    public bool ShowMinimized { get; set; }
    public string Theme { get; set; } = "system";
    public string UiLanguage { get; set; } = "";
    public string LastWorkspace { get; set; } = "normal";
    public Dictionary<string, string> Continuity { get; } = new();
    public List<SavedSession> Sessions { get; } = new();
}
internal sealed class SavedSession
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public int Number { get; set; }
    public string Nickname { get; set; } = "";
    public string Model { get; set; } = "";
    public string Draft { get; set; } = "";
    public bool Visible { get; set; }
    public int Position { get; set; }
    public bool Pending { get; set; }
    public List<SavedMessage> Messages { get; } = new();
}
internal sealed record SavedMessage(string Id,string Role,string Text);
