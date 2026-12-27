using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace Orderly.Runtime;

sealed record Stamp(string Identity, long Size, long Modified, string Hash, bool Folder);
sealed record Step(string Mode, string From, string To, Stamp? Source, Stamp? Result = null);

public sealed partial class Workspace
{
    const string Vault = ".orderly-recovery";
    static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    static string[] Protected(string home, string distribution) =>
        new[] { home, distribution, Environment.SystemDirectory, Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData) }
        .Where(x => !string.IsNullOrWhiteSpace(x)).Select(Path.GetFullPath).ToArray();
    static bool Inside(string path, string parent) => Names.Equals(path, parent) ||
        path.StartsWith(Path.TrimEndingDirectorySeparator(parent) + "\\", StringComparison.OrdinalIgnoreCase);

    [StructLayout(LayoutKind.Sequential)]
    struct HandleInfo
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Creation, Access, Write;
        public uint Serial, High, Low, Links, IndexHigh, IndexLow;
    }
    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern SafeFileHandle Open(string path, uint access, uint share, nint security, uint mode, uint flags, nint template);
    [DllImport("kernel32.dll")]
    static extern bool GetFileInformationByHandle(SafeFileHandle handle, out HandleInfo info);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle, StringBuilder buffer, uint size, uint flags);

    static string Verify(SafeFileHandle handle, string path, bool folder)
    {
        var final = new StringBuilder(32768);
        if (handle.IsInvalid || !GetFileInformationByHandle(handle, out var info) ||
            (info.Attributes & (uint)FileAttributes.ReparsePoint) != 0 || !folder && info.Links != 1 ||
            GetFinalPathNameByHandleW(handle, final, (uint)final.Capacity, 0) == 0 ||
            !Names.Equals(final.ToString(), @"\\?\" + path))
            throw Error("拒绝链接、别名或无法核验的对象。");
        // Windows may inherit a replaced name's creation time. Bind the volume + file ID instead.
        return $"{info.Serial:X}-{info.IndexHigh:X}-{info.IndexLow:X}";
    }
    static string Identity(string path, bool folder)
    {
        using var handle = Open(path, 0, 7, 0, 3, 0x02200000, 0);
        return Verify(handle, path, folder);
    }
    string InspectRoot(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith('\\') || Path.GetPathRoot(path) == path ||
            new DriveInfo(path).DriveType != DriveType.Fixed || protectedPaths.Any(p => Inside(path,p) || Inside(p,path)) ||
            path.Split('\\').Any(p => Names.Equals(p, Vault)))
            throw Error("请选择独立的本地工作目录，避开系统、程序和数据目录。");
        for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
            if ((dir.Attributes & FileAttributes.ReparsePoint) != 0) throw Error("不支持链接目录。");
        return Identity(path, true);
    }
    readonly ReaderWriterLockSlim reading = new();
    CancellationTokenSource rootChange = new();

    public void AuthorizeRoot(string? path)
    {
        lock (gate)
        {
            var full = path == null ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            var token = full == null ? null : InspectRoot(full);
            store.Transaction(() => {
                store.Put("access", "root", full);
                store.Put("access", "identity", token);
                Expire(c => features.TryGetValue(c.Source, out var f) && f.Kind == "filesystem");
            });
            rootChange.Cancel();
            reading.EnterWriteLock();
            try
            {
                rootChange.Dispose();
                rootChange = new();
                root = full;
                identity = token;
            }
            finally { reading.ExitWriteLock(); }
        }
    }

    static bool SafePart(string part) => part.Length is > 0 and <= 200 && !part.EndsWith('.') &&
        part.Trim() == part && part.IndexOfAny(Path.GetInvalidFileNameChars()) == -1 &&
        !Regex.IsMatch(part, @"^(CON|CONIN\$|CONOUT\$|AUX|NUL|PRN|COM[0-9¹²³]|LPT[0-9¹²³]) *(?:\.|$)|[\p{Cf}\p{Cc}]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    static string Relative(string value, bool empty = false, bool internalPath = false)
    {
        if (empty && value == "") return "";
        value = value.Replace('/', '\\');
        if (value.Split('\\').Any(part => !SafePart(part) || !internalPath && Names.Equals(part, Vault)))
            throw Error("请使用授权目录下的相对路径，禁止保留名、链接和越界。");
        return value;
    }

    string ResolvePath(string relative)
    {
        if (root == null || InspectRoot(root) != identity) throw Error("请重新授权工作目录。");
        var full = root;
        if (relative == "") return full;
        var parts = Relative(relative, internalPath: true).Split('\\');
        for (int i = 0; i < parts.Length; i++)
        {
            full = Path.Join(full, parts[i]);
            if (i == parts.Length - 1 && !Path.Exists(full)) break;
            var attr = File.GetAttributes(full);
            var folder = attr.HasFlag(FileAttributes.Directory);
            if (attr.HasFlag(FileAttributes.ReparsePoint) || !folder && i < parts.Length - 1)
                throw Error("路径不可用或包含链接。");
            Identity(full, folder);
        }
        return full;
    }

    Stamp? Scan(string path, CancellationToken ct = default)
    {
        var full = ResolvePath(path);
        if (!Path.Exists(full)) return null;
        if (Directory.Exists(full)) return new(Identity(full, true), 0, 0, "", true);
        using var file = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read);
        var token = Verify(file.SafeFileHandle, full, false);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[65536];
        int count;
        while ((count = file.Read(buffer)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            hash.AppendData(buffer, 0, count);
        }
        return new(token, file.Length, File.GetLastWriteTimeUtc(full).Ticks, Convert.ToHexString(hash.GetHashAndReset()), false);
    }
}
