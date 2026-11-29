using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace WindowsGSM
{
    public class NexusPluginEntry
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Version { get; set; }
        public string MinimumNexusVersion { get; set; }
        public string EntryPoint { get; set; }
        public string Description { get; set; }
        public string Notes { get; set; }
        public string Package { get; set; }
        public string Sha256 { get; set; }
        public long Size { get; set; }
        public string Author { get; set; }
        public string Source { get; set; }
        public string License { get; set; }
    }
    public class NexusPluginManifest
    {
        public int SchemaVersion { get; set; }
        public List<NexusPluginEntry> Plugins { get; set; }
    }
    public class NexusPluginReceipt
    {
        public string Id { get; set; }
        public string Version { get; set; }
        public string SourceSha256 { get; set; }
    }
    public sealed class NexusPluginCatalog
    {
        public const string Repository = "ElorinDev/nexus-server-manager";
        public const string BaseUrl = "https://raw.githubusercontent.com/" + Repository + "/main/plugins/";
        public const string CatalogUrl = BaseUrl + "catalog.json";
        private static readonly HttpClient Client = CreateClient();
        private readonly Func<Uri, long, CancellationToken, Task<byte[]>> fetch;
        private readonly string root;
        private readonly Version currentVersion;
        public NexusPluginCatalog(string root, Version version) : this(root, version, FetchAsync) { }
        internal NexusPluginCatalog(string root, Version version, Func<Uri, long, CancellationToken, Task<byte[]>> fetch)
        { this.root = Path.GetFullPath(root); currentVersion = version; this.fetch = fetch; }
        private static HttpClient CreateClient()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(45) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("NexusPluginCatalog/1.0");
            return client;
        }
        private static async Task<byte[]> FetchAsync(Uri uri, long limit, CancellationToken token)
        {
            using (var response = await Client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token))
            {
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("Download maior que o permitido.");
                using (var stream = await response.Content.ReadAsStreamAsync())
                using (var output = new MemoryStream())
                {
                    var buffer = new byte[32768];
                    int count;
                    while ((count = await stream.ReadAsync(buffer, 0, buffer.Length, token)) > 0)
                    {
                        if (output.Length + count > limit) throw new InvalidDataException("Download maior que o permitido.");
                        output.Write(buffer, 0, count);
                    }
                    return output.ToArray();
                }
            }
        }
        public async Task<List<NexusPluginEntry>> LoadAsync(CancellationToken token)
        {
            byte[] bytes = await fetch(new Uri(CatalogUrl), 1000000, token);
            token.ThrowIfCancellationRequested();
            return Parse(Encoding.UTF8.GetString(bytes));
        }
        public List<NexusPluginEntry> Parse(string json)
        {
            if (json == null || json.Length > 1000000) throw new InvalidDataException("Catálogo inválido.");
            var manifest = JsonConvert.DeserializeObject<NexusPluginManifest>(json, new JsonSerializerSettings { MaxDepth = 12 });
            if (manifest == null || manifest.SchemaVersion != 1 || manifest.Plugins == null || manifest.Plugins.Count > 500)
                throw new InvalidDataException("Formato de catálogo não suportado.");
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in manifest.Plugins)
            {
                Validate(entry);
                if (!ids.Add(entry.Id) || !names.Add(entry.EntryPoint)) throw new InvalidDataException("Plugin duplicado no catálogo.");
            }
            return manifest.Plugins.OrderBy(p => p.Name).ToList();
        }
        private static void Validate(NexusPluginEntry entry)
        {
            Version version, minimum;
            if (entry == null || !Regex.IsMatch(entry.Id ?? "", @"^[a-z][a-z0-9-]{0,63}$") ||
                !Regex.IsMatch(entry.EntryPoint ?? "", @"^[A-Za-z][A-Za-z0-9_]{0,63}$") ||
                !Regex.IsMatch(entry.Version ?? "", @"^[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}(\.[0-9]{1,5})?$") ||
                !System.Version.TryParse(entry.Version, out version) || !System.Version.TryParse(entry.MinimumNexusVersion, out minimum) ||
                string.IsNullOrWhiteSpace(entry.Name) || entry.Name.Length > 150 || (entry.Description ?? "").Length > 2000 ||
                (entry.Notes ?? "").Length > 10000 || !Regex.IsMatch(entry.Sha256 ?? "", @"^[a-fA-F0-9]{64}$") ||
                entry.Size < 1 || entry.Size > 10000000 || entry.Package != "packages/" + entry.Id + "/" + entry.Version + ".zip")
                throw new InvalidDataException("Entrada inválida no catálogo de plugins.");
        }
        private string Folder(NexusPluginEntry entry) => NexusUpdateEngine.Under(root, "plugins/" + entry.EntryPoint + ".cs");
        private string SourceFile(NexusPluginEntry entry) => Path.Combine(Folder(entry), entry.EntryPoint + ".cs");
        public bool Compatible(NexusPluginEntry entry) => currentVersion >= System.Version.Parse(entry.MinimumNexusVersion);
        public NexusPluginReceipt Installed(NexusPluginEntry entry)
        {
            Validate(entry);
            string source = SourceFile(entry);
            NexusUpdateEngine.NoLinks(root, source);
            if (!File.Exists(source)) return null;
            string receipt = Path.Combine(Folder(entry), ".nexus-catalog.json");
            NexusUpdateEngine.NoLinks(root, receipt);
            try
            {
                if (!File.Exists(receipt) || new FileInfo(receipt).Length > 8192) return new NexusPluginReceipt();
                var value = JsonConvert.DeserializeObject<NexusPluginReceipt>(File.ReadAllText(receipt));
                Version parsed;
                if (value == null || value.Id != entry.Id || !System.Version.TryParse(value.Version, out parsed)) return new NexusPluginReceipt();
                if (!string.Equals(Hash(File.ReadAllBytes(source)), value.SourceSha256, StringComparison.OrdinalIgnoreCase))
                    return new NexusPluginReceipt();
                return value;
            }
            catch (JsonException) { return new NexusPluginReceipt(); }
        }
        public bool HasUpdate(NexusPluginEntry entry)
        {
            var installed = Installed(entry);
            return Compatible(entry) && installed != null && installed.Version != null && System.Version.Parse(installed.Version) < System.Version.Parse(entry.Version);
        }
        public string Status(NexusPluginEntry entry)
        {
            if (!Compatible(entry)) return "Requer Nexus " + entry.MinimumNexusVersion;
            var installed = Installed(entry);
            if (installed == null) return "Não instalado";
            if (installed.Version == null) return "Instalado manualmente ou modificado";
            return System.Version.Parse(installed.Version) < System.Version.Parse(entry.Version) ? "Atualização disponível · " + installed.Version : "Instalado · " + installed.Version;
        }
        internal static string Hash(byte[] bytes)
        { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
        private void CopyExisting(string from, string to)
        {
            NexusUpdateEngine.NoLinks(root, from);
            Directory.CreateDirectory(to);
            foreach (var file in Directory.GetFiles(from))
            {
                NexusUpdateEngine.NoLinks(root, file);
                File.Copy(file, Path.Combine(to, Path.GetFileName(file)), true);
            }
            foreach (var directory in Directory.GetDirectories(from)) CopyExisting(directory, Path.Combine(to, Path.GetFileName(directory)));
        }
        public async Task InstallAsync(NexusPluginEntry entry, Func<bool> canInstall, Func<string, Task<string>> validatePlugin, CancellationToken token)
        {
            Validate(entry);
            if (!Compatible(entry)) throw new InvalidOperationException("Atualize o Nexus antes de instalar este plugin.");
            if (!canInstall()) throw new InvalidOperationException("Pare os servidores e aguarde as tarefas antes de alterar os plugins.");
            byte[] package = await fetch(new Uri(BaseUrl + entry.Package), 10000000, token);
            if (package.LongLength != entry.Size || !Hash(package).Equals(entry.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("O pacote não corresponde ao SHA-256 do catálogo.");
            token.ThrowIfCancellationRequested();
            string transaction = NexusUpdateEngine.Under(root, ".nexus-plugins/staging/" + Guid.NewGuid().ToString("N"));
            string staged = Path.Combine(transaction, entry.EntryPoint + ".cs");
            string destination = Folder(entry);
            string backup = NexusUpdateEngine.Under(root, ".nexus-plugins/history/" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N") + "/" + entry.EntryPoint + ".cs");
            NexusUpdateEngine.NoLinks(root, staged);
            NexusUpdateEngine.NoLinks(root, destination);
            Directory.CreateDirectory(staged);
            bool backedUp = false;
            try
            {
                if (Directory.Exists(destination)) CopyExisting(destination, staged);
                using (var stream = new MemoryStream(package))
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    if (zip.Entries.Count == 0 || zip.Entries.Count > 64) throw new InvalidDataException("Quantidade de arquivos inválida.");
                    long expanded = 0;
                    bool hasCode = false, hasLicense = false;
                    var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var file in zip.Entries)
                    {
                        token.ThrowIfCancellationRequested();
                        string prefix = entry.EntryPoint + ".cs/";
                        string name = file.FullName;
                        if (!name.StartsWith(prefix, StringComparison.Ordinal)) throw new InvalidDataException("Estrutura de plugin inválida.");
                        string leaf = name.Substring(prefix.Length);
                        if (leaf.Length == 0 && file.Length == 0) continue;
                        if (!Regex.IsMatch(leaf, @"^[A-Za-z0-9][A-Za-z0-9_.-]{0,119}$") || leaf.EndsWith(".") || !paths.Add(leaf) ||
                            Regex.IsMatch(leaf.Split('.')[0], @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$", RegexOptions.IgnoreCase) ||
                            file.Length > 16000000 || (expanded += file.Length) > 32000000)
                            throw new InvalidDataException("Caminho ou tamanho de arquivo inválido no pacote.");
                        string extension = Path.GetExtension(leaf).ToLowerInvariant();
                        if (!(new[] { ".cs", ".png", ".jpg", ".jpeg", ".ico", ".txt", ".md", ".json", "" }).Contains(extension) ||
                            (extension == ".cs" && leaf != entry.EntryPoint + ".cs")) throw new InvalidDataException("Arquivo não permitido no plugin.");
                        if (leaf.Equals("LICENSE.txt", StringComparison.OrdinalIgnoreCase)) hasLicense = true;
                        if (leaf == entry.EntryPoint + ".cs") hasCode = true;
                        string target = Path.Combine(staged, leaf);
                        using (var input = file.Open())
                        using (var output = new FileStream(target, FileMode.Create, FileAccess.Write))
                        {
                            var buffer = new byte[32768];
                            long written = 0;
                            int read;
                            while ((read = await input.ReadAsync(buffer, 0, buffer.Length, token)) > 0)
                            { if ((written += read) > file.Length) throw new InvalidDataException("Tamanho expandido inválido."); output.Write(buffer, 0, read); }
                            if (written != file.Length) throw new InvalidDataException("Arquivo incompleto.");
                        }
                    }
                    if (!hasCode || !hasLicense) throw new InvalidDataException("O pacote deve conter o código e LICENSE.txt.");
                }
                string stagedSource = Path.Combine(staged, entry.EntryPoint + ".cs");
                string validationError = await validatePlugin(stagedSource);
                if (validationError != null) throw new InvalidDataException("O plugin não pôde ser carregado: " + validationError);
                token.ThrowIfCancellationRequested();
                File.WriteAllText(Path.Combine(staged, ".nexus-catalog.json"), JsonConvert.SerializeObject(new NexusPluginReceipt { Id = entry.Id, Version = entry.Version, SourceSha256 = Hash(File.ReadAllBytes(stagedSource)) }, Formatting.Indented));
                if (!canInstall()) throw new InvalidOperationException("Um servidor ou tarefa foi iniciado. Aguarde antes de instalar o plugin.");
                NexusUpdateEngine.NoLinks(root, destination);
                NexusUpdateEngine.NoLinks(root, backup);
                if (Directory.Exists(destination))
                { Directory.CreateDirectory(Path.GetDirectoryName(backup)); Directory.Move(destination, backup); backedUp = true; }
                try { Directory.CreateDirectory(Path.GetDirectoryName(destination)); Directory.Move(staged, destination); }
                catch { if (backedUp) Directory.Move(backup, destination); throw; }
            }
            finally
            {
                // A staging failure must never remove the installed plugin or the preserved history.
                NexusUpdateEngine.NoLinks(root, transaction);
                if (Directory.Exists(transaction)) Directory.Delete(transaction, true);
            }
        }
    }
}
