using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using WindowsGSM;

class UpdateTests
{
    static int passed;
    static string testRoot, newExe;
    static string testVersion;
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    static void Test(string name, Action test) { test(); passed++; Console.WriteLine("PASS " + name); }
    static void Reject(Action action) { bool rejected = false; try { action(); } catch { rejected = true; } Assert(rejected, "Expected rejection"); }
    static string Folder()
    {
        string folder = Path.Combine(testRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        foreach (string name in new[] { "servers", "configs", "plugins", "backups", "logs" })
        {
            Directory.CreateDirectory(Path.Combine(folder, name));
            File.WriteAllText(Path.Combine(folder, name, "keep.txt"), "user data " + name);
        }
        return folder;
    }
    static void Preserved(string folder)
    {
        foreach (string name in new[] { "servers", "configs", "plugins", "backups", "logs" })
            Assert(File.ReadAllText(Path.Combine(folder, name, "keep.txt")) == "user data " + name, "User data changed: " + name);
    }
    static NexusUpdatePlan Plan(string folder, params string[] files)
    {
        string id = Guid.NewGuid().ToString("N");
        var plan = new NexusUpdatePlan { TargetDirectory = folder, StageDirectory = Path.Combine(folder, ".nexus-updates/staging", id), BackupDirectory = Path.Combine(folder, ".nexus-updates/history", id), Version = "1.0.4.0", PreviousVersion = "1.0.3.0" };
        foreach (string name in files)
        {
            string payload = NexusUpdateEngine.Under(plan.StageDirectory, "payload/" + name);
            Directory.CreateDirectory(Path.GetDirectoryName(payload));
            File.WriteAllText(payload, "new version " + name);
            plan.Files.Add(new NexusUpdateFile { Path = name, Sha256 = NexusUpdateEngine.Hash(payload), Size = new FileInfo(payload).Length });
        }
        return plan;
    }
    static NexusUpdateRelease Release(string folder, string version = null)
    {
        return new NexusUpdateRelease { SchemaVersion = 1, Product = "Nexus Server Manager", Version = version ?? testVersion, Notes = "Test", Files = new List<NexusUpdateFile> {
            new NexusUpdateFile { Path = "NexusServerManager.exe", Size = new FileInfo(newExe).Length, Sha256 = NexusUpdateEngine.Hash(newExe), Url = "https://github.com/test/nexus/releases/download/v1.0.4/main.bin" }
        } };
    }
    static NexusUpdateCheck Inspect(NexusUpdater updater, NexusUpdateRelease release) => updater.InspectRelease(JsonConvert.SerializeObject(release), "test/nexus");
    static byte[] PackageZip(params Tuple<string,byte[]>[] files)
    {
        using(var memory=new MemoryStream())
        {
            using(var zip=new ZipArchive(memory,ZipArchiveMode.Create,true))
                foreach(var file in files) using(var output=zip.CreateEntry(file.Item1).Open()) output.Write(file.Item2,0,file.Item2.Length);
            return memory.ToArray();
        }
    }
    static NexusUpdateRelease PackageRelease(byte[] bytes)
    {
        var release=Release(""); release.SchemaVersion=2; release.Files[0].Url=null;
        release.Package=new NexusUpdatePackage { Url="https://github.com/test/nexus/releases/download/v"+testVersion+"/software.zip",Sha256=NexusUpdater.HashBytes(bytes),Size=bytes.Length };
        return release;
    }
    static int Main(string[] args)
    {
        try
        {
            if (args[0] == "--live" || args[0] == "--manifest")
            {
                string installedVersion = FileVersionInfo.GetVersionInfo(Path.Combine(Path.GetFullPath(args[1]), "NexusServerManager.exe")).FileVersion;
                var live = new NexusUpdater(Path.GetFullPath(args[1]), new Version(installedVersion));
                var check = args[0] == "--live" ? live.CheckAsync(NexusUpdateSettings.DefaultRepository, CancellationToken.None).GetAwaiter().GetResult()
                    : live.InspectRelease(File.ReadAllText(args[2]), NexusUpdateSettings.DefaultRepository);
                Assert(check.Release.Version == installedVersion && !check.IsNewer && check.ChangedFiles.Count == 0, "Published files differ from the distribution");
                Console.WriteLine("PASS " + args[0] + ": version " + installedVersion + "; all published file hashes match; no download required.");
                return 0;
            }
            testRoot = Path.GetFullPath(args[0]); newExe = Path.GetFullPath(args[1]);
            testVersion = FileVersionInfo.GetVersionInfo(newExe).FileVersion;
            Directory.CreateDirectory(testRoot);
            Test("program file allowlist and data folders", () => {
                foreach (string path in new[] { "NexusServerManager.exe", "MahApps.Metro.dll", "bin/roslyn/csc.exe" }) Assert(NexusUpdateEngine.IsProgramFile(path), path);
                foreach (string path in new[] { "servers/map.cfg", "configs/nexus-updates.json", "plugins/mod.cs", "backups/save.zip", "../NexusServerManager.exe", "bin/../map.dll", "C:/file.dll", "bin\\evil.dll", "bin/CON.dll", "bin/evil.dll.", "bin//file.dll" }) Assert(!NexusUpdateEngine.IsProgramFile(path), path);
            });
            Test("successful replacement and preserved user data", () => {
                string root = Folder(); File.WriteAllText(Path.Combine(root, "MahApps.Metro.dll"), "original");
                var plan = Plan(root, "MahApps.Metro.dll", "Nexus.ico"); NexusUpdateEngine.Apply(plan);
                Assert(File.ReadAllText(Path.Combine(root, "MahApps.Metro.dll")) == "new version MahApps.Metro.dll", "Not updated");
                Assert(File.ReadAllText(Path.Combine(plan.BackupDirectory, "original/MahApps.Metro.dll")) == "original", "Missing original");
                Preserved(root);
            });
            Test("manual restore also removes newly introduced program files", () => {
                string root = Folder(); File.WriteAllText(Path.Combine(root, "MahApps.Metro.dll"), "original");
                var plan = Plan(root, "MahApps.Metro.dll", "Nexus.ico"); NexusUpdateEngine.Apply(plan);
                var rollback = new NexusUpdater(root, new Version("1.0.4.0")).PrepareRollback(); NexusUpdateEngine.Apply(rollback);
                Assert(File.ReadAllText(Path.Combine(root, "MahApps.Metro.dll")) == "original", "Restore failed");
                Assert(!File.Exists(Path.Combine(root, "Nexus.ico")), "New file not removed"); Preserved(root);
            });
            Test("corrupt payload rejected before any replacement", () => {
                string root = Folder(); var plan = Plan(root, "MahApps.Metro.dll"); File.WriteAllText(Path.Combine(root, "MahApps.Metro.dll"), "original");
                File.AppendAllText(NexusUpdateEngine.Under(plan.StageDirectory, "payload/MahApps.Metro.dll"), "corruption");
                Reject(() => NexusUpdateEngine.Apply(plan)); Assert(File.ReadAllText(Path.Combine(root, "MahApps.Metro.dll")) == "original", "Changed on failure"); Preserved(root);
            });
            Test("locked destination rolls back earlier replacements", () => {
                string root = Folder(); File.WriteAllText(Path.Combine(root, "MahApps.Metro.dll"), "original dll"); File.WriteAllText(Path.Combine(root, "Nexus.ico"), "original icon");
                var plan = Plan(root, "MahApps.Metro.dll", "Nexus.ico");
                using (var locked = new FileStream(Path.Combine(root, "Nexus.ico"), FileMode.Open, FileAccess.Read, FileShare.Read)) Reject(() => NexusUpdateEngine.Apply(plan));
                Assert(File.ReadAllText(Path.Combine(root, "MahApps.Metro.dll")) == "original dll", "Partial update remained");
                Assert(File.ReadAllText(Path.Combine(root, "Nexus.ico")) == "original icon", "Locked file changed"); Preserved(root);
            });
            Test("plan cannot target data or paths outside staging", () => {
                string root = Folder(); var plan = Plan(root, "MahApps.Metro.dll"); plan.Files[0].Path = "configs/keep.txt"; Reject(() => NexusUpdateEngine.Apply(plan));
                plan.Files[0].Path = "MahApps.Metro.dll"; plan.StageDirectory = testRoot; Reject(() => NexusUpdateEngine.Apply(plan)); Preserved(root);
            });
            Test("incremental check skips unchanged files", () => {
                string root = Folder(); File.Copy(newExe, Path.Combine(root, "NexusServerManager.exe"));
                var updater = new NexusUpdater(root, new Version("1.0.3.0")); var check = Inspect(updater, Release(root));
                Assert(check.IsNewer && check.ChangedFiles.Count == 0 && check.DownloadSize == 0, "Unchanged file queued");
            });
            Test("new version comparison", () => {
                string root = Folder(); var updater = new NexusUpdater(root, new Version(testVersion));
                Assert(!Inspect(updater, Release(root)).IsNewer, "Same version offered"); Assert(!Inspect(updater, Release(root, "1.0.3.0")).IsNewer, "Downgrade offered");
            });
            Test("manifest refuses duplicate files and external URLs", () => {
                string root = Folder(); var updater = new NexusUpdater(root, new Version("1.0.3.0")); var release = Release(root);
                release.Files.Add(release.Files[0]); Reject(() => Inspect(updater, release)); release.Files.RemoveAt(1);
                release.Files[0].Url = "https://example.org/file.exe"; Reject(() => Inspect(updater, release));
                release.Files[0].Url = "http://github.com/test/nexus/releases/download/v1/file.exe"; Reject(() => Inspect(updater, release));
            });
            Test("manifest refuses invalid hash product version and incomplete release", () => {
                string root = Folder(); var updater = new NexusUpdater(root, new Version("1.0.3.0")); var release = Release(root);
                release.Files[0].Sha256 = "bad"; Reject(() => Inspect(updater, release)); release = Release(root); release.Product = "Other"; Reject(() => Inspect(updater, release));
                release = Release(root); release.Version = "invalid"; Reject(() => Inspect(updater, release)); release = Release(root); release.Files[0].Path = "MahApps.Metro.dll"; Reject(() => Inspect(updater, release));
            });
            Test("GitHub source persistence and default", () => {
                string root = Folder(); var updater = new NexusUpdater(root, new Version("1.0.3.0"));
                Assert(updater.LoadSettings().Repository == "ElorinDev/nexus-server-manager", "Default source");
                updater.SaveSettings(new NexusUpdateSettings { Repository = "https://github.com/test/nexus/", CheckOnStartup = false });
                Assert(updater.LoadSettings().Repository == "test/nexus" && !updater.LoadSettings().CheckOnStartup, "Settings not saved"); Preserved(root);
            });
            Test("legacy update source migrates while preserving preferences", () => {
                string root = Folder();
                File.WriteAllText(Path.Combine(root, "configs/nexus-updates.json"), "{\"Repository\":\"fabriciodba/nexus-server-manager\",\"CheckOnStartup\":false}");
                var updater = new NexusUpdater(root, new Version(testVersion)); var settings = updater.LoadSettings();
                Assert(settings.Repository == NexusUpdateSettings.DefaultRepository && !settings.CheckOnStartup, "Legacy preferences were not migrated");
                Assert(updater.LoadSettings().Repository == NexusUpdateSettings.DefaultRepository, "Migration was not saved"); Preserved(root);
            });
            Test("renamed official sources migrate without enabling startup checks", () => {
                foreach (string source in new[] { "fabriciodba/nexus-server-manager-updates", "FABRICIODBA/NEXUS-SERVER-MANAGER-UPDATES", "elorindev/nexus-server-manager", "elorindev/nexus-server-manager-updates" })
                {
                    string root = Folder();
                    File.WriteAllText(Path.Combine(root, "configs/nexus-updates.json"), JsonConvert.SerializeObject(new NexusUpdateSettings { Repository=source, CheckOnStartup=false }));
                    var updater = new NexusUpdater(root, new Version(testVersion));
                    var settings = updater.LoadSettings();
                    Assert(settings.Repository == NexusUpdateSettings.DefaultRepository && !settings.CheckOnStartup, "Rename migration failed: " + source);
                    Assert(File.ReadAllText(Path.Combine(root,"configs/nexus-updates.json")).Contains("ElorinDev/"), "Canonical source not persisted");
                    Preserved(root);
                }
            });
            Test("official channel never accepts private repository asset URLs", () => {
                string root=Folder(); var updater=new NexusUpdater(root,new Version(testVersion)); var release=Release(root);
                release.Files[0].Url="https://github.com/ElorinDev/nexus-server-manager-updates/releases/download/v1/file.bin";
                Reject(()=>updater.InspectRelease(JsonConvert.SerializeObject(release),NexusUpdateSettings.DefaultRepository));
            });
            string packagePrefix="Nexus-Server-Manager-"+Version.Parse(testVersion).ToString(3)+"/";
            byte[] programBytes=File.ReadAllBytes(newExe);
            byte[] packageBytes=PackageZip(Tuple.Create(packagePrefix+"NexusServerManager.exe",programBytes));
            Test("public package size is used for download progress",()=>{
                var check=Inspect(new NexusUpdater(Folder(),new Version("1.0.10.0")),PackageRelease(packageBytes));
                Assert(check.DownloadSize==packageBytes.Length,"Wrong package size");
            });
            Test("schema two only accepts the selected public repository ZIP",()=>{
                var updater=new NexusUpdater(Folder(),new Version("1.0.10.0"));
                foreach(string url in new[]{"http://github.com/test/nexus/releases/download/v1/software.zip","https://github.com/other/nexus/releases/download/v1/software.zip","https://github.com/test/nexus/releases/download/v1/software.zip?token=secret","https://user:password@github.com/test/nexus/releases/download/v1/software.zip","https://github.com:8443/test/nexus/releases/download/v1/software.zip"})
                {var release=PackageRelease(packageBytes);release.Package.Url=url;Reject(()=>Inspect(updater,release));}
                var missing=PackageRelease(packageBytes);missing.Package=null;Reject(()=>Inspect(updater,missing));
                var perFile=PackageRelease(packageBytes);perFile.Files[0].Url="https://example.com/private";Reject(()=>Inspect(updater,perFile));
            });
            Test("old settings fetch the public feed without contacting the private repository",()=>{
                var release=PackageRelease(packageBytes);
                release.Package.Url="https://github.com/"+NexusUpdateSettings.DefaultRepository+"/releases/download/v1/software.zip";
                Uri requested=null;
                var updater=new NexusUpdater(Folder(),new Version("1.0.10.0"),(uri,limit,progress,token)=>{requested=uri;return Task.FromResult(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(release)));});
                updater.CheckAsync("fabriciodba/nexus-server-manager-updates",CancellationToken.None).GetAwaiter().GetResult();
                Assert(requested.AbsoluteUri==NexusUpdater.PublicFeedUrl,"Private repository contacted");
            });
            Test("public ZIP stages verifies applies and preserves user data",()=>{
                string root=Folder();File.WriteAllText(Path.Combine(root,"NexusServerManager.exe"),"old program");int requests=0;
                var updater=new NexusUpdater(root,new Version("1.0.10.0"),(uri,limit,progress,token)=>{requests++;return Task.FromResult(packageBytes);});
                var plan=updater.PrepareAsync(Inspect(updater,PackageRelease(packageBytes)),null,CancellationToken.None).GetAwaiter().GetResult();
                Assert(requests==1&&File.ReadAllText(Path.Combine(root,"NexusServerManager.exe"))=="old program","Changed before apply");
                NexusUpdateEngine.Apply(plan);Assert(NexusUpdateEngine.Hash(Path.Combine(root,"NexusServerManager.exe"))==NexusUpdateEngine.Hash(newExe),"Wrong program");Preserved(root);
            });
            Test("public ZIP rejects a wrong hash or download size",()=>{
                string root=Folder();File.WriteAllText(Path.Combine(root,"NexusServerManager.exe"),"old program");
                var updater=new NexusUpdater(root,new Version("1.0.10.0"),(uri,limit,progress,token)=>Task.FromResult(packageBytes));
                var release=PackageRelease(packageBytes);release.Package.Sha256=new string('0',64);Reject(()=>updater.PrepareAsync(Inspect(updater,release),null,CancellationToken.None).GetAwaiter().GetResult());
                release=PackageRelease(packageBytes);release.Package.Size++;Reject(()=>updater.PrepareAsync(Inspect(updater,release),null,CancellationToken.None).GetAwaiter().GetResult());
                Assert(File.ReadAllText(Path.Combine(root,"NexusServerManager.exe"))=="old program","Corrupt download applied");Preserved(root);
            });
            Test("Windows ZIP separators are normalized before path validation",()=>{
                byte[] windows=PackageZip(Tuple.Create((packagePrefix+"NexusServerManager.exe").Replace('/','\\'),programBytes));
                string root=Folder();var updater=new NexusUpdater(root,new Version("1.0.10.0"),(uri,limit,progress,token)=>Task.FromResult(windows));
                var plan=updater.PrepareAsync(Inspect(updater,PackageRelease(windows)),null,CancellationToken.None).GetAwaiter().GetResult();
                Assert(plan.Files.Count==1,"Windows ZIP rejected");
            });
            Test("public ZIP rejects traversal extra paths and case duplicates",()=>{
                foreach(string extra in new[]{packagePrefix+"../outside.txt",packagePrefix+"configs/keep.txt",packagePrefix+"nexusservermanager.exe","Other/NexusServerManager.exe"})
                {
                    byte[] bad=PackageZip(Tuple.Create(packagePrefix+"NexusServerManager.exe",programBytes),Tuple.Create(extra,new byte[]{1}));
                    string root=Folder();var updater=new NexusUpdater(root,new Version("1.0.10.0"),(uri,limit,progress,token)=>Task.FromResult(bad));
                    Reject(()=>updater.PrepareAsync(Inspect(updater,PackageRelease(bad)),null,CancellationToken.None).GetAwaiter().GetResult());Preserved(root);
                }
            });
            Test("public ZIP rejects missing files and incorrect per-file hashes",()=>{
                string root=Folder();var updater=new NexusUpdater(root,new Version("1.0.10.0"),(uri,limit,progress,token)=>Task.FromResult(packageBytes));
                var release=PackageRelease(packageBytes);release.Files.Add(new NexusUpdateFile { Path="LEIA-ME.txt",Size=1,Sha256=new string('0',64) });
                Reject(()=>updater.PrepareAsync(Inspect(updater,release),null,CancellationToken.None).GetAwaiter().GetResult());
                release=PackageRelease(packageBytes);release.Files[0].Sha256=new string('0',64);
                Reject(()=>updater.PrepareAsync(Inspect(updater,release),null,CancellationToken.None).GetAwaiter().GetResult());Preserved(root);
            });
            Test("public ZIP verifies unchanged members but stages only changed files",()=>{
                string root=Folder();File.Copy(newExe,Path.Combine(root,"NexusServerManager.exe"));byte[] guide=Encoding.UTF8.GetBytes("new guide");
                byte[] bytes=PackageZip(Tuple.Create(packagePrefix+"NexusServerManager.exe",programBytes),Tuple.Create(packagePrefix+"LEIA-ME.txt",guide));
                var release=PackageRelease(bytes);release.Files.Add(new NexusUpdateFile{Path="LEIA-ME.txt",Size=guide.Length,Sha256=NexusUpdater.HashBytes(guide)});
                var updater=new NexusUpdater(root,new Version("1.0.10.0"),(uri,limit,progress,token)=>Task.FromResult(bytes));
                var plan=updater.PrepareAsync(Inspect(updater,release),null,CancellationToken.None).GetAwaiter().GetResult();
                Assert(plan.Files.Count==1&&plan.Files[0].Path=="LEIA-ME.txt","Unchanged program staged");NexusUpdateEngine.Apply(plan);Preserved(root);
            });
            Test("legacy license transport resolves to the current filename", () => {
                string root = Folder(); var updater = new NexusUpdater(root, new Version("1.0.3.0")); var release = Release(root);
                var license = new NexusUpdateFile { Path = "LICENSE-WindowsGSM.txt", Sha256 = release.Files[0].Sha256, Size = release.Files[0].Size, Url = release.Files[0].Url };
                release.Files.Add(license);
                Assert(Inspect(updater, release).Release.Files[1].Path == "LICENSE.txt", "Legacy transport filename was not mapped");
                release.Files.Add(new NexusUpdateFile { Path = "LICENSE.txt", Sha256 = license.Sha256, Size = license.Size, Url = license.Url });
                Reject(() => Inspect(updater, release));
            });
            Test("new package license can be updated and rolled back", () => {
                string root = Folder(); File.WriteAllText(Path.Combine(root, "LICENSE.txt"), "original notice");
                var plan = Plan(root, "LICENSE.txt"); NexusUpdateEngine.Apply(plan);
                Assert(File.ReadAllText(Path.Combine(root, "LICENSE.txt")) == "new version LICENSE.txt", "License not updated");
                NexusUpdateEngine.Apply(new NexusUpdater(root, new Version(testVersion)).PrepareRollback());
                Assert(File.ReadAllText(Path.Combine(root, "LICENSE.txt")) == "original notice", "License not restored");
            });
            Test("download staging verifies executable and applies update", () => {
                string root = Folder(); File.WriteAllText(Path.Combine(root, "NexusServerManager.exe"), "old program"); int requests = 0;
                var updater = new NexusUpdater(root, new Version("1.0.3.0"), (uri, length, progress, token) => { requests++; return Task.FromResult(File.ReadAllBytes(newExe)); });
                var plan = updater.PrepareAsync(Inspect(updater, Release(root)), null, CancellationToken.None).GetAwaiter().GetResult();
                Assert(File.ReadAllText(Path.Combine(root, "NexusServerManager.exe")) == "old program", "Replaced before close");
                NexusUpdateEngine.Apply(plan); Assert(NexusUpdateEngine.Hash(Path.Combine(root, "NexusServerManager.exe")) == NexusUpdateEngine.Hash(newExe) && requests == 1, "Wrong downloaded file"); Preserved(root);
            });
            Test("bad and interrupted downloads leave application untouched", () => {
                string root = Folder(); File.WriteAllText(Path.Combine(root, "NexusServerManager.exe"), "old program");
                var updater = new NexusUpdater(root, new Version("1.0.3.0"), (uri, length, progress, token) => Task.FromResult(Encoding.UTF8.GetBytes("corrupt")));
                Reject(() => updater.PrepareAsync(Inspect(updater, Release(root)), null, CancellationToken.None).GetAwaiter().GetResult());
                updater = new NexusUpdater(root, new Version("1.0.3.0"), (uri, length, progress, token) => { throw new IOException("Connection interrupted"); });
                Reject(() => updater.PrepareAsync(Inspect(updater, Release(root)), null, CancellationToken.None).GetAwaiter().GetResult());
                Assert(File.ReadAllText(Path.Combine(root, "NexusServerManager.exe")) == "old program", "Program changed"); Preserved(root);
            });
            Test("cancellation never modifies installed files", () => {
                string root = Folder(); var updater = new NexusUpdater(root, new Version("1.0.3.0"), (uri, length, progress, token) => { throw new Exception("Should not download"); });
                using (var token = new CancellationTokenSource()) { token.Cancel(); Reject(() => updater.PrepareAsync(Inspect(updater, Release(root)), null, token.Token).GetAwaiter().GetResult()); } Preserved(root);
            });
            Test("tampered backup is rejected", () => {
                string root = Folder(); File.WriteAllText(Path.Combine(root, "MahApps.Metro.dll"), "original"); var plan = Plan(root, "MahApps.Metro.dll"); NexusUpdateEngine.Apply(plan);
                File.WriteAllText(Path.Combine(plan.BackupDirectory, "original/MahApps.Metro.dll"), "tampered"); Reject(() => new NexusUpdater(root, new Version("1.0.4.0")).PrepareRollback()); Preserved(root);
            });
            Test("XML plan round trip", () => { string root = Folder(); var plan = Plan(root, "Nexus.ico"); string path = Path.Combine(plan.StageDirectory, "plan.xml"); NexusUpdateEngine.SavePlan(path, plan); NexusUpdateEngine.Validate(NexusUpdateEngine.ReadPlan(path)); });
            Console.WriteLine("All " + passed + " updater tests passed."); return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
