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
        // New-format release asset name: semantic version and independent UTC build stamp.
        var version="2.0.0-alpha.5";
        var stamp="20301231-090010";
        var name=$"Orderly-{version}-win-x64-{stamp}.zip";
        var url="https://github.com/xinge233/Orderly-2.0/releases/download/v2/" + name;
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
            if (uri.AbsoluteUri==assetUrl)
                return new HttpResponseMessage(HttpStatusCode.Found){Headers={Location=new Uri(redirect)}};
            if (uri.Host=="release-assets.githubusercontent.com")
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(body)};
            throw new Exception("untrusted target reached");
        }));
        var feed=new ReleaseFeed(client);
        const string old="20261226000000";
        async Task Deny(Func<Task> action)
        {
            try { await action();throw new Exception("accepted invalid update"); }
            catch(InvalidDataException) { }
        }
        async Task ExpectNone(string current,string why)
        {
            if(await feed.CheckAsync(current,default)!=null)throw new Exception("release selection: "+why);
        }
        void Asset(string v,string s)
        {
            version=v;stamp=s;name=$"Orderly-{v}-win-x64-{s}.zip";
            url="https://github.com/xinge233/Orderly-2.0/releases/download/v2/"+name;assetUrl=url;
        }
        var asset=await feed.CheckAsync(old,default)??throw new Exception("no candidate");
        if(asset.Build!="20301231090010"||asset.Name!=name||asset.Size!=data.Length)
            throw new Exception("semantic name parsed into independent build number");
        var path=Path.Combine(folder,"asset.zip");
        await feed.DownloadAsync(asset,path,default);
        if(!File.ReadAllBytes(path).SequenceEqual(data)||await feed.CheckAsync(asset.Build,default)!=null)
            throw new Exception("release selection");
        Console.WriteLine("PASS new-format semantic asset selected and downloaded with digest verification");

        // Same semantic version: only a strictly newer UTC build is offered.
        await ExpectNone("20301231090011","same version with newer installed build must not downgrade");
        var newer=await feed.CheckAsync("20301231090009",default)??throw new Exception("same version newer build not offered");
        if(newer.Build!=asset.Build)throw new Exception("newer build");
        Console.WriteLine("PASS independent UTC build decides within the same semantic version, never downgrades");

        // Lower semantic version is refused even when its UTC build looks newer.
        Asset("2.0.0-alpha.4","20301231-235959"); digest="sha256:"+Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
        await ExpectNone(old,"older semantic version with newer build");
        Asset("2.0.0-alpha.5+local.1","20301230-000000");
        await ExpectNone(old,"build metadata has no semver precedence; build is older than candidate");
        // Newer semantic version wins regardless of the independent (older) build stamp.
        Asset("2.0.0-alpha.6","20260101-000000");
        var higher=await feed.CheckAsync(old,default)??throw new Exception("higher semantic version not offered");
        if(higher.Build!="20260101000000")throw new Exception("higher semantic build");
        Asset("2.0.0","20250101-000000");
        higher=await feed.CheckAsync(old,default)??throw new Exception("stable semver not preferred over prerelease");
        if(higher.Name!="Orderly-2.0.0-win-x64-20250101-000000.zip")throw new Exception("stable release precedence");
        // P4-era names, including the P4 transition ZIP, are not update sources for the new feed.
        var p4Name="Orderly-2.0-P4-win-x64-20301231-090010.zip";
        name=p4Name; assetUrl="https://github.com/xinge233/Orderly-2.0/releases/download/v2/"+p4Name;
        await ExpectNone(old,"P4-era asset name ignored");
        Asset("not-semver","20301231-090010");
        await ExpectNone(old,"malformed semantic version name ignored");
        Asset("2.0.0-beta.1","20301231-090010");
        if((await feed.CheckAsync(old,default))?.Name!=name)throw new Exception("beta semver name");
        Console.WriteLine("PASS semantic-version refusal, build-metadata handling, P4 names ignored");

        Asset("2.0.0-alpha.5","20301231-090010");
        digest="sha256:"+Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
        assetUrl=url; preview=false; code=HttpStatusCode.OK; body=data;
        asset=await feed.CheckAsync(old,default)??throw new Exception("no candidate after name cases");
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
        digest=asset.Digest;
        // Unsigned assets and assets whose URL does not end in the semantic name are rejected.
        digest="sha512:"+new string('a',128);
        await Deny(()=>feed.CheckAsync(old,default));
        digest="sha256:"+new string('a',64);
        assetUrl=url.Replace(name,"Orderly-9.9.9-win-x64-20301231-090010.zip");
        await Deny(()=>feed.CheckAsync(old,default));
        assetUrl=url;
        digest="sha256:"+Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
        preview=true;
        await ExpectNone(old,"selected preview");
        code=HttpStatusCode.Forbidden;
        await Deny(()=>feed.CheckAsync(old,default));
        code=HttpStatusCode.NotFound;
        await ExpectNone(old,"empty repository");
        Console.WriteLine("PASS synthetic GitHub update selection, digest, size, redirect, preview, rate limit, no release");
    }
}
