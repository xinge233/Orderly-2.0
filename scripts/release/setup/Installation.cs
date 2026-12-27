// Built with the Windows .NET Framework compiler so installation has no SDK prerequisite.
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

// Semantic version 2.0 precedence. Build metadata is ignored for precedence; the
// independent UTC build number (build.txt) is compared separately.
internal sealed class SemanticVersion : IComparable<SemanticVersion>
{
    static readonly Regex Pattern = new Regex(
        @"\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:-((?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*)(?:\.(?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*))*))?(?:\+([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?\z",
        RegexOptions.CultureInvariant);
    readonly string text;
    readonly string major, minor, patch;
    readonly string[] prerelease;

    SemanticVersion(string text, string major, string minor, string patch, string pre)
    {
        this.text = text;
        this.major = major;
        this.minor = minor;
        this.patch = patch;
        prerelease = string.IsNullOrEmpty(pre) ? new string[0] : pre.Split('.');
    }
    public static bool TryParse(string value, out SemanticVersion result)
    {
        result = null;
        if (string.IsNullOrEmpty(value) || value.Length > 64) return false;
        Match match = Pattern.Match(value);
        if (!match.Success) return false;
        result = new SemanticVersion(value, match.Groups[1].Value, match.Groups[2].Value, match.Groups[3].Value, match.Groups[4].Value);
        return true;
    }
    public static SemanticVersion Parse(string value)
    {
        SemanticVersion parsed;
        if (!TryParse(value, out parsed)) throw new InvalidDataException("版本号不是有效的语义版本。");
        return parsed;
    }
    static bool Digits(string value)
    {
        for (int i = 0; i < value.Length; i++) if (value[i] < '0' || value[i] > '9') return false;
        return true;
    }
    static int Numeric(string left, string right)
    {
        if (left.Length != right.Length) return left.Length < right.Length ? -1 : 1;
        return string.CompareOrdinal(left, right);
    }
    static int Identifier(string left, string right)
    {
        bool ln = Digits(left), rn = Digits(right);
        if (ln && rn) return Numeric(left, right);
        if (ln != rn) return ln ? -1 : 1;
        return string.CompareOrdinal(left, right);
    }
    public int CompareTo(SemanticVersion other)
    {
        int result = Numeric(major, other.major);
        if (result != 0) return result;
        result = Numeric(minor, other.minor);
        if (result != 0) return result;
        result = Numeric(patch, other.patch);
        if (result != 0) return result;
        if (prerelease.Length == 0 || other.prerelease.Length == 0)
            return prerelease.Length == other.prerelease.Length ? 0 : (prerelease.Length == 0 ? 1 : -1);
        for (int i = 0; i < prerelease.Length && i < other.prerelease.Length; i++)
        {
            result = Identifier(prerelease[i], other.prerelease[i]);
            if (result != 0) return result;
        }
        return prerelease.Length == other.prerelease.Length ? 0 : (prerelease.Length < other.prerelease.Length ? -1 : 1);
    }
    public override string ToString() { return text; }
}

internal sealed class PackageInfo
{
    internal readonly string Build;
    internal readonly SemanticVersion Version;
    internal readonly bool LegacyName;
    internal PackageInfo(string build, SemanticVersion version, bool legacyName)
    {
        Build = build; Version = version; LegacyName = legacyName;
    }
}

internal sealed class Installation
{
    const string Uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Orderly2";
    internal const string MinimumVersion = "2.0.0-alpha.5";
    internal const string TempPrefix = ".orderly-tmp-";
    internal static readonly TimeSpan TempLifetime = TimeSpan.FromHours(24);
    const long InstallBudget = 1L << 30;
    const int MaxEntries = 16384;
    internal readonly string Root;
    readonly string pointer, launcher;
    static readonly Regex NewPrefix = new Regex(@"\AOrderly-(?<v>[0-9A-Za-z.+-]{1,64})-win-x64-(?<d>[0-9]{8})-(?<t>[0-9]{6})\z", RegexOptions.CultureInvariant);
    static readonly Regex LegacyPrefix = new Regex(@"\AOrderly-2\.0-P4-win-x64-(?<d>[0-9]{8})-(?<t>[0-9]{6})\z", RegexOptions.CultureInvariant);
    static readonly Regex TempEntry = new Regex(@"\A\.orderly-tmp-(stage|probe|pointer|launcher|backup)-[0-9a-f]{32}\z", RegexOptions.CultureInvariant);
    static readonly Regex OwnSystemTemp = new Regex(@"\A(?:Orderly-tmp-(?:launcher|package)-[0-9a-f]{32}\.(?:exe|zip)|Orderly-[0-9a-f]{32}\.zip)\z", RegexOptions.CultureInvariant);

