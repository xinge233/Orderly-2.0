using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Security.Cryptography;

static class DeliveryFixture
{
    static void Check(bool ok, string text) {
        if (!ok) throw new Exception(text);
        Console.WriteLine("PASS " + text);
    }
    static void Reject(Action action, string text) {
        try { action(); }
        catch (InvalidDataException) { Console.WriteLine("PASS " + text); return; }
        throw new Exception(text);
    }
    static void Rewrite(string input, string output, string id, string variant)
    {
        string prefix = "Orderly-2.0-P4-win-x64-"+id.Insert(8,"-")+"/";
        using (var stream = File.OpenRead(input))
        using (var file = File.Create(output))
        using (var zip = new ZipArchive(stream,ZipArchiveMode.Read))
        using (var dest = new ZipArchive(file,ZipArchiveMode.Create))
        {
            if (variant=="escape") { dest.CreateEntry(prefix+"../outside"); return; }
            if (variant=="case") { dest.CreateEntry(prefix+"a"); dest.CreateEntry(prefix+"A"); return; }
            foreach (var entry in zip.Entries) {
                string rel=entry.FullName.Substring(entry.FullName.IndexOf('/')+1);
                using (var target=dest.CreateEntry(prefix+rel, CompressionLevel.NoCompression).Open())
                {
                    if (rel=="build.txt") { var bytes=System.Text.Encoding.ASCII.GetBytes(id);target.Write(bytes,0,bytes.Length); }
                    else if (variant=="broken" && rel=="builtin.json") target.WriteByte(32);
                    else using (var source=entry.Open()) source.CopyTo(target);
                }
            }
        }
    }
    [STAThread]
    static int Main(string[] args)
    {
        try { Run(args); return 0; }
        catch (Exception e) { Console.Error.WriteLine(e.GetType().Name + " " + e.Message); Console.Error.WriteLine(e.StackTrace); return 1; }
    }
    static void Run(string[] args)
    {
        string home=AppDomain.CurrentDomain.BaseDirectory;
        string data=Path.Combine(home,"user-data.txt");
        File.WriteAllText(data,"synthetic");
        var app=new Installation(Path.Combine(home,"program"));
        string current;
        using (var payload=Assembly.LoadFile(args[1]).GetManifestResourceStream("payload"))
        {
            using (var zip=File.OpenRead(args[0]))
                Check(Installation.Digest(payload)==Installation.Digest(zip),"embedded setup payload equals ZIP");
            current=Installation.Inspect(payload);
            app.Apply(payload,Installation.Digest(payload));
            Check(File.Exists(app.ProgramPath) && app.Active==current && File.Exists(Path.Combine(app.Root,"test.lnk")), "installation and isolated shortcut");
            Reject(()=>app.Apply(payload,Installation.Digest(payload)),"reject non-increasing version");
        }
        string next=(long.Parse(current)+1).ToString();
        string candidate=Path.Combine(home,"candidate.zip");
        foreach (string mode in new[]{"escape","case","broken","good"})
        {
            Rewrite(args[0],candidate,next,mode);
            using (var pkg=File.OpenRead(candidate)) {
                var sha=Installation.Digest(pkg);
                if (mode=="good") {
                    Reject(()=>app.Apply(pkg,new string('0',64)),"reject wrong digest");
                    app.Apply(pkg,sha);
                } else {
                    Reject(()=>app.Apply(pkg,sha),"reject candidate "+mode);
                    Check(app.Active==current && File.Exists(app.ProgramPath) && !File.Exists(Path.Combine(app.Root,"outside")), "old pointer intact");
                }
            }
        }
        Check(app.Active==next && File.Exists(app.ProgramPath),"upgrade committed after probe");
        string keep=Path.Combine(app.Root,"user.txt");
        File.WriteAllText(keep,"own file");
        string target=app.ProgramPath;
        app.Remove();
        Check(!File.Exists(target) && app.Active==null && File.ReadAllText(data)=="synthetic" && File.Exists(keep),"uninstall preserves profile and unrelated files");
    }
}
