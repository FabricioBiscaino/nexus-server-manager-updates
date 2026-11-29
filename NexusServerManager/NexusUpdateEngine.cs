using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml.Serialization;

namespace WindowsGSM
{
    public class NexusUpdateFile
    {
        public string Path { get; set; }
        public string Sha256 { get; set; }
        public long Size { get; set; }
        public string Url { get; set; }
        public bool Remove { get; set; }
        public bool Existed { get; set; }
        public string OriginalHash { get; set; }
        public long OriginalSize { get; set; }
    }

    public class NexusUpdatePlan
    {
        public string TargetDirectory { get; set; }
        public string StageDirectory { get; set; }
        public string BackupDirectory { get; set; }
        public string Version { get; set; }
        public string PreviousVersion { get; set; }
        public int ParentPid { get; set; }
        public long ParentStartTicks { get; set; }
        public bool Completed { get; set; }
        public List<NexusUpdateFile> Files { get; set; } = new List<NexusUpdateFile>();
    }

    // Shared by the app and the detached helper; no third-party dependencies.
    public static class NexusUpdateEngine
    {
        private static readonly HashSet<string> RootFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "NexusServerManager.exe", "NexusServerManager.exe.config", "MahApps.Metro.dll",
            "Nexus.ico", "LICENSE.txt", "LICENSE-WindowsGSM.txt", "LEIA-ME.txt", "AVISOS.txt"
        };