    internal Installation(string root)
    {
        Root = Path.GetFullPath(root);
        pointer = Path.Combine(Root, "active");
        launcher = Path.Combine(Root, "Orderly.Launcher.exe");
    }
    static void Verify(bool valid, string message)
    {
        if (!valid) throw new InvalidDataException(message);
    }
    static void Local(string path)
    {
        if (File.Exists(path) || Directory.Exists(path))
            Verify((File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0, "路径包含重定向。");
    }
    internal string Active
    {
        get {
            Local(Root);
            Local(pointer);
            if (!File.Exists(pointer)) return null;
            string version = File.ReadAllText(pointer).Trim();
            Verify(Regex.IsMatch(version, @"\A[0-9]{14}\z"), "版本指针无效。");
            Local(VersionPath(version));
            return version;
        }
    }
    string VersionPath(string id) { return Path.Combine(Root, "v" + id); }
    internal string ProgramPath { get { return Path.Combine(VersionPath(Active), "Orderly.exe"); } }

    internal static string Digest(Stream source)
    {
        source.Position = 0;
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(source)).Replace("-", "");
    }
    static string NewToken() { return Guid.NewGuid().ToString("N"); }
    static string Inside(string dir, string relative)
    {
        string path = dir;
        foreach (string segment in relative.Split('/'))
        {
            Verify(Regex.IsMatch(segment, @"\A[A-Za-z0-9_@.-]{1,128}\z") &&
                   !segment.EndsWith(".") && !Regex.IsMatch(segment, @"^(CON|AUX|PRN|NUL|COM[0-9]|LPT[0-9])(\.|$)", RegexOptions.IgnoreCase),
                   "压缩包包含无效路径。");
            path = Path.Combine(path, segment);
            Local(path);
        }
        return path;
    }
    // New release names carry the semantic version and an independent UTC build stamp.
    // The P4-compatible transition archive keeps the P4 name/root but is recognised only
    // because it contains version.txt with a supported semantic version.
    static string Prefix(ZipArchive archive)
    {
        Verify(archive.Entries.Count > 0 && archive.Entries.Count <= MaxEntries, "文件数量不正确。");
        string name = archive.Entries[0].FullName.Split('/')[0];
        Verify(NewPrefix.IsMatch(name) || LegacyPrefix.IsMatch(name), "请选择归序 2.0 的 Windows x64 发行包（新版格式或 P4 过渡包）。");
        return name;
    }
    static string Id(string prefix) { return prefix.Substring(prefix.Length - 15).Replace("-", ""); }
    static string ReadSmall(ZipArchive zip, string prefix, string relative)
    {
        string target = prefix + "/" + relative;
        ZipArchiveEntry found = null;
        foreach (var entry in zip.Entries)
            if (string.Equals(entry.FullName, target, StringComparison.Ordinal))
            {
                Verify(found == null, "压缩包包含重复条目。");
                found = entry;
            }
        Verify(found != null, "安装包缺少 " + relative + "。");
        Verify(found.Length >= 0 && found.Length <= 1024, "版本信息无效。");
        using (var reader = new StreamReader(found.Open(), Encoding.UTF8, true)) return reader.ReadToEnd();
    }
    static PackageInfo ReadPackage(Stream stream)
    {
        stream.Position = 0;
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, true))
        {
            Verify(zip.Entries.Count > 0 && zip.Entries.Count <= MaxEntries, "文件数量不正确。");
            string prefix = Prefix(zip);
            foreach (var item in zip.Entries)
                Verify(item.FullName.StartsWith(prefix + "/", StringComparison.Ordinal), "发行目录不一致。");
            Match legacy = LegacyPrefix.Match(prefix);
            string id = Id(prefix);
            SemanticVersion named = null;
            if (!legacy.Success)
            {
                Match match = NewPrefix.Match(prefix);
                Verify(match.Success, "发行包名称不符合归序 2.0 的格式。");
                named = SemanticVersion.Parse(match.Groups["v"].Value);
                Verify(match.Groups["d"].Value + match.Groups["t"].Value == id, "发行包名称无效。");
            }
            Verify(ReadSmall(zip, prefix, "build.txt").Trim() == id, "版本号不一致。");
            SemanticVersion version = SemanticVersion.Parse(ReadSmall(zip, prefix, "version.txt").Trim());
            Verify(version.CompareTo(SemanticVersion.Parse(MinimumVersion)) >= 0, "发行包版本低于支持的最低版本。");
            if (named != null) Verify(version.CompareTo(named) == 0, "版本号与发行包名称不一致。");
            return new PackageInfo(id, version, legacy.Success);
        }
    }
    internal static string Inspect(Stream stream) { return ReadPackage(stream).Build; }
    internal static string InspectVersion(Stream stream) { return ReadPackage(stream).Version.ToString(); }
    static void Extract(ZipArchive zip, string prefix, string dir)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long budget = InstallBudget;
        byte[] buffer = new byte[65536];
        foreach (var item in zip.Entries)
        {
            Verify(item.FullName.StartsWith(prefix + "/", StringComparison.Ordinal), "发行目录不一致。");
            string relative = item.FullName.Substring(prefix.Length + 1);
            string dest = Inside(dir, relative);
            Verify(paths.Add(relative) && item.Length >= 0 && item.Length <= budget, "重复文件或超出体积限制。");
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            using (Stream input = item.Open())
            using (Stream output = File.Open(dest, FileMode.CreateNew, FileAccess.Write))
            {
                long remaining = item.Length;
                int n;
                while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    Verify((remaining -= n) >= 0, "解压长度错误。");
                    output.Write(buffer, 0, n);
                }
                Verify(remaining == 0, "文件不完整。");
                budget -= item.Length;
            }
        }
        foreach (var required in new[] {"Orderly.exe","Orderly.dll","Orderly.McpBridge.exe","Orderly.Manager.exe",
            "runtime/dotnet.exe","ui/index.html","ui/runtime.js","build.txt","version.txt","builtin.json","features/schedule.dll","features/files.dll"})
            Verify(paths.Contains(required), "缺少必要文件 " + required);
        try
        {
            var manifest = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Path.Combine(dir, "builtin.json"))) as Dictionary<string, object>;
            Verify(manifest != null && manifest.ContainsKey("apiVersion") && manifest.ContainsKey("id"), "内置清单不是有效的归序清单。");
        }
        catch (Exception)
        {
            throw new InvalidDataException("内置清单格式无效，已停止更新。");
        }
        Verify(File.ReadAllText(Path.Combine(dir,"build.txt")).Trim() == Id(prefix), "版本号不一致。");
        using (var list = new StreamWriter(File.Open(Path.Combine(dir, "inventory"), FileMode.CreateNew)))
        {
            list.WriteLine("# orderly-managed " + Id(prefix));
            foreach (string path in paths.OrderBy(p => p, StringComparer.Ordinal)) list.WriteLine(path);
        }
    }
    // The old P4 installer checked this 45 second smoke run before committing.
    void Probe(string dir)
    {
        string probe = Path.Combine(Root, TempPrefix + "probe-" + NewToken());
        Directory.CreateDirectory(probe);
        Mark(probe, "probe");
        try
        {
            string test = Path.Combine(probe, "health.json");
            File.WriteAllText(test, "[{\"expect\":{\"#review\":1,\"#schedule\":1,\"#files\":1,\"[role=alert]\":0}}]");
            var start = new ProcessStartInfo(Path.Combine(dir,"Orderly.exe"), "--smoke") {
                UseShellExecute=false, WorkingDirectory=dir, WindowStyle=ProcessWindowStyle.Hidden };
            start.EnvironmentVariables["ORDERLY_DIAGNOSTICS"] = probe;
            start.EnvironmentVariables["ORDERLY_SCENARIO"] = test;
            start.EnvironmentVariables.Remove("DEEPSEEK_API_KEY");
            using (var child = Process.Start(start))
            {
                if (!child.WaitForExit(45000)) { child.Kill(); child.WaitForExit(); throw new TimeoutException("新版本启动检查超时。"); }
                Verify(child.ExitCode == 0 && File.Exists(Path.Combine(probe,"smoke.txt")), "新版本未通过启动检查。请检查 WebView2 运行环境。");
            }
        }
        finally { TryClean(probe); }
    }
    static void Mark(string directory, string purpose)
    {
        // The reserved ".orderly-tmp-<kind>-<guid>" name is the ownership marker.
        // The inner sentinel is written as soon as the directory exists.
        try { File.WriteAllText(Path.Combine(directory, ".orderly-temp"), "Orderly temporary " + purpose + " " + DateTime.UtcNow.ToString("o")); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
    static void TryClean(string temporary)
    {
        try { Local(temporary); if (Directory.Exists(temporary)) Directory.Delete(temporary, true); else if (File.Exists(temporary)) File.Delete(temporary); }
        catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
    static void Try(Action action)
    {
        try { action(); } catch (IOException) { } catch (UnauthorizedAccessException) { } catch (InvalidDataException) { }
    }
    #if FIXTURE
    // Test-only fault injection. CRASH exits without running finally blocks to model a
    // hard interruption; FAIL throws an I/O error to model disk or occupancy failures.
    static void Fault(string point)
    {
        if (Environment.GetEnvironmentVariable("ORDERLY_FIXTURE_CRASH") == point) Environment.Exit(70);
        if (Environment.GetEnvironmentVariable("ORDERLY_FIXTURE_FAIL") == point) throw new IOException("synthetic fault at " + point);
    }
    #else
    static void Fault(string point) { }
    #endif
    static string[] ReadInventory(string dir)
    {
        string inventory = Path.Combine(dir, "inventory");
        Local(inventory);
        Verify(File.Exists(inventory), "版本目录缺少清单。");
        var entries = new List<string>();
        foreach (string raw in File.ReadAllLines(inventory))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
            Inside(dir, line);
            entries.Add(line);
        }
        return entries.ToArray();
    }
    static bool IsManagedVersion(string dir, string id)
    {
        try
        {
            if (!Regex.IsMatch(Path.GetFileName(dir), @"\Av[0-9]{14}\z")) return false;
            if (Path.GetFileName(dir) != "v" + id) return false;
            Local(dir);
            if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) return false;
            string build = Path.Combine(dir, "build.txt");
            Local(build);
            if (!File.Exists(build) || File.ReadAllText(build).Trim() != id) return false;
            return ReadInventory(dir).Length > 0;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        catch (InvalidDataException) { return false; }
    }
    // Deletes only files listed in Orderly's own inventory. Foreign files (and their
    // folders) are preserved even inside an old version directory.
    static void RemoveManagedVersion(string dir)
    {
        string id = Path.GetFileName(dir).Substring(1);
        Verify(IsManagedVersion(dir, id), "版本目录不是由归序创建的受管版本。");
        string[] entries = ReadInventory(dir);
        foreach (string relative in entries)
        {
            string path = Inside(dir, relative);
            if (Directory.Exists(path)) continue;
            File.Delete(path);
            for (string parent = Path.GetDirectoryName(path); parent != null && parent.Length > dir.Length; parent = Path.GetDirectoryName(parent)) Empty(parent);
        }
        string inventory = Path.Combine(dir, "inventory");
        Local(inventory);
        File.Delete(inventory);
        // The reserved ".orderly-temp" sentinel at the version root is written only
        // by Orderly when it stages the directory, so it is safe to remove here.
        string markerFile = Path.Combine(dir, ".orderly-temp");
        Local(markerFile);
        if (File.Exists(markerFile)) File.Delete(markerFile);
        Empty(dir);
    }
    static void Empty(string path)
    {
        if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path);
    }
    // Removes every reserved temporary artifact left in Root by an interrupted Orderly
    // operation. Called only while this installation operation owns the installer mutex.
    internal void CleanupOrphans()
    {
        if (!Directory.Exists(Root)) return;
        Local(Root);
        foreach (string entry in Directory.GetFileSystemEntries(Root))
        {
            string name = Path.GetFileName(entry);
            if (!TempEntry.IsMatch(name)) continue;
            try
            {
                Local(entry);
                if (Directory.Exists(entry)) Directory.Delete(entry, true); else File.Delete(entry);
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { } catch (InvalidDataException) { }
        }
    }
    // Age-limited cleanup of marked temp artifacts: reserved names under Root and
    // Orderly's own temp packages/launcher copies in the user temp directory.
    internal void CleanupExpired()
    {
        try
        {
            DateTime cutoff = DateTime.UtcNow - TempLifetime;
            if (Directory.Exists(Root))
            {
                Local(Root);
                foreach (string entry in Directory.GetFileSystemEntries(Root))
                {
                    string name = Path.GetFileName(entry);
                    if (!TempEntry.IsMatch(name)) continue;
                    try
                    {
                        DateTime modified = Directory.Exists(entry) ? Directory.GetLastWriteTimeUtc(entry) : File.GetLastWriteTimeUtc(entry);
                        if (modified >= cutoff) continue;
                        Local(entry);
                        if (Directory.Exists(entry)) Directory.Delete(entry, true); else File.Delete(entry);
                    }
                    catch (IOException) { } catch (UnauthorizedAccessException) { } catch (InvalidDataException) { }
                }
            }
            string temp = Path.GetTempPath();
            foreach (string file in Directory.GetFiles(temp))
            {
                string name = Path.GetFileName(file);
                if (!OwnSystemTemp.IsMatch(name)) continue;
                try { if (File.GetLastWriteTimeUtc(file) < cutoff) File.Delete(file); }
                catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
    internal static bool IsOwnTempPackage(string path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        try
        {
            string full = Path.GetFullPath(path);
            string temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\', '/');
            string directory = Path.GetDirectoryName(full);
            if (directory == null || !string.Equals(directory.TrimEnd('\\', '/'), temp, StringComparison.OrdinalIgnoreCase)) return false;
            return Regex.IsMatch(Path.GetFileName(full), @"\AOrderly-(?:tmp-package-)?[0-9a-f]{32}\.zip\z");
        }
        catch (IOException) { return false; }
        catch (ArgumentException) { return false; }
    }
    void EnsureIdle()
    {
        if (Active == null) return;
        foreach (var process in Process.GetProcessesByName("Orderly"))
        using (process)
        {
            string exe;
            try { exe = process.MainModule.FileName; }
            catch (InvalidOperationException) { continue; }
            catch (System.ComponentModel.Win32Exception) { continue; }
            Verify(!exe.StartsWith(Root + "\\", StringComparison.OrdinalIgnoreCase), "请先从托盘或主窗口完全退出归序，然后重新操作。");
        }
    }
    SemanticVersion InstalledVersion(string build)
    {
        string file = Path.Combine(VersionPath(build), "version.txt");
        try
        {
            Local(file);
            if (!File.Exists(file)) return null; // P4 published instance: no semantic version file.
            SemanticVersion parsed;
            return SemanticVersion.TryParse(File.ReadAllText(file).Trim(), out parsed) ? parsed : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (InvalidDataException) { return null; }
    }
    bool IsNewer(PackageInfo info, string old)
    {
        SemanticVersion current = InstalledVersion(old);
        int comparison = current == null ? 1 : info.Version.CompareTo(current);
        if (comparison != 0) return comparison > 0;
        return string.CompareOrdinal(info.Build, old) > 0;
    }
    bool RecoverFirstInstall()
    {
        // A first install interrupted after moving the version directory leaves only
        // Orderly-owned artifacts in Root. Clean those so the same operation can retry;
        // any foreign file still makes the first-install emptiness check fail below.
        bool sawManaged = false;
        foreach (string dir in Directory.GetDirectories(Root))
        {
            string name = Path.GetFileName(dir);
            if (!Regex.IsMatch(name, @"\Av[0-9]{14}\z")) continue;
            string id = name.Substring(1);
            if (!IsManagedVersion(dir, id)) continue;
            RemoveManagedVersion(dir);
            sawManaged = true;
        }
        if (sawManaged)
        {
            Try(() => { Local(launcher); if (File.Exists(launcher)) File.Delete(launcher); });
            Try(Unregister);
        }
        return sawManaged;
    }
    internal void Apply(Stream source, string expected)
    {
        Verify(source.Length <= (300L << 20) && Digest(source).Equals(expected, StringComparison.OrdinalIgnoreCase), "SHA-256 不一致。请重新核对可信来源的校验值。");
        PackageInfo info = ReadPackage(source);
        string old = Active;
        if (old != null) Verify(IsNewer(info, old), "安装版已是相同或更新版本，不能降级。");
        Directory.CreateDirectory(Root);
        Local(Root);
        Local(launcher);
        CleanupOrphans();
        if (old == null)
        {
            RecoverFirstInstall();
            Verify(!Directory.EnumerateFileSystemEntries(Root).Any(), "安装目录已有文件，请先检查。");
        }
        EnsureIdle();
        CleanupExpired();
        string stage = Path.Combine(Root, TempPrefix + "stage-" + NewToken());
        string pointerTemp = Path.Combine(Root, TempPrefix + "pointer-" + NewToken());
        string launcherTemp = Path.Combine(Root, TempPrefix + "launcher-" + NewToken());
        string backup = Path.Combine(Root, TempPrefix + "backup-" + NewToken());
        string dest = VersionPath(info.Build);
        bool moved = false, launcherTouched = false, hadLauncher = false, registered = false, committed = false;
        Directory.CreateDirectory(stage);
        Mark(stage, "stage");
        try
        {
            source.Position = 0;
            using (var zip = new ZipArchive(source, ZipArchiveMode.Read, true))
                Extract(zip, Prefix(zip), stage);
            Fault("after-extract");
            Probe(stage);
            Fault("after-probe");
            EnsureIdle();
            if (Directory.Exists(dest))
            {
                // A complete version folder without the active pointer is a previous
                // interrupted attempt. Reuse of the same build is allowed only when it
                // is Orderly's own fully inventoried directory.
                Verify(IsManagedVersion(dest, info.Build), "目标版本目录已存在且不是归序创建的版本，请先检查。");
                RemoveManagedVersion(dest);
                Verify(!Directory.Exists(dest), "目标版本目录含非归序文件，无法完成安装。");
            }
            Fault("before-move");
            Directory.Move(stage, dest);
            moved = true;
            Fault("after-move");
            // Keep the stable maintenance launcher at its original path, but refresh it
            // from every installed version so uninstall/launch use the newest installer.
            hadLauncher = File.Exists(launcher);
            if (hadLauncher) File.Copy(launcher, backup, true);
            File.Copy(Path.Combine(dest, "Orderly.Manager.exe"), launcherTemp, true);
            if (hadLauncher) File.Replace(launcherTemp, launcher, null);
            else File.Move(launcherTemp, launcher);
            launcherTouched = true;
            Fault("after-launcher");
            if (old == null)
            {
                RegisterInstall(info.Version.ToString());
                registered = true;
            }
            Fault("after-register");
            File.WriteAllText(pointerTemp, info.Build);
            Fault("before-commit");
            if (old == null) File.Move(pointerTemp, pointer);
            else File.Replace(pointerTemp, pointer, null);
            committed = true;
            Fault("after-commit");
        }
        catch
        {
            if (!committed)
            {
                if (registered) Try(Unregister);
                if (launcherTouched)
                {
                    if (hadLauncher && File.Exists(backup))
                    {
                        Try(() =>
                        {
                            if (File.Exists(launcher)) File.Replace(backup, launcher, null);
                            else File.Move(backup, launcher);
                        });
                        // File.Replace can fail on some filters; fall back to a copy.
                        Try(() => { if (File.Exists(backup)) { File.Copy(backup, launcher, true); File.Delete(backup); } });
                    }
                    else if (!hadLauncher) Try(() => { if (File.Exists(launcher)) File.Delete(launcher); });
                }
                if (moved) Try(() => RemoveManagedVersion(dest));
            }
            throw;
        }
        finally
        {
            TryClean(pointerTemp);
            TryClean(launcherTemp);
            TryClean(backup);
            if (Directory.Exists(stage)) TryClean(stage);
        }
        // The pointer now selects the new version. Maintenance below is best effort and
        // can never turn a committed install into a reported failure.
        if (old != null) Try(() => RefreshRegistration(info.Version.ToString()));
        foreach (string dir in Directory.GetDirectories(Root))
        {
            string name = Path.GetFileName(dir);
            if (!Regex.IsMatch(name, @"\Av[0-9]{14}\z") || name == "v" + info.Build) continue;
            string previous = name.Substring(1);
            Try(() => { if (IsManagedVersion(dir, previous)) RemoveManagedVersion(dir); });
        }
        CleanupOrphans();
        CleanupExpired();
    }

    // Only delete inventoried files under known version folders. Foreign files and
    // the user profile (outside Root) are always preserved.
    internal void Remove()
    {
        Verify(Active != null, "未找到已安装的归序。");
        EnsureIdle();
        CleanupOrphans();
        var plans = new List<string>();
        foreach (string dir in Directory.GetDirectories(Root))
        {
            string name = Path.GetFileName(dir);
            if (!Regex.IsMatch(name, @"\Av[0-9]{14}\z")) continue;
            if (IsManagedVersion(dir, name.Substring(1))) plans.Add(dir);
        }
        foreach (string dir in plans) RemoveManagedVersion(dir);
        Unregister();
        Local(launcher);
        if (File.Exists(launcher)) File.Delete(launcher);
        Local(pointer);
        if (File.Exists(pointer)) File.Delete(pointer);
        Empty(Root);
    }
    string ShortcutPath
    {
        get
        {
#if FIXTURE
            return Path.Combine(Root, "test.lnk");
#else
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "归序 2.0.lnk");
#endif
        }
    }
    static dynamic Shell() { return Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")); }
    void CreateShortcut()
    {
        dynamic shell = Shell();
        dynamic link = shell.CreateShortcut(ShortcutPath);
        link.TargetPath = launcher;
        link.Arguments = "--launch";
        link.WorkingDirectory = Root;
        link.Save();
    }
    bool ShortcutIsOurs()
    {
        string shortcut = ShortcutPath;
        if (!File.Exists(shortcut)) return false;
        try
        {
            dynamic shell = Shell();
            dynamic link = shell.CreateShortcut(shortcut);
            return string.Equals((string)link.TargetPath, launcher, StringComparison.OrdinalIgnoreCase);
        }
        catch (System.Runtime.InteropServices.COMException) { return false; }
        catch (System.Reflection.TargetInvocationException) { return false; }
    }
    void DeleteShortcut()
    {
        if (ShortcutIsOurs()) File.Delete(ShortcutPath);
    }
    void WriteRegistration(string version)
    {
#if !FIXTURE
        using (var key = Registry.CurrentUser.CreateSubKey(Uninstall))
        {
            key.SetValue("DisplayName", "归序 2.0");
            key.SetValue("DisplayVersion", version);
            key.SetValue("InstallLocation", Root);
            key.SetValue("UninstallString", "\"" + launcher + "\" --uninstall");
            key.SetValue("NoModify", 1);
            key.SetValue("NoRepair", 1);
        }
#endif
    }
    // First-install registration. A same-target shortcut left by an interrupted first
    // install is replaced; a shortcut owned by anything else is never overwritten.
    void RegisterInstall(string version)
    {
        string shortcut = ShortcutPath;
        bool existingOurs = ShortcutIsOurs();
        if (File.Exists(shortcut))
        {
            Verify(existingOurs, "开始菜单已有同名快捷方式。");
            File.Delete(shortcut);
        }
        try
        {
            CreateShortcut();
            WriteRegistration(version);
        }
        catch
        {
            Try(() => { if (ShortcutIsOurs()) File.Delete(shortcut); });
#if !FIXTURE
            Try(() => Registry.CurrentUser.DeleteSubKeyTree(Uninstall, false));
#endif
            throw;
        }
    }
    // Post-commit maintenance for an upgrade: update the version registration and
    // recreate a missing shortcut at its original target.
    void RefreshRegistration(string version)
    {
        try
        {
            if (!File.Exists(ShortcutPath)) CreateShortcut();
        }
        catch (Exception error)
        {
            if (!(error is IOException || error is UnauthorizedAccessException || error is System.Runtime.InteropServices.COMException || error is System.Reflection.TargetInvocationException)) throw;
        }
        WriteRegistration(version);
    }
    void Unregister()
    {
        Try(DeleteShortcut);
#if !FIXTURE
        Registry.CurrentUser.DeleteSubKeyTree(Uninstall, false);
#endif
    }
}
