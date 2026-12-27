using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

// Builds synthetic packages and exercises Installation against isolated copies only.
static class DeliveryFixture
{
    static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
    static void Check(bool ok, string text) { if (!ok) throw new Exception("FAIL " + text); Console.WriteLine("PASS " + text); }
    static void Reject(Action action, string text)
    {
        try { action(); } catch (InvalidDataException) { Console.WriteLine("PASS " + text); return; }
        throw new Exception("FAIL " + text);
    }
    static void Fails(Action action, string text)
    {
        try { action(); } catch (IOException) { Console.WriteLine("PASS " + text); return; }
        throw new Exception("FAIL " + text);
    }
    static string Hex(byte[] bytes) { return BitConverter.ToString(bytes).Replace("-", ""); }
    static string Sha(Stream s) { using (var h = SHA256.Create()) return Hex(h.ComputeHash(s)); }
    static string Sha(string path) { using (var s = File.OpenRead(path)) return Sha(s); }
    static string BuildName(string build) { return build.Substring(0, 8) + "-" + build.Substring(8); }

    static void ExtractLegacyP4(string zipPath, string program)
    {
        using (var archive = File.OpenRead(zipPath))
        using (var zip = new ZipArchive(archive, ZipArchiveMode.Read))
        {
            Directory.CreateDirectory(program);
            string id;
            using (var reader = new StreamReader(zip.Entries.First(x => x.FullName.EndsWith("/build.txt")).Open())) id = reader.ReadToEnd().Trim();
            foreach (var e in zip.Entries)
            {
                if (e.FullName.EndsWith("/")) continue;
                string rel = e.FullName.Substring(e.FullName.IndexOf('/') + 1);
                string path = Path.Combine(program, "v" + id, rel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (var source = e.Open()) using (var target = File.Create(path)) source.CopyTo(target);
            }
            File.WriteAllText(Path.Combine(program, "active"), id);
            File.Copy(Path.Combine(program, "v" + id, "Orderly.Manager.exe"), Path.Combine(program, "Orderly.Launcher.exe"));
        }
    }

    // Copy a new-format package, changing its build stamp, version and/or file name.
    // variant: good | escape | case | broken | downgrade | p4plain | legacyname
    static string Rewrite(string input, string dir, string id, string variant)
    {
        string semver = variant == "downgrade" ? "2.0.0-alpha.4" : "2.0.0-alpha.5";
        string prefix = variant == "p4plain" ? "Orderly-2.0-P4-win-x64-" + BuildName(id)
                      : "Orderly-" + semver + "-win-x64-" + BuildName(id);
        string output = Path.Combine(dir, prefix + ".zip");
        using (var stream = File.OpenRead(input))
        using (var file = File.Create(output))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
        using (var dest = new ZipArchive(file, ZipArchiveMode.Create))
        {
            if (variant == "escape") { dest.CreateEntry(prefix + "/../outside"); return output; }
            if (variant == "case") { dest.CreateEntry(prefix + "/a"); dest.CreateEntry(prefix + "/A"); return output; }
            foreach (var entry in zip.Entries)
            {
                string rel = entry.FullName.Substring(entry.FullName.IndexOf('/') + 1);
                if (variant=="p4plain" && (rel=="version.txt" || rel.StartsWith("workers/"))) continue;
                using (var target = dest.CreateEntry(prefix + "/" + rel, CompressionLevel.NoCompression).Open())
                {
                    if (rel == "build.txt") { var bytes = Encoding.ASCII.GetBytes(id); target.Write(bytes, 0, bytes.Length); }
                    else if (rel == "version.txt") { if (variant == "p4plain") continue; var bytes = Encoding.ASCII.GetBytes(semver); target.Write(bytes, 0, bytes.Length); }
                    else if (variant == "broken" && rel == "builtin.json") target.WriteByte(32);
                    else using (var source = entry.Open()) source.CopyTo(target);
                }
            }
        }
        return output;
    }

    static void Apply(Installation app, string zip)
    {
        using (var s = File.OpenRead(zip)) app.Apply(s, Sha(s));
    }
    static void CrashApply(string root, string zip, string point, int expectedCode)
    {
        var psi = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,
            "--child-apply \"" + zip + "\" \"" + root + "\"");
        psi.UseShellExecute = false;
        psi.EnvironmentVariables["ORDERLY_FIXTURE_CRASH"] = point;
        using (var child = Process.Start(psi))
        {
            if (!child.WaitForExit(60000)) { child.Kill(); throw new Exception("child timeout"); }
            Check(child.ExitCode == expectedCode, "child exits " + expectedCode + " at " + point);
        }
    }
    static string[] Files(string dir) { return Directory.GetFileSystemEntries(dir, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal).ToArray(); }
    static bool Has(string dir, string rel) { return Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir, "*", SearchOption.AllDirectories).Any(x => x.Substring(dir.Length).TrimStart('\\').Replace('\\', '/') == rel); }

    static string ContentSignature(ZipArchive zip, string rootStripped)
    {
        using (var h = SHA256.Create())
        {
            foreach (var e in zip.Entries.OrderBy(x => x.FullName, StringComparer.Ordinal))
            {
                byte[] bytes = Encoding.UTF8.GetBytes(e.FullName.Substring(rootStripped.Length) + ":" + e.Length + "\n");
                h.TransformBlock(bytes, 0, bytes.Length, bytes, 0);
                if (e.Name.Length == 0) continue;
                using (var s = e.Open()) { var buf = new byte[65536]; int n; while ((n = s.Read(buf, 0, buf.Length)) > 0) h.TransformBlock(buf, 0, n, buf, 0); }
            }
            h.TransformFinalBlock(new byte[0], 0, 0);
            return Hex(h.Hash);
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            if (args.Length > 0 && args[0] == "--child-apply")
            {
                var app = new Installation(args[2]);
                Apply(app, args[1]);
                return 0;
            }
            Run(args);
            Console.WriteLine("DELIVERY ALL PASSED");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e.GetType().Name + " " + e.Message); Console.Error.WriteLine(e.StackTrace); return 1; }
    }

    static void Run(string[] args)
    {
        string package = Path.GetFullPath(args[0]), setup = Path.GetFullPath(args[1]);
        string transition = args.Length > 2 && args[2] != "-" ? Path.GetFullPath(args[2]) : null;
        string p4zip = args.Length > 3 && args[3] != "-" ? Path.GetFullPath(args[3]) : null;
        string work = Path.GetFullPath(args[4]);
        Directory.CreateDirectory(work);
        string id;
        using (var archive = File.OpenRead(package))
        using (var zip = new ZipArchive(archive, ZipArchiveMode.Read))
        {
            foreach (var dep in new[]{"Orderly.Worker.dll","Orderly.Worker.exe","Orderly.Worker.runtimeconfig.json","Orderly.Resources.dll","ModelContextProtocol.Core.dll"})
                Check(zip.Entries.Any(e => e.FullName.EndsWith("/workers/"+dep)), "package includes " + dep);
            Check(zip.Entries.Any(e => e.FullName.EndsWith("/features/schedule.dll")) && zip.Entries.Any(e => e.FullName.EndsWith("/features/files.dll")), "package includes both policies");
            Check(zip.Entries.Any(e => e.FullName.EndsWith("/ui/index.html")) && zip.Entries.Any(e => e.FullName.EndsWith("/Orderly.Manager.exe")), "package keeps ui and manager");
            using (var s = zip.GetEntry(zip.Entries[0].FullName.Split('/')[0] + "/build.txt").Open())
            using (var r = new StreamReader(s)) id = r.ReadToEnd().Trim();
            Check(id.Length == 14 && id.All(char.IsDigit), "root build.txt is 14 UTC digits");
            string root = "Orderly-2.0.0-alpha.5-win-x64-" + BuildName(id) + "/";
            Check(zip.Entries.All(e => e.FullName.StartsWith(root)), "new package uses semver name and root: " + root);
            using (var s = zip.GetEntry(root + "version.txt").Open()) using (var r = new StreamReader(s)) Check(r.ReadToEnd().Trim() == "2.0.0-alpha.5", "package version.txt is semantic 2.0.0-alpha.5");
            if (transition != null)
            {
                string oldRoot = "Orderly-2.0-P4-win-x64-" + BuildName(id) + "/";
                using (var tarch = File.OpenRead(transition))
                using (var tz = new ZipArchive(tarch, ZipArchiveMode.Read))
                {
                    Check(Path.GetFileName(transition) == "Orderly-2.0-P4-win-x64-" + BuildName(id) + ".zip", "transition ZIP name obeys P4 rule");
                    Check(tz.Entries.All(e => e.FullName.StartsWith(oldRoot)), "transition ZIP root obeys P4 rule");
                    Check(ContentSignature(zip, root) == ContentSignature(tz, oldRoot) && zip.Entries.Count == tz.Entries.Count, "transition ZIP carries identical content to new package");
                }
            }
        }
        using (var payload = Assembly.LoadFile(setup).GetManifestResourceStream("payload"))
        {
            using (var zip = File.OpenRead(package)) Check(Installation.Digest(payload) == Installation.Digest(zip), "embedded setup payload equals new-format ZIP");
            Check(Installation.Inspect(payload) == id && Installation.InspectVersion(payload) == "2.0.0-alpha.5", "new installer recognizes new-format package");
        }
        string longId = (long.Parse(id) + 1).ToString();
        string newerId = (long.Parse(id) + 2).ToString();

        // ---- P4 published instance -> P5 through the P4-recognisable transition ZIP ----
        if (p4zip == null) p4zip = Rewrite(package, work, "20250101000000", "p4plain");
        if (transition != null && p4zip != null)
        {
            var p4 = new Installation(Path.Combine(work, "p4-program"));
            ExtractLegacyP4(p4zip, p4.Root);
            File.WriteAllText(Path.Combine(work, "p4-data.txt"), "synthetic");
            Check(File.Exists(p4.ProgramPath) && p4.Active.Length == 14, "simulated P4 instance from real P4 ZIP has old pointer and layout");
            string oldVersionDir = Path.Combine(p4.Root, "v" + p4.Active);
            Apply(p4, transition);
            Check(p4.Active == id && File.Exists(p4.ProgramPath) && Directory.Exists(Path.Combine(p4.Root, "v" + id, "workers")), "P4 instance updated by P4-named transition ZIP and now runs new format");
            Check(File.ReadAllText(Path.Combine(p4.Root, "v" + id, "version.txt")).Trim() == "2.0.0-alpha.5", "transitioned instance records semantic version");
            Check(Directory.Exists(oldVersionDir) && File.Exists(Path.Combine(oldVersionDir, "build.txt")), "unmarked P4 version directory preserved for safety (only explicitly managed versions are cleaned)");
            Check(Sha(Path.Combine(p4.Root, "Orderly.Launcher.exe")) == Sha(Path.Combine(p4.Root, "v" + id, "Orderly.Manager.exe")), "launcher replaced with new manager for maintenance");
            string newer2 = Rewrite(package, work, newerId, "good");
            Apply(p4, newer2);
            Check(p4.Active == newerId && Directory.Exists(Path.Combine(p4.Root, "v" + newerId, "workers")), "transitioned P4 installation accepts next new-format update");
            Check(!Directory.Exists(Path.Combine(p4.Root, "v" + id)), "previous managed version removed after successful new-format update");
            // Feed naming agreement is checked by the workspace ReleaseCases and Test.ps1 Package checks.
        }

        // ---- fresh install, first failure cleanup, retry ----
        var app = new Installation(Path.Combine(work, "program"));
        string candidate = Path.Combine(work, "candidate.zip");
        string current = "";
        string first = Path.Combine(work, "first.zip");
        File.Copy(package, first);
        using (var s = File.OpenRead(first))
        {
            string sha = Sha(s);
            bool threw = false;
            try { app.Apply(s, new string('0', 64)); } catch (InvalidDataException) { threw = true; }
            Check(threw && app.Active == null && !Directory.Exists(app.Root), "first install wrong digest leaves nothing behind");
            using (var s2 = File.OpenRead(first))
            {
                Environment.SetEnvironmentVariable("ORDERLY_FIXTURE_FAIL", "after-register");
                Fails(() => app.Apply(s2, sha), "injected disk failure after registration during first install");
                Environment.SetEnvironmentVariable("ORDERLY_FIXTURE_FAIL", null);
            }
            Check(app.Active == null && !File.Exists(Path.Combine(app.Root, "test.lnk")) && !Directory.Exists(Path.Combine(app.Root, "v" + id)), "failed first install rolls back directory and shortcut");
            Apply(app, first);
            current = id;
            Check(app.Active == current && File.Exists(app.ProgramPath) && File.Exists(Path.Combine(app.Root, "test.lnk")), "first-install retry succeeds and registers shortcut");
            // occupied/foreign shortcut protection
            app.Remove();
            Check(!File.Exists(Path.Combine(app.Root, "Orderly.Launcher.exe")), "uninstall removes launcher");
            Apply(app, package);
            Check(app.Active == id && File.Exists(app.ProgramPath), "fresh install after clean uninstall succeeds");
        }
        // Simulate foreign shortcut occupying target before first install.
        {
            var occupied = new Installation(Path.Combine(work, "occupied-program"));
            Directory.CreateDirectory(occupied.Root);
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic foreign = shell.CreateShortcut(Path.Combine(occupied.Root, "test.lnk"));
            foreign.TargetPath = @"C:\Windows\System32\notepad.exe"; foreign.Save();
            using (var s = File.OpenRead(package))
            {
                bool threw = false;
                try { occupied.Apply(s, Sha(s)); } catch (InvalidDataException) { threw = true; }
                Check(threw && occupied.Active == null && File.Exists(Path.Combine(occupied.Root, "test.lnk")), "occupied foreign shortcut is preserved and install rejected");
                Check(!Directory.EnumerateDirectories(occupied.Root, "v*").Any(), "occupied first install cleaned its own files");
            }
        }

        // ---- upgrades: candidate matrix against committed new-format install ----
        using (var s = File.OpenRead(package))
        {
            string sha = Sha(s);
            Reject(() => app.Apply(s, new string('0', 64)), "reject wrong digest");
            Reject(() => app.Apply(s, sha), "reject same build as non-increasing");
            Check(app.Active == current && File.Exists(app.ProgramPath), "old pointer stays after rejected content");
        }
        string firstLauncherHash = Sha(Path.Combine(app.Root, "Orderly.Launcher.exe"));
        foreach (string mode in new[] { "escape", "case", "broken", "downgrade", "p4plain" })
        {
            string bad = Rewrite(package, work, longId, mode);
            using (var pkg = File.OpenRead(bad))
            {
                string sha = Sha(pkg);
                Reject(() => app.Apply(pkg, sha), "reject candidate " + mode);
                Check(app.Active == current && File.Exists(app.ProgramPath) && !File.Exists(Path.Combine(app.Root, "outside")) && !File.Exists(Path.Combine(app.Root, "v" + longId)), "old pointer and program intact after " + mode);
            }
        }
        // Injected first upgrade failure before commit: launcher restore/old pointer.
        string good = Rewrite(package, work, longId, "good");
        using (var pkg = File.OpenRead(good))
        {
            string sha = Sha(pkg);
            Environment.SetEnvironmentVariable("ORDERLY_FIXTURE_FAIL", "before-commit");
            Fails(() => app.Apply(pkg, sha), "injected failure before commit on update");
            Environment.SetEnvironmentVariable("ORDERLY_FIXTURE_FAIL", null);
            Check(app.Active == current && File.Exists(app.ProgramPath) && Sha(Path.Combine(app.Root, "Orderly.Launcher.exe")) == firstLauncherHash && !Directory.Exists(Path.Combine(app.Root, "v" + longId)), "failed update rolls back stage and keeps old pointer/launcher");
            app.Apply(pkg, sha);
            Check(app.Active == longId && File.Exists(app.ProgramPath) && Sha(Path.Combine(app.Root, "Orderly.Launcher.exe")) == Sha(Path.Combine(app.Root, "v" + longId, "Orderly.Manager.exe")) && !Directory.Exists(Path.Combine(app.Root, "v" + current)), "retry after fault commits, refreshes launcher and removes old version");
            current = longId;
        }

        // ---- hard interruption (no finally): pre-commit crash recovers on retry ----
        string crashCandidate = Rewrite(package, work, newerId, "good");
        Check((long.Parse(id) + 99).ToString().Length == 14, "synthetic ids stay 14 digits");
        string crashId = (long.Parse(id) + 3).ToString();
        string crashZip = Rewrite(package, work, crashId, "good");
        CrashApply(app.Root, crashZip, "after-move", 70);
        Check(app.Active == current && File.Exists(app.ProgramPath), "crash after move leaves old pointer usable");
        Check(Directory.Exists(Path.Combine(app.Root, "v" + crashId)), "crashed staged version remains for recovery");
        Apply(app, crashZip);
        Check(app.Active == crashId && !Directory.Exists(Path.Combine(app.Root, "v" + current)), "retry adopts/cleans interrupted stage and commits");
        current = crashId;
        // crash after commit: pointer already new, old version lingers; next update cleans it.
        string afterId = (long.Parse(id) + 4).ToString();
        string afterZip = Rewrite(package, work, afterId, "good");
        string beforeCrash = current;
        CrashApply(app.Root, afterZip, "after-commit", 70);
        Check(app.Active == afterId && File.Exists(app.ProgramPath) && Directory.Exists(Path.Combine(app.Root, "v" + beforeCrash)), "crash after commit keeps new pointer and leaves old version for next cleanup");
        current = afterId;

        // ---- first install hard crash after registration: retry cleans own shortcut ----
        {
            var fresh = new Installation(Path.Combine(work, "fresh-crash-program"));
            CrashApply(fresh.Root, package, "after-register", 70);
            Check(fresh.Active == null && File.Exists(Path.Combine(fresh.Root, "test.lnk")), "crashed first install leaves only own shortcut before commit");
            Apply(fresh, package);
            Check(fresh.Active == id && File.Exists(fresh.ProgramPath), "first install after hard crash recovers own stale shortcut");
        }

        // ---- temp cleanup: only Orderly-owned marked files, protect user files ----
        app.CleanupOrphans();
        string stageOld = Path.Combine(app.Root, ".orderly-tmp-stage-" + new string('a', 32));
        string lookalike = Path.Combine(app.Root, ".orderly-tmp-stage-user-notes");
        string userTmp = Path.Combine(app.Root, "notes.tmp");
        File.WriteAllText(stageOld, "stale"); File.WriteAllText(lookalike, "user"); File.WriteAllText(userTmp, "user");
        File.SetLastWriteTimeUtc(stageOld, DateTime.UtcNow.AddDays(-3));
        app.CleanupExpired();
        Check(!File.Exists(stageOld) && File.Exists(lookalike) && File.Exists(userTmp), "expired marked root temp removed; lookalike and user files protected");
        string freshTemp = Path.Combine(app.Root, ".orderly-tmp-probe-" + new string('b', 32));
        File.WriteAllText(freshTemp, "active"); app.CleanupExpired();
        Check(File.Exists(freshTemp), "fresh marked temp not expired");
        app.CleanupOrphans();
        Check(!File.Exists(freshTemp) && File.Exists(lookalike), "orphan cleanup removes strictly marked temp only");
        string temp = Path.GetTempPath();
        string ownTemp = Path.Combine(temp, "Orderly-tmp-package-" + new string('c', 32) + ".zip");
        string ownLegacyTemp = Path.Combine(temp, "Orderly-" + new string('d', 32) + ".zip");
        string userTemp = Path.Combine(temp, "Orderly-user-notes.zip");
        File.WriteAllText(ownTemp, "x"); File.WriteAllText(ownLegacyTemp, "x"); File.WriteAllText(userTemp, "keep");
        File.SetLastWriteTimeUtc(ownTemp, DateTime.UtcNow.AddDays(-3)); File.SetLastWriteTimeUtc(ownLegacyTemp, DateTime.UtcNow.AddDays(-3));
        app.CleanupExpired();
        Check(!File.Exists(ownTemp) && !File.Exists(ownLegacyTemp) && File.Exists(userTemp), "only old Orderly-owned temp packages removed; user temp protected");
        Check(Installation.IsOwnTempPackage(ownTemp) && !Installation.IsOwnTempPackage(userTemp) && !Installation.IsOwnTempPackage(Path.Combine(temp, "Orderly-tmp-package-short.zip")), "temp ownership check is strict");
        File.Delete(userTemp); File.Delete(userTmp); File.Delete(lookalike);

        // ---- uninstall: versions and pointers go, profile data and foreign files stay ----
        string data = Path.Combine(work, "user-data.txt"); File.WriteAllText(data, "synthetic");
        string keep = Path.Combine(app.Root, "user.txt"); File.WriteAllText(keep, "own file");
        string target = app.ProgramPath;
        app.Remove();
        Check(!File.Exists(target) && app.Active == null && File.ReadAllText(data) == "synthetic" && File.Exists(keep), "uninstall preserves profile and unrelated files");
        Check(!File.Exists(Path.Combine(app.Root, "Orderly.Launcher.exe")) && !File.Exists(Path.Combine(app.Root, "test.lnk")), "uninstall removes launcher, shortcut and versions");
        Console.WriteLine("Legacy new-format sanity candidate: " + Path.GetFileName(crashCandidate));
    }
}
