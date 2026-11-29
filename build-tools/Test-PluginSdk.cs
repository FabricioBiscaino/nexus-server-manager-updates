using System;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading.Tasks;
using Legacy = WindowsGSM.Functions;

class PluginSdkTests
{
    static int passed;
    static object manager;
    static Type managerType;
    static string root;
    static void Check(bool condition, string name) { if(!condition)throw new Exception(name);passed++;Console.WriteLine("PASS "+name); }
    static Legacy.PluginMetadata Load(string name,string source)
    {
        string path=Path.Combine(root,name+".cs");File.WriteAllText(path,source);
        return ((Task<Legacy.PluginMetadata>)managerType.GetMethod("LoadPlugin").Invoke(manager,new object[]{path,false})).GetAwaiter().GetResult();
    }
    static int Main(string[] args)
    {
        try
        {
            var host=typeof(WindowsGSM.Program).Assembly;
            var resolver=host.GetType("WindowsGSM.Program").GetMethod("ResolveEmbeddedAssembly",BindingFlags.NonPublic|BindingFlags.Static);
            AppDomain.CurrentDomain.AssemblyResolve+=(ResolveEventHandler)Delegate.CreateDelegate(typeof(ResolveEventHandler),resolver);
            return Run(args,host);
        }
        catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
    static int Run(string[] args,Assembly host)
    {
        root=Path.GetFullPath(args[0]);Directory.CreateDirectory(root);
        managerType=host.GetType("WindowsGSM.Functions.PluginManagement",true);
        manager=Activator.CreateInstance(managerType,true);
        var modern=Load("ModernFixture",@"using Nexus; using Nexus.Engine; namespace Nexus.Plugins { public class ModernFixture : SteamCmdAgent { public Plugin Plugin=new Plugin {name=""Nexus.ModernFixture"",version=""1.0.0""}; public string FullName=""Fixture""; public ModernFixture(ServerConfig data):base(data){if(data!=null)data.ServerName=""adapted"";} } }");
        Check(modern.IsLoaded&&modern.Type.FullName=="Nexus.Plugins.ModernFixture","new SDK compiles and loads through the actual plugin loader");
        Check(modern.Plugin.name=="Nexus.ModernFixture","Nexus plugin metadata is accepted by the host");
        var legacy=Load("LegacyFixture",@"using WindowsGSM.Functions; namespace WindowsGSM.Plugins { public class LegacyFixture { public Plugin Plugin=new Plugin(); public string FullName=""Fixture""; public ServerConfig Data; public LegacyFixture(ServerConfig data){Data=data;} } }");
        Check(legacy.IsLoaded&&legacy.Type.FullName=="WindowsGSM.Plugins.LegacyFixture","legacy namespace still loads");
        var namespaceOnly=Load("NamespaceOnly",@"using WindowsGSM.Functions; namespace Nexus.Plugins { public class NamespaceOnly { public Plugin Plugin=new Plugin(); public string FullName=""Fixture""; public NamespaceOnly(ServerConfig data){} } }");
        Check(namespaceOnly.IsLoaded,"namespace-only migration keeps old SDK references working");
        var dual=Load("Dual",@"namespace Nexus.Plugins {public class Dual {public Nexus.Plugin Plugin=new Nexus.Plugin();public string FullName=""Modern"";public Dual(Nexus.ServerConfig d){}}} namespace WindowsGSM.Plugins {public class Dual {public WindowsGSM.Functions.Plugin Plugin=new WindowsGSM.Functions.Plugin();public string FullName=""Old"";public Dual(WindowsGSM.Functions.ServerConfig d){}}}");
        Check(dual.IsLoaded&&dual.Type.Namespace=="Nexus.Plugins","Nexus namespace has priority when both forms exist");
        var config=(Legacy.ServerConfig)FormatterServices.GetUninitializedObject(typeof(Legacy.ServerConfig));
        config.ServerName="original";
        managerType.GetMethod("GetPluginClass").Invoke(null,new object[]{modern,config});
        Check(config.ServerName=="adapted","modern constructor receives a live configuration adapter");
        var oldInstance=managerType.GetMethod("GetPluginClass").Invoke(null,new object[]{legacy,config});
        Check(object.ReferenceEquals(legacy.Type.GetField("Data").GetValue(oldInstance),config),"legacy constructor retains the original configuration object");
        var wrap=typeof(Nexus.ServerConfig).GetMethod("Wrap",BindingFlags.NonPublic|BindingFlags.Static);
        var adapter=(Nexus.ServerConfig)wrap.Invoke(null,new object[]{config});
        foreach(var field in typeof(Legacy.ServerConfig).GetFields(BindingFlags.Instance|BindingFlags.Public))
        {
            var property=typeof(Nexus.ServerConfig).GetProperty(field.Name);
            if(property==null||property.PropertyType!=field.FieldType)throw new Exception("Missing SDK field: "+field.Name);
            object first=field.FieldType==typeof(bool)?(object)true:"first";
            object second=field.FieldType==typeof(bool)?(object)false:"second";
            field.SetValue(config,first);
            if(!object.Equals(property.GetValue(adapter,null),first))throw new Exception("Read adapter failed: "+field.Name);
            property.SetValue(adapter,second,null);
            if(!object.Equals(field.GetValue(config),second))throw new Exception("Write adapter failed: "+field.Name);
        }
        Check(true,"all configuration fields forward reads and writes without copying user data");
        Check(wrap.Invoke(null,new object[]{null})==null,"metadata loading preserves null configuration");
        var wrong=Load("Wrong",@"namespace Other { public class Wrong {} }");
        Check(!wrong.IsLoaded&&wrong.Error.Contains("Nexus.Plugins.Wrong"),"missing namespace reports the new format clearly");
        var badCtor=Load("BadCtor",@"namespace Nexus.Plugins {public class BadCtor {public BadCtor(){}}}");
        Check(!badCtor.IsLoaded,"unsupported constructor is rejected without breaking other plugins");
        string generated=File.ReadAllText(args[1]);
        var generatedPlugin=Load("MeuJogo",generated);
        Check(!generated.Contains("WindowsGSM")&&generatedPlugin.IsLoaded&&generatedPlugin.Type.Namespace=="Nexus.Plugins","generated template uses only Nexus SDK names and loads");
        var instance=managerType.GetMethod("GetPluginClass").Invoke(null,new object[]{generatedPlugin,null});
        var install=generatedPlugin.Type.GetMethod("Install",BindingFlags.Instance|BindingFlags.Public|BindingFlags.DeclaredOnly);
        var result=((Task<System.Diagnostics.Process>)install.Invoke(instance,new object[0])).GetAwaiter().GetResult();
        Check(result==null&&((string)generatedPlugin.Type.GetProperty("Error").GetValue(instance,null)).Contains("steamAppId"),"generated template still blocks placeholder App ID before downloading");
        var dragon=Load("RSDragonwilds",File.ReadAllText(args[2]));
        Check(dragon.IsLoaded&&dragon.Type.Namespace=="WindowsGSM.Plugins","existing Dragonwilds catalog plugin loads unchanged");
        Console.WriteLine("RESULT: "+passed+" SDK checks passed.");return 0;
    }
}
