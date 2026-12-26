using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Orderly.Runtime;

static class ReleaseCases
{
    sealed class Handler(Func<Uri,HttpResponseMessage> reply):HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message,CancellationToken ct)
            =>Task.FromResult(reply(message.RequestUri!));
    }
    public static async Task Run(string folder)
    {
        const string name="Orderly-2.0-P4-win-x64-20301231-090010.zip";
        const string url="https://github.com/xinge233/Orderly-2.0/releases/download/v2/" + name;
        var data="synthetic bytes"u8.ToArray();
        var digest="sha256:"+Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
        var assetUrl=url;
        var redirect="https://release-assets.githubusercontent.com/example";
        var body=data;
        var code=HttpStatusCode.OK;
        var preview=false;
        using var client=new HttpClient(new Handler(uri=>{
            if (uri.AbsoluteUri=="https://api.github.com/repos/xinge233/Orderly-2.0/releases/latest")
                return new HttpResponseMessage(code) {Content=new StringContent(JsonSerializer.Serialize(new{
                    draft=false,prerelease=preview,assets=new[]{new{name,browser_download_url=assetUrl,size=data.Length,digest}}
                }))};
            if (uri.AbsoluteUri==url)
                return new HttpResponseMessage(HttpStatusCode.Found){Headers={Location=new Uri(redirect)}};
            if (uri.Host=="release-assets.githubusercontent.com")
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(body)};
            throw new Exception("untrusted target reached");
        }));
        var feed=new ReleaseFeed(client);
        const string old="20261226000000";
        var asset=await feed.CheckAsync(old,default)??throw new Exception("no candidate");
        var path=Path.Combine(folder,"asset.zip");
        await feed.DownloadAsync(asset,path,default);
        if(!File.ReadAllBytes(path).SequenceEqual(data)||await feed.CheckAsync(asset.Build,default)!=null)
            throw new Exception("release selection");
        async Task Deny(Func<Task> action)
        {
            try { await action();throw new Exception("accepted invalid update"); }
            catch(InvalidDataException) { }
        }
        body=new byte[data.Length];
        await Deny(()=>feed.DownloadAsync(asset,path+"-invalid",default));
        body=new byte[data.Length+1];
        await Deny(()=>feed.DownloadAsync(asset,path+"-large",default));
        redirect="https://example.invalid/file";
        await Deny(()=>feed.DownloadAsync(asset,path+"-untrusted",default));
        assetUrl="https://github.com.invalid/xinge233/Orderly-2.0/releases/download/v2/"+name;
        await Deny(()=>feed.CheckAsync(old,default));
        assetUrl=url;
        digest="invalid";
        await Deny(()=>feed.CheckAsync(old,default));
        preview=true;
        if(await feed.CheckAsync(old,default)!=null)throw new Exception("selected preview");
        code=HttpStatusCode.Forbidden;
        await Deny(()=>feed.CheckAsync(old,default));
        code=HttpStatusCode.NotFound;
        if(await feed.CheckAsync(old,default)!=null)throw new Exception("empty repository");
        Console.WriteLine("PASS synthetic GitHub update selection, digest, size, redirect, preview, rate limit, no release");
    }
}
