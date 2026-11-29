using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using WindowsGSM.Functions;

namespace WindowsGSM
{
    public class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            // Register before JIT-compiling code that uses packaged dependencies.
            AppDomain.CurrentDomain.AssemblyResolve += ResolveEmbeddedAssembly;
            Run(args);
        }

        private static Assembly ResolveEmbeddedAssembly(object sender, ResolveEventArgs args)
        {
            string resourceName = typeof(Program).Namespace + ".ReferencesEx." + new AssemblyName(args.Name).Name + ".dll";
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
            {
                if (stream == null) return null;
                var data = new byte[stream.Length];
                int offset = 0;
                while (offset < data.Length)
                {
                    int count = stream.Read(data, offset, data.Length - offset);
                    if (count == 0) throw new EndOfStreamException(resourceName);
                    offset += count;
                }
                return Assembly.Load(data);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Run(string[] args)
        {
            if (args.Length == 2 && args[0] == "--apply-update")
            {
                Environment.ExitCode = NexusUpdateEngine.RunHelper(args[1]);
                return;
            }
            EnsureLicenseFiles(Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName));
            // Due to a weird error, MahApps.Metro.dll cannot be embed inside WindowsGSM.exe,
            // therefore, MahApps.Metro.dll is stored in Resources, and copy the file to the WindowsGSM directory.
            string mahAppPath = Path.Combine(Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName), "MahApps.Metro.dll");
            if (!File.Exists(mahAppPath) || new FileInfo(mahAppPath).Length != 3425392) // Latest MahApps.Metro.dll byte size is 3425392
            {
                File.WriteAllBytes(mahAppPath, Properties.Resources.MahApps_Metro);
            }

            string roslynBase = Path.Combine(Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName), ServerPath.FolderName.Bin);
            Directory.CreateDirectory(roslynBase);
            if (!Directory.Exists(Path.Combine(roslynBase, "roslyn")))
            {
                string roslynZipPath = Path.Combine(roslynBase, "roslyn.zip");
                if (!File.Exists(roslynZipPath) || new FileInfo(roslynZipPath).Length != 7529158) // Latest roslyn.zip byte size is 7529158
                {
                    File.WriteAllBytes(roslynZipPath, Properties.Resources.roslyn);
                    ZipFile.ExtractToDirectory(roslynZipPath, roslynBase);
                    File.Delete(roslynZipPath);
                }
            }

            string ntsJsonPath = Path.Combine(Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName), ServerPath.FolderName.Bin, "Newtonsoft.Json.dll");
            if (!File.Exists(ntsJsonPath) || new FileInfo(ntsJsonPath).Length != 700336) // Latest Newtonsoft.Json.dll byte size is 700336
            {
                File.WriteAllBytes(ntsJsonPath, Properties.Resources.Newtonsoft_Json);
            }

            App.Main();
        }

        private static void EnsureLicenseFiles(string folder)
        {
            string text;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("WindowsGSM.Licensing.LICENSE.txt"))
            using (var reader = new StreamReader(stream)) text = reader.ReadToEnd();
            string current = Path.Combine(folder, "LICENSE.txt");
            if (!File.Exists(current)) File.WriteAllText(current, text);
            string legacy = Path.Combine(folder, "LICENSE-WindowsGSM.txt");
            // Archive only a redundant copy of our own notice, never an unknown/custom file.
            if (File.Exists(legacy) && File.ReadAllText(legacy) == text)
            {
                string history = Path.Combine(folder, ".nexus-updates", "legacy");
                Directory.CreateDirectory(history);
                File.Move(legacy, Path.Combine(history, "LICENSE-previous-format-" + Guid.NewGuid().ToString("N") + ".txt"));
            }
        }
    }
}
