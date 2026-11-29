using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using WindowsGSM;
class PublicChannelTest
{
    static int Main(string[] args)
    {
        try
        {
            string root=Path.GetFullPath(args[0]);
            if(Directory.Exists(root))throw new Exception("Use a fresh isolated folder.");
            Directory.CreateDirectory(root);
            foreach(string name in new[]{"NexusServerManager.exe","NexusServerManager.exe.config"})File.Copy(Path.Combine(args[1],name),Path.Combine(root,name));
            foreach(string name in new[]{"servers","configs","plugins","backups","logs"})
            {Directory.CreateDirectory(Path.Combine(root,name));File.WriteAllText(Path.Combine(root,name,"keep.txt"),"preserved "+name);}
            File.WriteAllText(Path.Combine(root,"configs/nexus-updates.json"),"{\"Repository\":\"ElorinDev/nexus-server-manager-updates\",\"CheckOnStartup\":false}");
            var updater=new NexusUpdater(root,new Version(1,0,10,0));var settings=updater.LoadSettings();
            if(settings.Repository!=NexusUpdateSettings.DefaultRepository||settings.CheckOnStartup)throw new Exception("Preferences not migrated.");
            var check=updater.CheckAsync(settings.Repository,CancellationToken.None).GetAwaiter().GetResult();
            if(check.Release.SchemaVersion!=2||check.Release.Version!="1.0.11.0"||!check.IsNewer)throw new Exception("Wrong public feed.");
            var plan=updater.PrepareAsync(check,null,CancellationToken.None).GetAwaiter().GetResult();
            NexusUpdateEngine.Apply(plan);
            if(FileVersionInfo.GetVersionInfo(Path.Combine(root,"NexusServerManager.exe")).FileVersion!="1.0.11.0")throw new Exception("Wrong installed version.");
            var installed=new NexusUpdater(root,new Version(1,0,11,0));var current=installed.CheckAsync(settings.Repository,CancellationToken.None).GetAwaiter().GetResult();
            if(current.IsNewer||current.ChangedFiles.Count!=0||current.DownloadSize!=0)throw new Exception("Installed files differ from public feed.");
            Console.WriteLine("PASS public channel: anonymous feed and ZIP -> verified install 1.0.10 to 1.0.11; current version recognized.");
            NexusUpdateEngine.Apply(installed.PrepareRollback());
            if(FileVersionInfo.GetVersionInfo(Path.Combine(root,"NexusServerManager.exe")).FileVersion!="1.0.10.0")throw new Exception("Rollback failed.");
            foreach(string name in new[]{"servers","configs","plugins","backups","logs"})if(File.ReadAllText(Path.Combine(root,name,"keep.txt"))!="preserved "+name)throw new Exception("Data changed.");
            if(installed.LoadSettings().CheckOnStartup)throw new Exception("Preference changed.");
            Console.WriteLine("PASS rollback: original program restored; worlds, settings, plugins, backups, logs and startup preference preserved.");
            return 0;
        }
        catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
