using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Orderly.Runtime;

// P5.7 backup/restore tests. All data is fictitious and lives under .dev/tests/<run>/.
if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
var testsRoot = Path.GetFullPath(".dev/tests");
var root = Path.GetFullPath(Path.Combine(testsRoot, "backup-" + Guid.NewGuid().ToString("N")));
if (!root.StartsWith(testsRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
    throw new InvalidOperationException("Test root must live under .dev/tests.");
Directory.CreateDirectory(root);
Console.WriteLine("Test root: " + root);
void Check(bool ok, string label)
{
    if (!ok) throw new Exception("FAILED: " + label);
    Console.WriteLine("PASS " + label);
}
void Reject(Action run, string label)
{
    try { run(); }
    catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException)
    {
        Console.WriteLine("PASS " + label + "  [" + e.GetType().Name + "]");
        return;
    }
    throw new Exception("Should reject: " + label);
}
string Hash(string path) => File.Exists(path) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))) : "";
string Db(string home) => Path.Combine(home, "workspace.db");

// --- fixture: profile A with every relevant scope --------------------------------------------
var homeA = Path.Combine(root, "profile-a");
var dbA = Db(homeA);
using (var store = new Store(homeA))
{
    store.Put("access", "root", @"C:\fake\authorized-root");
    store.Put("access", "identity", "volume-token-old");
    store.Put("access", "version+schedule.delete", new { enabled = false, model = true, automatic = true });
    store.Put("backends", "schedule", new { Path = "untrusted" });
    store.Put("packages", "demo", new { id = "demo", Version = "1.0" });
    store.Put("archives", "demo", @"C:\fake\packages\demo.orderly");
    store.Put("appearance:installed", "user-theme", new { enabled = true, path = "fake-theme" });
    store.Put("appearance", "profile", new { Version = 1, accent = "pine" });
    store.Put("layouts", "schedule", new { Version = 1, kind = "interval", fields = new[] { "title" } });
    store.Put("schedule", "k1", new { Revision = 1, Data = new { Title = "backup-title" } });
    store.Put("migration:schedule:1", "k1", new { Revision = 1, Data = new { Title = "older" } });
    store.Put("history", "done-1", new { id = "done-1", State = "done", detail = "kept" });
    store.Put("plans", "done-1", new { id = "done-1", Note = "plan for undo" });
    store.Put("history", "pending-1", new { id = "pending-1", State = "pending", detail = "in flight" });
    store.Put("plans", "pending-1", new { id = "pending-1", Note = "must go" });
    store.Put("history", "running-1", new { id = "running-1", State = "executing", detail = "files" });
    store.Put("plans", "running-1", new { id = "running-1", Note = "must go" });
    store.Put("progress", "running-1", new { completed = 1 });
    store.Put("external-writes", "req-1", new { requestId = "req-1", changeId = "done-1", State = "done" });
}
// Real files that restore must never touch.
Directory.CreateDirectory(Path.Combine(homeA, "packages", "bundle"));
Directory.CreateDirectory(Path.Combine(homeA, ".orderly-recovery"));
Directory.CreateDirectory(Path.Combine(root, "user-files"));
File.WriteAllText(Path.Combine(homeA, "packages", "bundle", "code.bin"), "fake-package-binary");
File.WriteAllText(Path.Combine(homeA, ".orderly-recovery", "vault.dat"), "recovery-vault");
File.WriteAllText(Path.Combine(root, "user-files", "note.txt"), "actual-user-file");
var realFiles = new[] { Path.Combine(homeA, "packages", "bundle", "code.bin"), Path.Combine(homeA, ".orderly-recovery", "vault.dat"), Path.Combine(root, "user-files", "note.txt") };
var beforeReal = realFiles.Select(Hash).ToArray();

// --- manual backup through the instance API --------------------------------------------------
string manual;
using (var ws = new Workspace(Path.Combine(root,"separate-api"), homeA))
{
    Check(File.Exists(ws.Backup()), "API creates backup on an open workspace");
}
// Snapshot pre-recovery states before Workspace reconciles them at startup.
using (var store = new Store(homeA))
{
    manual = store.Backup("manual");
    Check(File.Exists(manual) && Path.GetDirectoryName(manual) == Path.Combine(homeA, "backups"), "manual backup returns a file under <home>/backups");
    Check(File.Exists(Path.Combine(homeA, "backups", "origin.key")), "origin.key created for new profile");
    Check(File.ReadAllBytes(manual).Take(27).SequenceEqual("ORDERLY-WORKSPACE-BACKUP/1\n"u8.ToArray()), "backup envelope magic");
    Check(manual.EndsWith(".orderly-backup"), "backup extension");
}
Check(Directory.GetFiles(homeA, ".*.tmp", SearchOption.AllDirectories).Length == 0, "no temp files left after backup");

