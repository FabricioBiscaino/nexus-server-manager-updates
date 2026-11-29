using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace WindowsGSM
{
    public class NexusUpdateSettings
    {
        public const string DefaultRepository = "ElorinDev/nexus-server-manager";
        public string Repository { get; set; } = DefaultRepository;
        public bool CheckOnStartup { get; set; } = true;
    }

    public class NexusUpdateRelease
    {
        public int SchemaVersion { get; set; }
        public string Product { get; set; }
        public string Version { get; set; }
        public string Notes { get; set; }
        public List<NexusUpdateFile> Files { get; set; }
        public NexusUpdatePackage Package { get; set; }
    }

    public class NexusUpdatePackage
    {
        public string Url { get; set; }
        public string Sha256 { get; set; }
        public long Size { get; set; }
    }

    public class NexusUpdateCheck
    {
        public NexusUpdateRelease Release { get; set; }
        public List<NexusUpdateFile> ChangedFiles { get; set; }
        public bool IsNewer { get; set; }
        public long DownloadSize => ChangedFiles.Count == 0 ? 0 : Release.Package != null ? Release.Package.Size : ChangedFiles.Sum(f => f.Size);
    }

    public sealed class NexusUpdater
    {
        public const string PublicFeedUrl = "https://raw.githubusercontent.com/ElorinDev/nexus-server-manager/main/updates/latest.json";
        public string Root { get; }
        public Version CurrentVersion { get; }
        private string SettingsPath => NexusUpdateEngine.Under(Root, "configs/nexus-updates.json");
        private static readonly HttpClient Client = CreateClient();
        private readonly Func<Uri, long, IProgress<long>, CancellationToken, Task<byte[]>> fetch;

        public NexusUpdater(string root, Version currentVersion) : this(root, currentVersion, FetchAsync) { }

        internal NexusUpdater(string root, Version currentVersion, Func<Uri, long, IProgress<long>, CancellationToken, Task<byte[]>> fetch)
        {
            Root = Path.GetFullPath(root);
            CurrentVersion = currentVersion;
            this.fetch = fetch;
        }

        private static HttpClient CreateClient()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true }) { Timeout = TimeSpan.FromMinutes(15) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("NexusServerManager/1.0");
            return client;
        }

        public NexusUpdateSettings LoadSettings()
        {
            if (!File.Exists(SettingsPath)) return new NexusUpdateSettings();
            var settings = JsonConvert.DeserializeObject<NexusUpdateSettings>(File.ReadAllText(SettingsPath)) ?? new NexusUpdateSettings();
            string migrated = CanonicalRepository(settings.Repository);
            if (!string.Equals(migrated, settings.Repository, StringComparison.Ordinal))
            {
                settings.Repository = migrated;
                SaveSettings(settings);
            }
            return settings;
        }

        public void SaveSettings(NexusUpdateSettings settings)
        {
            settings.Repository = CanonicalRepository(settings.Repository);
            NexusUpdateEngine.NoLinks(Root, SettingsPath);
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
            string temporary = SettingsPath + ".writing";
            NexusUpdateEngine.NoLinks(Root, temporary);
            File.WriteAllText(temporary, JsonConvert.SerializeObject(settings, Formatting.Indented));
            if (File.Exists(SettingsPath)) File.Replace(temporary, SettingsPath, null); else File.Move(temporary, SettingsPath);
        }

        public static string NormalizeRepository(string input)
        {
            string repository = (input ?? "").Trim().TrimEnd('/');
            const string prefix = "https://github.com/";
            if (repository.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) repository = repository.Substring(prefix.Length);
            if (!Regex.IsMatch(repository, @"^[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9_.-]+$"))
                throw new InvalidDataException("Informe o repositório no formato usuario/repositorio.");
            return repository;
        }

        private static string CanonicalRepository(string input)
        {
            string repository = NormalizeRepository(input);
            if (new[] { "fabriciodba/nexus-server-manager", "fabriciodba/nexus-server-manager-updates", "ElorinDev/nexus-server-manager-updates", NexusUpdateSettings.DefaultRepository }
                .Contains(repository, StringComparer.OrdinalIgnoreCase)) return NexusUpdateSettings.DefaultRepository;
            return repository;
        }

        public async Task<NexusUpdateCheck> CheckAsync(string repository, CancellationToken cancellation)
        {
            repository = CanonicalRepository(repository);
            var uri = new Uri(repository.Equals(NexusUpdateSettings.DefaultRepository, StringComparison.OrdinalIgnoreCase)
                ? PublicFeedUrl : "https://github.com/" + repository + "/releases/latest/download/nexus-update.json");
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(35));
                byte[] data = await fetch(uri, 2000000, null, timeout.Token);
                return await Task.Run(() => InspectRelease(System.Text.Encoding.UTF8.GetString(data).TrimStart('\uFEFF'), repository), cancellation);
            }
        }

        public NexusUpdateCheck InspectRelease(string json, string repository)
        {
            repository = CanonicalRepository(repository);
            var release = JsonConvert.DeserializeObject<NexusUpdateRelease>(json, new JsonSerializerSettings { MaxDepth = 12 });
            Version version;
            if (release == null || (release.SchemaVersion != 1 && release.SchemaVersion != 2) || release.Product != "Nexus Server Manager" || !System.Version.TryParse(release.Version, out version) ||
                release.Files == null || release.Files.Count == 0 || release.Files.Count > 1000 || (release.Notes ?? "").Length > 50000)
                throw new InvalidDataException("A publicação não contém uma atualização válida do Nexus.");
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var changed = new List<NexusUpdateFile>();
            if (release.SchemaVersion == 2)
            {
                var package = release.Package;
                Uri packageUri;
                if (package == null || package.Size <= 0 || package.Size > 134217728 || !Regex.IsMatch(package.Sha256 ?? "", "^[a-fA-F0-9]{64}$") ||
                    !Uri.TryCreate(package.Url, UriKind.Absolute, out packageUri) || packageUri.Scheme != "https" || packageUri.Host != "github.com" ||
                    !packageUri.IsDefaultPort || !string.IsNullOrEmpty(packageUri.UserInfo) || !string.IsNullOrEmpty(packageUri.Query) || !string.IsNullOrEmpty(packageUri.Fragment) ||
                    !packageUri.AbsolutePath.StartsWith("/" + repository + "/releases/download/", StringComparison.OrdinalIgnoreCase) || !packageUri.AbsolutePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Pacote público de atualização inválido.");
            }
            else if (release.Package != null) throw new InvalidDataException("Pacote não permitido neste formato de atualização.");
            foreach (var file in release.Files)
            {
                // Older clients accept the legacy filename; current installs keep the neutral filename.
                if (string.Equals(file.Path, "LICENSE-WindowsGSM.txt", StringComparison.OrdinalIgnoreCase)) file.Path = "LICENSE.txt";
                if (!NexusUpdateEngine.IsProgramFile(file.Path) || !paths.Add(file.Path) || file.Remove || file.Size <= 0 || file.Size > 536870912 ||
                    !Regex.IsMatch(file.Sha256 ?? "", "^[a-fA-F0-9]{64}$")) throw new InvalidDataException("Arquivo inválido na publicação: " + file.Path);
                if (release.SchemaVersion == 1)
                {
                    Uri uri;
                    if (!Uri.TryCreate(file.Url, UriKind.Absolute, out uri) || uri.Scheme != "https" || uri.Host != "github.com" || !string.IsNullOrEmpty(uri.UserInfo) ||
                        !uri.AbsolutePath.StartsWith("/" + repository + "/releases/download/", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("O arquivo não pertence às versões deste repositório: " + file.Path);
                }
                else if (!string.IsNullOrEmpty(file.Url)) throw new InvalidDataException("O arquivo deve vir somente do pacote público.");
                string installed = NexusUpdateEngine.Under(Root, file.Path);
                NexusUpdateEngine.NoLinks(Root, installed);
                if (!File.Exists(installed) || new FileInfo(installed).Length != file.Size || !NexusUpdateEngine.Hash(installed).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase)) changed.Add(file);
            }
            if (!paths.Contains("NexusServerManager.exe") || release.Files.Sum(f => f.Size) > (release.SchemaVersion == 2 ? 536870912L : 2147483648L)) throw new InvalidDataException("Publicação incompleta ou muito grande.");
            return new NexusUpdateCheck { Release = release, ChangedFiles = changed, IsNewer = version > CurrentVersion };
        }

        private static async Task<byte[]> FetchAsync(Uri uri, long maxLength, IProgress<long> progress, CancellationToken cancellation)
        {
            using (var response = await Client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellation))
            {
                if (response.StatusCode == HttpStatusCode.NotFound) throw new InvalidDataException("Não foi encontrada uma versão publicada com nexus-update.json nesse repositório.");
                response.EnsureSuccessStatusCode();
                if (response.RequestMessage.RequestUri.Scheme != "https") throw new InvalidDataException("A conexão da atualização precisa usar HTTPS.");
                if (response.Content.Headers.ContentLength > maxLength) throw new InvalidDataException("O arquivo excede o tamanho informado.");
                using (var input = await response.Content.ReadAsStreamAsync())
                using (var output = new MemoryStream())
                {
                    byte[] buffer = new byte[81920];
                    int count;
                    long total = 0;
                    while ((count = await input.ReadAsync(buffer, 0, buffer.Length, cancellation)) > 0)
                    {
                        total += count;
                        if (total > maxLength) throw new InvalidDataException("O arquivo excede o tamanho informado.");
                        await output.WriteAsync(buffer, 0, count, cancellation);
                        progress?.Report(total);
                    }
                    return output.ToArray();
                }
            }
        }

        public async Task<NexusUpdatePlan> PrepareAsync(NexusUpdateCheck check, IProgress<Tuple<double, string>> progress, CancellationToken cancellation)
        {
            if (!check.IsNewer) throw new InvalidOperationException("Esta versão já está instalada.");
            if (check.ChangedFiles.Count == 0) throw new InvalidOperationException("Todos os arquivos desta versão já estão instalados.");
            var plan = NewPlan(check.Release.Version);
            Directory.CreateDirectory(plan.StageDirectory);
            long completed = 0;
            if (check.Release.SchemaVersion == 2)
                await StagePackageAsync(check, plan, progress, cancellation);
            else
            foreach (var file in check.ChangedFiles)
            {
                cancellation.ThrowIfCancellationRequested();
                long previous = completed;
                var itemProgress = new Progress<long>(n => progress?.Report(Tuple.Create((previous + n) * 100.0 / check.DownloadSize, "Baixando " + file.Path)));
                byte[] bytes = await fetch(new Uri(file.Url), file.Size, itemProgress, cancellation);
                if (bytes.LongLength != file.Size) throw new InvalidDataException("Download incompleto: " + file.Path);
                string path = NexusUpdateEngine.Under(plan.StageDirectory, "payload/" + file.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                    await stream.WriteAsync(bytes, 0, bytes.Length, cancellation);
                if (!NexusUpdateEngine.Hash(path).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("A verificação de integridade falhou: " + file.Path);
                plan.Files.Add(new NexusUpdateFile { Path = file.Path, Sha256 = file.Sha256, Size = file.Size });
                completed += file.Size;
                progress?.Report(Tuple.Create(completed * 100.0 / check.DownloadSize, "Conferido: " + file.Path));
            }
            // A version in the feed must match the actual application being installed.
            var main = plan.Files.FirstOrDefault(f => f.Path.Equals("NexusServerManager.exe", StringComparison.OrdinalIgnoreCase));
            string executable = main == null ? NexusUpdateEngine.Under(Root, "NexusServerManager.exe") : NexusUpdateEngine.Under(plan.StageDirectory, "payload/" + main.Path);
            if (new Version(FileVersionInfo.GetVersionInfo(executable).FileVersion) != new Version(plan.Version))
                throw new InvalidDataException("A versão do executável não corresponde à publicação.");
            NexusUpdateEngine.Validate(plan);
            return plan;
        }

        private async Task StagePackageAsync(NexusUpdateCheck check, NexusUpdatePlan plan, IProgress<Tuple<double, string>> progress, CancellationToken cancellation)
        {
            var package = check.Release.Package;
            var packageProgress = new Progress<long>(n => progress?.Report(Tuple.Create(n * 90.0 / package.Size, "Baixando o pacote do Nexus…")));
            byte[] bytes = await fetch(new Uri(package.Url), package.Size, packageProgress, cancellation);
            if (bytes.LongLength != package.Size || !HashBytes(bytes).Equals(package.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("O pacote não corresponde ao SHA-256 da publicação.");
            cancellation.ThrowIfCancellationRequested();
            string prefix = "Nexus-Server-Manager-" + System.Version.Parse(check.Release.Version).ToString(3) + "/";
            var expected = check.Release.Files.ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);
            var changed = new HashSet<string>(check.ChangedFiles.Select(f => f.Path), StringComparer.OrdinalIgnoreCase);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var stream = new MemoryStream(bytes))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                if (zip.Entries.Count > expected.Count * 2 + 4) throw new InvalidDataException("O pacote contém arquivos inesperados.");
                foreach (var entry in zip.Entries)
                {
                    cancellation.ThrowIfCancellationRequested();
                    string name = entry.FullName.Replace('\\', '/');
                    if (name == prefix && entry.Length == 0) continue;
                    if (!name.StartsWith(prefix, StringComparison.Ordinal)) throw new InvalidDataException("Estrutura do pacote inválida.");
                    string relative = name.Substring(prefix.Length);
                    NexusUpdateFile file;
                    if (!expected.TryGetValue(relative, out file) || !seen.Add(relative) || entry.Length != file.Size)
                        throw new InvalidDataException("Arquivo inesperado, duplicado ou incompleto no pacote.");
                    string target = NexusUpdateEngine.Under(plan.StageDirectory, "payload/" + file.Path);
                    NexusUpdateEngine.NoLinks(Root, target);
                    bool stage = changed.Contains(file.Path);
                    if (stage) Directory.CreateDirectory(Path.GetDirectoryName(target));
                    using (var input = entry.Open())
                    using (var output = stage ? new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None) : null)
                    using (var hash = System.Security.Cryptography.SHA256.Create())
                    {
                        var buffer = new byte[81920];
                        long total = 0;
                        int count;
                        while ((count = await input.ReadAsync(buffer, 0, buffer.Length, cancellation)) > 0)
                        {
                            if ((total += count) > file.Size) throw new InvalidDataException("O arquivo expandido excede o tamanho informado.");
                            hash.TransformBlock(buffer, 0, count, buffer, 0);
                            if (stage) await output.WriteAsync(buffer, 0, count, cancellation);
                        }
                        hash.TransformFinalBlock(new byte[0], 0, 0);
                        if (total != file.Size || !BitConverter.ToString(hash.Hash).Replace("-", "").Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("A integridade de um arquivo do pacote falhou: " + file.Path);
                    }
                    if (stage) plan.Files.Add(new NexusUpdateFile { Path = file.Path, Sha256 = file.Sha256, Size = file.Size });
                }
            }
            if (seen.Count != expected.Count) throw new InvalidDataException("O pacote de atualização está incompleto.");
            progress?.Report(Tuple.Create(100.0, "Pacote e arquivos conferidos."));
        }

        internal static string HashBytes(byte[] bytes)
        { using (var hash = System.Security.Cryptography.SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }

        private NexusUpdatePlan NewPlan(string version)
        {
            string id = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N");
            var plan = new NexusUpdatePlan
            {
                TargetDirectory = Root, StageDirectory = NexusUpdateEngine.Under(Root, ".nexus-updates/staging/" + id),
                BackupDirectory = NexusUpdateEngine.Under(Root, ".nexus-updates/history/" + id),
                Version = version, PreviousVersion = CurrentVersion.ToString()
            };
            NexusUpdateEngine.NoLinks(Root, plan.StageDirectory);
            return plan;
        }

        public NexusUpdatePlan PreviousBackup()
        {
            string pointer = NexusUpdateEngine.Under(Root, ".nexus-updates/last-backup.txt");
            if (!File.Exists(pointer)) return null;
            string path = Path.GetFullPath(File.ReadAllText(pointer).Trim());
            string history = NexusUpdateEngine.Under(Root, ".nexus-updates/history") + "\\";
            if (!path.StartsWith(history, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Backup inválido.");
            NexusUpdateEngine.NoLinks(Root, path);
            var previous = NexusUpdateEngine.ReadPlan(Path.Combine(path, "plan.xml"));
            if (!previous.Completed || !Path.GetFullPath(previous.TargetDirectory).Equals(Root, StringComparison.OrdinalIgnoreCase) || !Path.GetFullPath(previous.BackupDirectory).Equals(path, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Backup incompleto ou de outra instalação.");
            return previous;
        }

        public NexusUpdatePlan PrepareRollback()
        {
            var previous = PreviousBackup();
            if (previous == null) throw new InvalidOperationException("Ainda não existe uma versão anterior salva pelo atualizador.");
            var plan = NewPlan(previous.PreviousVersion);
            Directory.CreateDirectory(plan.StageDirectory);
            foreach (var file in previous.Files)
            {
                if (!NexusUpdateEngine.IsProgramFile(file.Path)) throw new InvalidDataException("Arquivo inválido no backup.");
                var restore = new NexusUpdateFile { Path = file.Path, Remove = !file.Existed, Sha256 = file.OriginalHash, Size = file.OriginalSize };
                if (file.Existed)
                {
                    string original = NexusUpdateEngine.Under(previous.BackupDirectory, "original/" + file.Path);
                    NexusUpdateEngine.NoLinks(Root, original);
                    string payload = NexusUpdateEngine.Under(plan.StageDirectory, "payload/" + file.Path);
                    Directory.CreateDirectory(Path.GetDirectoryName(payload));
                    File.Copy(original, payload, false);
                }
                plan.Files.Add(restore);
            }
            NexusUpdateEngine.Validate(plan);
            return plan;
        }

        public void LaunchHelper(NexusUpdatePlan plan)
        {
            NexusUpdateEngine.Validate(plan);
            using (var current = Process.GetCurrentProcess())
            {
                plan.ParentPid = current.Id;
                plan.ParentStartTicks = current.StartTime.ToUniversalTime().Ticks;
            }
            string planPath = Path.Combine(plan.StageDirectory, "plan.xml");
            NexusUpdateEngine.SavePlan(planPath, plan);
            string helper = Path.Combine(plan.StageDirectory, "NexusUpdate.exe");
            File.Copy(Assembly.GetExecutingAssembly().Location, helper, false);
            string config = Assembly.GetExecutingAssembly().Location + ".config";
            if (File.Exists(config)) File.Copy(config, helper + ".config");
            Process.Start(new ProcessStartInfo { FileName = helper, Arguments = "--apply-update \"" + planPath + "\"", WorkingDirectory = plan.StageDirectory, UseShellExecute = true });
        }
    }
}
