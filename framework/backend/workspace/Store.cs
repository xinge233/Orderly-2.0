using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace Orderly.Runtime;

// One writer per profile. Values are versioned by the owning feature, not by SQLite.
sealed class Store : IDisposable
{
    static Store() => SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
    readonly FileStream owner;
    readonly SqliteConnection db;
    SqliteTransaction? tx;

    public Store(string home)
    {
        Directory.CreateDirectory(home);
        owner = new(Path.Combine(home, "writer.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        db = new(new SqliteConnectionStringBuilder { DataSource = Path.Combine(home, "workspace.db"), Pooling = false }.ToString());
        try
        {
            db.Open();
            Exec("PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL;");
            var version = Convert.ToInt32(Scalar("PRAGMA user_version"));
            if (version > 1) throw new InvalidDataException("数据由更新版本创建。");
            if (version == 0) Transaction(() => Exec("""
                CREATE TABLE entries(scope TEXT, id TEXT, body TEXT NOT NULL, PRIMARY KEY(scope,id));
                PRAGMA user_version=1;
                """));
        }
        catch { Dispose(); throw; }
    }

    public void Transaction(Action action)
    {
        using var transaction = db.BeginTransaction();
        tx = transaction;
        try { action(); transaction.Commit(); }
        finally { tx = null; }
    }

    SqliteCommand Command(string sql, params string[] args)
    {
        var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = sql;
        for (var i = 0; i < args.Length; i++) command.Parameters.AddWithValue("$p" + i, args[i]);
        return command;
    }
    object? Scalar(string sql, params string[] args)
    {
        using var command = Command(sql, args);
        return command.ExecuteScalar();
    }
    void Exec(string sql, params string[] args)
    {
        using var command = Command(sql, args);
        command.ExecuteNonQuery();
    }
    public T? Get<T>(string scope, string id) where T : class =>
        Scalar("SELECT body FROM entries WHERE scope=$p0 AND id=$p1", scope, id) is string body
        ? JsonSerializer.Deserialize<T>(body) : null;
    public List<T> All<T>(string scope)
    {
        using var command = Command("SELECT body FROM entries WHERE scope=$p0 ORDER BY rowid DESC", scope);
        using var reader = command.ExecuteReader();
        List<T> items = [];
        while (reader.Read()) items.Add(JsonSerializer.Deserialize<T>(reader.GetString(0))!);
        return items;
    }
    public void Put<T>(string scope, string id, T value) =>
        Exec("INSERT OR REPLACE INTO entries VALUES ($p0,$p1,$p2)", scope, id, JsonSerializer.Serialize(value));
    public void Dispose() { db.Dispose(); owner.Dispose(); }
}