        public static string Hash(string path)
        {
            using (var stream = File.OpenRead(path))
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        public static bool IsProgramFile(string relative)
        {
            if (string.IsNullOrWhiteSpace(relative) || relative.Length > 220 || relative.Contains('\\')) return false;
            var parts = relative.Split('/');
            if (parts.Any(p => p == "." || p == ".." || !Regex.IsMatch(p, @"^[A-Za-z0-9_-][A-Za-z0-9_.-]*$") || p.EndsWith("."))) return false;
            if (parts.Any(p => Regex.IsMatch(p.Split('.')[0], @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$", RegexOptions.IgnoreCase))) return false;
            if (parts.Length == 1) return RootFiles.Contains(relative);
            if (!parts[0].Equals("bin", StringComparison.OrdinalIgnoreCase)) return false;
            var extension = System.IO.Path.GetExtension(relative);
            return new[] { ".dll", ".exe", ".config", ".json", ".pdb", ".rsp" }.Contains(extension, StringComparer.OrdinalIgnoreCase);
        }

        public static string Under(string root, string relative)
        {
            string prefix = System.IO.Path.GetFullPath(root).TrimEnd('\\', '/') + System.IO.Path.DirectorySeparatorChar;
            string result = System.IO.Path.GetFullPath(System.IO.Path.Combine(prefix, relative.Replace('/', System.IO.Path.DirectorySeparatorChar)));
            if (!result.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Caminho fora da pasta do Nexus.");
            return result;
        }

        public static void NoLinks(string root, string path)
        {
            string current = System.IO.Path.GetFullPath(path);
            string stop = System.IO.Path.GetFullPath(root).TrimEnd('\\', '/');
            while (current != null)
            {
                if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("A atualização não aceita atalhos de pasta ou links: " + current);
                if (current.Equals(stop, StringComparison.OrdinalIgnoreCase)) return;
                current = System.IO.Path.GetDirectoryName(current);
            }
            throw new InvalidDataException("Pasta de atualização inválida.");
        }

        public static void SavePlan(string path, NexusUpdatePlan plan)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
            string temp = path + ".writing";
            using (var file = File.Create(temp)) new XmlSerializer(typeof(NexusUpdatePlan)).Serialize(file, plan);
            if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
        }

        public static NexusUpdatePlan ReadPlan(string path)
        {
            using (var stream = File.OpenRead(path))
            using (var reader = System.Xml.XmlReader.Create(stream, new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 2000000 }))
                return (NexusUpdatePlan)new XmlSerializer(typeof(NexusUpdatePlan)).Deserialize(reader);
        }

        public static void Validate(NexusUpdatePlan plan)
        {
            Version parsed;
            if (plan == null || !System.Version.TryParse(plan.Version, out parsed) || plan.Files == null || plan.Files.Count == 0 || plan.Files.Count > 1000)
                throw new InvalidDataException("Plano de atualização inválido.");
            string stagingRoot = Under(plan.TargetDirectory, ".nexus-updates/staging");
            string historyRoot = Under(plan.TargetDirectory, ".nexus-updates/history");
            if (!System.IO.Path.GetFullPath(plan.StageDirectory).StartsWith(stagingRoot + "\\", StringComparison.OrdinalIgnoreCase) ||
                !System.IO.Path.GetFullPath(plan.BackupDirectory).StartsWith(historyRoot + "\\", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("A pasta temporária não pertence a esta instalação.");
            NoLinks(plan.TargetDirectory, plan.StageDirectory);
            NoLinks(plan.TargetDirectory, plan.BackupDirectory);
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in plan.Files)
            {
                if (!IsProgramFile(file.Path) || !paths.Add(file.Path) || (file.Path.Equals("NexusServerManager.exe", StringComparison.OrdinalIgnoreCase) && file.Remove))
                    throw new InvalidDataException("Arquivo não permitido: " + file.Path);
                string destination = Under(plan.TargetDirectory, file.Path);
                NoLinks(plan.TargetDirectory, destination);
                if (!file.Remove)
                {
                    if (file.Size <= 0 || !Regex.IsMatch(file.Sha256 ?? "", "^[a-fA-F0-9]{64}$")) throw new InvalidDataException("Integridade ausente: " + file.Path);
                    string staged = Under(plan.StageDirectory, "payload/" + file.Path);
                    NoLinks(plan.TargetDirectory, staged);
                    if (!File.Exists(staged) || new FileInfo(staged).Length != file.Size || !Hash(staged).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Arquivo incompleto ou corrompido: " + file.Path);
                }
            }
        }

        public static void Apply(NexusUpdatePlan plan)
        {
            Validate(plan);
            if (Directory.Exists(plan.BackupDirectory)) throw new IOException("Já existe um backup para esta operação.");
            Directory.CreateDirectory(plan.BackupDirectory);
            // Snapshot every original before the first replacement.
            foreach (var file in plan.Files)
            {
                string destination = Under(plan.TargetDirectory, file.Path);
                file.Existed = File.Exists(destination);
                if (!file.Existed) continue;
                file.OriginalHash = Hash(destination);
                file.OriginalSize = new FileInfo(destination).Length;
                string original = Under(plan.BackupDirectory, "original/" + file.Path);
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(original));
                File.Copy(destination, original, false);
                if (Hash(original) != file.OriginalHash) throw new IOException("Não foi possível conferir o backup de " + file.Path);
            }
            string receipt = System.IO.Path.Combine(plan.BackupDirectory, "plan.xml");
            SavePlan(receipt, plan);
            var applied = new List<NexusUpdateFile>();
            try
            {
                foreach (var file in plan.Files.OrderBy(f => f.Path.Equals("NexusServerManager.exe", StringComparison.OrdinalIgnoreCase) ? 1 : 0))
                {
                    string destination = Under(plan.TargetDirectory, file.Path);
                    NoLinks(plan.TargetDirectory, destination);
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(destination));
                    if (file.Remove)
                    {
                        if (File.Exists(destination)) File.Delete(destination);
                    }
                    else
                    {
                        string temporary = destination + ".nexus-new";
                        NoLinks(plan.TargetDirectory, temporary);
                        File.Copy(Under(plan.StageDirectory, "payload/" + file.Path), temporary, true);
                        try
                        {
                            if (File.Exists(destination)) File.Replace(temporary, destination, null);
                            else File.Move(temporary, destination);
                        }
                        finally { if (File.Exists(temporary)) File.Delete(temporary); }
                    }
                    applied.Add(file);
                }
                plan.Completed = true;
                SavePlan(receipt, plan);
                File.WriteAllText(Under(plan.TargetDirectory, ".nexus-updates/last-backup.txt"), plan.BackupDirectory);
                File.WriteAllText(Under(plan.TargetDirectory, ".nexus-updates/result.txt"), "Atualização concluída: " + plan.Version);
            }
            catch (Exception failure)
            {
                var rollbackErrors = new List<string>();
                foreach (var file in applied.AsEnumerable().Reverse())
                {
                    try
                    {
                        string destination = Under(plan.TargetDirectory, file.Path);
                        if (file.Existed) File.Copy(Under(plan.BackupDirectory, "original/" + file.Path), destination, true);
                        else if (File.Exists(destination)) File.Delete(destination);
                    }
                    catch (Exception error) { rollbackErrors.Add(error.Message); }
                }
                plan.Completed = false;
                SavePlan(receipt, plan);
                string message = rollbackErrors.Count == 0 ? "A atualização falhou. A versão anterior foi restaurada." : "A atualização falhou e exige recuperação a partir de " + plan.BackupDirectory + ": " + string.Join("; ", rollbackErrors);
                File.WriteAllText(Under(plan.TargetDirectory, ".nexus-updates/result.txt"), message + "\n" + failure.Message);
                throw new IOException(message, failure);
            }
        }

        public static int RunHelper(string planPath)
        {
            NexusUpdatePlan plan = null;
            try
            {
                plan = ReadPlan(planPath);
                Validate(plan);
                if (plan.ParentPid > 0)
                {
                    try
                    {
                        using (var parent = Process.GetProcessById(plan.ParentPid))
                        {
                            if (parent.StartTime.ToUniversalTime().Ticks != plan.ParentStartTicks) throw new IOException("O processo do Nexus mudou. Abra o programa e tente novamente.");
                            if (!parent.WaitForExit(90000)) throw new IOException("O Nexus ainda está aberto. A atualização foi cancelada.");
                        }
                    }
                    catch (ArgumentException) { /* The parent already exited. */ }
                }
                using (var mutex = new Mutex(false, "Local\\NexusUpdate-" + HashText(plan.TargetDirectory.ToLowerInvariant())))
                {
                    if (!mutex.WaitOne(0)) throw new IOException("Outra atualização está em andamento.");
                    try { Apply(plan); } finally { mutex.ReleaseMutex(); }
                }
                StartNexus(plan.TargetDirectory);
                return 0;
            }
            catch (Exception error)
            {
                System.Windows.MessageBox.Show(error.Message, "Atualização do Nexus", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
                if (plan != null && File.Exists(Under(plan.TargetDirectory, "NexusServerManager.exe")))
                    try { StartNexus(plan.TargetDirectory); } catch { }
                return 1;
            }
        }

        private static string HashText(string value)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(value))).Replace("-", "");
        }

        private static void StartNexus(string folder)
        {
            Process.Start(new ProcessStartInfo { FileName = Under(folder, "NexusServerManager.exe"), WorkingDirectory = folder, UseShellExecute = true });
        }
    }
}