// --- migration backup through internal Store.Backup() while the store is open ----------------
string migration;
using (var store = new Store(homeA))
{
    migration = store.Backup();
    Check(File.Exists(migration) && Path.GetDirectoryName(migration) == Path.Combine(homeA, "backups"), "Store.Backup works on live open store");
    Check(Path.GetFileName(migration).Contains("-auto-"), "Store.Backup labels the migration (auto) snapshot");
    store.Put("schedule", "k2", new { Revision = 1, Data = new { Title = "after-backup" } });
    store.Transaction(() => store.Put("schedule", "k3", new { Revision = 1, Data = new { Title = "after-backup-tx" } }));
    store.Put("layouts", "schedule", new { Version = 2, kind = "interval", fields = new[] { "title", "notes" } });
}

// --- restore manual backup: data comes back, trust records do not ---------------------------
var preserved = Workspace.RestoreBackup(homeA, manual);
Check(preserved.Length > 0 && File.Exists(preserved) && Path.GetDirectoryName(preserved) == Path.Combine(homeA, "backups"), "RestoreBackup returns preserved pre-restore backup path");
Check(preserved.Contains("pre-restore"), "pre-restore copy is labelled");
using (var store = new Store(homeA))
{
    Check(store.Get<Doc>("schedule", "k1")?.Data?.Title == "backup-title", "record restored from backup");
    Check(store.All<Doc>("schedule").Count == 1, "post-backup rows (including transaction rows) removed");
    Check(store.Get<object>("access", "root") == null && store.Get<object>("access", "identity") == null && store.All<object>("access").Count == 0, "root authorization, identity and tool permissions are not restored");
    Check(store.All<object>("backends").Count == 0, "native execution grants are never restored");
    Check(store.Get<object>("packages", "demo") == null && store.Get<object>("archives", "demo") == null, "old package install trust is not restored");
    Check(store.Get<object>("appearance:installed", "user-theme") == null, "old theme install records are not restored");
    Check(store.All<object>("appearance").Count == 1, "non-permission preferences restored");
    Check(store.All<Doc>("layouts").Count == 1 && store.Get<Doc>("layouts", "schedule")?.Version == 1, "layouts restored");
    Check(store.All<object>("migration:schedule:1").Count == 1, "migration snapshots are kept as data");
    Check(store.All<Doc>("plans").Count == 1 && store.Get<Doc>("plans", "done-1")?.Note == "plan for undo", "done operation snapshots kept for undo");
    Check(store.Get<object>("plans", "pending-1") == null && store.Get<object>("plans", "running-1") == null && store.Get<object>("progress", "running-1") == null, "in-flight plans/progress are not restored");
    Check(store.Get<Doc>("history", "done-1")?.State == "done", "completed history keeps its state");
    Check(store.Get<Doc>("history", "pending-1")?.State == "expired" && store.Get<Doc>("history", "running-1")?.State == "expired", "in-flight history is marked expired so reopening never resumes or reconciles it");
    Check(store.Get<Doc>("external-writes", "req-1")?.State == "done", "non-permission idempotency receipts restored");
}
Check(realFiles.Select(Hash).SequenceEqual(beforeReal), "real files (packages, recovery vault, user files) untouched by backup/restore");

// --- the preserved pre-restore version is itself a usable backup -----------------------------
var preserved2 = Workspace.RestoreBackup(homeA, preserved);
using (var store = new Store(homeA))
{
    Check(store.Get<Doc>("schedule", "k2")?.Data?.Title == "after-backup", "pre-restore backup brings the newer data back");
    Check(store.Get<Doc>("schedule", "k3")?.Data?.Title == "after-backup-tx", "pre-restore backup includes committed WAL data");
    Check(store.Get<object>("access", "root") == null, "restoring a pre-restore copy also withholds permissions");
    Check(store.Get<Doc>("layouts", "schedule")?.Version == 2, "pre-restore layouts survived");
}
Check(File.Exists(preserved2), "second restore preserved a version too");

