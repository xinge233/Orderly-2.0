using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;

namespace Orderly.Runtime;

// P5.7 local workspace database backup, restore and migration protection.
// A backup is ONE self-contained file: magic | u32 little-endian header length | header JSON |
// raw SQLite snapshot | HMAC-SHA256(key, everything before the tag). It covers workspace.db only:
// never the authorized file root, .orderly-recovery, packages/ or any other real file.
public sealed partial class Workspace
{
    const string BackupFolder = "backups";
    const string BackupKeyFile = "origin.key";
    const int BackupFormat = 1;
    const int BackupSchema = 1;
    const long MaxBackupPayload = 1L << 30;
    static readonly byte[] BackupMagic = Encoding.ASCII.GetBytes("ORDERLY-WORKSPACE-BACKUP/1\n");
    static readonly JsonSerializerOptions BackupJson = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false
    };
    // Trust decisions are never restored automatically from an old database.
    static readonly string[] WithheldScopes = ["access", "backends", "packages", "archives", "appearance:installed"];

    sealed record BackupHeader(int Format, string Kind, DateTimeOffset CreatedAt, int SchemaVersion, string Origin,
        long Length, string Sha256);

    static InvalidDataException Bad(string message) => new(message);

    // Public entry for the UI. Holds the workspace gate so no transaction is in flight.
    public string Backup()
    {
        lock (gate) return store.Backup("manual");
    }

    internal static string CreateBackup(string home, string kind, Action<string> snapshot)
    {
        var fullHome = Path.GetFullPath(home);
        var backups = Path.Combine(fullHome, BackupFolder);
        Directory.CreateDirectory(backups);
        if (!SafeKind(kind)) throw new ArgumentException("不支持的备份类型。", nameof(kind));
        var token = Guid.NewGuid().ToString("N");
        var staging = Path.Combine(backups, "." + token + ".snapshot.tmp");
        try
        {
            snapshot(staging);
            ValidateDatabase(staging, out var schema);
            var path = Path.Combine(backups, FileName(kind));
            var temp = Path.Combine(backups, "." + token + ".envelope.tmp");
            try
            {
                WriteEnvelope(staging, schema, kind, fullHome, temp);
                File.Move(temp, path, false);
            }
            catch { TryDelete(temp); throw; }
            return path;
        }
        finally { TryDelete(staging); }
    }

    // Restores workspace.db from an authenticated backup. The caller must have closed and
    // disposed the Workspace/Store first; this method itself takes writer.lock exclusively
    // for the whole restore, so an open workspace, another process or another restore is refused.
    // Returns the path of the preserved pre-restore backup (or "" when there was no database yet).
    public static string RestoreBackup(string home, string backupFile)
    {
        Store.EnsureProvider();
        if (string.IsNullOrWhiteSpace(home) || string.IsNullOrWhiteSpace(backupFile))
            throw Bad("请指定资料目录和备份文件。");
        var fullHome = Path.GetFullPath(home);
        if (!Directory.Exists(fullHome)) throw Bad("资料目录不存在。");
        var source = Path.GetFullPath(backupFile);
        FileStream gate;
        try
        {
            gate = new FileStream(Path.Combine(fullHome, "writer.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite,
                FileShare.None);
        }
        catch (IOException e)
        {
            throw new IOException("工作区正在使用或无法取得 writer.lock，请先关闭所有工作区后再还原。", e);
        }
        using (gate)
        {
            var token = Guid.NewGuid().ToString("N");
            var staged = Path.Combine(fullHome, "." + token + ".restore.tmp");
            try
            {
                // Missing key means this profile never issued (or lost) its identity: never create one here.
                var key = ReadKey(fullHome);
                VerifyEnvelope(source, key, staged, out _);
                ValidateDatabase(staged, out _);
                Sanitize(staged);
                ValidateDatabase(staged, out _);
                var preserved = Preserve(fullHome, token);
                var db = Path.Combine(fullHome, "workspace.db");
                var moved = new List<(string From, string To)>();
                try
                {
                    foreach (var suffix in new[] { "-wal", "-shm", "-journal" })
                    {
                        var side = db + suffix;
                        if (!File.Exists(side)) continue;
                        var aside = Path.Combine(fullHome, "." + token + ".old" + suffix);
                        File.Move(side, aside);
                        moved.Add((aside, side));
                    }
                    File.Move(staged, db, true);
                }
                catch
                {
                    foreach (var pair in moved.AsEnumerable().Reverse())
                        try { if (File.Exists(pair.From)) File.Move(pair.From, pair.To, true); } catch { }
                    throw;
                }
                foreach (var pair in moved) TryDelete(pair.From);
                return preserved;
            }
            finally { TryDelete(staged); }
        }
    }

    static bool SafeKind(string kind) =>
        kind.Length is > 0 and <= 24 && kind.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    static string FileName(string kind) =>
        $"workspace-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{kind}-{Guid.NewGuid().ToString("N")[..8]}.orderly-backup";

    static string KeyPath(string home) => Path.Combine(home, BackupFolder, BackupKeyFile);

    static byte[] ReadKey(string home)
    {
        var path = KeyPath(home);
        if (!File.Exists(path)) throw Bad("找不到本资料目录的备份校验密钥，无法验证备份来源。");
        var text = File.ReadAllText(path).Trim();
        if (text.Length != 64) throw Bad("备份校验密钥已损坏。");
        try
        {
            var key = Convert.FromHexString(text);
            if (key.Length != 32) throw Bad("备份校验密钥已损坏。");
            return key;
        }
        catch (FormatException) { throw Bad("备份校验密钥已损坏。"); }
    }

    static byte[] LoadOrCreateKey(string home)
    {
        var path = KeyPath(home);
        if (File.Exists(path)) return ReadKey(home);
        var folder = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(folder);
        var key = RandomNumberGenerator.GetBytes(32);
        var temp = Path.Combine(folder, "." + Guid.NewGuid().ToString("N") + ".key.tmp");
        try
        {
            File.WriteAllText(temp, Convert.ToHexString(key));
            try { File.Move(temp, path, false); }
            catch (IOException) when (File.Exists(path)) { return ReadKey(home); }
            return key;
        }
        finally { TryDelete(temp); }
    }

    static string Origin(byte[] key) => Convert.ToHexString(SHA256.HashData(key))[..16];

    static void WriteEnvelope(string snapshot, int schema, string kind, string home, string target)
    {
        var key = LoadOrCreateKey(home);
        using var input = new FileStream(snapshot, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length is <= 0 or > MaxBackupPayload) throw Bad("数据库大小超出备份上限。");
        var sha = Convert.ToHexString(SHA256.HashData(input));
        input.Position = 0;
        var header = new BackupHeader(BackupFormat, kind, DateTimeOffset.UtcNow, schema, Origin(key), input.Length, sha);
        var headerBytes = JsonSerializer.SerializeToUtf8Bytes(header, BackupJson);
        if (headerBytes.Length > 8192) throw Bad("备份文件头过大。");
        var length = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(length, headerBytes.Length);
        using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        output.Write(BackupMagic);
        output.Write(length);
        output.Write(headerBytes);
        using var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, key);
        hmac.AppendData(BackupMagic);
        hmac.AppendData(length);
        hmac.AppendData(headerBytes);
        var buffer = new byte[65536];
        int read;
        while ((read = input.Read(buffer)) > 0)
        {
            output.Write(buffer, 0, read);
            hmac.AppendData(buffer, 0, read);
        }
        output.Write(hmac.GetHashAndReset());
        output.Flush(true);
    }

    static void VerifyEnvelope(string source, byte[] key, string destination, out BackupHeader header)
    {
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read);
        var prefix = BackupMagic.Length + 4 + 32;
        if (input.Length < prefix + 1) throw Bad("备份文件已截断，或不是归序工作区备份。");
        var magic = new byte[BackupMagic.Length];
        input.ReadExactly(magic);
        if (!magic.AsSpan().SequenceEqual(BackupMagic)) throw Bad("不是归序工作区备份文件。");
        var length = new byte[4];
        input.ReadExactly(length);
        var headerLength = BinaryPrimitives.ReadInt32LittleEndian(length);
        if (headerLength is <= 0 or > 8192 || BackupMagic.Length + 4L + headerLength + 32 >= input.Length)
            throw Bad("备份文件头无效。");
        var headerBytes = new byte[headerLength];
        input.ReadExactly(headerBytes);
        BackupHeader? parsed;
        try { parsed = JsonSerializer.Deserialize<BackupHeader>(headerBytes, BackupJson); }
        catch (JsonException) { throw Bad("备份文件头无效。"); }
        if (parsed is null || parsed.Format != BackupFormat || parsed.SchemaVersion != BackupSchema ||
            parsed.Length is <= 0 or > MaxBackupPayload || !SafeKind(parsed.Kind ?? "") ||
            string.IsNullOrEmpty(parsed.Sha256) || parsed.Sha256.Length != 64 ||
            !string.Equals(parsed.Origin, Origin(key), StringComparison.Ordinal))
            throw Bad("备份来源、格式或数据版本与本资料目录不匹配。");
        var expectedLength = BackupMagic.Length + 4L + headerLength + parsed.Length + 32;
        if (input.Length != expectedLength) throw Bad("备份文件长度不符，可能已截断或被改动。");
        header = parsed;
        using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, key);
        hmac.AppendData(magic);
        hmac.AppendData(length);
        hmac.AppendData(headerBytes);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[65536];
        var left = header.Length;
        while (left > 0)
        {
            var read = input.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
            if (read <= 0) throw Bad("备份文件已截断。");
            output.Write(buffer, 0, read);
            hmac.AppendData(buffer, 0, read);
            sha.AppendData(buffer, 0, read);
            left -= read;
        }
        var tag = new byte[32];
        input.ReadExactly(tag);
        if (!CryptographicOperations.FixedTimeEquals(tag, hmac.GetHashAndReset()) ||
            !string.Equals(Convert.ToHexString(sha.GetHashAndReset()), header.Sha256, StringComparison.OrdinalIgnoreCase))
            throw Bad("备份文件校验失败：内容已损坏、被修改，或来自其他资料目录。");
        output.Flush(true);
    }

    // Opens a snapshot read-only and proves it is a structurally valid, uncorrupted v1 workspace database.
    static void ValidateDatabase(string path, out int schema)
    {
        try
        {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false
        }.ToString());
        db.Open();
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = "PRAGMA integrity_check";
            using var reader = cmd.ExecuteReader();
            var rows = new List<string>();
            while (reader.Read()) rows.Add(reader.GetString(0));
            if (rows.Count != 1 || !string.Equals(rows[0], "ok", StringComparison.OrdinalIgnoreCase))
                throw Bad("备份数据库完整性校验失败。");
        }
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = "PRAGMA user_version";
            schema = Convert.ToInt32(cmd.ExecuteScalar());
        }
        if (schema != BackupSchema) throw Bad("备份的数据版本不受支持。");
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = "SELECT type,name FROM sqlite_master WHERE name NOT LIKE 'sqlite_%'";
            using var reader = cmd.ExecuteReader();
            var objects = new List<(string Type, string Name)>();
            while (reader.Read()) objects.Add((reader.GetString(0), reader.GetString(1)));
            if (objects.Count != 1 || objects[0] != ("table", "entries"))
                throw Bad("备份包含不受支持的数据库对象。");
        }
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = "PRAGMA table_info(entries)";
            using var reader = cmd.ExecuteReader();
            var columns = new List<string>();
            while (reader.Read()) columns.Add(reader.GetString(1));
            if (!columns.SequenceEqual(["scope", "id", "body"])) throw Bad("备份的数据结构不受支持。");
        }
        }
        catch (SqliteException e)
        {
            schema = 0;
            throw Bad("备份数据库完整性校验失败：" + e.Message);
        }
    }

    // Removes things that must not be re-activated by restoring an old database. Runs on the
    // staged copy only, inside one transaction, before the original workspace.db is replaced.
    static void Sanitize(string path)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false
        }.ToString());
        db.Open();
        using var tx = db.BeginTransaction();
        using (var cmd = db.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM entries WHERE scope IN (" + string.Join(",", WithheldScopes.Select((_, i) => "$s" + i)) + ")";
            for (var i = 0; i < WithheldScopes.Length; i++) cmd.Parameters.AddWithValue("$s" + i, WithheldScopes[i]);
            cmd.ExecuteNonQuery();
        }
        // A database-only restore cannot know the real state of a half-done file operation.
        // Drop its plan/progress so opening the restored workspace never resumes or reverses files.
        var inflight = new List<(string Id, string Body)>();
        using (var cmd = db.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT id,body FROM entries WHERE scope='history'";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                try
                {
                    using var doc = JsonDocument.Parse(reader.GetString(1));
                    if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                        doc.RootElement.TryGetProperty("State", out var state) && state.ValueKind == JsonValueKind.String &&
                        state.GetString() is "pending" or "executing" or "uncertain")
                        inflight.Add((reader.GetString(0), reader.GetString(1)));
                }
                catch (JsonException) { throw Bad("备份中的操作历史格式无效。"); }
            }
        }
        foreach (var (id, body) in inflight)
        {
            foreach (var scope in new[] { "plans", "progress" })
                using (var cmd = db.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "DELETE FROM entries WHERE scope=$s AND id=$i";
                    cmd.Parameters.AddWithValue("$s", scope);
                    cmd.Parameters.AddWithValue("$i", id);
                    cmd.ExecuteNonQuery();
                }
            // It was neither completed nor verifiably undone; "expired" keeps it non-resumable,
            // instead of letting the runtime reconcile it to "rolledBack" without any file evidence.
            var item = JsonNode.Parse(body)!.AsObject();
            item["State"] = "expired";
            using (var cmd = db.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE entries SET body=$b WHERE scope='history' AND id=$i";
                cmd.Parameters.AddWithValue("$b", item.ToJsonString());
                cmd.Parameters.AddWithValue("$i", id);
                cmd.ExecuteNonQuery();
            }
        }
        tx.Commit();
    }

    // Makes a verified, signed backup of the database that is about to be replaced.
    // If the current database is already damaged it is copied byte-for-byte instead.
    static string Preserve(string home, string token)
    {
        var db = Path.Combine(home, "workspace.db");
        if (!File.Exists(db)) return "";
        var backups = Path.Combine(home, BackupFolder);
        Directory.CreateDirectory(backups);
        var snapshot = Path.Combine(backups, "." + token + ".pre.tmp");
        try
        {
            try
            {
                using (var source = new SqliteConnection(new SqliteConnectionStringBuilder
                {
                    DataSource = db, Pooling = false
                }.ToString()))
                {
                    source.Open();
                    using var cmd = source.CreateCommand();
                    cmd.CommandText = "VACUUM INTO '" + snapshot.Replace("'", "''") + "'";
                    cmd.ExecuteNonQuery();
                }
                ValidateDatabase(snapshot, out var schema);
                var path = Path.Combine(backups, FileName("pre-restore"));
                var temp = Path.Combine(backups, "." + token + ".pre.envelope.tmp");
                try
                {
                    WriteEnvelope(snapshot, schema, "pre-restore", home, temp);
                    File.Move(temp, path, false);
                }
                catch { TryDelete(temp); throw; }
                return path;
            }
            catch (Exception error) when (error is SqliteException or InvalidDataException)
            {
                var raw = Path.Combine(backups, $"raw-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{token[..8]}");
                Directory.CreateDirectory(raw);
                foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
                {
                    var side = db + suffix;
                    if (File.Exists(side)) File.Copy(side, Path.Combine(raw, "workspace.db" + suffix), false);
                }
                return raw;
            }
        }
        finally
        {
            TryDelete(snapshot);
            TryDelete(snapshot + "-journal");
        }
    }

    static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
