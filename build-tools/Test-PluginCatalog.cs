using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using WindowsGSM;

class CatalogTests
{
    static int passed;
    static void Assert(bool value, string label) { if (!value) throw new Exception(label); passed++; Console.WriteLine("PASS " + label); }
    static byte[] Zip(params string[] names)
    {
        using (var memory = new MemoryStream())
        {
            using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
                foreach (string name in names) using (var writer = new StreamWriter(zip.CreateEntry(name).Open())) writer.Write("fixture code");
            return memory.ToArray();
        }
    }
    static NexusPluginEntry Entry(byte[] bytes, string version = "1.0.0") => new NexusPluginEntry
    { Id="fixture", Name="Fixture", Version=version, MinimumNexusVersion="1.0.9", EntryPoint="Fixture", Package="packages/fixture/"+version+".zip", Sha256=NexusPluginCatalog.Hash(bytes), Size=bytes.Length };
    static async Task Reject(Func<Task> action, string label)
    { try { await action(); } catch { Assert(true,label); return; } throw new Exception("Expected rejection: " + label); }
    static Task<string> Valid(string path) => Task.FromResult<string>(null);
    static async Task Run(string root)
    {
        Directory.CreateDirectory(root);
        byte[] good = Zip("Fixture.cs/Fixture.cs", "Fixture.cs/LICENSE.txt");
        var entry = Entry(good);
        byte[] served = good;
        var catalog = new NexusPluginCatalog(root, new Version(1,0,9), (uri,limit,token) => { token.ThrowIfCancellationRequested(); return Task.FromResult(served); });
        string manifest = JsonConvert.SerializeObject(new NexusPluginManifest { SchemaVersion=1, Plugins=new System.Collections.Generic.List<NexusPluginEntry>{entry} });
        Assert(catalog.Parse(manifest).Count == 1,"valid manifest");
        await Reject(() => Task.Run(() => catalog.Parse(manifest.Replace("packages/fixture/1.0.0.zip","https://example.com/x.zip"))),"external package URL rejected");
        await Reject(() => Task.Run(() => catalog.Parse(manifest.Replace("\"EntryPoint\":\"Fixture\"","\"EntryPoint\":\"../outside\""))),"entry point traversal rejected");
        var duplicate = new NexusPluginManifest { SchemaVersion=1, Plugins=new System.Collections.Generic.List<NexusPluginEntry>{entry,entry} };
        await Reject(() => Task.Run(() => catalog.Parse(JsonConvert.SerializeObject(duplicate))),"duplicate plugin rejected");
        Assert(catalog.Status(entry)=="Não instalado","initial state");
        await Reject(() => catalog.InstallAsync(entry,()=>false,Valid,CancellationToken.None),"running servers block installation");
        served = Encoding.UTF8.GetBytes("corrupt");
        await Reject(() => catalog.InstallAsync(entry,()=>true,Valid,CancellationToken.None),"bad hash or size rejected");
        served = good;
        var incompatible = new NexusPluginCatalog(root,new Version(1,0,8),(uri,limit,token)=>Task.FromResult(good));
        await Reject(() => incompatible.InstallAsync(entry,()=>true,Valid,CancellationToken.None),"minimum Nexus version enforced");
        foreach (var names in new[] {
            new[]{"Fixture.cs/Fixture.cs"},new[]{"Fixture.cs/LICENSE.txt"},
            new[]{"Fixture.cs/Fixture.cs","Fixture.cs/LICENSE.txt","Fixture.cs/../outside.txt"},
            new[]{"Other.cs/Fixture.cs","Other.cs/LICENSE.txt"},
            new[]{"Fixture.cs/Fixture.cs","Fixture.cs/LICENSE.txt","Fixture.cs/tool.exe"},
            new[]{"Fixture.cs/Fixture.cs","Fixture.cs/LICENSE.txt","Fixture.cs/license.TXT"},
            new[]{"Fixture.cs/Fixture.cs","Fixture.cs/LICENSE.txt","Fixture.cs/CON.txt"}
        })
        {
            served=Zip(names); var invalid=Entry(served);
            await Reject(()=>catalog.InstallAsync(invalid,()=>true,Valid,CancellationToken.None),"invalid ZIP: "+string.Join(",",names));
        }
        served=good;
        await Reject(()=>catalog.InstallAsync(entry,()=>true,path=>Task.FromResult("compile failed"),CancellationToken.None),"failed compilation rejects package");
        Assert(!Directory.Exists(Path.Combine(root,"plugins/Fixture.cs")),"failed install leaves no plugin");
        var cancelled=new CancellationTokenSource(); cancelled.Cancel();
        await Reject(()=>catalog.InstallAsync(entry,()=>true,Valid,cancelled.Token),"cancellation preserves installation");
        Directory.CreateDirectory(Path.Combine(root,"plugins/Fixture.cs"));
        File.WriteAllText(Path.Combine(root,"plugins/Fixture.cs/Fixture.cs"),"original");
        File.WriteAllText(Path.Combine(root,"plugins/Fixture.cs/custom.json"),"custom");
        Directory.CreateDirectory(Path.Combine(root,"servers/1"));
        File.WriteAllText(Path.Combine(root,"servers/1/world.sav"),"world");
        bool allowed=true;
        await Reject(()=>catalog.InstallAsync(entry,()=>allowed,path=>{allowed=false;return Valid(path);},CancellationToken.None),"state rechecked before commit");
        Assert(File.ReadAllText(Path.Combine(root,"plugins/Fixture.cs/Fixture.cs"))=="original","original retained after rejected commit");
        await catalog.InstallAsync(entry,()=>true,Valid,CancellationToken.None);
        Assert(catalog.Installed(entry).Version=="1.0.0","install and receipt");
        Assert(File.ReadAllText(Path.Combine(root,"plugins/Fixture.cs/custom.json"))=="custom","custom files preserved");
        Assert(File.ReadAllText(Path.Combine(root,"servers/1/world.sav"))=="world","world untouched");
        Assert(Directory.GetFiles(Path.Combine(root,".nexus-plugins/history"),"Fixture.cs",SearchOption.AllDirectories).Any(p=>File.ReadAllText(p)=="original"),"original backed up");
        var newer=Entry(good,"1.1.0"); Assert(catalog.HasUpdate(newer),"independent plugin update detected");
        await catalog.InstallAsync(newer,()=>true,Valid,CancellationToken.None);
        Assert(!catalog.HasUpdate(newer)&&catalog.Installed(newer).Version=="1.1.0","update installed");
        File.AppendAllText(Path.Combine(root,"plugins/Fixture.cs/Fixture.cs"),"edited");
        Assert(catalog.Installed(newer).Version==null,"local edits detected");
        Assert(!Directory.GetFiles(Path.Combine(root,".nexus-plugins/staging"),"*",SearchOption.AllDirectories).Any(),"staging cleaned");
        Console.WriteLine("RESULT: "+passed+" checks passed.");
    }
    static int Main(string[] args)
    {
        try
        {
            if (args.Length>0 && args[0]=="--live")
            {
                var catalog=new NexusPluginCatalog(args[1],new Version(1,0,9));
                var entries=catalog.LoadAsync(CancellationToken.None).GetAwaiter().GetResult();
                var entry=entries.Single(e=>e.Id=="rsdragonwilds");
                catalog.InstallAsync(entry,()=>true,Valid,CancellationToken.None).GetAwaiter().GetResult();
                Assert(catalog.Installed(entry).Version==entry.Version,"live catalog, hash, ZIP and installation");
            }
            else Run(args[0]).GetAwaiter().GetResult();
            return 0;
        }
        catch(Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
