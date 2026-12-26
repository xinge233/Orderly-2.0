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
        ReleaseAsset? candidate = null;
        foreach (var asset in release.GetProperty("assets").EnumerateArray())
        {
            string name = asset.GetProperty("name").GetString()!;
            var match = Regex.Match(name, @"\AOrderly-2\.0-P4-win-x64-(\d{8})-(\d{6})\.zip\z", RegexOptions.ECMAScript);
            if (!match.Success) continue;
            string version = match.Groups[1].Value + match.Groups[2].Value;
            if (string.CompareOrdinal(version, candidate?.Build ?? build) <= 0) continue;
            long size = asset.GetProperty("size").GetInt64();
            var url = new Uri(asset.GetProperty("browser_download_url").GetString()!);
            var digest = asset.TryGetProperty("digest",out var h) ? h.GetString() ?? "" : "";
            if (size is <= 0 or > Limit || !Regex.IsMatch(digest, @"\Asha256:[0-9A-Fa-f]{64}\z") ||
                !Trusted(url) || !url.AbsolutePath.StartsWith($"/{Repository}/releases/download/", StringComparison.Ordinal)
                || !url.AbsolutePath.EndsWith("/"+name,StringComparison.Ordinal))
                throw new InvalidDataException("发行地址、大小或校验值无效。");
            candidate = new(version,name,url,size,digest[7..]);
        }
        return candidate;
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
