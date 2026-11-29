// Public plugin SDK for Nexus. Legacy types remain in the host for existing plugins.
namespace Nexus
{
    public class Plugin : WindowsGSM.Functions.Plugin { }

    public sealed class ServerConfig
    {
        internal WindowsGSM.Functions.ServerConfig Legacy { get; private set; }
        public ServerConfig(string serverId) : this(new WindowsGSM.Functions.ServerConfig(serverId)) { }
        private ServerConfig(WindowsGSM.Functions.ServerConfig config) { Legacy = config; }
        internal static ServerConfig Wrap(WindowsGSM.Functions.ServerConfig config)
        { return config == null ? null : new ServerConfig(config); }
        public string ServerID { get { return Legacy.ServerID; } set { Legacy.ServerID = value; } }
        public string ServerGame { get { return Legacy.ServerGame; } set { Legacy.ServerGame = value; } }
        public string ServerName { get { return Legacy.ServerName; } set { Legacy.ServerName = value; } }
        public string ServerIP { get { return Legacy.ServerIP; } set { Legacy.ServerIP = value; } }
        public string ServerPort { get { return Legacy.ServerPort; } set { Legacy.ServerPort = value; } }
        public string ServerQueryPort { get { return Legacy.ServerQueryPort; } set { Legacy.ServerQueryPort = value; } }
        public string ServerMap { get { return Legacy.ServerMap; } set { Legacy.ServerMap = value; } }
        public string ServerMaxPlayer { get { return Legacy.ServerMaxPlayer; } set { Legacy.ServerMaxPlayer = value; } }
        public string ServerGSLT { get { return Legacy.ServerGSLT; } set { Legacy.ServerGSLT = value; } }
        public string ServerParam { get { return Legacy.ServerParam; } set { Legacy.ServerParam = value; } }
        public bool AutoRestart { get { return Legacy.AutoRestart; } set { Legacy.AutoRestart = value; } }
        public bool AutoStart { get { return Legacy.AutoStart; } set { Legacy.AutoStart = value; } }
        public bool AutoUpdate { get { return Legacy.AutoUpdate; } set { Legacy.AutoUpdate = value; } }
        public bool UpdateOnStart { get { return Legacy.UpdateOnStart; } set { Legacy.UpdateOnStart = value; } }
        public bool BackupOnStart { get { return Legacy.BackupOnStart; } set { Legacy.BackupOnStart = value; } }
        public bool DiscordAlert { get { return Legacy.DiscordAlert; } set { Legacy.DiscordAlert = value; } }
        public string DiscordMessage { get { return Legacy.DiscordMessage; } set { Legacy.DiscordMessage = value; } }
        public string DiscordWebhook { get { return Legacy.DiscordWebhook; } set { Legacy.DiscordWebhook = value; } }
        public bool RestartCrontab { get { return Legacy.RestartCrontab; } set { Legacy.RestartCrontab = value; } }
        public string CrontabFormat { get { return Legacy.CrontabFormat; } set { Legacy.CrontabFormat = value; } }
        public bool EmbedConsole { get { return Legacy.EmbedConsole; } set { Legacy.EmbedConsole = value; } }
        public bool AutoStartAlert { get { return Legacy.AutoStartAlert; } set { Legacy.AutoStartAlert = value; } }
        public bool AutoRestartAlert { get { return Legacy.AutoRestartAlert; } set { Legacy.AutoRestartAlert = value; } }
        public bool AutoUpdateAlert { get { return Legacy.AutoUpdateAlert; } set { Legacy.AutoUpdateAlert = value; } }
        public bool RestartCrontabAlert { get { return Legacy.RestartCrontabAlert; } set { Legacy.RestartCrontabAlert = value; } }
        public bool CrashAlert { get { return Legacy.CrashAlert; } set { Legacy.CrashAlert = value; } }
        public string CPUPriority { get { return Legacy.CPUPriority; } set { Legacy.CPUPriority = value; } }
        public string CPUAffinity { get { return Legacy.CPUAffinity; } set { Legacy.CPUAffinity = value; } }
        public bool AutoScroll { get { return Legacy.AutoScroll; } set { Legacy.AutoScroll = value; } }
    }

    public static class ServerPath
    {
        public static string GetServerFiles(string serverId, string path1 = "", string path2 = "", string path3 = "")
        { return WindowsGSM.Functions.ServerPath.GetServersServerFiles(serverId, path1, path2, path3); }
        public static string GetServerConfigs(string serverId, string path1 = "", string path2 = "")
        { return WindowsGSM.Functions.ServerPath.GetServersConfigs(serverId, path1, path2); }
        public static string GetServerCache(string serverId, string path1 = "", string path2 = "")
        { return WindowsGSM.Functions.ServerPath.GetServersCache(serverId, path1, path2); }
        public static string GetBackups(string serverId)
        { return WindowsGSM.Functions.ServerPath.GetBackups(serverId); }
        public static string GetPlugins(string path1 = "", string path2 = "", string path3 = "")
        { return WindowsGSM.Functions.ServerPath.GetPlugins(path1, path2, path3); }
        public static string GetLogs(string path1 = "", string path2 = "", string path3 = "")
        { return WindowsGSM.Functions.ServerPath.GetLogs(path1, path2, path3); }
    }

    public class ServerConsole : WindowsGSM.Functions.ServerConsole
    {
        public ServerConsole(string serverId) : base(serverId) { }
        public ServerConsole(int serverId) : base(serverId) { }
    }
}

namespace Nexus.Engine
{
    public class SteamCmdAgent : WindowsGSM.GameServer.Engine.SteamCMDAgent
    {
        public SteamCmdAgent(Nexus.ServerConfig data) : base(data == null ? null : data.Legacy) { }
    }
}