// --- a copy exported outside the profile works only because it is signed for the same origin --
var exported = Path.Combine(root, "exported");
Directory.CreateDirectory(exported);
var exportedFile = Path.Combine(exported, "workspace-from-usb.orderly-backup");
File.Copy(manual, exportedFile);
Workspace.RestoreBackup(homeA, exportedFile);
using (var store = new Store(homeA)) Check(store.All<Doc>("schedule").Count == 1, "authenticated backup copied to another folder restores");

// --- rejection matrix: every rejection leaves workspace.db byte-identical ---------------------
var originalHash = Hash(dbA);
var junk = Path.Combine(exported, "junk.orderly-backup");
File.WriteAllText(junk, "not a backup");
Reject(() => Workspace.RestoreBackup(homeA, junk), "reject unknown text file");
var raw = Path.Combine(exported, "raw.db");
File.Copy(dbA, raw);
Reject(() => Workspace.RestoreBackup(homeA, raw), "reject raw sqlite database without envelope");
var truncated = Path.Combine(exported, "truncated.orderly-backup");
var manualBytes = File.ReadAllBytes(manual);
File.WriteAllBytes(truncated, manualBytes[..(manualBytes.Length / 2)]);
Reject(() => Workspace.RestoreBackup(homeA, truncated), "reject truncated backup");
var flipped = Path.Combine(exported, "flipped.orderly-backup");
var flippedBytes = manualBytes.ToArray();
flippedBytes[flippedBytes.Length - 100] ^= 0x5a;
File.WriteAllBytes(flipped, flippedBytes);
Reject(() => Workspace.RestoreBackup(homeA, flipped), "reject bit-flipped payload");
var appended = Path.Combine(exported, "appended.orderly-backup");
File.WriteAllBytes(appended, manualBytes.Concat(new byte[] { 0 }).ToArray());
Reject(() => Workspace.RestoreBackup(homeA, appended), "reject trailing data");
var headerTamper = Path.Combine(exported, "header.orderly-backup");
var headerBytes = manualBytes.ToArray();
var headerStart = 27 + 4;
headerBytes[headerStart + 1] = headerBytes[headerStart + 1] == (byte)'f' ? (byte)'g' : (byte)'f';
File.WriteAllBytes(headerTamper, headerBytes);
Reject(() => Workspace.RestoreBackup(homeA, headerTamper), "reject tampered header");

// Forged valid envelopes built with this profile key but invalid payloads.
const string Magic = "ORDERLY-WORKSPACE-BACKUP/1\n";
static byte[] BuildEnvelope(string home, byte[] payload)
{
    var key = Convert.FromHexString(File.ReadAllText(Path.Combine(home, "backups", "origin.key")).Trim());
    var origin = Convert.ToHexString(SHA256.HashData(key))[..16];
    var header = JsonSerializer.SerializeToUtf8Bytes(new
    {
        format = 1, kind = "manual", createdAt = DateTimeOffset.UtcNow, schemaVersion = 1, origin,
        length = payload.Length, sha256 = Convert.ToHexString(SHA256.HashData(payload))
    });
    var length = new byte[4];
    BinaryPrimitives.WriteInt32LittleEndian(length, header.Length);
    var magic = Encoding.ASCII.GetBytes(Magic);
    using var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, key);
    hmac.AppendData(magic);
    hmac.AppendData(length);
    hmac.AppendData(header);
    hmac.AppendData(payload);
    using var ms = new MemoryStream();
    ms.Write(magic);
    ms.Write(length);
    ms.Write(header);
    ms.Write(payload);
    ms.Write(hmac.GetHashAndReset());
    return ms.ToArray();
}
var signedGarbage = Path.Combine(exported, "signed-garbage.orderly-backup");
File.WriteAllBytes(signedGarbage, BuildEnvelope(homeA, Encoding.UTF8.GetBytes("definitely not sqlite, only correctly signed")));
Reject(() => Workspace.RestoreBackup(homeA, signedGarbage), "reject correctly signed but corrupt database payload");
var extraObject = Path.Combine(root, "extra-object.db");
using (var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = extraObject, Pooling = false }.ToString()))
{
    c.Open();
    using var cmd = c.CreateCommand();
    cmd.CommandText = "CREATE TABLE entries(scope TEXT,id TEXT,body TEXT NOT NULL,PRIMARY KEY(scope,id)); CREATE TABLE evil(x TEXT); PRAGMA user_version=1;";
    cmd.ExecuteNonQuery();
}
var extraEnvelope = Path.Combine(exported, "extra-object.orderly-backup");
File.WriteAllBytes(extraEnvelope, BuildEnvelope(homeA, File.ReadAllBytes(extraObject)));
Reject(() => Workspace.RestoreBackup(homeA, extraEnvelope), "reject backup with unexpected schema objects");
var keyPath = Path.Combine(homeA, "backups", "origin.key");
var keyBackup = keyPath + ".keep";
File.Move(keyPath, keyBackup);
try { Reject(() => Workspace.RestoreBackup(homeA, manual), "reject when profile origin key is missing"); }
finally { File.Move(keyBackup, keyPath); }
using (var ws = new Workspace(homeA, homeA))
{
    Reject(() => Workspace.RestoreBackup(homeA, manual), "reject while workspace holds writer.lock");
    Check(ws.Backup().Length > 0, "backup works while another workspace is open in-process");
}
Check(Hash(dbA) == originalHash, "all rejected restores left original workspace.db byte-identical");
Check(realFiles.Select(Hash).SequenceEqual(beforeReal), "real files untouched after rejected restores");
Check(Directory.GetFiles(homeA, ".*.tmp", SearchOption.AllDirectories).Length == 0, "no temp files left after rejected restores");

