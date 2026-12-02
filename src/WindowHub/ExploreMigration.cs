// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using Microsoft.Data.Sqlite;

namespace WindowHub;

// Only the legacy Explore database is opened, read-only. The target is published
// without overwrite after a consistent SQLite backup (including committed WAL).
internal static class ExploreMigration
{
    internal static bool CopyIfNeeded(string source, string destination)
    {
        if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Source and destination must be separate.");
        var marker = destination + ".imported-v1";
        if (Exists(destination)) return false;
        if (Exists(marker) || Exists(destination + "-wal") || Exists(destination + "-shm") || Exists(destination + "-journal"))
            throw new InvalidDataException("Existing destination metadata must be recovered without overwriting it.");
        if (!Exists(source))
        {
            if (Exists(source + "-wal") || Exists(source + "-shm") || Exists(source + "-journal"))
                throw new InvalidDataException("Legacy database is missing but its sidecar exists.");
            return false; // Normal new installation.
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!);
        var temporary = destination + ".migration-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var original = Open(source, SqliteOpenMode.ReadOnly))
            using (var snapshot = original.BeginTransaction(deferred: true))
            {
                var expected = Validate(original, snapshot);
                using (var target = Open(temporary, SqliteOpenMode.ReadWriteCreate))
                {
                    original.BackupDatabase(target);
                    // Ensure the published file is self-contained before closing.
                    using (var checkpoint = target.CreateCommand())
                    {
                        checkpoint.CommandText = "PRAGMA journal_mode=DELETE";
                        if (!string.Equals(Convert.ToString(checkpoint.ExecuteScalar()), "delete", StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("Could not finalize migration snapshot.");
                    }
                    var actual = Validate(target, null);
                    if (expected != actual)
                        throw new InvalidDataException("Migration record counts do not match.");
                }
                snapshot.Commit();
            }
            if (Exists(temporary + "-wal") || Exists(temporary + "-shm") || Exists(temporary + "-journal"))
                throw new InvalidDataException("Migration snapshot still has a journal.");
            // File.Move with overwrite=false is atomic within this directory.
            File.Move(temporary, destination, overwrite: false);
            // Publish the completion marker only after the validated target exists.
            using (var done = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                done.Write(System.Text.Encoding.UTF8.GetBytes("completed-v1"));
                done.Flush(flushToDisk: true);
            }
            return true;
        }
        finally
        {
            // Only temporary paths created by this invocation can be cleaned.
            foreach (var path in new[] { temporary, temporary + "-wal", temporary + "-shm", temporary + "-journal" })
                try { File.Delete(path); } catch { }
        }
    }

    internal static void ValidateExisting(string path)
    {
        using var db = Open(path, SqliteOpenMode.ReadOnly);
        using var snapshot = db.BeginTransaction(deferred: true);
        _ = Validate(db, snapshot);
        snapshot.Commit();
    }

    private static bool Exists(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.Directory) != 0)
                throw new InvalidDataException("Expected a file, not a directory.");
            return true;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    private static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = mode, Cache = SqliteCacheMode.Private, Pooling = false, DefaultTimeout = 5
        }.ToString());
        try { db.Open(); return db; }
        catch { db.Dispose(); throw; }
    }

    private static (long Sessions, long Messages, long Settings) Validate(SqliteConnection db, SqliteTransaction? tx)
    {
        object? Scalar(string sql)
        {
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = sql;
            return cmd.ExecuteScalar();
        }
        if (Convert.ToInt32(Scalar("PRAGMA user_version")) != 1)
            throw new InvalidDataException("Unsupported Explore schema version.");
        if (!string.Equals(Convert.ToString(Scalar("PRAGMA integrity_check")), "ok", StringComparison.Ordinal))
            throw new InvalidDataException("Explore database integrity check failed.");
        using (var fk = db.CreateCommand())
        {
            fk.Transaction = tx;
            fk.CommandText = "PRAGMA foreign_key_check";
            using var rows = fk.ExecuteReader();
            if (rows.Read()) throw new InvalidDataException("Explore database references are inconsistent.");
        }
        foreach (var sql in new[]
        {
            "SELECT key,value FROM settings LIMIT 0",
            "SELECT id,number,nickname,model_slug,draft,is_visible,position,pending FROM sessions LIMIT 0",
            "SELECT id,session_id,position,role,body FROM messages LIMIT 0"
        }) { _ = Scalar(sql); }
        return (Convert.ToInt64(Scalar("SELECT count(*) FROM sessions")),
                Convert.ToInt64(Scalar("SELECT count(*) FROM messages")),
                Convert.ToInt64(Scalar("SELECT count(*) FROM settings")));
    }
}
