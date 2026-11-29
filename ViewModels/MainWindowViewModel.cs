using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Threading;
using CodingSeb.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LesserDashboardClient.Helpers;
using LesserDashboardClient.Models;
using SharedClientSide.ServerInteraction.Users.Results;
using LesserDashboardClient.ViewModels.Collections;
using LesserDashboardClient.ViewModels.Options;
using LesserDashboardClient.ViewModels.SearchGraduate;
using LesserDashboardClient.Views;
using MsBox.Avalonia;
using SharedClientSide.Helpers;
using SharedClientSide.ServerInteraction;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace LesserDashboardClient.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    public static MainWindowViewModel Instance { get; set; }
    public string AppVersion
    {
        get
        {
            return $"v{GetParentFolderName()}";
        }
    }
    public string Greeting { get; } = "Welcome to Avalonia!";
    public string CompanyName => GlobalAppStateViewModel.lfc.loginResult.User.company;

    // ---- Quem está logado (cabeçalho e abas) ----
    // Company vê tudo, com cabeçalho completo; professional vê só as abas das permissões dele e um
    // cabeçalho mais simples. Ver Helpers/DashboardPermissions.
    public DashboardPermissions Permissions { get; } = DashboardPermissions.From(
        GlobalAppStateViewModel.lfc?.loginResult?.User?.userType,
        GlobalAppStateViewModel.lfc?.loginResult?.User?.Authorization);

    public bool IsCompanyLogin => Permissions.IsCompany;
    public bool IsProfessionalLogin => !Permissions.IsCompany;

    /// <summary>Letra do "avatar" da company no cabeçalho.</summary>
    public string CompanyInitial => string.IsNullOrWhiteSpace(CompanyName) ? "?" : CompanyName.Trim()[..1].ToUpperInvariant();

    // Cabeçalho do professional: Usuário / Tipo de conta / Empresa.
    public string LoggedUsername => GlobalAppStateViewModel.lfc?.loginResult?.User?.username ?? "";
    public string AccountTypeText => Loc.Tr("Professional");

    /// <summary>Resumo das permissões do professional: as funções ("Separador"), "Personalizadas" ou "Nenhuma".</summary>
    public string PermissionsSummaryText => PermissionNames.Summary(Permissions);

    /// <summary>Balão do resumo: uma linha por área liberada ("Coleções: Ver, Criar, Editar").</summary>
    public string PermissionsDetailText => PermissionNames.Detail(Permissions);

    // Índices das abas no MainWindow.axaml (as escondidas continuam ocupando o índice).
    private const int CollectionsTab = 0, DiagrammerTab = 1, SearchGraduateTab = 2, InvoicesTab = 3,
                      UsersTab = 4, PersonalizeTab = 5, UserSettingsTab = 6, OptionsTab = 7;

    /// <summary>Primeira aba que o usuário pode ver (Opções, se nenhuma de conteúdo).</summary>
    private int FirstVisibleTabIndex()
    {
        if (Permissions.CanSeeCollections) return CollectionsTab;
        if (Permissions.CanSeeDiagrammer) return DiagrammerTab;
        if (Permissions.CanSeeSearchGraduate) return SearchGraduateTab;
        if (Permissions.CanSeeInvoices) return InvoicesTab;
        if (Permissions.CanManageProfessionals) return UsersTab;
        if (Permissions.CanSeeCompanyConfig) return PersonalizeTab;
        return OptionsTab;
    }
    [ObservableProperty] public  int progressBarUpdanteComponents = 10;
    [ObservableProperty] public bool isUpdateSomeOneComponent = false;

    [ObservableProperty]
    public bool isLoadingEndpointsInfo = false;

    [ObservableProperty]
    public string appMode;

    [ObservableProperty]
    public string titleApp;

    /// <summary>Texto de validade da sessão mostrado no topo do app (ex.: "A sessão expira em 3h 12min").</summary>
    [ObservableProperty]
    private string sessionValidityText = "";

    /// <summary>true quando a sessão está perto de expirar (ou já expirou) — a View usa pra destacar.</summary>
    [ObservableProperty]
    private bool sessionExpiringSoon;

    [ObservableProperty]
    private int unreadMessagesCount = 0;

    [ObservableProperty]
    private ObservableCollection<UserMessage> userMessages = new();

    /// <summary>
    /// Indica se as mensagens já foram carregadas da API (mesmo que vazias)
    /// </summary>
    private bool _messagesLoaded = false;
    
    /// <summary>
    /// Guarda o número de mensagens não lidas antes da última verificação (para detectar novas mensagens)
    /// </summary>
    private int _previousUnreadMessagesCount = 0;
    
    /// <summary>
    /// Indica se as mensagens já foram carregadas da API
    /// </summary>
    public bool MessagesLoaded => _messagesLoaded;

    [ObservableProperty]
    private int selectedTabIndex = 0;

    private int _previousSelectedTabIndex;

    partial void OnSelectedTabIndexChanged(int value)
    {
        if (_previousSelectedTabIndex == 2 && value != 2)
            SearchGraduateNavigationState.Clear();
        _previousSelectedTabIndex = value;
    }

    public bool HasUnreadMessages => UnreadMessagesCount > 0;

    /// <summary>
    /// Mensagens ordenadas: não lidas primeiro, depois por data decrescente
    /// </summary>
    public IEnumerable<UserMessage> SortedUserMessages => UserMessages
        .OrderBy(m => m.IsRead)
        .ThenByDescending(m => m.CreatedDate);

    private void RefreshAppModeAndTitle()
    {
        AppMode = LesserFunctionClient.GetConfig();
        TitleApp = $"LetsPic Lesser Client - {AppVersion} - {AppMode}";
    }

    public MainWindowViewModel()
    {
        Instance = this;
        
        // Ambiente na barra de título: vem do servidor (GetTargetEnvironment), não do build — atualiza quando ele
        // responder ou o usuário trocar de conta.
        LesserFunctionClient.TargetEnvironmentChanged += () => Dispatcher.UIThread.Post(RefreshAppModeAndTitle);
        RefreshAppModeAndTitle();

        SelectedTabIndex = FirstVisibleTabIndex();
        _previousSelectedTabIndex = SelectedTabIndex;

        // Carrega mensagens do usuário ao inicializar
        _ = LoadUserMessagesAsync();

        // Atualiza periodicamente as mensagens (a cada 30 segundos)
        var timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(30)
        };
        timer.Tick += async (s, e) => await LoadUserMessagesAsync();
        timer.Start();

        // Validade da sessão no topo do app — recalcula do claim "exp" do loginToken a cada 30s.
        RefreshSessionValidity();
        var sessionTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(30)
        };
        sessionTimer.Tick += (s, e) => RefreshSessionValidity();
        sessionTimer.Start();
    }

    /// <summary>
    /// Recalcula <see cref="SessionValidityText"/> / <see cref="SessionExpiringSoon"/> a partir do
    /// claim <c>exp</c> do loginToken atual (JWT). Não faz rede — só lê o token guardado.
    /// </summary>
    public void RefreshSessionValidity()
    {
        try
        {
            var token = GlobalAppStateViewModel.lfc?.loginResult?.User?.loginToken;
            var exp = Helpers.JwtSessionInfo.GetExpiration(token);

            if (exp == null)
            {
                SessionValidityText = Loc.Tr("Session validity unknown");
                SessionExpiringSoon = false;
                return;
            }

            var remaining = exp.Value - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                SessionValidityText = Loc.Tr("Session expired");
                SessionExpiringSoon = true;
                return;
            }

            string human = remaining.TotalHours >= 1
                ? $"{(int)remaining.TotalHours}h {remaining.Minutes}min"
                : $"{remaining.Minutes}min";

            SessionValidityText = $"{Loc.Tr("Session expires in")} {human}";
            SessionExpiringSoon = remaining <= TimeSpan.FromMinutes(30);
        }
        catch
        {
            SessionValidityText = "";
            SessionExpiringSoon = false;
        }
    }
    
    partial void OnUnreadMessagesCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasUnreadMessages));
        // Notifica que o estado de mensagens não lidas mudou
        OnPropertyChanged(nameof(ShouldShowMessagesOnStartup));
    }

    partial void OnUserMessagesChanged(ObservableCollection<UserMessage> value)
    {
        OnPropertyChanged(nameof(SortedUserMessages));
        // Notifica que o estado de mensagens não lidas mudou
        OnPropertyChanged(nameof(ShouldShowMessagesOnStartup));
    }

    /// <summary>
    /// Indica se deve mostrar a tela de mensagens na inicialização
    /// (true se houver pelo menos uma mensagem não lida)
    /// Retorna false em caso de erro ou se não houver mensagens carregadas
    /// </summary>
    public bool ShouldShowMessagesOnStartup
    {
        get
        {
            try
            {
                // Se UserMessages for null ou vazio, não mostrar mensagens (mostrar welcome)
                if (UserMessages == null || UserMessages.Count == 0)
                {
                    return false;
                }
                
                // Verificar se há mensagens não lidas
                return HasUnreadMessages;
            }
            catch
            {
                // Em caso de qualquer erro, mostrar welcome por padrão
                return false;
            }
        }
    }
    private string GetParentFolderName()
    {
        try
        {
            string currentDirectory = AppDomain.CurrentDomain.BaseDirectory;
            DirectoryInfo? parentDirectory = Directory.GetParent(currentDirectory);
            if (parentDirectory != null)
            {
                return parentDirectory.Name;
            }
            return "...";

        }
        catch (Exception e)
        {
            return "...";
        }
    }
    public async void UpdateProgressBarUpdateComponent(int value)
    {
        try
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (value > 0 && value < 100)
                {
                    IsUpdateSomeOneComponent = true;
                }
                else
                {
                    IsUpdateSomeOneComponent = false;
                    return;
                }

                ProgressBarUpdanteComponents = Math.Max(0, Math.Min(100, value));

            });
        }
        catch(Exception e)
        {
            Dispatcher.UIThread.Invoke(() => 
            {
                IsUpdateSomeOneComponent = false;
                ProgressBarUpdanteComponents = 0;
                if (MainWindow.instance != null)
                {
                    var bbox = MessageBoxManager.GetMessageBoxStandard("", $"{e.Message} | {e.StackTrace}");
                    var response = bbox.ShowWindowDialogAsync(MainWindow.instance);
                }
            });
        }
    }
    [RelayCommand]
    public async Task OpenWhatsAppSuportCommand()
    {
        await GlobalAppStateViewModel.Instance.ShowSupportHelpDialogAsync();
    }

    /// <summary>Notas de atualização desta versão (botão ao lado do Suporte) — ver Helpers/ReleaseNotesTarget.</summary>
    [RelayCommand]
    public async Task OpenReleaseNotesCommand()
    {
        var packaged = PackagedAppHelper.ShouldUsePackagedBinaries();
        var (appName, version) = ReleaseNotesTarget.Resolve(packaged, packaged ? PackagedAppHelper.GetPackageFullName() : null, GetParentFolderName());
        var dlg = new ReleaseNotesDialog(appName, version);
        if (MainWindow.instance != null)
            await dlg.ShowDialog(MainWindow.instance);
        else
            dlg.Show();
    }
    [RelayCommand]
    public async Task LogoutAndExitCommand()
    {
        File.Delete(LesserFunctionClient.loginFileInfo.FullName);
        
        // Reseta a instância estática do LesserFunctionClient
        GlobalAppStateViewModel.ResetLesserFunctionClient();
        
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.Shutdown();
            }
        });
    }
    [RelayCommand]
    public async Task LogoutCommand()
    {
        try
        {
            // Remove o arquivo de login para limpar as credenciais
            File.Delete(LesserFunctionClient.loginFileInfo.FullName);
            
            // Reseta a instância estática do LesserFunctionClient
            GlobalAppStateViewModel.ResetLesserFunctionClient();
            
            await Dispatcher.UIThread.InvokeAsync(async () =>
            {
                if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                {
                    if (desktop.MainWindow != null)
                    {
                        var oldWindow = desktop.MainWindow;
                        
                        // NÃO reinicializar configurações - elas já estão aplicadas
                        // As configurações só devem ser alteradas manualmente pelo usuário nas Opções
                        
                        // Cria e mostra uma nova janela de login
                        var authWindow = new AuthWindow();
                        App.AuthWindowInstance = authWindow;
                        authWindow.Show();
                        
                        // Define a janela de login como a janela principal
                        desktop.MainWindow = authWindow;
                        
                        // Fecha a janela antiga
                        (oldWindow?.DataContext as IDisposable)?.Dispose();
                        oldWindow?.Close();
                    }
                }
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Erro durante logout: {ex.Message}");
            // Em caso de erro, usa o método original como fallback
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                {
                    if(desktop.MainWindow != null)
                        desktop.MainWindow.Close();
                    App.StartAuthWindow();
                }
            });
        }
    }

    [RelayCommand]
    public async Task GoBackToPreviousVersionCommand()
    {
        try
        {
            // Mostrar confirmação antes de fechar
            var result = await GlobalAppStateViewModel.Instance.ShowDialogYesNo(
                Loc.Tr("Do you really want to go back to the previous version of the dashboard? The current application will be closed."),
                Loc.Tr("Confirmation"));
            
            if (result == true)
            {
                // Tentar abrir a versão anterior do LesserDashboard (WPF)
                await StartPreviousVersionDashboard();
                
                // Fechar a aplicação atual
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                    {
                        desktop.Shutdown();
                    }
                });
            }
        }
        catch (Exception ex)
        {
            var errorBox = MessageBoxManager.GetMessageBoxStandard(
                "Erro", 
                $"Erro ao tentar abrir a versão anterior: {ex.Message}",
                MsBox.Avalonia.Enums.ButtonEnum.Ok,
                MsBox.Avalonia.Enums.Icon.Error);
            await errorBox.ShowWindowDialogAsync(MainWindow.instance);
        }
    }

    private async Task StartPreviousVersionDashboard()
    {
        try
        {
            // Em MSIX/Store a versão é a do pacote — não há "versão anterior" em Documents nem download do blob.
            if (PackagedAppHelper.ShouldUsePackagedBinaries())
            {
                throw new InvalidOperationException(
                    "Nesta instalação (Microsoft Store / MSIX) a versão do Dashboard é a do pacote. " +
                    "Atualize ou restaure versões pela Microsoft Store.");
            }

            // Caminho para as versões do LesserDashboard (WPF) conforme informado pelo usuário
            string documentsPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string appVersionsPath = Path.Combine(documentsPath, "Separacao", "apps", "LesserDashboard", "v");
            
            string previousVersionPath = "";
            
            if (Directory.Exists(appVersionsPath))
            {
                // Buscar todas as versões disponíveis, excluindo a versão atual
                var versionDirs = Directory.GetDirectories(appVersionsPath)
                    .Where(d => !d.EndsWith(GetParentFolderName())) // Excluir a versão atual
                    .OrderByDescending(d => d) // Ordenar por nome (versão mais recente primeiro)
                    .ToArray();
                
                if (versionDirs.Length > 0)
                {
                    // Pegar a versão mais recente disponível (que não seja a atual)
                    previousVersionPath = Path.Combine(versionDirs[0], "LesserDashboard.exe");
                }
            }

            if (File.Exists(previousVersionPath))
            {
                // Abrir diretamente com Process.Start usando o caminho encontrado
                Process.Start(new ProcessStartInfo
                {
                    FileName = previousVersionPath,
                    UseShellExecute = true
                });
            }
            else
            {
                // Fallback web: AppInstaller com versão hardcoded
                SharedClientSide.Helpers.AppInstaller installer = new SharedClientSide.Helpers.AppInstaller("LesserDashboard", _ => { }, "188");
                await installer.startApp();
            }
        }
        catch (Exception ex)
        {
            throw new Exception($"Não foi possível localizar ou executar a versão anterior do dashboard: {ex.Message}");
        }
    }

    /// <summary>
    /// Carrega as mensagens não lidas do usuário do servidor
    /// A lógica de verificar se precisa carregar está aqui, não na View
    /// </summary>
    public async Task LoadUserMessagesAsync(bool forceReload = false)
    {
        try
        {
            // Regra de negócio: só recarrega se forçado ou se não houver mensagens
            if (!forceReload && UserMessages != null && UserMessages.Count > 0)
            {
                return;
            }

            // Verificar se o cliente está disponível
            if (GlobalAppStateViewModel.lfc == null)
            {
                Console.WriteLine("LoadUserMessagesAsync: LesserFunctionClient não está disponível");
                // Garantir que ShouldShowMessagesOnStartup retorne false em caso de erro
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    _messagesLoaded = true; // Marcar como carregado mesmo com erro (para não ficar esperando)
                    OnPropertyChanged(nameof(ShouldShowMessagesOnStartup));
                    OnPropertyChanged(nameof(MessagesLoaded));
                });
                return;
            }

            var result = await GlobalAppStateViewModel.lfc.GetUserNotifications<UserMessage>();
            
            // Tratar casos de erro ou null
            if (result == null)
            {
                Console.WriteLine("LoadUserMessagesAsync: Resultado da API é null");
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    // Limpar mensagens existentes se houver erro
                    UserMessages?.Clear();
                    UnreadMessagesCount = 0;
                    _messagesLoaded = true; // Marcar como carregado mesmo com erro (para não ficar esperando)
                    OnPropertyChanged(nameof(SortedUserMessages));
                    OnPropertyChanged(nameof(ShouldShowMessagesOnStartup));
                    OnPropertyChanged(nameof(MessagesLoaded));
                });
                return;
            }

            if (!result.success)
            {
                Console.WriteLine($"LoadUserMessagesAsync: API retornou erro - {result.message ?? "Erro desconhecido"}");
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    // Limpar mensagens existentes se houver erro
                    UserMessages?.Clear();
                    UnreadMessagesCount = 0;
                    _messagesLoaded = true; // Marcar como carregado mesmo com erro (para não ficar esperando)
                    OnPropertyChanged(nameof(SortedUserMessages));
                    OnPropertyChanged(nameof(ShouldShowMessagesOnStartup));
                    OnPropertyChanged(nameof(MessagesLoaded));
                });
                return;
            }

            if (result.Content == null)
            {
                Console.WriteLine("LoadUserMessagesAsync: Content da resposta é null");
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    // Limpar mensagens existentes se houver erro
                    UserMessages?.Clear();
                    UnreadMessagesCount = 0;
                    _messagesLoaded = true; // Marcar como carregado mesmo com erro (para não ficar esperando)
                    OnPropertyChanged(nameof(SortedUserMessages));
                    OnPropertyChanged(nameof(ShouldShowMessagesOnStartup));
                    OnPropertyChanged(nameof(MessagesLoaded));
                });
                return;
            }
            
            // Sucesso: processar mensagens
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                try
                {
                    UserMessages.Clear();
                    
                    foreach (var message in result.Content)
                    {
                        // Garantir que MessageType tenha um valor padrão se não vier da API
                        if (string.IsNullOrEmpty(message.MessageType))
                        {
                            message.MessageType = "info";
                        }
                        
                        UserMessages.Add(message);
                    }
                    
                    // Atualiza a contagem de mensagens não lidas
                    UnreadMessagesCount = UserMessages.Count(m => !m.IsRead);
                    
                    // Marcar que as mensagens foram carregadas (mesmo que vazias)
                    _messagesLoaded = true;
                    
                    // Notifica mudança na coleção ordenada
                    OnPropertyChanged(nameof(SortedUserMessages));
                    
                    // Notifica mudança no estado de mensagens não lidas (para decidir view inicial)
                    OnPropertyChanged(nameof(ShouldShowMessagesOnStartup));
                    OnPropertyChanged(nameof(MessagesLoaded));
                }
                catch (Exception innerEx)
                {
                    Console.WriteLine($"Erro ao processar mensagens: {innerEx.Message}");
                    // Em caso de erro ao processar, garantir estado seguro
                    UnreadMessagesCount = 0;
                    _messagesLoaded = true; // Marcar como carregado mesmo com erro (para não ficar esperando)
                    OnPropertyChanged(nameof(ShouldShowMessagesOnStartup));
                    OnPropertyChanged(nameof(MessagesLoaded));
                }
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Erro ao carregar mensagens do usuário: {ex.Message}");
            // Em caso de exceção, garantir que ShouldShowMessagesOnStartup retorne false
            try
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    UserMessages?.Clear();
                    UnreadMessagesCount = 0;
                    _messagesLoaded = true; // Marcar como carregado mesmo com erro (para não ficar esperando)
                    OnPropertyChanged(nameof(ShouldShowMessagesOnStartup));
                    OnPropertyChanged(nameof(MessagesLoaded));
                });
            }
            catch
            {
                // Se nem isso funcionar, pelo menos logar
                Console.WriteLine("Erro crítico ao limpar estado de mensagens após exceção");
            }
        }
    }

    /// <summary>
    /// Marca uma mensagem específica como lida
    /// </summary>
    [RelayCommand]
    public async Task MarkMessageAsReadAsync(string messageId)
    {
        try
        {
            var message = UserMessages.FirstOrDefault(m => m.Id == messageId);
            if (message != null && !message.IsRead)
            {
                // Chama o endpoint para marcar como visualizada no servidor
                var result = await GlobalAppStateViewModel.lfc.MarkUserNotificationAsViewed(messageId);
                
                if (result != null && result.success)
                {
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        message.IsRead = true;
                        UnreadMessagesCount = UserMessages.Count(m => !m.IsRead);
                        // Notifica mudança na coleção ordenada
                        OnPropertyChanged(nameof(SortedUserMessages));
                        // Notifica mudança no estado de mensagens não lidas
                        OnPropertyChanged(nameof(ShouldShowMessagesOnStartup));
                    });
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Erro ao marcar mensagem como lida: {ex.Message}");
        }
    }

    /// <summary>
    /// Marca todas as mensagens como lidas
    /// </summary>
    [RelayCommand]
    public async Task MarkAllMessagesAsReadAsync()
    {
        try
        {
            var unreadMessages = UserMessages.Where(m => !m.IsRead).ToList();
            
            // Marca cada mensagem não lida no servidor
            foreach (var message in unreadMessages)
            {
                var result = await GlobalAppStateViewModel.lfc.MarkUserNotificationAsViewed(message.Id);
                if (result != null && result.success)
                {
                    message.IsRead = true;
                }
            }
            
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                UnreadMessagesCount = UserMessages.Count(m => !m.IsRead);
                // Notifica mudança na coleção ordenada
                OnPropertyChanged(nameof(SortedUserMessages));
                // Notifica mudança no estado de mensagens não lidas
                OnPropertyChanged(nameof(ShouldShowMessagesOnStartup));
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Erro ao marcar todas mensagens como lidas: {ex.Message}");
        }
    }

    /// <summary>
    /// Comando para abrir a página de mensagens do usuário
    /// </summary>
    [RelayCommand]
    public void OpenMessagesCommand()
    {
        try
        {
            // Navega para a aba de Collections (índice 0)
            SelectedTabIndex = 0;
            
            // Aguarda um pouco para garantir que a aba foi trocada antes de mudar a view
            Dispatcher.UIThread.Post(() =>
            {
                // Abre a view de mensagens
                var collectionsViewModel = CollectionsViewModel.Instance;
                if (collectionsViewModel != null)
                {
                    collectionsViewModel.ActiveComponent = CollectionsViewModel.ActiveViews.MessagesView;
                }
            }, DispatcherPriority.Background);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Erro ao abrir mensagens: {ex.Message}");
        }
    }

}