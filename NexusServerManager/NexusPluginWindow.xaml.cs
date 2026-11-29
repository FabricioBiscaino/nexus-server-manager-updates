using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using MahApps.Metro.Controls;
using WindowsGSM.Functions;

namespace WindowsGSM
{
    public partial class NexusPluginWindow : MetroWindow
    {
        private readonly NexusPluginCatalog catalog;
        private readonly Func<bool> canInstall;
        private readonly Action reload;
        private CancellationTokenSource cancellation;
        private bool busy;
        public NexusPluginWindow(NexusPluginCatalog catalog, Func<bool> canInstall, Action reload)
        {
            InitializeComponent(); this.catalog = catalog; this.canInstall = canInstall; this.reload = reload;
            Loaded += async (s, e) => await RefreshAsync();
        }
        private async void Refresh_Click(object sender, RoutedEventArgs e) { await RefreshAsync(); }
        private async Task RefreshAsync()
        {
            if (busy) return;
            SetBusy(true); StatusLabel.Text = "Consultando o catálogo de plugins…";
            try
            {
                PluginList.ItemsSource = await catalog.LoadAsync(cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                PluginList.SelectedIndex = PluginList.Items.Count == 0 ? -1 : 0;
                StatusLabel.Text = PluginList.Items.Count + " plugin(s) disponível(is). Selecione um jogo para ver os detalhes.";
            }
            catch (OperationCanceledException) { StatusLabel.Text = "Consulta cancelada."; }
            catch (Exception error) { PluginList.ItemsSource = null; StatusLabel.Text = "Não foi possível consultar: " + error.Message; }
            finally { SetBusy(false); }
        }
        private void SelectionChanged(object sender, SelectionChangedEventArgs e) { ShowSelection(); }
        private void ShowSelection()
        {
            var entry = PluginList.SelectedItem as NexusPluginEntry;
            if (entry == null)
            {
                NameLabel.Text = "Selecione um jogo";
                VersionLabel.Text = StateLabel.Text = DescriptionLabel.Text = NotesLabel.Text = AuthorLabel.Text = "";
                InstallButton.IsEnabled = false; return;
            }
            try
            {
                NameLabel.Text = entry.Name;
                VersionLabel.Text = "Versão " + entry.Version + " · Nexus " + entry.MinimumNexusVersion + " ou superior";
                StateLabel.Text = catalog.Status(entry);
                DescriptionLabel.Text = entry.Description;
                NotesLabel.Text = entry.Notes;
                AuthorLabel.Text = "Autor: " + entry.Author + " · Licença: " + entry.License;
                var installed = catalog.Installed(entry);
                bool current = installed != null && installed.Version != null && Version.Parse(installed.Version) >= Version.Parse(entry.Version);
                InstallButton.Content = current ? "Reinstalar plugin" : installed == null ? "Instalar plugin" : "Atualizar plugin";
                InstallButton.IsEnabled = !busy && catalog.Compatible(entry);
            }
            catch (Exception error) { InstallButton.IsEnabled = false; StatusLabel.Text = error.Message; }
        }
        private async void Install_Click(object sender, RoutedEventArgs e)
        {
            var entry = PluginList.SelectedItem as NexusPluginEntry;
            if (busy || entry == null) return;
            if (!canInstall()) { StatusLabel.Text = "Pare os servidores e aguarde as tarefas antes de alterar os plugins."; return; }
            SetBusy(true); StatusLabel.Text = "Baixando e validando " + entry.Name + "…";
            try
            {
                await catalog.InstallAsync(entry, canInstall, async source =>
                {
                    var plugin = await new PluginManagement().LoadPlugin(source, true);
                    return plugin != null && plugin.IsLoaded ? null : plugin?.Error ?? "Plugin inválido.";
                }, cancellation.Token);
                reload();
                StatusLabel.Text = "Plugin instalado. Abra Novo servidor e pesquise por " + entry.Name + ".";
            }
            catch (OperationCanceledException) { StatusLabel.Text = "Instalação cancelada. O plugin anterior foi preservado."; }
            catch (Exception error) { StatusLabel.Text = "Não foi possível instalar: " + error.Message; }
            finally { SetBusy(false); }
        }
        private void SetBusy(bool value)
        {
            busy = value; RefreshButton.IsEnabled = PluginList.IsEnabled = !value;
            ProgressBar.Visibility = CancelButton.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            if (value) cancellation = new CancellationTokenSource();
            else { cancellation?.Dispose(); cancellation = null; }
            ShowSelection();
        }
        private void Cancel_Click(object sender, RoutedEventArgs e) { cancellation?.Cancel(); }
        private void OnClosing(object sender, CancelEventArgs e)
        { if (busy) { cancellation?.Cancel(); e.Cancel = true; StatusLabel.Text = "Cancelando. Aguarde o término da operação."; } }
    }
    public partial class MainWindow
    {
        private NexusPluginCatalog GameCatalog => new NexusPluginCatalog(WGSM_PATH, System.Reflection.Assembly.GetExecutingAssembly().GetName().Version);
        private void OpenPluginCatalog(object sender, RoutedEventArgs e)
        { ShowPluginCatalog(this); }
        private void ShowPluginCatalog(Window owner)
        {
            var window = new NexusPluginWindow(GameCatalog, CanUpdateNexus, () => { LoadPlugins(false); LoadServerTable(); }) { Owner = owner, Icon = Icon };
            window.ShowDialog();
        }
    }
}
