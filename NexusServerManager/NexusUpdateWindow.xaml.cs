using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using MahApps.Metro.Controls;

namespace WindowsGSM
{
    public partial class NexusUpdateWindow : MetroWindow
    {
        private readonly NexusUpdater updater;
        private readonly Func<bool> canInstall;
        private readonly Action closeNexus;
        private NexusUpdateCheck check;
        private CancellationTokenSource cancellation;
        private bool busy;
        private bool applying;
        private string repository = NexusUpdateSettings.DefaultRepository;

        public NexusUpdateWindow(NexusUpdater updater, Func<bool> canInstall, Action closeNexus)
        {
            InitializeComponent();
            this.updater = updater;
            this.canInstall = canInstall;
            this.closeNexus = closeNexus;
            CurrentVersionLabel.Text = "Versão instalada: " + updater.CurrentVersion.ToString(3);
            try
            {
                var settings = updater.LoadSettings();
                repository = settings.Repository;
                StartupCheckBox.IsChecked = settings.CheckOnStartup;
                var backup = updater.PreviousBackup();
                RestoreButton.IsEnabled = backup != null;
                RestoreButton.ToolTip = backup == null ? "Disponível após a primeira atualização pelo aplicativo." : "Voltar para a versão " + backup.PreviousVersion;
            }
            catch (Exception error) { StatusLabel.Text = error.Message; RestoreButton.IsEnabled = false; }
            Loaded += CheckOnOpen;
        }

        private string SaveSource()
        {
            var settings = new NexusUpdateSettings { Repository = repository, CheckOnStartup = StartupCheckBox.IsChecked == true };
            updater.SaveSettings(settings);
            repository = settings.Repository;
            return settings.Repository;
        }

        private async void Check_Click(object sender, RoutedEventArgs e)
        {
            await CheckForUpdatesAsync();
        }

        private async void CheckOnOpen(object sender, RoutedEventArgs e)
        {
            Loaded -= CheckOnOpen;
            await CheckForUpdatesAsync();
        }

        private async Task CheckForUpdatesAsync()
        {
            if (busy) return;
            bool alreadyUpdated = false;
            check = null;
            try
            {
                string repository = SaveSource();
                SetBusy(true);
                StatusLabel.Text = "Consultando as versões publicadas…";
                check = await updater.CheckAsync(repository, cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                ReleaseLabel.Text = "Nexus " + new Version(check.Release.Version).ToString(3);
                ReleaseNotes.Text = string.IsNullOrWhiteSpace(check.Release.Notes) ? "Esta versão não informou notas de atualização." : check.Release.Notes;
                StatusLabel.Text = check.IsNewer
                    ? string.Format("Nova versão disponível · {0} arquivo(s) · {1:0.0} MB para baixar. O Nexus será fechado e aberto novamente.", check.ChangedFiles.Count, check.DownloadSize / 1048576.0)
                    : "Seu Nexus está atualizado.";
                alreadyUpdated = !check.IsNewer;
            }
            catch (OperationCanceledException) { StatusLabel.Text = "Consulta cancelada ou conexão sem resposta. Tente novamente."; }
            catch (Exception error) { StatusLabel.Text = "Não foi possível verificar: " + error.Message; }
            finally { SetBusy(false); }
            if (alreadyUpdated && IsVisible)
                MessageBox.Show(this, "Seu Nexus já está atualizado.\nVersão instalada: " + updater.CurrentVersion.ToString(3) + ".", "Nexus atualizado", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private async void Install_Click(object sender, RoutedEventArgs e)
        {
            if (busy || check == null || !check.IsNewer) return;
            if (!canInstall()) { StatusLabel.Text = "Pare os servidores e aguarde as tarefas em andamento antes de atualizar o Nexus."; return; }
            try
            {
                SetBusy(true);
                DownloadProgress.IsIndeterminate = false;
                DownloadProgress.Value = 0;
                StatusLabel.Text = "Preparando a atualização…";
                var progress = new Progress<Tuple<double, string>>(value => { DownloadProgress.Value = value.Item1; StatusLabel.Text = value.Item2; });
                var plan = await updater.PrepareAsync(check, progress, cancellation.Token);
                if (!canInstall()) throw new InvalidOperationException("Um servidor ou tarefa foi iniciado. Pare-o antes de concluir a atualização.");
                applying = true;
                updater.LaunchHelper(plan);
                Close();
                closeNexus();
            }
            catch (OperationCanceledException) { applying = false; StatusLabel.Text = "Download cancelado. O Nexus permanece na versão atual."; }
            catch (Exception error) { applying = false; StatusLabel.Text = "Não foi possível atualizar: " + error.Message; }
            finally { if (!applying) SetBusy(false); }
        }

        private async void Restore_Click(object sender, RoutedEventArgs e)
        {
            if (busy) return;
            if (!canInstall()) { StatusLabel.Text = "Pare os servidores e aguarde as tarefas em andamento antes de restaurar o Nexus."; return; }
            var answer = MessageBox.Show(this, "O Nexus será fechado para restaurar os arquivos da versão anterior. Seus dados serão preservados. Continuar?", "Restaurar versão anterior", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;
            try
            {
                SetBusy(true);
                StatusLabel.Text = "Conferindo o backup da versão anterior…";
                var plan = await Task.Run(() => updater.PrepareRollback());
                if (!canInstall()) throw new InvalidOperationException("Um servidor ou tarefa foi iniciado. Aguarde antes de restaurar.");
                applying = true;
                updater.LaunchHelper(plan);
                Close();
                closeNexus();
            }
            catch (Exception error) { applying = false; StatusLabel.Text = "Não foi possível restaurar: " + error.Message; }
            finally { if (!applying) SetBusy(false); }
        }

        private void SetBusy(bool value)
        {
            busy = value;
            StartupCheckBox.IsEnabled = CheckButton.IsEnabled = !value;
            RestoreButton.IsEnabled = !value && HasBackup();
            InstallButton.IsEnabled = !value && check != null && check.IsNewer && check.ChangedFiles.Count > 0;
            DownloadProgress.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            DownloadProgress.IsIndeterminate = value;
            CancelButton.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            if (value) cancellation = new CancellationTokenSource();
            else { cancellation?.Dispose(); cancellation = null; }
        }

        private bool HasBackup() { try { return updater.PreviousBackup() != null; } catch { return false; } }
        private void Cancel_Click(object sender, RoutedEventArgs e) { cancellation?.Cancel(); }
        private void OnClosing(object sender, CancelEventArgs e)
        {
            if (busy && !applying) { cancellation?.Cancel(); e.Cancel = true; StatusLabel.Text = "Cancelando. Aguarde o término da operação."; return; }
            if (!applying)
                try { SaveSource(); } catch { /* Invalid, unfinished edits do not replace saved settings. */ }
        }
    }
}
