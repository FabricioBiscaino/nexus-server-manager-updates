using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace WindowsGSM
{
    public partial class MainWindow
    {
        private NexusUpdater nexusUpdater;
        private NexusUpdater AppUpdater => nexusUpdater ?? (nexusUpdater = new NexusUpdater(WGSM_PATH, System.Reflection.Assembly.GetExecutingAssembly().GetName().Version));

        private void OpenNexusUpdates(object sender, RoutedEventArgs e)
        {
            var window = new NexusUpdateWindow(AppUpdater, CanUpdateNexus, () => Close()) { Owner = this };
            window.ShowDialog();
        }

        private bool CanUpdateNexus()
        {
            try
            {
                if (progressbar_InstallProgress.IsIndeterminate || progressbar_ImportProgress.IsIndeterminate) return false;
                if (Installer != null && !Installer.HasExited) return false;
                foreach (var metadata in _serverMetadata.Values)
                    if (metadata.ServerStatus != ServerStatus.Stopped || (metadata.Process != null && !metadata.Process.HasExited)) return false;
                return true;
            }
            catch { return false; }
        }

        private async void CheckNexusUpdatesOnStartup(object sender, RoutedEventArgs e)
        {
            Loaded -= CheckNexusUpdatesOnStartup;
            try
            {
                string result = NexusUpdateEngine.Under(WGSM_PATH, ".nexus-updates/result.txt");
                if (File.Exists(result)) Log("Nexus", File.ReadAllText(result));
                var settings = AppUpdater.LoadSettings();
                if (!settings.CheckOnStartup) return;
                await Task.Delay(4000);
                var check = await AppUpdater.CheckAsync(settings.Repository, CancellationToken.None);
                if (check.IsNewer)
                {
                    Menu_NexusUpdates.Header = "Atualizações do Nexus · nova versão";
                    Log("Nexus", "Versão " + check.Release.Version + " disponível. Abra Ajuda > Atualizações do Nexus para instalar.");
                    notifyIcon.ShowBalloonTip(8000, "Atualização do Nexus", "Uma nova versão está disponível no menu Ajuda.", System.Windows.Forms.ToolTipIcon.Info);
                }
            }
            catch (Exception error) { Log("Nexus", "Não foi possível consultar atualizações: " + error.Message); }
        }
    }
}
