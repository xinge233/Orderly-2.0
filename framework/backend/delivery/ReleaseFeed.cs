using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Orderly.Runtime;

internal record ReleaseAsset(string Build, string Name, Uri Url, long Size, string Digest);

internal sealed class ReleaseFeed(HttpClient client)
{
    const string Repository = "xinge233/Orderly-2.0";
    public const long Limit = 300L << 20;
    // Semantic version of this application. Candidates below it are never offered; the
    // independent UTC build stamp only orders builds that share the same semantic version.
    public const string Version = "2.0.0-alpha.5";
    static readonly Regex NewAsset = new(
        @"\AOrderly-(?<version>[0-9A-Za-z.+-]{1,64})-win-x64-(?<date>[0-9]{8})-(?<time>[0-9]{6})\.zip\z",
        RegexOptions.CultureInvariant);

    public async Task<ReleaseAsset?> CheckAsync(string build, CancellationToken token)
    {
        using var response = await client.GetAsync($"https://api.github.com/repos/{Repository}/releases/latest", token);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            throw new InvalidDataException("GitHub 限制了当前请求。请稍后重试，或用本地 ZIP 更新。");
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token));
        var release = doc.RootElement;
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean()) return null;
        string currentBuild = build is not null && Regex.IsMatch(build, @"\A[0-9]{14}\z", RegexOptions.CultureInvariant) ? build : "";
        ReleaseAsset? candidate = null;
        string? candidateVersion = null;
        foreach (var asset in release.GetProperty("assets").EnumerateArray())
        {
            string name = asset.GetProperty("name").GetString()!;
            // Only the new semantic-version release name is an update source. P4-named
            // assets (including the P4-recognisable transition ZIP) are never offered here.
            if (!TryParseName(name, out string version, out string stamp)) continue;
            // Never offer a downgrade: lower semantic versions are skipped; within the
            // same version only a strictly newer UTC build is an update.
            int against = ReleaseVersion.Compare(version, Version);
            // Same precedence but different text (e.g. extra build metadata) is not
            // this application's version and cannot be ordered safely; ignore it.
            if (against < 0 || (against == 0 && version != Version)) continue;
            if (against == 0 && string.CompareOrdinal(stamp, currentBuild) <= 0) continue;
            if (candidate != null)
            {
                int order = ReleaseVersion.Compare(version, candidateVersion!);
                if (order < 0 || (order == 0 && string.CompareOrdinal(stamp, candidate.Build) <= 0)) continue;
            }
            long size = asset.GetProperty("size").GetInt64();
            var url = new Uri(asset.GetProperty("browser_download_url").GetString()!);
            var digest = asset.TryGetProperty("digest",out var h) ? h.GetString() ?? "" : "";
            if (size is <= 0 or > Limit || !Regex.IsMatch(digest, @"\Asha256:[0-9A-Fa-f]{64}\z") ||
                !Trusted(url) || !url.AbsolutePath.StartsWith($"/{Repository}/releases/download/", StringComparison.Ordinal)
                || !url.AbsolutePath.EndsWith("/"+name,StringComparison.Ordinal))
                throw new InvalidDataException("发行地址、大小或校验值无效。");
            candidate = new(stamp,name,url,size,digest[7..]);
            candidateVersion = version;
        }
        return candidate;
    }

    internal static bool TryParseName(string name, out string version, out string build)
    {
        version = ""; build = "";
        var match = NewAsset.Match(name);
        if (!match.Success) return false;
        string text = match.Groups["version"].Value;
        if (!ReleaseVersion.TryParse(text, out _)) return false;
        version = text;
        build = match.Groups["date"].Value + match.Groups["time"].Value;
        return true;
    }

    static bool Trusted(Uri url) => url.Scheme == "https" && url.IsDefaultPort && url.UserInfo.Length == 0 && url.Host == "github.com";
    public async Task DownloadAsync(ReleaseAsset asset,string target,CancellationToken token)
    {
        var url=asset.Url;
        for (int redirects=0; redirects<=3; redirects++)
        {
            if (!Trusted(url) && !(url.Scheme=="https" && url.IsDefaultPort && url.UserInfo.Length==0 &&
                url.Host is "release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
                throw new InvalidDataException("更新地址不受信任。");
            using var response = await client.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,token);
            if ((int)response.StatusCode is >=300 and <400 && response.Headers.Location is { } location)
            {
                url = new Uri(url,location);
                continue;
            }
            response.EnsureSuccessStatusCode();
            using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using var output=File.Open(target,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            using var data=await response.Content.ReadAsStreamAsync(token);
            byte[] buffer=new byte[65536];
            int count;
            while ((count=await data.ReadAsync(buffer,token))>0)
            {
                if (output.Length+count>asset.Size) throw new InvalidDataException("下载超出预期大小。");
                hash.AppendData(buffer,0,count);
                await output.WriteAsync(buffer.AsMemory(0,count),token);
            }
            if (output.Length!=asset.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(asset.Digest,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("下载包校验失败，已停止更新。");
            return;
        }
        throw new InvalidDataException("下载重定向过多。");
    }
}

// Semantic Versioning 2.0 precedence (build metadata does not affect precedence).
internal static class ReleaseVersion
{
    static readonly Regex Pattern = new(
        @"\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:-((?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*)(?:\.(?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*))*))?(?:\+([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?\z",
        RegexOptions.CultureInvariant);

    internal static bool TryParse(string value, out SemanticParts parts)
    {
        parts = default;
        if (string.IsNullOrEmpty(value) || value.Length > 64) return false;
        var match = Pattern.Match(value);
        if (!match.Success) return false;
        parts = new(match.Groups[1].Value, match.Groups[2].Value, match.Groups[3].Value,
            match.Groups[4].Success ? match.Groups[4].Value.Split('.') : Array.Empty<string>());
        return true;
    }

    internal readonly record struct SemanticParts(string Major, string Minor, string Patch, string[] Pre);
    static int Numeric(string left, string right)
    {
        if (left.Length != right.Length) return left.Length < right.Length ? -1 : 1;
        return string.CompareOrdinal(left, right);
    }
    static bool Digits(string value) => value.All(c => c is >= '0' and <= '9');
    static int Identifier(string left, string right)
    {
        bool ln = Digits(left), rn = Digits(right);
        if (ln && rn) return Numeric(left, right);
        if (ln != rn) return ln ? -1 : 1;
        return string.CompareOrdinal(left, right);
    }
    internal static int Compare(string left, string right)
    {
        if (!TryParse(left, out var a) || !TryParse(right, out var b)) throw new InvalidDataException("版本号不是有效的语义版本。");
        int result = Numeric(a.Major, b.Major);
        if (result != 0) return result;
        result = Numeric(a.Minor, b.Minor);
        if (result != 0) return result;
        result = Numeric(a.Patch, b.Patch);
        if (result != 0) return result;
        if (a.Pre.Length == 0 || b.Pre.Length == 0)
            return a.Pre.Length == b.Pre.Length ? 0 : (a.Pre.Length == 0 ? 1 : -1);
        for (int i = 0; i < a.Pre.Length && i < b.Pre.Length; i++)
        {
            result = Identifier(a.Pre[i], b.Pre[i]);
            if (result != 0) return result;
        }
        return a.Pre.Length == b.Pre.Length ? 0 : (a.Pre.Length < b.Pre.Length ? -1 : 1);
    }
}