// --- foreign profile backup -------------------------------------------------------------------
var homeB = Path.Combine(root, "profile-b");
string backupB;
using (var store = new Store(homeB))
{
    store.Put("schedule", "foreign", new { Revision = 1, Data = new { Title = "secret-from-b" } });
}
using (var ws = new Workspace(homeB, homeB)) backupB = ws.Backup();
var bHash = Hash(Db(homeB));
Reject(() => Workspace.RestoreBackup(homeA, backupB), "reject backup from another profile (cross-directory origin)");
Check(Hash(Db(homeB)) == bHash, "foreign profile untouched by rejected restore");
var foreignCopy = Path.Combine(homeA, "backups", "copied-from-b.orderly-backup");
File.Copy(backupB, foreignCopy);
Reject(() => Workspace.RestoreBackup(homeA, foreignCopy), "reject foreign backup even when copied into this home's backups folder");
Check(Hash(dbA) == originalHash, "original still byte-identical after foreign rejection");

// --- fresh home: needs the origin key; missing DB yields no pre-restore copy ------------------
var homeC = Path.Combine(root, "profile-c");
Directory.CreateDirectory(Path.Combine(homeC, "backups"));
File.Copy(Path.Combine(homeA, "backups", "origin.key"), Path.Combine(homeC, "backups", "origin.key"));
var cSource = Path.Combine(homeC, "backups", "restore-me.orderly-backup");
File.Copy(manual, cSource);
var none = Workspace.RestoreBackup(homeC, cSource);
Check(none == "", "fresh home returns empty pre-restore path");
using (var store = new Store(homeC))
    Check(store.Get<Doc>("schedule", "k1")?.Data?.Title == "backup-title", "restored into fresh home with copied origin key");
var homeD = Path.Combine(root, "profile-d");
Directory.CreateDirectory(homeD);
Reject(() => Workspace.RestoreBackup(homeD, manual), "fresh home without origin key rejects externally supplied backup");
Check(!File.Exists(Db(homeD)), "rejected restore created no database");

// --- damaged current database: raw pre-restore copy is kept and restore still succeeds -------
File.WriteAllText(Db(homeC), "corrupted-current-database-before-restore");
var rawPreserved = Workspace.RestoreBackup(homeC, manual);
Check(rawPreserved.Length > 0 && Directory.Exists(rawPreserved) && File.ReadAllText(Path.Combine(rawPreserved, "workspace.db")) == "corrupted-current-database-before-restore", "damaged current database is preserved byte-for-byte");
using (var store = new Store(homeC))
    Check(store.Get<Doc>("schedule", "k1")?.Data?.Title == "backup-title", "restore succeeds even when the previous database was damaged");

// --- argument / path validation ---------------------------------------------------------------
Reject(() => Workspace.RestoreBackup(Path.Combine(root, "does-not-exist"), manual), "reject missing profile directory");
Reject(() => Workspace.RestoreBackup(homeA, ""), "reject empty backup path");
Reject(() => Workspace.RestoreBackup(homeA, Path.Combine(exported, "missing.orderly-backup")), "reject missing backup file");

Console.WriteLine("ALL BACKUP TESTS PASSED");
