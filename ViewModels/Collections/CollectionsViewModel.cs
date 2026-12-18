using Avalonia.Interactivity;
using Avalonia.Threading;
using CodingSeb.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ExCSS;
using JavaScriptCore;
using LesserDashboardClient.Models;
using LesserDashboardClient.Helpers;
using LesserDashboardClient.ViewModels.SearchGraduate;
using LesserDashboardClient.Views;
using LesserDashboardClient.Views.Collections;
using LesserDashboardClient.Views.SearchGraduate;
using MsBox.Avalonia;
using Newtonsoft.Json;
using OfficeOpenXml;
using SharedClientSide;
using SharedClientSide.DataStructure.CoreApp;
using SharedClientSide.Helpers;
using SharedClientSide.ServerInteraction;
using SharedClientSide.ServerInteraction.Users.Companies.Requests;
using SharedClientSide.ServerInteraction.Users.Graduate;
using SharedClientSide.ServerInteraction.Users.Professionals;
using SharedClientSide.ServerInteraction.Users.Requests;
using SharedClientSide.ServerInteraction.Users.Results;
using SharedClientSide_AVALONIA.Helpers;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reactive.Concurrency;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LesserDashboardClient.Services;


namespace LesserDashboardClient.ViewModels.Collections;

public partial class CollectionsViewModel : ViewModelBase
{
    public static CollectionsViewModel Instance { get; set; }
    private static Queue<string> CollectionCreationQueue = new Queue<string>();

    public class GraduateReportInfo
    {
        public string Name { get; set; } = "";
        public int BlueTags { get; set; } = 0;
        public int RedTags { get; set; } = 0;
        public int TotalTags
        {
            get
            {
                return BlueTags + RedTags;
            }
        }
    }

    #region VIEWS
    // ======================== VIEWS ======================== 

    private CancellationTokenSource _previewDebounceCtsViewCollection;
    private CancellationTokenSource _filterDebounceCts;
    private bool _isUpdatingSelectedCollection = false;
    private bool _isLoadingReuploadData = false; // Flag para prevenir eventos durante carregamento de reupload
    private bool _isOpeningSelectProfessionalView = false; // Evita fechar a lista no 1º clique (quando LoadProfessionals define SelectedProfessional)
    /// <summary>Combo da coleção pré-configurada; ao criar turma, a PT deve espelhar estes valores (autoridade máxima).</summary>
    private CollectionComboOptions _preConfiguredComboAuthority;
    [ObservableProperty] public ProfessionalTask selectedCollection;
    
    /// <summary>
    /// Verifica se faltam 30 dias ou menos para a deleção
    /// </summary>
    public bool IsDeletionDateNear => SelectedCollection?.ScheduledDeletionDate != null && 
        (SelectedCollection.ScheduledDeletionDate.Value - DateTimeOffset.Now).TotalDays <= 30;
    
    /// <summary>
    /// Retorna a cor do texto da data de deleção (vermelho vibrante se <= 30 dias)
    /// </summary>
    public Avalonia.Media.IBrush DeletionDateForeground
    {
        get
        {
            if (IsDeletionDateNear)
            {
                // Vermelho vibrante para alerta
                return new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(255, 50, 50));
            }
            // Cor padrão (WarningTextBrush)
            return Avalonia.Application.Current?.Resources["WarningTextBrush"] as Avalonia.Media.IBrush 
                ?? Avalonia.Media.Brushes.Orange;
        }
    }
    
    /// <summary>
    /// Indica se deve mostrar o ícone de alerta
    /// </summary>
    public bool ShowDeletionDateAlertIcon => IsDeletionDateNear;
    
    /// <summary>
    /// Retorna o peso da fonte para a data de deleção (Bold se <= 30 dias)
    /// </summary>
    public Avalonia.Media.FontWeight DeletionDateFontWeight => IsDeletionDateNear 
        ? Avalonia.Media.FontWeight.Bold 
        : Avalonia.Media.FontWeight.Normal;
    
    /// <summary>
    /// Verifica se a data de vencimento já passou (para habilitar botão de deletar turma)
    /// </summary>
    public bool IsDeletionDatePassed => SelectedCollection?.ScheduledDeletionDate != null && 
        SelectedCollection.ScheduledDeletionDate.Value <= DateTimeOffset.Now;

    /// <summary>Coleção selecionada com venda de fotos habilitada (exibe botão Compartilhar).</summary>
    public bool IsSelectedCollectionPhotoSalesEnabled => SelectedCollection?.EnablePhotosSales == true;
    /// <summary>Botão de compartilhar (link e QR code): toda coleção com acesso ao visualizador.</summary>
    public bool IsSelectedCollectionShareVisible =>
        CollectionShareRules.HasViewerAccess(SelectedCollection?.EnablePhotosSales, SelectedCollection?.PhotosDistribution);

    private string? _companyShareUsername;
    private SharedClientSide.ServerInteraction.Users.Companies.Company? _cachedCompanyForShare;

    /// <summary>Exibe "Deletar coleção" para coleções HD (exceto na lista de deletadas).</summary>
    public bool IsDeleteCollectionButtonVisible =>
        !IsSelectedCollectionInDeletedList &&
        SelectedCollection?.UploadHD == true;

    /// <summary>Habilita "Deletar coleção" apenas quando estiver na aba Vencidas e a data de deleção já passou.</summary>
    public bool IsDeleteCollectionButtonEnabled =>
        IsSelectedCollectionInExpiredList && IsDeletionDatePassed;

    partial void OnSelectedCollectionChanged(ProfessionalTask value)
    {
        // Edição de label é da coleção anterior (CollectionsViewModel.CollectionLabel.cs).
        if (IsEditingLabel && value?.classCode != _labelEditClassCode)
            CancelEditLabel();

        if (_isUpdatingSelectedCollection)
            return;

        // Seleção ficou null na CollectionView: troca estado primeiro (NewsView), depois a UI atualiza sem frame vazio
        if (value == null && ActiveComponent == ActiveViews.CollectionView)
        {
            _isUpdatingSelectedCollection = true;
            try { ActiveComponent = ActiveViews.NewsView; }
            finally { _isUpdatingSelectedCollection = false; }
            return;
        }

        if (value != null)
            OnPropertyChanged(nameof(ComponentCollectionViewIsVisibleAndSafe));

        _previewDebounceCtsViewCollection?.Cancel();
        _previewDebounceCtsViewCollection = new();
        var token = _previewDebounceCtsViewCollection.Token;

        Task.Run(async () =>
        {
            try
            {
                await Task.Delay(100, token); // Reduzido de 250ms para 100ms
                if (token.IsCancellationRequested)
                    return;
                
                // Marcar que estamos atualizando para evitar loops
                _isUpdatingSelectedCollection = true;
                
                // dispara carregamentos com base no ActiveCollection
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    UpdateCollectionViewSelected();
                    // Notificar mudanças nas propriedades calculadas da data de deleção
                    OnPropertyChanged(nameof(IsDeletionDateNear));
                    OnPropertyChanged(nameof(DeletionDateForeground));
                    OnPropertyChanged(nameof(ShowDeletionDateAlertIcon));
                    OnPropertyChanged(nameof(IsDeletionDatePassed));
                    OnPropertyChanged(nameof(IsDeleteCollectionButtonVisible));
                    OnPropertyChanged(nameof(IsDeleteCollectionButtonEnabled));
                    OnPropertyChanged(nameof(IsSelectedCollectionPhotoSalesEnabled));
                    OnPropertyChanged(nameof(IsSelectedCollectionShareVisible));
                    OnPropertyChanged(nameof(IsReprocessButtonVisible));
                    NotifyDeletedCollectionViewState();
                });
            }
            catch (OperationCanceledException) { }
            finally
            {
                _isUpdatingSelectedCollection = false;
            }
        }, token);
    }

    [RelayCommand]
    private async Task CopyCollectionCpfsAsync(ProfessionalTask professionalTask)
    {
        if (professionalTask == null || string.IsNullOrWhiteSpace(professionalTask.classCode))
        {
            await MessageBoxManager.GetMessageBoxStandard(
                "Erro",
                "Coleção invalida: classCode ausente.",
                MsBox.Avalonia.Enums.ButtonEnum.Ok,
                MsBox.Avalonia.Enums.Icon.Error).ShowAsync();
            return;
        }

        if (CopyingCollectionCpfs || ManagingCollectionCpfs)
            return;

        CopyingCollectionCpfs = true;
        try
        {
            var result = await GlobalAppStateViewModel.lfc.GetGraduatesByCPFByClassCode(professionalTask.classCode);
            if (!result.success || result.Content == null)
            {
                await MessageBoxManager.GetMessageBoxStandard(
                    "Erro",
                    string.IsNullOrWhiteSpace(result.message) ? "Falha ao carregar CPFs da coleção." : result.message,
                    MsBox.Avalonia.Enums.ButtonEnum.Ok,
                    MsBox.Avalonia.Enums.Icon.Error).ShowAsync();
                return;
            }

            var cpfs = result.Content
                .Select(g => (g?.CPF ?? string.Empty))
                .Select(raw => new string(raw.Where(char.IsDigit).ToArray()))
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToList();

            if (cpfs.Count == 0)
            {
                await MessageBoxManager.GetMessageBoxStandard(
                    "Aviso",
                    "Nenhum CPF encontrado nessa coleção.",
                    MsBox.Avalonia.Enums.ButtonEnum.Ok,
                    MsBox.Avalonia.Enums.Icon.Info).ShowAsync();
                return;
            }

            var text = string.Join(" ", cpfs);
            await Dispatcher.UIThread.InvokeAsync(async () =>
            {
                var topLevel = Avalonia.Application.Current?.ApplicationLifetime switch
                {
                    Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop => desktop.MainWindow,
                    Avalonia.Controls.ApplicationLifetimes.ISingleViewApplicationLifetime singleView => Avalonia.Controls.TopLevel.GetTopLevel(singleView.MainView),
                    _ => null
                };
                if (topLevel != null)
                {
                    await topLevel.Clipboard.SetTextAsync(text);
                }
            });

            await MessageBoxManager.GetMessageBoxStandard(
                "Sucesso",
                $"{cpfs.Count} CPF(s) copiado(s) para a área de transferência.",
                MsBox.Avalonia.Enums.ButtonEnum.Ok,
                MsBox.Avalonia.Enums.Icon.Success).ShowAsync();
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            await MessageBoxManager.GetMessageBoxStandard(
                "Erro",
                "Erro ao copiar CPFs da coleção.",
                MsBox.Avalonia.Enums.ButtonEnum.Ok,
                MsBox.Avalonia.Enums.Icon.Error).ShowAsync();
        }
        finally
        {
            CopyingCollectionCpfs = false;
        }
    }

    [RelayCommand]
    private async Task ManageCollectionCpfsAsync(ProfessionalTask professionalTask)
    {
        if (professionalTask == null || string.IsNullOrWhiteSpace(professionalTask.classCode))
        {
            await MessageBoxManager.GetMessageBoxStandard(
                "Erro",
                "Coleção inválida: classCode ausente.",
                MsBox.Avalonia.Enums.ButtonEnum.Ok,
                MsBox.Avalonia.Enums.Icon.Error).ShowAsync();
            return;
        }

        if (CopyingCollectionCpfs || ManagingCollectionCpfs)
            return;

        ManagingCollectionCpfs = true;
        try
        {
            var result = await GlobalAppStateViewModel.lfc.GetGraduatesByCPFByClassCode(professionalTask.classCode);
            if (!result.success || result.Content == null)
            {
                await MessageBoxManager.GetMessageBoxStandard(
                    "Erro",
                    string.IsNullOrWhiteSpace(result.message) ? "Falha ao carregar CPFs da coleção." : result.message,
                    MsBox.Avalonia.Enums.ButtonEnum.Ok,
                    MsBox.Avalonia.Enums.Icon.Error).ShowAsync();
                return;
            }

            var cpfs = result.Content
                .Select(g => (g?.CPF ?? string.Empty))
                .Select(raw => new string(raw.Where(char.IsDigit).ToArray()))
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToList();

            if (cpfs.Count == 0)
            {
                await MessageBoxManager.GetMessageBoxStandard(
                    "Aviso",
                    "Nenhum CPF encontrado nessa coleção.",
                    MsBox.Avalonia.Enums.ButtonEnum.Ok,
                    MsBox.Avalonia.Enums.Icon.Info).ShowAsync();
                return;
            }

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (MainWindowViewModel.Instance.SelectedTabIndex == 2)
                {
                    // Já na aba – injetar via ExecuteScriptAsync no WebView existente.
                    SearchGraduateControl.InjectCpfsIfVisible(cpfs);
                }
                else
                {
                    // Gravar CPFs no estado; o construtor do controle os consome.
                    SearchGraduateNavigationState.PendingCpfs = cpfs;
                    MainWindowViewModel.Instance.SelectedTabIndex = 2;
                }
            });
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            await MessageBoxManager.GetMessageBoxStandard(
                "Erro",
                "Erro ao abrir gerenciamento de CPF para esta coleção.",
                MsBox.Avalonia.Enums.ButtonEnum.Ok,
                MsBox.Avalonia.Enums.Icon.Error).ShowAsync();
        }
        finally
        {
            ManagingCollectionCpfs = false;
        }
    }

    /// <summary>Aba ativa na lista de coleções: normais, vencidas ou deletadas.</summary>
    public enum CollectionsTabKind
    {
        Normal,
        Expired,
        Deleted
    }

    public enum ActiveViews
    {
        QuickAccess,
        NewsView,
        MessagesView,
        NewCollection,
        AddIds,
        EditIds,
        NewCollectionPreConfigured,
        CollectionView,
        SelectProfessional,
        CancelBilling,
        CollectionInvoiceItems,
        PartialAutoTreatment
    }
    [ObservableProperty]
    private ActiveViews activeComponent = ActiveViews.NewsView;
    private ActiveViews lastActiveComponent;
    private ProfessionalTask? _lastSelectedCollection; // Guarda a coleção selecionada ao navegar para outras views
    partial void OnActiveComponentChanged(ActiveViews oldValue, ActiveViews newValue)
    {
        lastActiveComponent = oldValue;

        // Detectar navegação manual para MessagesView
        if (newValue == ActiveViews.MessagesView && oldValue != ActiveViews.MessagesView)
        {
            // Guardar a turma selecionada antes de limpar, para restaurar ao voltar
            _lastSelectedCollection = SelectedCollection;
            
            // Limpar a turma selecionada quando abrir o componente de mensagens
            SelectedCollection = null;
            
            // Se não foi a primeira verificação inicial, é navegação manual
            if (_hasCheckedInitialMessages)
            {
                _userManuallyNavigatedToMessages = true;
            }
        }
        // Se sair de MessagesView, resetar flag de navegação manual
        else if (oldValue == ActiveViews.MessagesView && newValue != ActiveViews.MessagesView)
        {
            _userManuallyNavigatedToMessages = false;
        }

        OnPropertyChanged(nameof(ComponentNewsViewIsVisible));
        OnPropertyChanged(nameof(ComponentNewCollectionIsVisible));
        OnPropertyChanged(nameof(ComponentAddIdsIsVisible));
        OnPropertyChanged(nameof(ComponentEditIdsIsVisible));
        OnPropertyChanged(nameof(ComponentCollectionViewIsVisible));
        OnPropertyChanged(nameof(ComponentSelectProfessionalIsIsVisible));
        OnPropertyChanged(nameof(ComponentQuickAccessIsVisible));
        OnPropertyChanged(nameof(ComponentCancelBillingIsVisible));
        OnPropertyChanged(nameof(ComponentCollectionInvoiceItemsIsVisible));
        OnPropertyChanged(nameof(ComponentPartialAutoTreatmentIsVisible));
        OnPropertyChanged(nameof(ComponentNewCollectionPreConfiguredIsVisible));
        OnPropertyChanged(nameof(ComponentMessagesViewIsVisible));
        OnPropertyChanged(nameof(ComponentCollectionViewIsVisibleAndSafe));
    }

    /// <summary>CollectionView só aparece quando há coleção selecionada (evita view quebrada se SelectedCollection virar null).</summary>
    public bool ComponentCollectionViewIsVisibleAndSafe =>
        ActiveComponent == ActiveViews.CollectionView && SelectedCollection != null;

    public bool ComponentQuickAccessIsVisible => ActiveComponent == ActiveViews.QuickAccess;
    public bool ComponentNewsViewIsVisible => ActiveComponent == ActiveViews.NewsView;
    public bool ComponentSelectProfessionalIsIsVisible => ActiveComponent == ActiveViews.SelectProfessional;
    public bool ComponentNewCollectionIsVisible => ActiveComponent == ActiveViews.NewCollection;
    public bool ComponentAddIdsIsVisible => ActiveComponent == ActiveViews.AddIds;
    public bool ComponentEditIdsIsVisible => ActiveComponent == ActiveViews.EditIds;
    public bool ComponentCollectionViewIsVisible => ActiveComponent == ActiveViews.CollectionView;
    public bool ComponentCancelBillingIsVisible => ActiveComponent == ActiveViews.CancelBilling;
    public bool ComponentCollectionInvoiceItemsIsVisible => ActiveComponent == ActiveViews.CollectionInvoiceItems;
    public bool ComponentPartialAutoTreatmentIsVisible => ActiveComponent == ActiveViews.PartialAutoTreatment;
    public bool ComponentNewCollectionPreConfiguredIsVisible => ActiveComponent == ActiveViews.NewCollectionPreConfigured;
    public bool ComponentMessagesViewIsVisible => ActiveComponent == ActiveViews.MessagesView;

    #endregion
    [ObservableProperty] private ObservableCollection<ProfessionalTask> collectionsList = new();
    [ObservableProperty] private ObservableCollection<ProfessionalTask> collectionsListFiltered = new();
    partial void OnCollectionsListFilteredChanged(ObservableCollection<ProfessionalTask> value) => OnPropertyChanged(nameof(VisibleCollectionsList));

    [ObservableProperty] private ObservableCollection<ProfessionalTask> expiredCollectionsListFiltered = new();
    partial void OnExpiredCollectionsListFilteredChanged(ObservableCollection<ProfessionalTask> value)
    {
        OnPropertyChanged(nameof(VisibleCollectionsList));
        NotifyExpiredCollectionsCount();
    }

    [ObservableProperty] private ObservableCollection<ProfessionalTask> deletedCollectionsListFiltered = new();
    partial void OnDeletedCollectionsListFilteredChanged(ObservableCollection<ProfessionalTask> value) => OnPropertyChanged(nameof(VisibleCollectionsList));

    /// <summary>Filtro: ID da coleção (sincronizado com a view).</summary>
    [ObservableProperty] private string filterClassCode = "";

    /// <summary>Filtro: separador (sincronizado com a view).</summary>
    [ObservableProperty] private string filterProfessionalText = "";

    private bool _isClearingFiltersForTabChange;

    partial void OnFilterClassCodeChanged(string value)
    {
        if (_isClearingFiltersForTabChange) return;
        FilterProfessionalTasks(FilterClassCode, FilterProfessionalText);
    }

    partial void OnFilterProfessionalTextChanged(string value)
    {
        if (_isClearingFiltersForTabChange) return;
        FilterProfessionalTasks(FilterClassCode, FilterProfessionalText);
    }

    /// <summary>Aba ativa na lista de coleções (normais, vencidas ou deletadas).</summary>
    [ObservableProperty] private CollectionsTabKind selectedCollectionsTab = CollectionsTabKind.Normal;
    partial void OnSelectedCollectionsTabChanged(CollectionsTabKind value)
    {
        _filterDebounceCts?.Cancel();
        IsSearchingOnServer = false;
        ShowNoResultsMessage = false;

        _isClearingFiltersForTabChange = true;
        try
        {
            filterClassCode = string.Empty;
            filterProfessionalText = string.Empty;
            OnPropertyChanged(nameof(FilterClassCode));
            OnPropertyChanged(nameof(FilterProfessionalText));
            ApplyLocalFilterAllSources(string.Empty, string.Empty);
        }
        finally
        {
            _isClearingFiltersForTabChange = false;
        }

        OnPropertyChanged(nameof(VisibleCollectionsList));
        NotifyDeletedCollectionViewState();
        OnPropertyChanged(nameof(ShowLoadMoreButtonInList));
        OnPropertyChanged(nameof(IsEnabledFiltersInList));
        OnPropertyChanged(nameof(IsListAreaLoading));
        OnPropertyChanged(nameof(IsExpiredTabActive));
        OnPropertyChanged(nameof(IsDeletedTabActive));
        OnPropertyChanged(nameof(IsNormalTabActive));
        NotifyExpiredCollectionsCount();
        ClearSelectedIfNotInCurrentFilteredVisible();
        EnsureTabDataLoadedAsync(value);
    }

    /// <summary>Lista de coleções vencidas (prazo expirado). Carregada ao abrir a aba "Vencidas" pela primeira vez.</summary>
    [ObservableProperty] private ObservableCollection<ProfessionalTask> expiredCollectionsList = new();
    partial void OnExpiredCollectionsListChanged(ObservableCollection<ProfessionalTask> value)
    {
        RequestPartialAutoTreatmentClassCodesRefresh();
        OnPropertyChanged(nameof(VisibleCollectionsList));
        OnPropertyChanged(nameof(IsSelectedCollectionInExpiredList));
        OnPropertyChanged(nameof(IsDeleteCollectionButtonVisible));
    }

    [ObservableProperty] private bool expiredCollectionsListIsLoading;
    partial void OnExpiredCollectionsListIsLoadingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsListAreaLoading));
        NotifyExpiredCollectionsCount();
    }

    /// <summary>Lista de coleções com solicitação de exclusão pendente (exibida na aba Deletadas).</summary>
    [ObservableProperty] private ObservableCollection<ProfessionalTask> deletedCollectionsList = new();
    partial void OnDeletedCollectionsListChanged(ObservableCollection<ProfessionalTask> value)
    {
        RequestPartialAutoTreatmentClassCodesRefresh();
        OnPropertyChanged(nameof(VisibleCollectionsList));
    }

    /// <summary>Lista que a view deve exibir conforme a aba ativa (sempre a variante filtrada da sub-aba).</summary>
    public IEnumerable<ProfessionalTask> VisibleCollectionsList =>
        SelectedCollectionsTab == CollectionsTabKind.Deleted ? DeletedCollectionsListFiltered
        : SelectedCollectionsTab == CollectionsTabKind.Expired ? ExpiredCollectionsListFiltered
        : CollectionsListFiltered;

    /// <summary>True quando a aba "Deletadas" está ativa (para mostrar menu Restaurar nos itens).</summary>
    public bool IsDeletedTabActive => SelectedCollectionsTab == CollectionsTabKind.Deleted;
    /// <summary>True quando a aba "Vencidas" está ativa.</summary>
    public bool IsExpiredTabActive => SelectedCollectionsTab == CollectionsTabKind.Expired;

    /// <summary>Quantidade de coleções exibidas na aba Vencidas (lista filtrada).</summary>
    public int ExpiredCollectionsCount => ExpiredCollectionsListFiltered?.Count ?? 0;

    /// <summary>Rodapé com total de coleções vencidas (canto inferior esquerdo da lista).</summary>
    public bool ShowExpiredCollectionsCountFooter => IsExpiredTabActive && !IsListAreaLoading;

    void NotifyExpiredCollectionsCount()
    {
        OnPropertyChanged(nameof(ExpiredCollectionsCount));
        OnPropertyChanged(nameof(ShowExpiredCollectionsCountFooter));
    }
    /// <summary>True quando a aba "Normais" está ativa.</summary>
    public bool IsNormalTabActive => SelectedCollectionsTab == CollectionsTabKind.Normal;

    /// <summary>True quando a coleção selecionada pertence à lista de deletadas (para mostrar botão "Cancelar deleção" no detalhe).</summary>
    public bool IsSelectedCollectionInDeletedList =>
        SelectedCollectionsTab == CollectionsTabKind.Deleted && SelectedCollection != null &&
        DeletedCollectionsList.Any(c => c?.classCode == SelectedCollection.classCode);

    /// <summary>True quando a coleção selecionada está na lista de vencidas (aba "Vencidas").</summary>
    public bool IsSelectedCollectionInExpiredList =>
        SelectedCollectionsTab == CollectionsTabKind.Expired && SelectedCollection != null &&
        ExpiredCollectionsList.Any(c => c?.classCode == SelectedCollection.classCode);

    void NotifyDeletedCollectionViewState()
    {
        OnPropertyChanged(nameof(IsSelectedCollectionInDeletedList));
        OnPropertyChanged(nameof(IsSelectedCollectionInExpiredList));
        OnPropertyChanged(nameof(IsDeleteCollectionButtonVisible));
        OnPropertyChanged(nameof(IsDeleteCollectionButtonEnabled));
        NotifyTagSortBypassState();
        OnPropertyChanged(nameof(BtExportIsEnabledForView));
        OnPropertyChanged(nameof(BtDownloadHdIsEnabledForView));
        OnPropertyChanged(nameof(ExpanderAdvancedIsEnabled));
        OnPropertyChanged(nameof(ExpanderAdvancedIsVisible));
    }

    /// <summary>Temporário: permitir Tag/Separar sem aguardar upload/reconhecimento no servidor. Remover quando não for mais necessário.</summary>
    private const bool TempAllowTagSortWithoutRules = false;

    private bool TagSortRulesBypassActive =>
        TempAllowTagSortWithoutRules
        && SelectedCollection != null
        && SelectedCollection.BillingCancelled != true
        && !IsSelectedCollectionInDeletedList;

    private void NotifyTagSortBypassState()
    {
        OnPropertyChanged(nameof(BtTagSortIsEnabledForView));
        OnPropertyChanged(nameof(BtTagSortIsVisibleForView));
    }

    /// <summary>Tag/Sort habilitado apenas quando a coleção selecionada não é da lista de deletadas.</summary>
    public bool BtTagSortIsEnabledForView =>
        (BtTagSortIsEnabled || TagSortRulesBypassActive) && !IsSelectedCollectionInDeletedList;

    /// <summary>Visibilidade do botão Tag/Separar (inclui exceção temporária sem regras de progresso).</summary>
    public bool BtTagSortIsVisibleForView =>
        ActionsButtonsIsVisible || TagSortRulesBypassActive;
    /// <summary>Export habilitado apenas quando a coleção selecionada não é da lista de deletadas.</summary>
    public bool BtExportIsEnabledForView => BtExportIsEnabled && !IsSelectedCollectionInDeletedList;
    /// <summary>Download HD habilitado apenas quando a coleção selecionada não é da lista de deletadas.</summary>
    public bool BtDownloadHdIsEnabledForView => BtDownloadHdIsEnabled && !IsSelectedCollectionInDeletedList;
    /// <summary>Avançado expansível apenas quando a coleção não está cancelada e não é da lista de deletadas.</summary>
    public bool ExpanderAdvancedIsEnabled => SelectedCollection?.BillingCancelled != true && !IsSelectedCollectionInDeletedList;

    /// <summary>Expander Avançado oculto quando cobrança cancelada ou coleção deletada.</summary>
    public bool ExpanderAdvancedIsVisible => ExpanderAdvancedIsEnabled;

    [ObservableProperty] private bool deletedCollectionsListIsLoading;
    partial void OnDeletedCollectionsListIsLoadingChanged(bool value) => OnPropertyChanged(nameof(IsListAreaLoading));

    /// <summary>True quando a área da lista está em loading (conforme a aba ativa).</summary>
    public bool IsListAreaLoading =>
        SelectedCollectionsTab == CollectionsTabKind.Normal ? CollectionsListIsLoading
        : SelectedCollectionsTab == CollectionsTabKind.Expired ? ExpiredCollectionsListIsLoading
        : DeletedCollectionsListIsLoading;

    /// <summary>Mostrar botão "Carregar mais" apenas na aba de coleções normais.</summary>
    public bool ShowLoadMoreButtonInList => ShowLoadMoreButton && SelectedCollectionsTab == CollectionsTabKind.Normal;

    /// <summary>Filtros de ID / separador habilitados em todas as sub-abas (Normais, Vencidas, Lixeira).</summary>
    public bool IsEnabledFiltersInList => IsEnabledFilters;
    [ObservableProperty] private ObservableCollection<GraduateByCPF> graduatesData = new();
    [ObservableProperty] private bool updatingGraduatesData;
    [ObservableProperty] private bool copyingCollectionCpfs;
    [ObservableProperty] private bool managingCollectionCpfs;

    public bool CollectionCpfsCommandsEnabled => !CopyingCollectionCpfs && !ManagingCollectionCpfs;

    partial void OnCopyingCollectionCpfsChanged(bool value) => OnPropertyChanged(nameof(CollectionCpfsCommandsEnabled));

    partial void OnManagingCollectionCpfsChanged(bool value) => OnPropertyChanged(nameof(CollectionCpfsCommandsEnabled));
    [ObservableProperty] public bool collectionsListIsLoading = true;
    partial void OnCollectionsListIsLoadingChanged(bool value) => OnPropertyChanged(nameof(IsListAreaLoading));
    [ObservableProperty] public bool isEnabledFilters = false;
    partial void OnIsEnabledFiltersChanged(bool value) => OnPropertyChanged(nameof(IsEnabledFiltersInList));
    [ObservableProperty] public bool isSearchingOnServer = false;
    [ObservableProperty] public bool showNoResultsMessage = false;
    [ObservableProperty] public bool isUpdateProgressBars = false;
    [ObservableProperty] public int? totalPhotosForRecognition;
    [ObservableProperty] public int? totalPhotosForRecognitionDone;
    [ObservableProperty] public int? totalPhotosForAutoTreatment;
    [ObservableProperty] public int? totalPhotosForAutoTreatmentDone;
    [ObservableProperty] public bool uploadComplete = true;
    partial void OnUploadCompleteChanged(bool value) => NotifyTagSortBypassState();
    [ObservableProperty] public int? totalPhotosForOCR;
    [ObservableProperty] public int? totalPhotosForOCRDone;
    [ObservableProperty] public bool? cbUploadOnTestSystem;
    [ObservableProperty] public bool? cbAllowDeletedProductionToBeFoundAnyone;
    
    /// <summary>
    /// Indica se o combo selecionado é apenas para tratamento (sem reconhecimento facial)
    /// </summary>
    [ObservableProperty] public bool isTreatmentOnlyCombo = false;

    /// <summary>
    /// Modo "Adicionar IDs" (sem reupload): mostra apenas Graduates + nome da coleção.
    /// </summary>
    [ObservableProperty] private bool isAddIdsOnlyMode = false;

    //ProfessionalTask Props
    [ObservableProperty] public string tbCollectionName;
    partial void OnTbCollectionNameChanged(string value)
    {
        ValidateCollectionName();
    }
    public const int MinCollectionIdLength = 3;
    [ObservableProperty] public bool tbCollectionNameHasError = false;
    [ObservableProperty] public bool tbCollectionNameIsEmpty = false;
    [ObservableProperty] public bool tbCollectionNameIsTooShort = false;
    [ObservableProperty] public bool tbCollectionNameHasInvalidChars = false;
    /// <summary>"/" ou "\" no ID de uma coleção nova (ver <see cref="NewCollectionClassCodeRules"/>).</summary>
    [ObservableProperty] public bool tbCollectionNameHasFolderSeparator = false;
    [ObservableProperty] public string tbEventFolder;
    partial void OnTbEventFolderChanged(string value)
    {
        CheckPathEventFolder();
    }
    [ObservableProperty] public string tbRecFolder;
    partial void OnTbRecFolderChanged(string value)
    {
        // Se for apenas tratamento, não processar pasta de reconhecimentos
        if (IsTreatmentOnlyCombo)
        {
            TbRecFolderError = false;
            return;
        }

        if (Directory.Exists(value))
        {
            TbRecFolderError = false;
            InsertDataBasedOnRecFolderCommand();
        }
        else
            TbRecFolderError = true;
    }
    [ObservableProperty] public bool tbEventFolderError = false;
    [ObservableProperty] public bool tbRecFolderError = false;
    [ObservableProperty] public bool? cbHDBackup;
    
    /// <summary>
    /// Indica se o checkbox HD está desabilitado devido ao período de faturamento
    /// </summary>
    [ObservableProperty] public bool cbHDBackupIsDisabled = false;
    
    /// <summary>
    /// Mensagem de erro para exibir quando o HD não pode ser habilitado
    /// </summary>
    [ObservableProperty] public string cbHDBackupErrorMessage = string.Empty;

    /// <summary>
    /// HD marcado e o toggle bloqueado porque há CPF/ID na lista (paridade com WPF CreateNewClassView.UpdateCbHdBackupIsEnabled).
    /// </summary>
    [ObservableProperty] public bool cbHDBackupLockedByCpfs = false;

    /// <summary>
    /// Habilita o checkbox HD quando não está travado por faturamento nem por CPFs na lista.
    /// </summary>
    public bool CbHDBackupToggleIsEnabled => !CbHDBackupIsDisabled && !CbHDBackupLockedByCpfs;

    partial void OnCbHDBackupIsDisabledChanged(bool value) =>
        OnPropertyChanged(nameof(CbHDBackupToggleIsEnabled));

    partial void OnCbHDBackupLockedByCpfsChanged(bool value) =>
        OnPropertyChanged(nameof(CbHDBackupToggleIsEnabled));

    /// <summary>Toast: ao incluir CPF/ID em graduandos, a coleção passa a HD automaticamente.</summary>
    [ObservableProperty] public bool isGraduateHdToastVisible;

    [ObservableProperty] public string graduateHdToastMessage = string.Empty;

    private bool _graduateHdToastShownUntilCleared;
    private CancellationTokenSource? _graduateHdToastDismissCts;

    private void ShowGraduateForcesHdToast()
    {
        GraduateHdToastMessage = Loc.Tr(
            "When you add graduates with CPF/ID, the collection becomes HD automatically.",
            "Ao incluir graduandos (CPF/ID), a coleção passa a ser em HD automaticamente.");
        IsGraduateHdToastVisible = true;
        _graduateHdToastDismissCts?.Cancel();
        _graduateHdToastDismissCts = new CancellationTokenSource();
        var ct = _graduateHdToastDismissCts.Token;
        _ = DismissGraduateHdToastAfterDelayAsync(ct);
    }

    private async Task DismissGraduateHdToastAfterDelayAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(5000, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (!ct.IsCancellationRequested)
                IsGraduateHdToastVisible = false;
        });
    }
    
    /// <summary>
    /// Indica se as opções de armazenamento HD estão visíveis (quando HD está marcado)
    /// </summary>
    [ObservableProperty] public bool isHDStorageOptionsVisible = false;
    
    /// <summary>
    /// Opção de armazenamento HD por 3 meses
    /// </summary>
    [ObservableProperty] public bool? cbHDStorageThreeMonths = false;
    
    /// <summary>
    /// Opção de armazenamento HD por 2 anos
    /// </summary>
    [ObservableProperty] public bool? cbHDStorageTwoYears = false;
    
    /// <summary>
    /// Opção de armazenamento HD por 5 anos
    /// </summary>
    [ObservableProperty] public bool? cbHDStorageFiveYears = false;
    
    /// <summary>
    /// Data calculada para armazenamento de 3 meses
    /// </summary>
    public DateTimeOffset? HdStorageThreeMonthsDate => DateTimeOffset.Now.AddMonths(3);
    
    /// <summary>
    /// Data calculada para armazenamento de 2 anos
    /// </summary>
    public DateTimeOffset? HdStorageTwoYearsDate => DateTimeOffset.Now.AddYears(2);
    
    /// <summary>
    /// Data calculada para armazenamento de 5 anos
    /// </summary>
    public DateTimeOffset? HdStorageFiveYearsDate => DateTimeOffset.Now.AddYears(5);
    
    /// <summary>
    /// Data selecionada para armazenamento HD (baseada na opção escolhida)
    /// </summary>
    public DateTimeOffset? SelectedHdStorageDate
    {
        get
        {
            if (CbHDStorageThreeMonths == true)
                return HdStorageThreeMonthsDate;
            if (CbHDStorageTwoYears == true)
                return HdStorageTwoYearsDate;
            if (CbHDStorageFiveYears == true)
                return HdStorageFiveYearsDate;
            return null;
        }
    }
    
    /// <summary>
    /// Texto formatado da data de 3 meses
    /// </summary>
    public string HdStorageThreeMonthsDateText => HdStorageThreeMonthsDate?.ToString("dd/MM/yyyy") ?? "";
    
    /// <summary>
    /// Texto formatado da data de 2 anos
    /// </summary>
    public string HdStorageTwoYearsDateText => HdStorageTwoYearsDate?.ToString("dd/MM/yyyy") ?? "";
    
    /// <summary>
    /// Texto formatado da data de 5 anos
    /// </summary>
    public string HdStorageFiveYearsDateText => HdStorageFiveYearsDate?.ToString("dd/MM/yyyy") ?? "";
    
    /// <summary>
    /// Texto do preço para armazenamento HD selecionado
    /// </summary>
    [ObservableProperty] public string hdStoragePriceText = string.Empty;
    
    /// <summary>
    /// Indica se o texto do preço está visível
    /// </summary>
    public bool IsHdStoragePriceTextVisible => !string.IsNullOrEmpty(HdStoragePriceText);
    
    partial void OnHdStoragePriceTextChanged(string value)
    {
        OnPropertyChanged(nameof(IsHdStoragePriceTextVisible));
    }
    
    /// <summary>
    /// Indica se está carregando o preço
    /// </summary>
    [ObservableProperty] public bool isLoadingHDStoragePrice = false;
    
    /// <summary>
    /// Indica se pode adicionar/editar CPFs (usado para bloquear em reuploads de turmas de outro período)
    /// </summary>
    [ObservableProperty] public bool canAddCPFs = true;
    
    /// <summary>
    /// Mensagem de erro para exibir quando CPFs não podem ser adicionados
    /// </summary>
    [ObservableProperty] public string cPFsErrorMessage = string.Empty;
    
    /// <summary>
    /// Indica se o checkbox AutoTreatment está desabilitado devido ao período de faturamento
    /// </summary>
    [ObservableProperty]
    public bool cbEnableAutoTreatmentIsDisabled = false;
    
    /// <summary>
    /// Indica se o checkbox "já estão separados" está desabilitado durante reupload
    /// </summary>
    [ObservableProperty]
    public bool cbUploadedPhotosAreAlreadySortedIsDisabled = false;
    
    /// <summary>
    /// Mensagem de erro para exibir quando AutoTreatment não pode ser habilitado
    /// </summary>
    [ObservableProperty]
    public string cbEnableAutoTreatmentErrorMessage = string.Empty;

    //Buttons
    [ObservableProperty] public bool actionsButtonsIsVisible = false;
    partial void OnActionsButtonsIsVisibleChanged(bool value) => NotifyTagSortBypassState();
    [ObservableProperty] public bool showButtonsCollectionView = true;
    [ObservableProperty] public bool btTagSortIsEnabled = false;
    partial void OnBtTagSortIsEnabledChanged(bool value) => NotifyTagSortBypassState();
    [ObservableProperty] public bool btTagSortIsRunning = false;
    [ObservableProperty] public bool btExportIsEnabled = false;
    partial void OnBtExportIsEnabledChanged(bool value) => OnPropertyChanged(nameof(BtExportIsEnabledForView));
    [ObservableProperty] public bool btExportIsRunning = false;
    [ObservableProperty] public bool btReportsIsEnabled = false;
    [ObservableProperty] public bool btDownloadHdIsEnabled = false;
    partial void OnBtDownloadHdIsEnabledChanged(bool value) => OnPropertyChanged(nameof(BtDownloadHdIsEnabledForView));
    [ObservableProperty] public bool btDownloadHdIsRunning = false;
    [ObservableProperty] public bool btReEnqueueIsEnabled = true;
    [ObservableProperty] public bool btReenqueueIsRunning = false;
    [ObservableProperty] public bool btRequestManualTreatmentAllCollectionIsEnabled = true;
    [ObservableProperty] public bool btRequestManualTreatmentAllCollectionIsRunning = false;
    [ObservableProperty] public bool selectedCollectionIsCanceled;
    [ObservableProperty] public bool expanderAdvancedOptionsIsEnabled;
    partial void OnCbHDBackupChanged(bool? oldValue, bool? newValue)
    {
        // Não processar eventos enquanto estamos carregando dados de reupload
        if (_isLoadingReuploadData)
            return;
            
        // Mostrar/esconder opções de armazenamento quando HD é marcado/desmarcado
        IsHDStorageOptionsVisible = newValue == true;
        
        // Se desmarcar HD, resetar opções de armazenamento
        if (newValue == false)
        {
            CbEnableAutoTreatment = false;
            CbHDStorageThreeMonths = false;
            CbHDStorageTwoYears = false;
            CbHDStorageFiveYears = false;
        }
        else if (newValue == true)
        {
            // Por padrão, marcar 5 anos quando HD é habilitado
            CbHDStorageFiveYears = true;
            CbHDStorageThreeMonths = false;
            CbHDStorageTwoYears = false;
        }
            
        // Validar período de faturamento quando tentando habilitar HD
        if (newValue == true && IsReupload && SelectedCollection != null)
        {
            if (IsCollectionFromDifferentBillingPeriod(SelectedCollection))
            {
                // Desabilitar o checkbox e mostrar erro
                CbHDBackupIsDisabled = true;
                CbHDBackupErrorMessage = Loc.Tr("This collection is from another billing period, please create a new collection to perform an HD backup.");
                
                // Reverter o valor para false
                CbHDBackup = false;
                IsHDStorageOptionsVisible = false;
                
                // Bloquear adição de CPFs quando não é HD
                CanAddCPFs = false;
                CPFsErrorMessage = Loc.Tr("This collection is from another billing period. CPFs cannot be added or modified during reupload.");
                return;
            }
        }
    }
    
    partial void OnCbHDStorageThreeMonthsChanged(bool? oldValue, bool? newValue)
    {
        if (newValue == true)
        {
            // Se marcar 3 meses, desmarcar outras opções
            CbHDStorageTwoYears = false;
            CbHDStorageFiveYears = false;
            // Carregar preço
            LoadHDStoragePriceAsync();
        }
        else
        {
            HdStoragePriceText = string.Empty;
        }
        // Notificar mudanças nas propriedades calculadas
        OnPropertyChanged(nameof(SelectedHdStorageDate));
    }
    
    partial void OnCbHDStorageTwoYearsChanged(bool? oldValue, bool? newValue)
    {
        if (newValue == true)
        {
            // Se marcar 2 anos, desmarcar outras opções
            CbHDStorageThreeMonths = false;
            CbHDStorageFiveYears = false;
            // Carregar preço
            LoadHDStoragePriceAsync();
        }
        else
        {
            HdStoragePriceText = string.Empty;
        }
        // Notificar mudanças nas propriedades calculadas
        OnPropertyChanged(nameof(SelectedHdStorageDate));
    }
    
    partial void OnCbHDStorageFiveYearsChanged(bool? oldValue, bool? newValue)
    {
        if (newValue == true)
        {
            // Se marcar 5 anos, desmarcar outras opções
            CbHDStorageThreeMonths = false;
            CbHDStorageTwoYears = false;
            // Carregar preço
            LoadHDStoragePriceAsync();
        }
        else
        {
            HdStoragePriceText = string.Empty;
        }
        // Notificar mudanças nas propriedades calculadas
        OnPropertyChanged(nameof(SelectedHdStorageDate));
    }
    
    private async void LoadHDStoragePriceAsync()
    {
        // Verifica se há data de armazenamento selecionada
        if (!SelectedHdStorageDate.HasValue)
        {
            HdStoragePriceText = string.Empty;
            return;
        }
        
        try
        {
            IsLoadingHDStoragePrice = true;
            HdStoragePriceText = Loc.Tr("Loading price...");
            
            if (GlobalAppStateViewModel.lfc == null)
            {
                HdStoragePriceText = Loc.Tr("Error loading price");
                return;
            }
            
            // Determina se é coleção nova ou existente
            bool isNewCollection = SelectedCollection == null || string.IsNullOrEmpty(SelectedCollection.classCode);
            
            // Para coleção nova: oldScheduledDeletionDate = data de hoje, isCollectionCreation = true
            // Para coleção existente: oldScheduledDeletionDate = ScheduledDeletionDate da coleção, isCollectionCreation = false
            DateTimeOffset oldDate;
            string classCodeToUse;
            
            if (isNewCollection)
            {
                // Coleção nova: usa data de hoje como oldScheduledDeletionDate
                oldDate = DateTimeOffset.Now;
                classCodeToUse = TbCollectionName ?? "new_collection"; // Usa nome temporário se não houver classCode
            }
            else
            {
                // Coleção existente: usa ScheduledDeletionDate da coleção
                oldDate = SelectedCollection.ScheduledDeletionDate ?? DateTimeOffset.Now;
                classCodeToUse = SelectedCollection.classCode;
            }
            
            // Sempre enviar newScheduledDeletionDate com 5 horas a mais (05:00 UTC em vez de 00:00)
            var newDateTimeOffset = SelectedHdStorageDate.Value.ToUniversalTime().AddHours(5);
            
            var result = await GlobalAppStateViewModel.lfc.SimulateExtendScheduledDeletionDate(
                classCodeToUse,
                oldDate.ToUniversalTime(),
                newDateTimeOffset,
                isNewCollection // isCollectionCreation
            );
            
            if (result != null && result.success == true && result.Content != null)
            {
                // Para coleção nova, usamos o preço diário por foto retornado pelo backend
                // Para coleção existente, usamos o valor total retornado
                if (isNewCollection)
                {
                    // Para coleção nova, o backend retorna o preço diário por foto em centavos,
                    // então dividimos por 100 para exibir em reais.
                    double dailyPricePerPhotoInReais = result.Content.DailyPricePerPhoto / 100.0;
                    
                    // Calcula o preço por mês (assumindo 30 dias por mês)
                    int daysPerMonth = 30;
                    double monthlyPricePerPhoto = dailyPricePerPhotoInReais * daysPerMonth;
                    
                    // Formata com 4 casas decimais e substitui ponto por vírgula (formato brasileiro)
                    string monthlyPriceFormatted = monthlyPricePerPhoto.ToString("F4", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',');
                    HdStoragePriceText = Loc.Tr("Price per photo per month:") + $" R$ {monthlyPriceFormatted}";
                }
                else
                {
                    // Para coleção existente, o backend retorna o valor total em centavos,
                    // então dividimos por 100 para exibir em reais.
                    double totalPrice = result.Content.TotalValue / 100.0;
                    HdStoragePriceText = Loc.Tr("Price:") + $" R$ {totalPrice:F2}";
                }
            }
            else
            {
                HdStoragePriceText = Loc.Tr("Error loading price");
            }
        }
        catch (Exception ex)
        {
            HdStoragePriceText = Loc.Tr("Error loading price");
        }
        finally
        {
            IsLoadingHDStoragePrice = false;
        }
    }
    
    [RelayCommand]
    private void SelectHDStorageThreeMonths()
    {
        CbHDStorageThreeMonths = true;
    }
    
    [RelayCommand]
    private void SelectHDStorageTwoYears()
    {
        CbHDStorageTwoYears = true;
    }
    
    [RelayCommand]
    private void SelectHDStorageFiveYears()
    {
        CbHDStorageFiveYears = true;
    }


    [ObservableProperty] public bool? cbEnableAutoTreatment;
    partial void OnCbEnableAutoTreatmentChanged(bool? oldValue, bool? newValue)
    {
        // Não processar eventos enquanto estamos carregando dados de reupload
        if (_isLoadingReuploadData)
            return;
            
        // Bloquear habilitação de AutoTreatment em turmas de outro período de faturamento
        if (newValue == true && IsReupload && SelectedCollection != null)
        {
            if (IsCollectionFromDifferentBillingPeriod(SelectedCollection))
            {
                // Desabilitar o checkbox e mostrar erro
                CbEnableAutoTreatmentIsDisabled = true;
                CbEnableAutoTreatmentErrorMessage = Loc.Tr("This collection is from another billing period, please create a new collection to enable automatic enhancement.");
                
                // Reverter o valor para false
                CbEnableAutoTreatment = false;
                return;
            }
        }
        
        if (newValue == true)
        {
            CbHDBackup = true;
        }

        SyncShowPhotosTreatmentDefaultsFromAutoTreatmentState();
    }

    private void SyncShowPhotosTreatmentDefaultsFromAutoTreatmentState()
    {
        if (CbEnableAutoTreatment == true)
        {
            if (CbShowPhotosWithFacialEnhancementByDefault == null)
                CbShowPhotosWithFacialEnhancementByDefault = false;
            if (CbShowPhotosWithColorCorrectionByDefault == null)
                CbShowPhotosWithColorCorrectionByDefault = false;
        }
        else
        {
            CbShowPhotosWithFacialEnhancementByDefault = null;
            CbShowPhotosWithColorCorrectionByDefault = null;
        }
    }
    [ObservableProperty] public bool? cbEnableAutoExclusion = true;
    [ObservableProperty] public bool? cbEnablePhotoSales;
    partial void OnCbEnablePhotoSalesChanged(bool? value)
    {
        if (value == true && (TbPricePerPhotoForSellingOnline ?? 0) < MinPhotoSalesPriceReais)
            TbPricePerPhotoForSellingOnline = MinPhotoSalesPriceReais;
    }

    [ObservableProperty] public bool? cbGraduatesCanViewAllPhotosFromThisClassCode;
    [ObservableProperty] public bool? cbPhotosCannotHaveWatermarks;
    /// <summary>Preço mínimo de venda (acima de zero). Valores válidos: 0 ou &gt;= 5.</summary>
    public const double MinPhotoSalesPriceReais = 5.0;
    private bool _isNormalizingPhotoSalesPrice;
    private double _lastNormalizedPhotoSalesPrice;
    [ObservableProperty] public double? tbPricePerPhotoForSellingOnline;
    /// <summary>
    /// Aceita 0; de 0 sobe direto para 5 (não permite 0,01…4,99).
    /// De 5 para baixo volta para 0.
    /// </summary>
    partial void OnTbPricePerPhotoForSellingOnlineChanged(double? value)
    {
        if (_isNormalizingPhotoSalesPrice)
            return;

        var raw = value ?? 0;
        double normalized;
        if (raw <= 0)
            normalized = 0;
        else if (raw < MinPhotoSalesPriceReais)
        {
            if (_lastNormalizedPhotoSalesPrice >= MinPhotoSalesPriceReais && raw < _lastNormalizedPhotoSalesPrice)
                normalized = 0;
            else
                normalized = MinPhotoSalesPriceReais;
        }
        else
            normalized = raw;

        _lastNormalizedPhotoSalesPrice = normalized;

        if (value is null || Math.Abs(normalized - raw) > 0.0001)
        {
            _isNormalizingPhotoSalesPrice = true;
            try
            {
                TbPricePerPhotoForSellingOnline = normalized;
            }
            finally
            {
                _isNormalizingPhotoSalesPrice = false;
            }
        }
    }
    [ObservableProperty] public double? tbTotalPhotosForFreePerGraduate;
    [ObservableProperty] public bool? cbAllowCPFsToSeeAllPhotos;
    partial void OnCbAllowCPFsToSeeAllPhotosChanged(bool? value)
    {
        OnPropertyChanged(nameof(IsTotalPhotosForFreePerGraduateVisible));
        if (value != true)
            CbPhotosCannotHaveWatermarks = false;
        else
            CbGraduatesCanViewAllPhotosFromThisClassCode =
                PhotoApprovalRules.CollectionDefault(openToEveryone: true, CbGraduatesCanViewAllPhotosFromThisClassCode);
    }
    [ObservableProperty] public bool? cbUploadedPhotosAreAlreadySorted;
    [ObservableProperty] public string tbProfessionalTaskDescription;
    [ObservableProperty] public string? autoTreatmentVersion;
    [ObservableProperty] public bool isReupload = false;
    /// <summary>Modo somente leitura das configurações da coleção (sem reupload).</summary>
    [ObservableProperty] public bool isViewingCollectionConfig = false;

    public bool NewCollectionFormIsEnabled => !IsCreatingCollection && !IsViewingCollectionConfig;
    public bool IsCreateCollectionButtonVisible => !IsReupload && !IsViewingCollectionConfig;
    public bool IsReuploadActionButtonsVisible => IsReupload && !IsViewingCollectionConfig;

    partial void OnIsCreatingCollectionChanged(bool value) => OnPropertyChanged(nameof(NewCollectionFormIsEnabled));
    partial void OnIsReuploadChanged(bool value)
    {
        OnPropertyChanged(nameof(IsCreateCollectionButtonVisible));
        OnPropertyChanged(nameof(IsReuploadActionButtonsVisible));
        OnPropertyChanged(nameof(IsCreatingNewCollectionId));
        ValidateCollectionName();
    }
    partial void OnIsViewingCollectionConfigChanged(bool value)
    {
        OnPropertyChanged(nameof(NewCollectionFormIsEnabled));
        OnPropertyChanged(nameof(IsCreateCollectionButtonVisible));
        OnPropertyChanged(nameof(IsReuploadActionButtonsVisible));
        OnPropertyChanged(nameof(IsCreatingNewCollectionId));
        ValidateCollectionName();
        RefreshViewedCollectionCombo();
    }
    [ObservableProperty] public bool? cbOcr;
    [ObservableProperty] public bool? cbShowPhotosWithFacialEnhancementByDefault;
    [ObservableProperty] public bool? cbShowPhotosWithColorCorrectionByDefault;

    [ObservableProperty] public bool expanderAdvancedOptions;
    [ObservableProperty] public int scrollComponentNewCollection = 0;
    [ObservableProperty] public ObservableCollection<ClassSeparationFile> classSeparationFiles = new();
    [ObservableProperty] public ClassSeparationFile selectedSeparationFile;
    partial void OnSelectedSeparationFileChanged(ClassSeparationFile value)
    {
        UpdateSeparationProgress();
        OpenSeparationFileDirectoryCommand.NotifyCanExecuteChanged();
    }

    private bool CanOpenSeparationFileDirectory =>
        SelectedSeparationFile != null
        && SelectedSeparationFile.FileLocationType == ClassSeparationFile.FileLocationTypes.LOCAL
        && !string.IsNullOrWhiteSpace(SelectedSeparationFile.FilePathInLocalDisk);

    [RelayCommand(CanExecute = nameof(CanOpenSeparationFileDirectory))]
    private void OpenSeparationFileDirectory()
    {
        if (SelectedSeparationFile?.FilePathInLocalDisk == null) return;
        try
        {
            var path = SelectedSeparationFile.FilePathInLocalDisk.Trim();
            // Abrir a pasta Save (onde está o separacao.hermes)
            var saveDir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(saveDir) && Directory.Exists(saveDir))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{saveDir}\"") { UseShellExecute = true });
                return;
            }
            // Fallback: pasta pai (ex.: .../17_03_2026__13_04_TesteEmbaralhamento)
            var parentDir = Path.GetDirectoryName(saveDir);
            if (!string.IsNullOrWhiteSpace(parentDir) && Directory.Exists(parentDir))
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{parentDir}\"") { UseShellExecute = true });
        }
        catch
        {
            // best-effort: não interromper se o Explorer falhar
        }
    }

    [ObservableProperty] public bool classSeparationFilesIsVisible;
    [ObservableProperty] public bool isCreatingCollection = false;
    [ObservableProperty] public ObservableCollection<CollectionComboOptions> dynamicCombos = new();
    partial void OnDynamicCombosChanged(ObservableCollection<CollectionComboOptions> value)
    {
        OnPropertyChanged(nameof(HasCombos));
        OnPropertyChanged(nameof(NoCombosAvailable));
    }
    
    /// <summary>
    /// Indica se há combos disponíveis
    /// </summary>
    public bool HasCombos => DynamicCombos != null && DynamicCombos.Count > 0;
    
    /// <summary>
    /// Indica se não há combos disponíveis (para exibir mensagem de fallback)
    /// </summary>
    public bool NoCombosAvailable => DynamicCombos == null || DynamicCombos.Count == 0;

    /// <summary>
    /// Exibe o campo "Total de fotos grátis por formando" quando há pelo menos um formando com CPF ou quando o checkbox "Permitir que as fotos sejam encontradas por qualquer pessoa" está marcado.
    /// </summary>
    public bool IsTotalPhotosForFreePerGraduateVisible => (CbAllowCPFsToSeeAllPhotos == true) || (GraduatesData?.Any(g => !string.IsNullOrWhiteSpace(g?.CPF)) == true);

    /// <summary>Visibilidade do campo de pasta de reconhecimentos (não aparece em combo apenas tratamento).</summary>
    public bool RecFolderFieldIsVisible => !IsTreatmentOnlyCombo;

    partial void OnIsTreatmentOnlyComboChanged(bool value) => OnPropertyChanged(nameof(RecFolderFieldIsVisible));

    [ObservableProperty] public bool componentNewCollectionIsEnabled = true;
    [ObservableProperty] public bool loadProfessionalsIsRunning = false;
    private Task? _loadProfessionalsTask;
    private bool _professionalsLoaded;
    private CancellationTokenSource? _professionalFilterCts;
    private string? _removeInFlightUsername;

    [ObservableProperty] public List<Professional> professionals = new();
    [ObservableProperty] public Professional selectedProfessional;
    private bool isFirstProfessionalSelection = true;
    partial void OnSelectedProfessionalChanged(Professional value)
    {
        // Não volta para a última view na primeira seleção automática
        if (value == null)
            return;

        var wasViewingCollection = SelectedCollection != null && ActiveComponent == ActiveViews.CollectionView;
        
        // Não voltar quando estamos apenas abrindo a lista (LoadProfessionals define SelectedProfessional e fechava a lista no 1º clique)
        if (!isFirstProfessionalSelection && !wasViewingCollection && !_isOpeningSelectProfessionalView)
        {
            BackLasViewCommand();
        }
        isFirstProfessionalSelection = false;
        
        // Só atualizar e salvar o separador quando o usuário escolher um profissional DIFERENTE do atual da coleção
        // (evita salvar ao abrir a lista, quando LoadProfessionals define SelectedProfessional = Professionals[0])
        if (SelectedCollection != null && value.username != SelectedCollection.professionalLogin)
        {
            SelectedCollection.professionalLogin = SelectedProfessional.username;
            _ = SaveCollectionSeparatorChange();
        }
        CurrentProfessionalName = SelectedProfessional.username;
        
        // Só voltar para a view da coleção se o usuário realmente escolheu um separador (não quando estamos apenas abrindo a lista)
        if (wasViewingCollection && !_isOpeningSelectProfessionalView)
        {
            ActiveComponent = ActiveViews.CollectionView;
        }

    }
    
    private async Task SaveCollectionSeparatorChange()
    {
        if (SelectedCollection == null || GlobalAppStateViewModel.lfc == null)
            return;
            
        IsChangingSeparator = true;
        try
        {
            // Criar um ProfessionalTask apenas com as informações necessárias para atualizar o separador
            // CORREÇÃO: Normalizar os paths removendo barras finais para evitar duplicação no backend
            ProfessionalTask pt = new ProfessionalTask()
            {
                professionalLogin = SelectedProfessional.username,
                classCode = SelectedCollection.classCode,
                companyUsername = SelectedCollection.companyUsername,
                // Manter os valores atuais da coleção (normalizados)
                originalClassFolder = SelectedCollection.originalClassFolder?.TrimEnd('\\', '/'),
                originalEventsFolder = SelectedCollection.originalEventsFolder?.TrimEnd('\\', '/'),
                originalRecFolder = SelectedCollection.originalRecFolder?.TrimEnd('\\', '/'),
                UploadOnTestSystem = SelectedCollection.UploadOnTestSystem ?? false,
                EnableFaceRelevanceDetection = SelectedCollection.EnableFaceRelevanceDetection,
                AutoTreatment = SelectedCollection.AutoTreatment,
                UploadPhotosAreAlreadySorted = SelectedCollection.UploadPhotosAreAlreadySorted,
                AllowCPFsToSeeAllPhotos = SelectedCollection.AllowCPFsToSeeAllPhotos,
                UploadHD = SelectedCollection.UploadHD,
                UploadComplete = SelectedCollection.UploadComplete,
                Description = SelectedCollection.Description,
                EnablePhotosSales = SelectedCollection.EnablePhotosSales,
                PhotosCannotHaveWatermarks = SelectedCollection.PhotosCannotHaveWatermarks,
                PricePerPhotoForSellingOnlineInCents = SelectedCollection.PricePerPhotoForSellingOnlineInCents,
                TotalPhotosForFreePerGraduate = SelectedCollection.TotalPhotosForFreePerGraduate,
                GraduatesCanViewAllPhotosFromThisClassCode = SelectedCollection.GraduatesCanViewAllPhotosFromThisClassCode,
                OCR = SelectedCollection.OCR,
                AllowDeletedProductionToBeFoundAnyone = SelectedCollection.AllowDeletedProductionToBeFoundAnyone,
                ShowPhotosWithFacialEnhancementByDefault = SelectedCollection.AutoTreatment == true ? SelectedCollection.ShowPhotosWithFacialEnhancementByDefault : null,
                ShowPhotosWithColorCorrectionByDefault = SelectedCollection.AutoTreatment == true ? SelectedCollection.ShowPhotosWithColorCorrectionByDefault : null,
            };
            
            // Salvar o classCode antes de atualizar a lista (para evitar NullReferenceException)
            var currentClassCode = SelectedCollection.classCode;
            
            // Atualizar apenas o separador (sem alterar as fotos)
            var r = await GlobalAppStateViewModel.lfc.UpdateOrCreateProfessionalTaskAsync(pt, new List<string>(), new List<string>());
            if (r != null && r.success)
            {
                // Atualizar apenas a PT específica (não recarregar toda a lista de coleções)
                var updatedCollection = await GlobalAppStateViewModel.lfc.GetProfessionalTask(currentClassCode);
                if (updatedCollection != null)
                {
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        UpdateCollectionInList(updatedCollection, currentClassCode);
                        var collectionInList = CollectionsList.FirstOrDefault(c => c.classCode == currentClassCode);
                        if (collectionInList != null)
                        {
                            if (SelectedCollection != collectionInList)
                            {
                                _isUpdatingSelectedCollection = true;
                                SelectedCollection = collectionInList;
                                _isUpdatingSelectedCollection = false;
                            }
                            else
                            {
                                OnPropertyChanged(nameof(SelectedCollection));
                            }
                        }
                    });
                }
            }
            else
            {
                GlobalAppStateViewModel.Instance.ShowDialogOk(r?.message ?? "Erro ao atualizar o separador da coleção.");
            }
        }
        catch (Exception ex)
        {
            GlobalAppStateViewModel.Instance.ShowDialogOk($"Erro ao salvar alteração do separador: {ex.Message}");
        }
        finally
        {
            IsChangingSeparator = false;
        }
    }
    
    [ObservableProperty] public string currentProfessionalName;
    [ObservableProperty] public bool isChangingSeparator = false;

    //FREE TRIAL PROPERTIES
    //[ObservableProperty] public bool accountInPeriodFreeTrial = false;
    //[ObservableProperty] public string? freePhotosRemainingInTrialPeriod;
    //[ObservableProperty] public double currentPercentagePhotosFreeTrialRemaining;
    //[ObservableProperty] public string freeTrialExpiryDate = "N/A";
    //[ObservableProperty] public bool isFirstUse = false;
    [ObservableProperty] public RemainingFreeTrialPhotosResult remainingFreeTrialPhotosResult = new RemainingFreeTrialPhotosResult { IsFreeTrialActive = false };


    //PPP
    [ObservableProperty] public bool resumeSeparationFileComponentIsVisible;
    [ObservableProperty] public SeparationProgress? separationProgressValue;
    [ObservableProperty] public string labelPercentNotSeparated;
    [ObservableProperty] public string labelPercentSeparated;
    [ObservableProperty] public double separatedRectHeight;
    [ObservableProperty] public double notSeparatedRectHeight;
    [ObservableProperty] public ServerProgress? serverProgressValues;
    partial void OnServerProgressValuesChanged(ServerProgress? value) => OnPropertyChanged(nameof(IsReprocessButtonVisible));

    /// <summary>
    /// Botão "Solicitar Reprocessamento" só aparece quando o progresso da coleção ainda não está 100%.
    /// </summary>
    public bool IsReprocessButtonVisible =>
        CollectionReprocessRules.ShouldShowReprocessButton(
            ServerProgressValues != null && SelectedCollection != null,
            IsServerProgressFullyComplete());

    public ObservableCollection<string> BlockTypeOptions { get; } =
    new ObservableCollection<string> { "WATERMARK", "ACCESS_DENIED" };

    [ObservableProperty] private AddIdsViewModel? addIdsVm;
    [ObservableProperty] private EditIdsViewModel? editIdsVm;

    [ObservableProperty] public ProfessionalTask selectedCollectionForCancelBilling;
    [ObservableProperty] public bool cancelBillingIsRunning;

    [ObservableProperty] public bool reportsContainerIsVisible = false;

    [ObservableProperty] public bool generatingGeneralReport = false;
    [ObservableProperty] public bool generatingReportPerGraduate = false;

    // Add New Professional Properties
    [ObservableProperty] public string tbNewProfessionalSurname = "";
    [ObservableProperty] public string tbNewProfessionalUsername = "";
    [ObservableProperty] public string tbNewProfessionalEmail = "";
    [ObservableProperty] public string tbNewProfessionalConfirmEmail = "";
    [ObservableProperty] public bool createProfessionalIsRunning = false;
    [ObservableProperty] public string createProfessionalErrorMessage = "";
    [ObservableProperty] public string createProfessionalSuccessMessage = "";

    // Professional list UI
    [ObservableProperty] public string professionalSearchText = "";
    [ObservableProperty] public bool removeProfessionalIsRunning = false;
    [ObservableProperty] public bool isProfessionalSearchPending = false;
    [ObservableProperty] public bool isProfessionalFilterBusy = false;
    [ObservableProperty] public bool isProfessionalToastVisible = false;
    [ObservableProperty] public string professionalToastMessage = string.Empty;
    [ObservableProperty] private ObservableCollection<Professional> filteredProfessionals = new();

    public bool ShowProfessionalBusyIndicator =>
        LoadProfessionalsIsRunning || IsProfessionalSearchPending || IsProfessionalFilterBusy;

    public bool ShowProfessionalListEmptyState =>
        !LoadProfessionalsIsRunning && !IsProfessionalFilterBusy && FilteredProfessionals.Count == 0;

    public bool ShowProfessionalListContent =>
        !LoadProfessionalsIsRunning && FilteredProfessionals.Count > 0;

    public string ProfessionalCountLabel
    {
        get
        {
            var total = Professionals?.Count ?? 0;
            var shown = FilteredProfessionals.Count;
            if (string.IsNullOrWhiteSpace(ProfessionalSearchText))
                return total == 1
                    ? Loc.Tr("1 professional available", "1 profissional disponível")
                    : string.Format(Loc.Tr("{0} professionals available", "{0} profissionais disponíveis"), total);
            return string.Format(Loc.Tr("Showing {0} of {1}", "Exibindo {0} de {1}"), shown, total);
        }
    }

    partial void OnProfessionalSearchTextChanged(string value)
    {
        IsProfessionalSearchPending = true;
        OnPropertyChanged(nameof(ShowProfessionalBusyIndicator));
        ScheduleProfessionalFilter();
    }

    partial void OnLoadProfessionalsIsRunningChanged(bool value)
    {
        NotifyProfessionalListUiChanged();
    }

    partial void OnIsProfessionalSearchPendingChanged(bool value) => OnPropertyChanged(nameof(ShowProfessionalBusyIndicator));
    partial void OnIsProfessionalFilterBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowProfessionalBusyIndicator));
        NotifyProfessionalListUiChanged();
    }

    private void NotifyProfessionalListUiChanged()
    {
        OnPropertyChanged(nameof(ShowProfessionalListEmptyState));
        OnPropertyChanged(nameof(ShowProfessionalListContent));
        OnPropertyChanged(nameof(ShowProfessionalBusyIndicator));
        OnPropertyChanged(nameof(ProfessionalCountLabel));
    }

    private void ScheduleProfessionalFilter()
    {
        _professionalFilterCts?.Cancel();
        _professionalFilterCts = new CancellationTokenSource();
        var ct = _professionalFilterCts.Token;
        _ = ApplyProfessionalFilterDebouncedAsync(ct);
    }

    private async Task ApplyProfessionalFilterDebouncedAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(300, ct);
            IsProfessionalSearchPending = false;
            await ApplyProfessionalFilterAsync(ct);
        }
        catch (OperationCanceledException)
        {
            // Nova digitação cancelou este ciclo.
        }
    }

    // Load More Button Properties
    [ObservableProperty] public bool showLoadMoreButton = true;
    partial void OnShowLoadMoreButtonChanged(bool value) => OnPropertyChanged(nameof(ShowLoadMoreButtonInList));
    [ObservableProperty] public bool isLoadingMoreTasks = false;
    partial void OnIsLoadingMoreTasksChanged(bool value)
    {
        // Atualiza o texto do botão quando o estado de carregamento muda
        UpdateLoadOldButtonText();
    }
    [ObservableProperty] public bool hasLoadedAllTasks = false;
    
    // CORREÇÃO: Propriedade para texto dinâmico do botão "Load old"
    [ObservableProperty] public string loadOldButtonText = "";


    public CollectionsViewModel()
    {
        Instance = this;
        LoadProfessionalTasks();
        
        // CORREÇÃO: Inicializa o texto do botão e escuta mudanças de idioma
        UpdateLoadOldButtonText();
        App.LanguageChanged += OnLanguageChanged;
        ThemeManager.ThemeApplied += OnApplicationThemeApplied;
        // Tema já pode ter sido aplicado antes do VM existir — alinha conversores das abas ao tema atual
        Dispatcher.UIThread.Post(() => OnApplicationThemeApplied(this, EventArgs.Empty), DispatcherPriority.Loaded);
        _ = LoadProfessionalsAsync();
        _ = LoadCompanyDetailsAsync();
        GetInfosAboutFreeTrialPeriod();
        LoadDynamicCombos();
        
        GraduatesData.CollectionChanged += GraduatesData_CollectionChanged;
        
        // Observar mudanças nas mensagens não lidas para decidir view inicial
        InitializeMessagesViewLogic();
        
        _timerServerProgress = new System.Timers.Timer();
        _timerServerProgress.AutoReset = false;
        _timerServerProgress.Elapsed += (_, _) =>
        {
            if (ActiveComponent != ActiveViews.CollectionView || SelectedCollection == null) return;
            _ = Dispatcher.UIThread.InvokeAsync(async () =>
            {
                await RefreshServerProgressAndRelatedUI();
                RefreshServerProgressPollingState();
            });
        };

        _timerSeparationProgress = new System.Timers.Timer();
        _timerSeparationProgress.AutoReset = false;
        _timerSeparationProgress.Elapsed += (_, _) =>
        {
            if (ActiveComponent != ActiveViews.CollectionView || SelectedCollection == null) return;
            _ = Dispatcher.UIThread.InvokeAsync(async () =>
            {
                await UpdateSeparationProgress();
                RefreshSeparationProgressPollingState();
            });
        };

        RefreshServerProgressPollingState();

        _timerCollectionsListRefresh = new System.Timers.Timer
        {
            AutoReset = true,
            Interval = CollectionsListRefreshSettings.Interval.TotalMilliseconds
        };
        _timerCollectionsListRefresh.Elapsed += (_, _) => _ = RefreshCollectionsListSilently();
        _timerCollectionsListRefresh.Start();
    }

    private readonly HashSet<INotifyPropertyChanged> _graduatePropertyChangedSubscriptions = new();

    private void GraduatesData_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(IsTotalPhotosForFreePerGraduateVisible));
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            foreach (var inpc in _graduatePropertyChangedSubscriptions)
                inpc.PropertyChanged -= GraduateByCPF_PropertyChanged;
            _graduatePropertyChangedSubscriptions.Clear();
            UpdateHdBackupStateFromGraduatesData();
            return;
        }
        if (e.NewItems != null)
        {
            foreach (var item in e.NewItems.Cast<GraduateByCPF>())
            {
                if (item is INotifyPropertyChanged inpc)
                {
                    inpc.PropertyChanged += GraduateByCPF_PropertyChanged;
                    _graduatePropertyChangedSubscriptions.Add(inpc);
                }
            }
        }
        if (e.OldItems != null)
        {
            foreach (var item in e.OldItems.Cast<GraduateByCPF>())
            {
                if (item is INotifyPropertyChanged inpc)
                {
                    inpc.PropertyChanged -= GraduateByCPF_PropertyChanged;
                    _graduatePropertyChangedSubscriptions.Remove(inpc);
                }
            }
        }
        UpdateHdBackupStateFromGraduatesData();
    }

    private void GraduateByCPF_PropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GraduateByCPF.CPF))
        {
            OnPropertyChanged(nameof(IsTotalPhotosForFreePerGraduateVisible));
            UpdateHdBackupStateFromGraduatesData();
        }
    }

    /// <summary>
    /// Com CPF/ID na lista, o backup HD fica obrigatório e o toggle é desabilitado (igual ao dashboard WPF).
    /// </summary>
    private void UpdateHdBackupStateFromGraduatesData()
    {
        var hasCpfs = GraduatesData != null &&
                      GraduatesData.Any(static g => g != null && !string.IsNullOrWhiteSpace(g.CPF));
        CbHDBackupLockedByCpfs = hasCpfs;
        if (hasCpfs && CbHDBackup != true)
            CbHDBackup = true;

        if (hasCpfs && !_graduateHdToastShownUntilCleared)
        {
            _graduateHdToastShownUntilCleared = true;
            ShowGraduateForcesHdToast();
        }
        else if (!hasCpfs)
            _graduateHdToastShownUntilCleared = false;
    }

    private bool _hasCheckedInitialMessages = false;
    private bool _userManuallyNavigatedToMessages = false;

    // --- Timer: progresso no servidor (rec, OCR, tratamento) ---
    private System.Timers.Timer? _timerServerProgress;
    private const int ServerProgressPollingIntervalWhenLoadingMinMs = 10000;
    private const int ServerProgressPollingIntervalWhenLoadingMaxMs = 420000;
    private const int ServerProgressPollingIntervalFallbackMs = 60000;

    // --- Timer: tagadas/não tagadas (arquivo de separação) ---
    private System.Timers.Timer? _timerSeparationProgress;
    private const int SeparationProgressPollingIntervalMinMs = 60000;   // 1 min
    private const int SeparationProgressPollingIntervalMaxMs = 600000;   // 10 min

    // --- Timer: lista de coleções ---
    private System.Timers.Timer? _timerCollectionsListRefresh;

    /// <summary>
    /// Fotos que não esperam mais pelo reconhecimento: as reconhecidas mais as RECOGNITION_NOT_REQUESTED (foto de
    /// upload direto com arquivo irregular, que nunca será reconhecida). Coleção que chega já separada segue como
    /// antes: só as reconhecidas contam.
    /// </summary>
    private int RecognitionSettledCount()
    {
        if (ServerProgressValues == null) return 0;
        return SelectedCollection?.UploadPhotosAreAlreadySorted == true
            ? ServerProgressValues.done
            : ServerProgressValues.GetRecognitionSettled();
    }

    /// <summary>Indica se rec + OCR + tratamento estão em 100%. Se true, não faz polling; só atualiza ao clicar na coleção.</summary>
    private bool IsServerProgressFullyComplete()
    {
        if (ServerProgressValues == null || SelectedCollection == null) return false;
        return CollectionReprocessRules.IsFullyComplete(
            ServerProgressValues.total,
            RecognitionSettledCount(),
            ServerProgressValues.ocr,
            ServerProgressValues.autoTreated,
            SelectedCollection.OCR == true,
            SelectedCollection.AutoTreatment == true);
    }

    /// <summary>Indica se todas as fotos do arquivo de separação estão tagadas. Se true, não faz polling; só atualiza ao clicar.</summary>
    private bool IsSeparationProgressFullyTagged()
    {
        if (SelectedSeparationFile == null || SeparationProgressValue == null) return true;
        if (SeparationProgressValue.totalPhotos == 0) return true;
        return SeparationProgressValue.emptyPhotos == 0;
    }

    /// <summary>Intervalo para polling do servidor (rec/OCR/tratamento). Só usado quando não está 100%.</summary>
    private double GetServerProgressPollingIntervalMs()
    {
        if (SelectedCollection == null) return ServerProgressPollingIntervalFallbackMs;
        var totalPhotos = (SelectedCollection.eventPhotos ?? 0) + (SelectedCollection.recognitionPhotos ?? 0);
        return Math.Min(Math.Max(ServerProgressPollingIntervalWhenLoadingMinMs, totalPhotos * 50), ServerProgressPollingIntervalWhenLoadingMaxMs);
    }

    /// <summary>Intervalo para polling de tagadas/não tagadas. Dinâmico entre 1 min e 10 min.</summary>
    private double GetSeparationProgressPollingIntervalMs()
    {
        if (SeparationProgressValue == null || SeparationProgressValue.totalPhotos <= 0)
            return SeparationProgressPollingIntervalMinMs;
        var total = SeparationProgressValue.totalPhotos;
        return Math.Min(SeparationProgressPollingIntervalMaxMs, Math.Max(SeparationProgressPollingIntervalMinMs, total * 150));
    }

    /// <summary>Atualiza apenas progresso do servidor (rec, OCR, tratamento) e UI que depende dele. Usado pelo timer e ao clicar na coleção.</summary>
    private async Task RefreshServerProgressAndRelatedUI()
    {
        if (SelectedCollection == null) return;
        try
        {
            IsUpdateProgressBars = true;
            ActionsButtonsIsVisible = false;
            await UpdateProgressBars();
            if (SelectedCollection != null)
                await UpdateClassSeparationFile(SelectedCollection.classCode);
            SelectedCollectionIsCanceled = SelectedCollection?.BillingCancelled == true;
            UploadComplete = SelectedCollection?.UploadComplete == true;
            if (ServerProgressValues != null)
                BtTagSortIsEnabled = RecognitionSettledCount() >= ServerProgressValues.total;
            if (ServerProgressValues != null && RecognitionSettledCount() >= ServerProgressValues.total)
                ActionsButtonsIsVisible = true;
            BtExportIsEnabled = SelectedSeparationFile != null;
            BtDownloadHdIsEnabled = SelectedCollection?.UploadHD == true;
            if (SelectedCollection?.BillingCancelled == true)
            {
                BtTagSortIsEnabled = false;
                BtExportIsEnabled = false;
                BtReportsIsEnabled = false;
                BtDownloadHdIsEnabled = false;
            }
        }
        finally
        {
            IsUpdateProgressBars = false;
            NotifyTagSortBypassState();
            OnPropertyChanged(nameof(IsReprocessButtonVisible));
        }
    }

    /// <summary>Liga/desliga o timer de progresso do servidor: desliga se 100% ou sem coleção; senão agenda próximo disparo.</summary>
    private void RefreshServerProgressPollingState()
    {
        _timerServerProgress?.Stop();
        if (ActiveComponent != ActiveViews.CollectionView || SelectedCollection == null) return;
        if (IsServerProgressFullyComplete()) return;
        _timerServerProgress!.Interval = GetServerProgressPollingIntervalMs();
        _timerServerProgress.Start();
    }

    /// <summary>Liga/desliga o timer de tagadas/não tagadas: desliga se 100% tagadas ou sem arquivo; senão agenda próximo disparo (1–10 min).</summary>
    private void RefreshSeparationProgressPollingState()
    {
        _timerSeparationProgress?.Stop();
        if (ActiveComponent != ActiveViews.CollectionView || SelectedCollection == null || SelectedSeparationFile == null) return;
        if (IsSeparationProgressFullyTagged()) return;
        _timerSeparationProgress!.Interval = GetSeparationProgressPollingIntervalMs();
        _timerSeparationProgress.Start();
    }
    
    /// <summary>
    /// Inicializa a lógica de observação de mensagens não lidas para decidir qual view mostrar
    /// </summary>
    private void InitializeMessagesViewLogic()
    {
        // Aguardar um pouco para garantir que o MainWindowViewModel foi inicializado e carregou as mensagens
        Task.Run(async () =>
        {
            // Aguardar até que o MainWindowViewModel esteja disponível
            MainWindowViewModel? mainVM = null;
            int attempts = 0;
            while (mainVM == null && attempts < 50) // Máximo 5 segundos
            {
                await Task.Delay(100);
                mainVM = MainWindowViewModel.Instance;
                attempts++;
            }
            
            if (mainVM == null)
            {
                Console.WriteLine("CollectionsViewModel: MainWindowViewModel não encontrado após inicialização");
                return;
            }
            
            // Aguardar até que as mensagens sejam carregadas da API (ou timeout)
            // Isso garante que a decisão de qual view mostrar seja baseada na resposta real da API
            int maxWaitAttempts = 100; // Máximo 10 segundos (100 * 100ms)
            int waitAttempts = 0;
            bool messagesLoaded = false;
            
            while (!messagesLoaded && waitAttempts < maxWaitAttempts)
            {
                await Task.Delay(100);
                waitAttempts++;
                
                // Verificar se as mensagens foram carregadas
                try
                {
                    messagesLoaded = mainVM.MessagesLoaded;
                }
                catch
                {
                    // Se houver erro ao verificar, continuar aguardando
                }
            }
            
            if (!messagesLoaded)
            {
                Console.WriteLine("CollectionsViewModel: Timeout aguardando carregamento de mensagens. Usando estado padrão (welcome).");
            }
            
            // Verificar estado inicial das mensagens apenas uma vez na inicialização
            // Agora que as mensagens foram carregadas (ou timeout), podemos decidir qual view mostrar
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!_hasCheckedInitialMessages)
                {
                    CheckAndUpdateInitialView(mainVM, isInitialCheck: true);
                    _hasCheckedInitialMessages = true;
                }
            });
            
            // Observar mudanças futuras em ShouldShowMessagesOnStartup usando PropertyChanged
            // Criar um observador que verifica quando a propriedade muda
            System.Timers.Timer messagesCheckTimer = new System.Timers.Timer();
            messagesCheckTimer.Interval = 2000; // Verificar a cada 2 segundos (menos agressivo)
            bool lastState = mainVM.ShouldShowMessagesOnStartup;
            messagesCheckTimer.Elapsed += (s, e) =>
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (mainVM.ShouldShowMessagesOnStartup != lastState)
                    {
                        lastState = mainVM.ShouldShowMessagesOnStartup;
                        CheckAndUpdateInitialView(mainVM, isInitialCheck: false);
                    }
                }, DispatcherPriority.Background);
            };
            messagesCheckTimer.Start();
        });
    }
    
    /// <summary>
    /// Verifica se deve mostrar a view de mensagens ou welcome baseado em mensagens não lidas
    /// </summary>
    private void CheckAndUpdateInitialView(MainWindowViewModel mainVM, bool isInitialCheck)
    {
        try
        {
            // Verificar se mainVM é válido
            if (mainVM == null)
            {
                Console.WriteLine("CollectionsViewModel: MainWindowViewModel é null ao verificar view inicial");
                // Em caso de erro, garantir que mostra welcome (padrão seguro)
                if (isInitialCheck && ActiveComponent != ActiveViews.NewsView)
                {
                    ActiveComponent = ActiveViews.NewsView;
                }
                return;
            }

            if (isInitialCheck)
            {
                // Na inicialização: se houver mensagens não lidas, mostrar mensagens
                // Se houver erro (ShouldShowMessagesOnStartup retorna false), mostrar welcome
                try
                {
                    if (mainVM.ShouldShowMessagesOnStartup)
                    {
                        ActiveComponent = ActiveViews.MessagesView;
                    }
                    else
                    {
                        // Se não houver mensagens ou houver erro, garantir que mostra welcome
                        ActiveComponent = ActiveViews.NewsView;
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"CollectionsViewModel: Erro ao verificar ShouldShowMessagesOnStartup: {ex.Message}");
                    // Em caso de erro, mostrar welcome por padrão
                    ActiveComponent = ActiveViews.NewsView;
                }
            }
            else
            {
                // Após inicialização: se todas as mensagens foram lidas e estamos em MessagesView,
                // voltar para NewsView (mas só se não foi navegação manual)
                try
                {
                    if (!mainVM.ShouldShowMessagesOnStartup && ActiveComponent == ActiveViews.MessagesView && !_userManuallyNavigatedToMessages)
                    {
                        ActiveComponent = ActiveViews.NewsView;
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"CollectionsViewModel: Erro ao verificar mudança de estado: {ex.Message}");
                    // Em caso de erro, não fazer nada (manter estado atual)
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"CollectionsViewModel: Erro ao verificar view inicial: {ex.Message}");
            // Em caso de erro geral, garantir que mostra welcome (padrão seguro)
            if (isInitialCheck)
            {
                try
                {
                    ActiveComponent = ActiveViews.NewsView;
                }
                catch
                {
                    // Se nem isso funcionar, pelo menos logar
                    Console.WriteLine("CollectionsViewModel: Erro crítico ao definir view inicial");
                }
            }
        }
    }
    
    /// <summary>
    /// Método chamado quando o idioma é alterado
    /// </summary>
    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        try
        {
            // CORREÇÃO: Atualiza o texto do botão "Load old" quando o idioma muda
            UpdateLoadOldButtonText();
            
            // Recarregar combos com o novo idioma (sem await para evitar erro)
            Task.Run(() => LoadDynamicCombos());
        }
        catch (Exception ex)
        {
            // Log error silently
        }
    }
    
    // CORREÇÃO: Método para atualizar o texto do botão "Load old"
    private void UpdateLoadOldButtonText()
    {
        LoadOldButtonText = IsLoadingMoreTasks ? Loc.Tr("Loading...") : Loc.Tr("Load old");
    }
    
    /// <summary>
    /// Descarrega os eventos quando o ViewModel é destruído
    /// </summary>
    ~CollectionsViewModel()
    {
        App.LanguageChanged -= OnLanguageChanged;
        ThemeManager.ThemeApplied -= OnApplicationThemeApplied;
        _timerCollectionsListRefresh?.Stop();
        _timerCollectionsListRefresh?.Dispose();
        _timerServerProgress?.Stop();
        _timerSeparationProgress?.Stop();
    }

    /// <summary>Conversores das sub-abas de coleções leem ThemeDictionaries via ActualThemeVariant; força rebind ao mudar dark/light.</summary>
    private void OnApplicationThemeApplied(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(IsNormalTabActive));
        OnPropertyChanged(nameof(IsExpiredTabActive));
        OnPropertyChanged(nameof(IsDeletedTabActive));
    }

    public async Task LoadProfessionalTasks()
    {
        try
        {
            CollectionsListIsLoading = true;
            IsEnabledFilters = false;
            
            var r = await GlobalAppStateViewModel.lfc.getCompanyProfessionalTasks();

            if (r != null)
            {
                CollectionsList = new ObservableCollection<ProfessionalTask>(r);
                ApplyLocalFilterAllSources(FilterClassCode ?? string.Empty, FilterProfessionalText ?? string.Empty);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex.Message);
        }
        finally
        {
            CollectionsListIsLoading = false;
            IsEnabledFilters = true;
        }
    }

    /// <summary>
    /// Recarrega a lista de coleções sem skeleton, a cada 10 min, preservando a seleção atual.
    /// </summary>
    private async Task RefreshCollectionsListSilently()
    {
        if (IsCreatingCollection || CollectionsListIsLoading || IsLoadingMoreTasks)
            return;
        if (GlobalAppStateViewModel.lfc?.loginResult?.User == null)
            return;

        try
        {
            var r = HasLoadedAllTasks
                ? await GlobalAppStateViewModel.lfc.getCompanyProfessionalTasks(365 * 5)
                : await GlobalAppStateViewModel.lfc.getCompanyProfessionalTasks();
            if (r == null)
                return;

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                var selectedCode = SelectedCollection?.classCode;
                var wasCollectionView = ActiveComponent == ActiveViews.CollectionView;
                _isUpdatingSelectedCollection = true;
                try
                {
                    CollectionsList = new ObservableCollection<ProfessionalTask>(r);
                    ApplyLocalFilterAllSources(FilterClassCode ?? string.Empty, FilterProfessionalText ?? string.Empty);
                    if (string.IsNullOrEmpty(selectedCode))
                        return;

                    var match = FindCollectionInAnyList(selectedCode);
                    SelectedCollection = match;
                    if (match == null && wasCollectionView)
                        ActiveComponent = ActiveViews.NewsView;
                }
                finally
                {
                    _isUpdatingSelectedCollection = false;
                }
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex.Message);
        }
    }

    public async Task UpdateProfessionalTasksList(ProfessionalTask pt = null)
    {
        try
        {
            CollectionsListIsLoading = true;
            IsEnabledFilters = false;
            
            // CORREÇÃO: Salvar o classCode da coleção selecionada antes de atualizar a lista
            string? selectedClassCode = SelectedCollection?.classCode;
            
            {
                if(pt != null)
                {
                    CollectionsList.Insert(0, pt);
                    ApplyLocalFilterAllSources(FilterClassCode ?? string.Empty, FilterProfessionalText ?? string.Empty);
                }
                else
                {
                    var r = await GlobalAppStateViewModel.lfc.getCompanyProfessionalTasks();
                    if (r != null)
                    {
                        CollectionsList = new ObservableCollection<ProfessionalTask>(r);
                        ApplyLocalFilterAllSources(FilterClassCode ?? string.Empty, FilterProfessionalText ?? string.Empty);
                    }
                }
            }
            
            // CORREÇÃO: Se havia uma coleção selecionada, verificar se ela ainda existe na lista
            // Se não existir mais (foi deletada), limpar a seleção (vai voltar para home automaticamente)
            if (!string.IsNullOrEmpty(selectedClassCode))
            {
                var collectionStillExists = CollectionsList.Any(c => c.classCode == selectedClassCode);
                if (!collectionStillExists && SelectedCollection != null)
                {
                    SelectedCollection = null;
                }
            }

        }
        catch
        {

        }
        finally
        {
            CollectionsListIsLoading = false;
            IsEnabledFilters = true;
        }
    }

    public async Task LoadAllTasksFromLastFiveYears()
    {
        try
        {
            IsLoadingMoreTasks = true;
            ShowLoadMoreButton = false;
            CollectionsListIsLoading = true; // Mostrar loading geral (esconde a lista e mostra skeleton)
            
            int daysFilterLimit = 365 * 5; // 5 anos
            var pts = await GlobalAppStateViewModel.lfc.getCompanyProfessionalTasks(daysFilterLimit);

            if (pts != null && pts.Count > 0)
            {
                // Carregar todas as coleções em memória primeiro (sem atualizar UI)
                var newCollections = new List<ProfessionalTask>();
                foreach (var pt in pts)
                {
                    // Verificar se o item já existe na lista para evitar duplicatas
                    if (!CollectionsList.Any(existing => existing.classCode == pt.classCode))
                    {
                        newCollections.Add(pt);
                    }
                }
                
                // Adicionar todas as novas coleções de uma vez na UI (evita piscar)
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    foreach (var pt in newCollections)
                    {
                        CollectionsList.Add(pt);
                    }
                    
                    // Reaplicar o filtro atual (vazio por padrão, mas mantém qualquer filtro que o usuário tenha aplicado)
                    // O filtro será reaplicado automaticamente quando CollectionsListIsLoading for false
                    // e a view for atualizada
                });
            }
            
            HasLoadedAllTasks = true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Erro ao carregar tarefas dos últimos 5 anos: {ex.Message}");
            ShowLoadMoreButton = true; // Mostrar o botão novamente em caso de erro
        }
        finally
        {
            IsLoadingMoreTasks = false;
            CollectionsListIsLoading = false; // Esconder loading geral (mostra a lista atualizada)
            
            // Reaplicar o filtro após o loading terminar para atualizar a lista filtrada
            // Isso garante que as novas coleções apareçam na lista filtrada
            FilterProfessionalTasks("", "");
        }
    }

    private enum CollectionSearchCategory
    {
        Normal,
        StorageExpired,
        PendingDeletion
    }

    private static CollectionSearchCategory GetCollectionSearchCategory(ProfessionalTask pt)
    {
        if (pt == null) return CollectionSearchCategory.Normal;
        if (pt.DeletionRequested == true || pt.EnqueuedForDeletion == true)
            return CollectionSearchCategory.PendingDeletion;
        if (pt.ScheduledDeletionDate.HasValue && pt.ScheduledDeletionDate.Value <= DateTimeOffset.Now)
            return CollectionSearchCategory.StorageExpired;
        return CollectionSearchCategory.Normal;
    }

    private static CollectionsTabKind TabForSearchCategory(CollectionSearchCategory category) =>
        category switch
        {
            CollectionSearchCategory.PendingDeletion => CollectionsTabKind.Deleted,
            CollectionSearchCategory.StorageExpired => CollectionsTabKind.Expired,
            _ => CollectionsTabKind.Normal
        };

    private bool FilterTextsMatch(string classCode, string professional) =>
        string.Equals(FilterClassCode ?? string.Empty, classCode, StringComparison.Ordinal) &&
        string.Equals(FilterProfessionalText ?? string.Empty, professional, StringComparison.Ordinal);

    /// <summary>
    /// Aplica o filtro de ID / separador sobre as três fontes e atualiza as listas filtradas de cada sub-aba.
    /// </summary>
    private void ApplyLocalFilterAllSources(string classCode, string professional)
    {
        bool Match(ProfessionalTask task, string cc, string sep)
        {
            var login = task.professionalLogin ?? string.Empty;
            var taskClass = task.classCode ?? string.Empty;
            // O campo de pesquisa de ID também procura na label (nome de exibição).
            bool matchClass = string.IsNullOrEmpty(cc) ||
                              taskClass.Contains(cc, StringComparison.OrdinalIgnoreCase) ||
                              (task.Label?.Contains(cc, StringComparison.OrdinalIgnoreCase) ?? false);
            bool matchProfessional = string.IsNullOrEmpty(sep) ||
                                     login.Contains(sep, StringComparison.OrdinalIgnoreCase);
            return matchClass && matchProfessional && MatchesFeatureFilters(task);
        }

        if (CollectionsList != null)
        {
            var filtered = CollectionsList.Where(t => Match(t, classCode, professional)).ToList();
            CollectionsListFiltered = new ObservableCollection<ProfessionalTask>(filtered);
        }
        else
            CollectionsListFiltered = new ObservableCollection<ProfessionalTask>();

        var filteredEx = ExpiredCollectionsList.Where(t => Match(t, classCode, professional)).ToList();
        ExpiredCollectionsListFiltered = new ObservableCollection<ProfessionalTask>(filteredEx);

        var filteredDel = DeletedCollectionsList.Where(t => Match(t, classCode, professional)).ToList();
        DeletedCollectionsListFiltered = new ObservableCollection<ProfessionalTask>(filteredDel);
        UpdateNoFeatureMatches();
    }

    private void MergeServerFetchedTaskForCategory(ProfessionalTask pt, CollectionSearchCategory category)
    {
        if (pt == null || string.IsNullOrEmpty(pt.classCode)) return;
        switch (category)
        {
            case CollectionSearchCategory.PendingDeletion:
                if (!DeletedCollectionsList.Any(c => c.classCode == pt.classCode))
                    DeletedCollectionsList.Insert(0, pt);
                break;
            case CollectionSearchCategory.StorageExpired:
                if (!ExpiredCollectionsList.Any(c => c.classCode == pt.classCode))
                    ExpiredCollectionsList.Insert(0, pt);
                break;
            default:
                if (CollectionsList == null) return;
                if (!CollectionsList.Any(c => c.classCode == pt.classCode))
                    CollectionsList.Add(pt);
                break;
        }
    }

    private void ClearSelectedIfNotInCurrentFilteredVisible()
    {
        if (SelectedCollection == null) return;
        var ok = SelectedCollectionsTab switch
        {
            CollectionsTabKind.Normal => CollectionsListFiltered.Contains(SelectedCollection),
            CollectionsTabKind.Expired => ExpiredCollectionsListFiltered.Contains(SelectedCollection),
            CollectionsTabKind.Deleted => DeletedCollectionsListFiltered.Contains(SelectedCollection),
            _ => false
        };
        if (!ok)
            SelectedCollection = null;
    }

    /// <summary>
    /// Filtra as coleções na lista local e, se não encontrar resultados na sub-aba ativa, busca no servidor.
    /// </summary>
    public void FilterProfessionalTasks(string? classCode, string? professional)
    {
        _filterDebounceCts?.Cancel();
        _filterDebounceCts = new CancellationTokenSource();
        var token = _filterDebounceCts.Token;

        var searchClassCode = classCode ?? string.Empty;
        var searchProfessional = professional ?? string.Empty;

        if (!FilterTextsMatch(searchClassCode, searchProfessional))
        {
            _isClearingFiltersForTabChange = true;
            try
            {
                filterClassCode = searchClassCode;
                filterProfessionalText = searchProfessional;
                OnPropertyChanged(nameof(FilterClassCode));
                OnPropertyChanged(nameof(FilterProfessionalText));
            }
            finally
            {
                _isClearingFiltersForTabChange = false;
            }
        }

        ShowNoResultsMessage = false;

        if (CollectionsList == null && SelectedCollectionsTab == CollectionsTabKind.Normal)
        {
            CollectionsListFiltered = new ObservableCollection<ProfessionalTask>();
            ExpiredCollectionsListFiltered = new ObservableCollection<ProfessionalTask>();
            DeletedCollectionsListFiltered = new ObservableCollection<ProfessionalTask>();
            if (SelectedCollection != null)
                SelectedCollection = null;
            return;
        }

        ApplyLocalFilterAllSources(searchClassCode, searchProfessional);

        var activeCount = SelectedCollectionsTab switch
        {
            CollectionsTabKind.Normal => CollectionsListFiltered.Count,
            CollectionsTabKind.Expired => ExpiredCollectionsListFiltered.Count,
            CollectionsTabKind.Deleted => DeletedCollectionsListFiltered.Count,
            _ => 0
        };

        if (activeCount == 0 && !string.IsNullOrWhiteSpace(searchClassCode) && GlobalAppStateViewModel.lfc != null)
        {
            IsSearchingOnServer = true;
            var tabSnapshot = SelectedCollectionsTab;
            _ = SearchCollectionOnServerAsync(searchClassCode, searchProfessional, tabSnapshot, token)
                .ContinueWith(task =>
                {
                    if (task.IsFaulted && task.Exception != null)
                        System.Diagnostics.Debug.WriteLine($"Erro não tratado na busca de coleção: {task.Exception.GetBaseException().Message}");
                }, TaskContinuationOptions.OnlyOnFaulted);
        }
        else
            IsSearchingOnServer = false;

        ClearSelectedIfNotInCurrentFilteredVisible();
    }

    /// <summary>
    /// Busca uma coleção no servidor quando não encontrada na lista local da sub-aba ativa.
    /// Só exibe o resultado se a categoria (normal / vencida / exclusão pendente) corresponder à sub-aba.
    /// </summary>
    private async Task SearchCollectionOnServerAsync(string classCode, string professional, CollectionsTabKind tabWhenRequested, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(500, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                await Dispatcher.UIThread.InvokeAsync(() => { IsSearchingOnServer = false; });
                return;
            }

            // Busca por trecho do classCode ou da label (SearchCompanyProfessionalTasks_v2). Se o endpoint falhar
            // (servidor ainda sem ele), cai na busca antiga por classCode exato.
            List<ProfessionalTask> found;
            var search = await GlobalAppStateViewModel.lfc.SearchCompanyProfessionalTasks(classCode);
            if (search?.success == true && search.Content != null)
                found = search.Content;
            else
            {
                var pt = await GlobalAppStateViewModel.lfc.GetProfessionalTask(classCode);
                found = pt == null ? new List<ProfessionalTask>() : new List<ProfessionalTask> { pt };
            }

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                IsSearchingOnServer = false;

                if (cancellationToken.IsCancellationRequested)
                    return;

                if (SelectedCollectionsTab != tabWhenRequested)
                    return;

                if (found.Count == 0)
                {
                    ShowNoResultsMessage = true;
                    return;
                }

                // Cada resultado vai para a lista da sua categoria (normal / vencida / exclusão pendente); só
                // aparece aqui o que for da sub-aba atual.
                var anyInThisTab = false;
                foreach (var pt in found)
                {
                    var category = GetCollectionSearchCategory(pt);
                    MergeServerFetchedTaskForCategory(pt, category);
                    anyInThisTab |= TabForSearchCategory(category) == tabWhenRequested;
                }

                ApplyLocalFilterAllSources(classCode, professional);
                ShowNoResultsMessage = !anyInThisTab;
                ClearSelectedIfNotInCurrentFilteredVisible();
            });
        }
        catch (OperationCanceledException)
        {
            await Dispatcher.UIThread.InvokeAsync(() => { IsSearchingOnServer = false; });
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Erro ao buscar coleção no servidor: {ex.Message}");
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                IsSearchingOnServer = false;
                ShowNoResultsMessage = true;
            });
        }
    }

    public async Task UpdateProgressBars()
    {
            try
            {
                //var stopwatch = Stopwatch.StartNew();

                if (SelectedCollection == null || SelectedCollection.companyUsername == null || SelectedCollection.classCode == null || SelectedCollection.UploadComplete == null)
                    return;

                var selected = SelectedCollection;
                ServerProgressValues = await GlobalAppStateViewModel.lfc.UpdateAndGetServerProgress(selected.companyUsername, selected.classCode);


                if (ServerProgressValues == null)
                        return;
                TotalPhotosForRecognition = ServerProgressValues.total;
                TotalPhotosForRecognitionDone = ServerProgressValues.done;
                TotalPhotosForAutoTreatment = ServerProgressValues.total;
                TotalPhotosForAutoTreatmentDone = ServerProgressValues.autoTreated;
                TotalPhotosForOCR = ServerProgressValues.total;
                TotalPhotosForOCRDone = ServerProgressValues.ocr;

                //if (ServerProgressValues.uploaded < ServerProgressValues.total || ServerProgressValues.total == null)
                //{
                //    //UploadComplete = false;
                //}
                //else
                //{
                //    //UploadComplete = true;
                //}
                selected.UploadComplete = (ServerProgressValues.uploaded < ServerProgressValues.total || ServerProgressValues.total == null) ? false : true;

                // Tratamento parcial: progresso detalhado (tratadas / na fila / disponíveis) — só em coleção HD sem auto tratamento completo.
                await RefreshPartialAutoTreatmentOverviewAsync(selected);
                //stopwatch.Stop();
                //Console.WriteLine($"UpdateProgressBarAndButtons levou {stopwatch.ElapsedMilliseconds} ms");
            }
            catch
            {

            }
            finally
            {

            }
    }
    private async void LoadGraduatesData(ProfessionalTask professionalTask)
    {
        GraduatesData.Clear();
        var result = await GlobalAppStateViewModel.lfc.GetGraduatesByCPFByClassCode(professionalTask.classCode);
        var graduates = result.Content;
        foreach (var g in graduates)
        {
            GraduatesData.Add(g);
        }
        SortGraduatesDataAlphabetically();
        UpdateHdBackupStateFromGraduatesData();
    }

    public async Task UpdateClassSeparationFile(string classCode)
    {
        List<ClassSeparationFile> sepFiles = new List<ClassSeparationFile>();

        var saveFolderPath = SharedClientSide.Helpers.Constants.SeparationFolder + "/" + classCode + "/Save";
        var redirectFilePath = SharedClientSide.Helpers.Constants.SeparationFolder + "/" + classCode + "/redirect.txt";
        if (File.Exists(redirectFilePath))
            saveFolderPath = File.ReadAllText(redirectFilePath) + "/Save";

        var localFilePath = SharedClientSide.Helpers.Constants.GetSaveFolder(classCode) + "/separacao.hermes";
        if (File.Exists(localFilePath))
            sepFiles.Add(new ClassSeparationFile()
            {
                Creator = "Este computador.",
                FileLocationType = ClassSeparationFile.FileLocationTypes.LOCAL,
                ModificationDate = File.GetLastWriteTime(localFilePath),
                FilePathInLocalDisk = localFilePath,
                SeparationProgressFilePath = localFilePath.Replace("separacao.hermes", "separationProgress.txt")
            });

        var localFilePathInLegacySaveFolder = SharedClientSide.Helpers.Constants.GetLegacySaveFolder(classCode) + "/separacao.hermes";
        if (File.Exists(localFilePathInLegacySaveFolder))
            sepFiles.Add(new ClassSeparationFile()
            {
                Creator = "Este computador",
                FileLocationType = ClassSeparationFile.FileLocationTypes.LOCAL,
                ModificationDate = File.GetLastWriteTime(localFilePath),
                FilePathInLocalDisk = localFilePathInLegacySaveFolder,
                SeparationProgressFilePath = localFilePathInLegacySaveFolder.Replace("separacao.hermes", "separationProgress.txt")
            });

        ClassSeparationFiles.Clear();
        foreach (var f in sepFiles) { ClassSeparationFiles.Add(f); }

        var userFiles = await LesserFunctionClient.DefaultClient.GetUserFilesInClass(classCode);
        if (userFiles != null && userFiles.success)
        {
            foreach (var f in userFiles.Content ?? new List<UserFileRecord>())
            {
                if (f.blobName == "")
                    continue;
                if (f.blobName.EndsWith("separacao.hermes") == false)
                    continue;

                var pathParts = f.blobName.Split('/');
                if (pathParts.Length < 2)
                    continue;
                    
                var user = pathParts[pathParts.Length - 2];
                var company = pathParts[0];
                var cloudFilePathInCompanyFolder = f.blobName.Substring(company.Length + 1);
                ClassSeparationFiles.Add(
                    new ClassSeparationFile()
                    {
                        SeparationProgressPathCloudCompanyFolder = cloudFilePathInCompanyFolder.Replace("separacao.hermes", "separationProgress.txt"),
                        FilePathInCloudCompanyFolder = cloudFilePathInCompanyFolder,
                        Creator = user,
                        ModificationDate = f.modificationDate.Value.Date,
                        FileLocationType = ClassSeparationFile.FileLocationTypes.CLOUD,
                        StorageLocation = f.storageLocation
                    }
                );
            }
        }
        if (ClassSeparationFiles.Count == 0)
        {
            ClassSeparationFilesIsVisible = false;
            SelectedSeparationFile = null;
        }
        else
        {
            ClassSeparationFilesIsVisible = true;
            SelectedSeparationFile = ClassSeparationFiles[0];
        }
    }

    /// <summary>Atualiza a view da coleção selecionada (servidor + tagadas). Chamado ao clicar na coleção e pelos timers quando não estão em 100%.</summary>
    public async void UpdateCollectionViewSelected()
    {
        if (SelectedCollection == null) return;
        try
        {
            ActiveComponent = ActiveViews.CollectionView;
            ExpanderAdvancedOptions = false;

            await RefreshServerProgressAndRelatedUI();
            await UpdateSeparationProgress();

            OnPropertyChanged(nameof(IsDeletionDateNear));
            OnPropertyChanged(nameof(DeletionDateForeground));
            OnPropertyChanged(nameof(ShowDeletionDateAlertIcon));
            OnPropertyChanged(nameof(DeletionDateFontWeight));

            RefreshServerProgressPollingState();
            RefreshSeparationProgressPollingState();
        }
        catch (Exception ex)
        {
            Console.WriteLine("UpdateCollectionViewSelected: " + ex.Message);
        }
    }

    public double ConvertCentsToDecimal(int? cents)
    {
        if (cents is null)
            return 0;
        // Divisão em ponto flutuante: int/int truncaria (ex.: 5/100 == 0).
        return cents.Value / 100.0;
    }
    public int ConvertDecimalToCents(double? decimalValue)
    {
        if (decimalValue is null)
            return 0;
        return (int)(decimalValue.Value * 100);
    }

    /// <summary>Com venda ativa: preço pode ser 0 ou no mínimo R$ 5,00 (sem valores intermediários).</summary>
    private bool TryValidatePhotoSalesPrice()
    {
        if (CbEnablePhotoSales != true)
            return true;
        var price = TbPricePerPhotoForSellingOnline ?? 0;
        if (price <= 0 || price >= MinPhotoSalesPriceReais)
            return true;
        GlobalAppStateViewModel.Instance.ShowDialogOk(
            Loc.Tr("Photo sales minimum price required",
                "Para habilitar a venda de fotos, o preço por foto deve ser R$ 0,00 ou no mínimo R$ 5,00."));
        return false;
    }

    /// <summary>ID da coleção: mesmo conjunto que <see cref="RegexHelper.RegexToClassCode"/> (letras, números, _ / ' . -).</summary>
    public bool IsTextAllowed(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;
        return RegexHelper.RegexToClassCode.IsMatch(text);
    }

    public static bool IsClassCodeCharAllowed(char c) =>
        RegexHelper.RegexToClassCode.IsMatch(c.ToString());

    /// <summary>Remove caracteres inválidos (ex.: colar texto) quando o TextInput não bloqueia.</summary>
    public static string SanitizeClassCodeInput(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return text ?? string.Empty;
        return new string(text.Where(IsClassCodeCharAllowed).ToArray());
    }
    
    private void ValidateCollectionName()
    {
        TbCollectionNameIsEmpty = string.IsNullOrWhiteSpace(TbCollectionName);
        TbCollectionNameIsTooShort = !TbCollectionNameIsEmpty
            && (TbCollectionName?.Trim().Length ?? 0) < MinCollectionIdLength;
        TbCollectionNameHasInvalidChars = !TbCollectionNameIsEmpty
            && !TbCollectionNameIsTooShort
            && !IsTextAllowed(TbCollectionName);
        TbCollectionNameHasFolderSeparator = IsCreatingNewCollectionId
            && NewCollectionClassCodeRules.HasForbiddenChar(TbCollectionName);
        TbCollectionNameHasError = TbCollectionNameIsEmpty || TbCollectionNameIsTooShort || TbCollectionNameHasInvalidChars
            || TbCollectionNameHasFolderSeparator;
    }

    /// <summary>
    /// O formulário está criando uma coleção (não reenviando nem vendo uma existente): só aí vale a regra de
    /// <see cref="NewCollectionClassCodeRules"/>, para não travar coleções antigas que já têm "/" no ID.
    /// </summary>
    public bool IsCreatingNewCollectionId => !IsReupload && !IsViewingCollectionConfig;
    
    private bool CheckIfClassAlreadyExists(string classCode)
    {
        foreach (ProfessionalTask pt in CollectionsList)
        {
            if (pt.classCode == classCode)
                return true;
        }
        return false;
    }
    public (bool response, string message) CheckIfClassCanBeCreated(ProfessionalTask pt, List<FileInfo> EventFiles, List<FileInfo> RecFiles)
    {
        DirectoryInfo di = new DirectoryInfo(pt.originalEventsFolder);

        List<FileInfo> files = EventFiles.ToArray().Concat(RecFiles).ToList();

        (bool isThereFilepathTooLong, string firstFilepathTooLong) = FileHelper.FileListHasFilepathsLargerThan(files, 200);

        if (isThereFilepathTooLong)
            return (false, "O caminho do arquivo " + firstFilepathTooLong + " é muito longo, por isso o Windows não permite ao programa acessá-lo. O máximo permitido são 200 caracteres.");

        (bool isThereFilepathWithProhibitedCharacter, string firstFilepathWithProhibitedCharacter, string prohibitedCharacterFound)
            = FileHelper.FileListHasFilepathWithProhibitedCharacter(files, new string[] { "&", ";" });

        if (isThereFilepathWithProhibitedCharacter)
            return (false, "O caminho " + firstFilepathWithProhibitedCharacter + " possui o caracter " + prohibitedCharacterFound + ", que não é permitido.");

        foreach (FileInfo c in files)
        {
            if (!SharedClientSide.Helpers.RegexHelper.RegexToFileName.IsMatch(c.Name))
            {
                string chBlocked = "";
                foreach (char ch in c.Name)
                {
                    if (!SharedClientSide.Helpers.RegexHelper.RegexToFileName.IsMatch(ch.ToString()))
                    {
                        chBlocked = ch.ToString();
                        break;
                    }
                }
                return (false, $"Não é permitido utilizar o caractere '{chBlocked}' no nome do arquivo \"{c.FullName}\".\nRenomeie o arquivo e tente novamente.");
            }
        }

        // Validação: Verificar se há pelo menos 1 foto na pasta de reconhecimento
        // Exceto quando as fotos já foram separadas (UploadPhotosAreAlreadySorted = true) ou quando for apenas tratamento
        if (!(pt.IsTreatmentOnly ?? false) && !(pt.UploadPhotosAreAlreadySorted ?? false) && RecFiles.Count == 0)
        {
            return (false, "É necessário ter pelo menos 1 foto na pasta de reconhecimento para criar a coleção. Se as fotos já foram separadas, marque a opção 'Fotos já foram separadas'.");
        }

        return (true, "");
    }
    private string GenerateDynamicClassCode()
    {
        return DateTime.Now.ToString("dd_MM_yyyy__HH_mm_");
    }
    private void WaitForProcess(System.Diagnostics.Process p)
    {
        if (p == null)
        {
            Console.WriteLine("O processo é nulo");
            return;
        }
        try
        {
            p.WaitForInputIdle();
            p.WaitForExit();
        }
        catch (InvalidOperationException ex)
        {
            GlobalAppStateViewModel.Instance.ShowDialogOk($"Erro ao aguardar o processo: {ex.Message}");
        }
    }
    private Task LoadProfessionalsAsync(bool forceReload = false)
    {
        if (!forceReload && _professionalsLoaded && Professionals.Count > 0)
            return Task.CompletedTask;

        if (_loadProfessionalsTask is { IsCompleted: false } existing)
            return existing;

        _loadProfessionalsTask = LoadProfessionalsInternalAsync(forceReload);
        return _loadProfessionalsTask;
    }

    private async Task LoadProfessionalsInternalAsync(bool forceReload = false)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            await Dispatcher.UIThread.InvokeAsync(() => LoadProfessionalsInternalAsync(forceReload));
            return;
        }

        try
        {
            LoadProfessionalsIsRunning = true;
            await Task.Yield();

            if (GlobalAppStateViewModel.lfc != null)
            {
                // Evita trabalho pesado (desserialização + materialização) na UI thread.
                var loaded = await Task.Run(async () => await GlobalAppStateViewModel.lfc.getCompanyProfessionals());
                Professionals = loaded ?? new List<Professional>();
                _professionalsLoaded = true;

                if (forceReload || string.IsNullOrWhiteSpace(ProfessionalSearchText))
                    await ApplyProfessionalFilterAsync(CancellationToken.None);
                else
                    ScheduleProfessionalFilter();

                // Só sem coleção selecionada: com coleção, trocar SelectedProfessional grava o separador dela
                // (OnSelectedProfessionalChanged). O seletor "Separador:" escolhe o da coleção depois de carregar.
                if (Professionals.Count > 0 && SelectedProfessional == null && SelectedCollection == null)
                    SelectedProfessional = Professionals[0];
            }
        }
        catch (Exception e)
        {
            Console.WriteLine(e.Message);
        }
        finally
        {
            LoadProfessionalsIsRunning = false;
            _loadProfessionalsTask = null;
            NotifyProfessionalListUiChanged();
        }
    }

    private async Task ApplyProfessionalFilterAsync(CancellationToken ct)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            await Dispatcher.UIThread.InvokeAsync(() => ApplyProfessionalFilterAsync(ct));
            return;
        }

        IsProfessionalFilterBusy = true;
        var searchText = ProfessionalSearchText;
        var source = Professionals?.ToList() ?? new List<Professional>();

        List<Professional> filtered;
        try
        {
            filtered = await Task.Run(() => FilterProfessionals(source, searchText), ct);
        }
        catch (OperationCanceledException)
        {
            IsProfessionalFilterBusy = false;
            return;
        }

        if (ct.IsCancellationRequested)
        {
            IsProfessionalFilterBusy = false;
            return;
        }

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            FilteredProfessionals = new ObservableCollection<Professional>(filtered);
            IsProfessionalFilterBusy = false;
            NotifyProfessionalListUiChanged();
        }, DispatcherPriority.Background);
    }

    private static List<Professional> FilterProfessionals(List<Professional> source, string searchText)
    {
        if (source.Count == 0)
            return source;

        if (string.IsNullOrWhiteSpace(searchText))
            return source;

        var query = searchText.Trim();
        return source.Where(p =>
            (p.username?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
            (p.surname?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
            (p.contactMail?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
        ).ToList();
    }

    private void RemoveProfessionalFromLocalLists(string username, bool fromUsersTab = false)
    {
        if (string.IsNullOrWhiteSpace(username))
            return;

        Professionals = Professionals.Where(p => !string.Equals(p.username, username, StringComparison.OrdinalIgnoreCase)).ToList();

        if (SelectedProfessional != null &&
            string.Equals(SelectedProfessional.username, username, StringComparison.OrdinalIgnoreCase))
        {
            // Aba Usuários: null não grava separador em coleção nenhuma (OnSelectedProfessionalChanged ignora null).
            SelectedProfessional = fromUsersTab ? null : Professionals.FirstOrDefault();
        }

        FilteredProfessionals = new ObservableCollection<Professional>(
            FilterProfessionals(Professionals, ProfessionalSearchText));
        NotifyProfessionalListUiChanged();
    }

    private async Task ShowProfessionalToastAsync(string message)
    {
        ProfessionalToastMessage = message;
        IsProfessionalToastVisible = true;
        try
        {
            await Task.Delay(2800);
        }
        finally
        {
            IsProfessionalToastVisible = false;
        }
    }

    public static string GetProfessionalDisplayName(string? username)
    {
        if (string.IsNullOrWhiteSpace(username))
            return string.Empty;

        var professional = Instance?.Professionals?.FirstOrDefault(p =>
            string.Equals(p.username, username, StringComparison.OrdinalIgnoreCase));

        if (professional != null && !string.IsNullOrWhiteSpace(professional.surname))
            return professional.surname.Trim();

        return username;
    }

    public static string? GetProfessionalSurname(string? username)
    {
        if (string.IsNullOrWhiteSpace(username))
            return null;

        var professional = Instance?.Professionals?.FirstOrDefault(p =>
            string.Equals(p.username, username, StringComparison.OrdinalIgnoreCase));

        return string.IsNullOrWhiteSpace(professional?.surname) ? null : professional!.surname.Trim();
    }
    private void CheckPathEventFolder()
    {
        try
        {
            if (!Directory.Exists(TbEventFolder))
            {
                TbEventFolderError = true;
                return;
            }
            else
            {
                TbEventFolderError = false;
            }

            // Combo apenas tratamento: exceção robusta — aceitar qualquer pasta; não sobrescrever TbEventFolder nem buscar reconhecimentos
            if (IsTreatmentOnlyCombo)
            {
                TbRecFolder = "";
                return;
            }

            DirectoryInfo inputDir = new DirectoryInfo(TbEventFolder);
            DirectoryInfo eventFolder;

            string dirName = inputDir.Name.ToLower();
            var subDirectories = inputDir.GetDirectories().ToList();

            if (dirName == "1.eventos" || dirName.Contains("1.eventos_grande") || dirName.Contains("event"))
            {
                eventFolder = inputDir;
            }
            else
            {
                eventFolder = subDirectories.Find(x => x.Name.ToLower() == "1.eventos");
                    if (eventFolder == null)
                        eventFolder = subDirectories.Find(x => x.Name.ToLower().Contains("1.eventos_grande"));
                    if (eventFolder == null)
                        eventFolder = subDirectories.Find(x => x.Name.ToLower().Contains("event"));
            }

            DirectoryInfo classFolder;
            if (eventFolder != null)
            {
                classFolder = eventFolder;
                TbEventFolder = eventFolder.FullName;
            }
            else
            {
                classFolder = inputDir;
            }

            DirectoryInfo parentFolder = classFolder.Parent;

            if (parentFolder == null)
                return;
            string parentPath = parentFolder.FullName;
            if (!Directory.Exists(parentPath))
                return;
            classFolder = new DirectoryInfo(parentPath);

            subDirectories = classFolder.GetDirectories().ToList();

            DirectoryInfo recFolder;
            recFolder = subDirectories.Find(x => x.Name.ToLower() == "2.reconhecimentos");
            if (recFolder == null)
                recFolder = subDirectories.Find(x => x.Name.ToLower() == "2.reconhecimentos_grande");
            if (recFolder == null)
                recFolder = subDirectories.Find(x => x.Name.ToLower().Contains("reco"));
            if (recFolder == null)
                recFolder = subDirectories.Find(x => x.Name.ToLower().Contains("id"));
            if (recFolder == null)
                recFolder = subDirectories.Find(x => x.Name.ToLower().Contains("2.id"));
            if (recFolder != null)
            {
                TbRecFolder = recFolder.FullName;
            }
            else
            {
                TbRecFolder = "";
            }
        }
        catch (UnauthorizedAccessException uex)
        {
            TbEventFolderError = true;
            var denied = FileHelper.GetDeniedPathFromUnauthorizedAccess(uex) ?? TbEventFolder ?? "";
            _ = Dispatcher.UIThread.InvokeAsync(async () =>
            {
                await GlobalAppStateViewModel.Instance.ShowFolderAccessDeniedDialogAsync(
                    TbEventFolder ?? "",
                    denied,
                    uex,
                    "Não foi possível ler o conteúdo da pasta de eventos. O Windows negou permissão ao listar as subpastas — a pasta pode estar bloqueada, ser de outro usuário ou exigir permissões de administrador.");
            });
        }
        catch (IOException ioex)
        {
            TbEventFolderError = true;
            _ = Dispatcher.UIThread.InvokeAsync(() =>
            {
                GlobalAppStateViewModel.Instance.ShowDialogOk(
                    "Não foi possível acessar a pasta de eventos ao listar subpastas.\n\n" + ioex.Message,
                    "Acesso à pasta");
            });
        }
        finally
        {
        }
    }
    /// <summary>Atualiza dados de tagadas/não tagadas do arquivo de separação. Ao final atualiza o estado do timer de polling.</summary>
    private async Task UpdateSeparationProgress()
    {
        if (SelectedSeparationFile == null)
        {
            ResumeSeparationFileComponentIsVisible = false;
            return;
        }


        //BtExportIsRunning = false;

        LabelPercentNotSeparated = "loading...";
        LabelPercentSeparated = "loading...";
        NotSeparatedRectHeight = 0;
        SeparatedRectHeight = 0;

        //if (CompanyWindow == null) return;
        //if (CompanyWindow.LesserFunctionClient == null) return;
        //if(ProfessionalTask == null) return;


        //gridHours.Visibility = Visibility.Collapsed;
        //SeparationProgressGrid.Visibility = Visibility.Collapsed;
        //BtReport.IsEnabled = false;
        //BtExport.IsEnabled = false;

        if (SelectedSeparationFile != null && SelectedSeparationFile.Creator != "")
        {
            if (SelectedSeparationFile.FileLocationType == ClassSeparationFile.FileLocationTypes.LOCAL)
            {
                if (File.Exists(SelectedSeparationFile.SeparationProgressFilePath))
                {
                    // checking if the file starts with '<' can be waived in future versions. This check was introduced because a version
                    // release in July 2022 caused the app to download metadata inside the SeparationProgressFilePath instead of the Json.
                    var str = File.ReadAllText(SelectedSeparationFile.SeparationProgressFilePath);
                    if (str.StartsWith("<"))
                        File.Delete(SelectedSeparationFile.SeparationProgressFilePath);
                    else
                        SeparationProgressValue = JsonConvert.DeserializeObject<SeparationProgress>(str);
                }
            }
            else
            {
                //Redundancia  necessária pois ha casos em que alternar rapidamente entre turmas faz com que haja um erro dentro do LesserFunctionClient.General.cs, arquivo que não é recomendável alterar por enquanto.
                //Acredito que o erro seja ocasionado porque a response chega depois que o objeto já foi destruído, ou seja, o objeto que chama o método já não existe mais.
                //Colocar qualquer tipo de trava para aguardar uma chamada acontecer prejudica a experiência do usuário para esse caso.
                //Para conservar a boa experiência do usuário, o melhor é tratar o erro internamente e deixar o programa seguir sem problemas ou avisos.
                try
                {
                    if (GlobalAppStateViewModel.lfc == null || SelectedCollection == null || SelectedSeparationFile == null)
                        return;

                    if (string.IsNullOrWhiteSpace(SelectedCollection.classCode) ||
                        string.IsNullOrWhiteSpace(SelectedCollection.companyUsername) ||
                        string.IsNullOrWhiteSpace(SelectedSeparationFile.Creator))
                        return;
                    SeparationProgressValue = await GlobalAppStateViewModel.lfc.getSeparationProgress(SelectedCollection.classCode, SelectedSeparationFile.Creator, SelectedCollection.companyUsername);
                }
                catch (Exception ex)
                {
                    SeparationProgressValue = null;
                    Console.WriteLine("Erro ao obter progresso de separação: " + ex.Message);
                }
            }
        }
        if (SeparationProgressValue == null)
            return;
        if (SelectedCollection == null || SelectedCollection.classCode != SeparationProgressValue.code)
            return;

        ResumeSeparationFileComponentIsVisible = SeparationProgressValue.totalPhotos == 0 ? false : true;


        //labelHours.Content = TranslationHelper.Default.TOTAL_HOURS_WORKING + SeparationProgress.totalHours.ToString("F1");
        //gridHours.Visibility = Visibility.Visible;

        var percentNotSeparated = (double)SeparationProgressValue.emptyPhotos / (double)SeparationProgressValue.totalPhotos;

        LabelPercentNotSeparated = SeparationProgressValue.emptyPhotos + " fotos (" + percentNotSeparated.ToString("P1") + ")";
        LabelPercentSeparated = (SeparationProgressValue.totalPhotos - SeparationProgressValue.emptyPhotos) + " fotos (" + (1 - percentNotSeparated).ToString("P1") + ")";


        const double totalGraphRectHeight = 100;
        NotSeparatedRectHeight = totalGraphRectHeight * percentNotSeparated;
        SeparatedRectHeight = totalGraphRectHeight * (1 - percentNotSeparated);

        RefreshSeparationProgressPollingState();
    }

    /// <summary>
    /// Retorna null em caso de sucesso, ou a mensagem de erro para o caller exibir com await.
    /// </summary>
    public string? UpdateGraduateDataFromFile(FileInfo f)
    {
        if (IsTreatmentOnlyCombo)
            return null;

        var err = ImportGraduatesFromExcel(f, GraduatesData, TbRecFolder, CanAddCPFs, CPFsErrorMessage, CbAllowCPFsToSeeAllPhotos == true);
        if (err == null)
            SortGraduatesDataAlphabetically();
        return err;
    }

    public string? ImportGraduatesFromExcel(
        FileInfo f,
        ObservableCollection<GraduateByCPF> graduates,
        string recFolder,
        bool canEditCpfs,
        string cpfsErrorMessage,
        bool openToEveryone = false,
        bool readParticipantId = false)
    {
        if (!canEditCpfs)
            return cpfsErrorMessage;

        graduates.Clear();
        ExcelPackage.LicenseContext = OfficeOpenXml.LicenseContext.NonCommercial;
        using var package = new ExcelPackage(f);

        ExcelWorksheet workSheet = package.Workbook.Worksheets[0];
        if (workSheet?.Dimension == null)
            return null;

        // Mapear colunas por cabeçalho (inclui Nome / Name)
        static string NormalizeHeader(string? h)
        {
            return (h ?? "")
                .Trim()
                .ToLowerInvariant()
                .Replace("á", "a").Replace("à", "a").Replace("ã", "a").Replace("â", "a")
                .Replace("é", "e").Replace("ê", "e")
                .Replace("í", "i")
                .Replace("ó", "o").Replace("ô", "o").Replace("õ", "o")
                .Replace("ú", "u")
                .Replace("ç", "c");
        }

        var colCount = workSheet.Dimension.End.Column;
        var rowCount = workSheet.Dimension.End.Row;
        var headerToCol = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int c = 1; c <= colCount; c++)
        {
            var headerText = workSheet.Cells[1, c].Text;
            var norm = NormalizeHeader(headerText);
            if (!string.IsNullOrWhiteSpace(norm) && !headerToCol.ContainsKey(norm))
                headerToCol[norm] = c;
        }

        bool LooksLikeHeaderRow()
        {
            // Se a primeira célula parece um nome de arquivo de imagem, é dado (não cabeçalho).
            var firstCell = (workSheet.Cells[1, 1].Text ?? "").Trim().ToLowerInvariant();
            if (firstCell.EndsWith(".jpg") || firstCell.EndsWith(".jpeg") || firstCell.EndsWith(".png")
                || firstCell.EndsWith(".nef") || firstCell.EndsWith(".cr2") || firstCell.EndsWith(".cr3")
                || firstCell.EndsWith(".raw") || firstCell.EndsWith(".crw") || firstCell.EndsWith(".arw")
                || firstCell.EndsWith(".dng") || firstCell.EndsWith(".heic") || firstCell.EndsWith(".raf"))
                return false;

            // Evitar falsos positivos quando uma tradução vier vazia (Contains("") seria sempre true).
            var photoKey = NormalizeHeader(TranslationHelper.Default.PHOTO_NAME);
            var idKey = NormalizeHeader(TranslationHelper.Default.ID);
            var maxKey = NormalizeHeader(TranslationHelper.Default.MAX_PHOTOS);
            var maxTreatKey = NormalizeHeader(TranslationHelper.Default.MAX_PHOTOS_FOR_TREATMENT);

            int hits = 0;
            for (int c = 1; c <= colCount; c++)
            {
                var norm = NormalizeHeader(workSheet.Cells[1, c].Text);
                if (string.IsNullOrWhiteSpace(norm))
                    continue;

                // Só contar "contains" quando o token tem conteúdo suficiente.
                if ((!string.IsNullOrWhiteSpace(photoKey) && photoKey.Length >= 3 && norm.Contains(photoKey))
                    || norm == "photo" || norm == "foto" || norm.Contains("shortpath") || norm.Contains("short path"))
                    hits++;
                else if ((!string.IsNullOrWhiteSpace(idKey) && idKey.Length >= 2 && norm == idKey) || norm == "cpf" || norm == "id")
                    hits++;
                else if (norm == "email" || norm == "e-mail" || norm.Replace(" ", "") == "email")
                    hits++;
                else if ((!string.IsNullOrWhiteSpace(maxKey) && maxKey.Length >= 3 && norm.Contains(maxKey)) || norm.Contains("max fotos") || norm.Contains("max photos"))
                    hits++;
                else if ((!string.IsNullOrWhiteSpace(maxTreatKey) && maxTreatKey.Length >= 3 && norm.Contains(maxTreatKey)) || norm.Contains("trat") || norm.Contains("treatment"))
                    hits++;

                if (hits >= 2)
                    return true;
            }
            return false;
        }

        int getCol(params string[] keys)
        {
            foreach (var k in keys)
            {
                var nk = NormalizeHeader(k);
                if (headerToCol.TryGetValue(nk, out var col))
                    return col;
            }
            return -1;
        }

        var colPhoto = getCol(TranslationHelper.Default.PHOTO_NAME, "photo", "foto", "nome da foto", "shortpath", "short path");
        var colCpf = getCol(TranslationHelper.Default.ID, "cpf", "id");
        var colName = getCol("nome", "name");
        var colEmail = getCol("email", "e-mail", "e mail");
        var colMaxPhotos = getCol(TranslationHelper.Default.MAX_PHOTOS, "max photos", "max fotos");
        var colMaxTreatment = getCol(TranslationHelper.Default.MAX_PHOTOS_FOR_TREATMENT, "max photos for treatment", "max fotos p/ tratar", "max fotos para tratamento");
        var colFreePhotosFromClass = getCol(TranslationHelper.Default.FREE_PHOTOS_FROM_THIS_CLASS_CODE, "free photos from this class", "fotos gratis desta turma", "fotos grátis desta turma");
        var colGraduateCanViewAllPhotos = getCol(TranslationHelper.Default.GRADUATE_CAN_VIEW_ALL_PHOTOS_FROM_THIS_CLASS_CODE, "graduate can view all photos from this class", "formando pode ver todas as fotos desta turma");
        var colBlocked = getCol(TranslationHelper.Default.BLOCKED, "blocked", "bloqueado");
        var colBlockMode = getCol(TranslationHelper.Default.BLOCK_MODE, "block mode", "block type", "tipo de bloqueio");
        // Só no Editar IDs (Excel gerado por "Baixar Excel dos participantes"): Id do participante no servidor
        // (CompanyCustomersCollectionId). Só por cabeçalho, sem posição padrão: Excel sem a coluna segue como antes.
        var colParticipantId = readParticipantId
            ? getCol(EditIdsViewModel.ParticipantIdHeader, "participant id", "id do participante")
            : -1;

        static string ExcelColumnName(int colNumber)
        {
            if (colNumber <= 0) return "?";
            var name = "";
            while (colNumber > 0)
            {
                colNumber--;
                name = (char)('A' + (colNumber % 26)) + name;
                colNumber /= 26;
            }
            return name;
        }

        // Fallback compatível com layout antigo (sem a coluna Nome)
        if (colPhoto == -1) colPhoto = 1;
        if (colCpf == -1) colCpf = 2;
        if (colName == -1) colName = 3;
        if (colEmail == -1) colEmail = headerToCol.ContainsKey(NormalizeHeader("nome")) || headerToCol.ContainsKey(NormalizeHeader("name")) ? 4 : 3;

        // Aceita a planilha nova (sem "Max photos" nem tratamento) e as antigas (com as duas). A coluna de tratamento
        // é só localizada para o fallback posicional das colunas seguintes: o limite de tratamento agora só se altera
        // no Explorer web (o back ignora o campo vindo daqui), então o valor dela nunca é lido. "Max photos"
        // ausente (colMaxPhotos == -1) deixa MaxPhotos nulo, sem inventar padrão.
        var hasHeader = LooksLikeHeaderRow();
        var importCols = GraduateSpreadsheetLayout.ResolveImportColumns(
            hasHeader, colEmail, colMaxPhotos, colMaxTreatment,
            colFreePhotosFromClass, colGraduateCanViewAllPhotos, colBlocked, colBlockMode);
        colMaxPhotos = importCols.MaxPhotos;
        colFreePhotosFromClass = importCols.FreePhotos;
        colGraduateCanViewAllPhotos = importCols.CanViewAll;
        colBlocked = importCols.Blocked;
        colBlockMode = importCols.BlockMode;
        var startRow = hasHeader ? 2 : 1;

        for (int i = startRow; i <= rowCount && i <= 1_000_000; i++)
        {
            GraduateByCPF gradByCPF = new GraduateByCPF { Name = "" };

            var photoPathCell = workSheet.Cells[i, colPhoto].Value;
            if (photoPathCell == null)
                break;

            var recFolderNorm = (recFolder ?? "").Replace("\\", "/").TrimEnd('/');
            var photoPath = photoPathCell.ToString().Replace("\\", "/");
            if (!string.IsNullOrEmpty(recFolderNorm) && photoPath.StartsWith(recFolderNorm, StringComparison.OrdinalIgnoreCase))
                photoPath = photoPath.Replace(recFolderNorm, "", StringComparison.OrdinalIgnoreCase).TrimStart('/');

            if (string.IsNullOrWhiteSpace(recFolderNorm) || !Directory.Exists(recFolderNorm))
                return "A pasta de reconhecimentos especificada não existe.";

            if (!File.Exists(recFolderNorm + "/" + photoPath))
            {
                return "O arquivo " + recFolderNorm + "/" + photoPath + " não existe.";
            }
            gradByCPF.ShortPath = photoPath;

            var CPFCell = workSheet.Cells[i, colCpf].Value;
            if (CPFCell != null)
                gradByCPF.CPF = CPFCell.ToString();

            var nameCell = workSheet.Cells[i, colName].Value;
            if (nameCell != null)
                gradByCPF.Name = nameCell.ToString();

            var emailCell = workSheet.Cells[i, colEmail].Value;
            if (emailCell != null)
                gradByCPF.Email = emailCell.ToString();

            // "Max photos" nunca é lido, mesmo que a planilha antiga tenha a coluna: o campo não é usado por nenhuma
            // regra e saiu das telas. A coluna só é reconhecida (colMaxPhotos) para as colunas seguintes de planilhas
            // antigas serem lidas na posição certa. MaxPhotos fica nulo e o back não altera o valor guardado.
            gradByCPF.MaxPhotos = null;

            var freePhotosCell = workSheet.Cells[i, colFreePhotosFromClass].Value;
            if (freePhotosCell == null || string.IsNullOrWhiteSpace(freePhotosCell.ToString()))
            {
                gradByCPF.FreePhotosFromThisClassCode = null;
            }
            else
            {
                var raw = freePhotosCell.ToString();
                var onlyDigits = StringHelper.RemoveAllCharactersButNumbers(raw);
                if (string.IsNullOrWhiteSpace(onlyDigits) || !int.TryParse(onlyDigits, out var parsed))
                {
                    var header = hasHeader ? workSheet.Cells[1, colFreePhotosFromClass].Text : "(sem cabeçalho)";
                    var colExcel = ExcelColumnName(colFreePhotosFromClass);
                    return $"Excel formatado de forma errada — importação interrompida.\n\n" +
                           $"Linha: {i}\n" +
                           $"Campo: {TranslationHelper.Default.FREE_PHOTOS_FROM_THIS_CLASS_CODE}\n" +
                           $"Coluna (Excel): {colExcel} (#{colFreePhotosFromClass})\n" +
                           $"Cabeçalho: {header}\n" +
                           $"Valor: {raw}\n\n" +
                           "Corrija o Excel e tente novamente.";
                }
                gradByCPF.FreePhotosFromThisClassCode = parsed;
            }

            gradByCPF.GraduateCanViewAllPhotosFromThisClassCode = null;
            if (openToEveryone)
            {
                var graduateCanViewCellValue = workSheet.Cells[i, colGraduateCanViewAllPhotos].Value;
                // Célula vazia: formando sem marca própria.
                if (graduateCanViewCellValue != null && !string.IsNullOrWhiteSpace(graduateCanViewCellValue.ToString()))
                {
                    var graduateCanViewCell = graduateCanViewCellValue.ToString()!.ToLower();
                    var trueValues = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                    {
                        "sim", "s", "v", "true", "t", "verdadeiro", "yes", "y", "si", "1"
                    };
                    var falseValues = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                    {
                        "não", "nao", "no", "not", "n", "false", "f", "falso", "0"
                    };
                    if (trueValues.Contains(graduateCanViewCell))
                        gradByCPF.GraduateCanViewAllPhotosFromThisClassCode = true;
                    else if (falseValues.Contains(graduateCanViewCell))
                        gradByCPF.GraduateCanViewAllPhotosFromThisClassCode = false;
                }
            }

            var blockedCellValue = workSheet.Cells[i, colBlocked].Value ?? false;
            if (blockedCellValue == null || string.IsNullOrWhiteSpace(blockedCellValue.ToString()))
            {
                gradByCPF.Blocked = false;
            }
            else
            {
                var blockedCell = blockedCellValue.ToString().ToLower();
                if (blockedCell != null && (blockedCell as string) != "")
                {
                    var trueValues = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                        {
                            "sim", "s", "v", "true", "t","verdadeiro","yes","y", "si","1"
                        };
                    var falseValues = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                        {
                            "não","nao", "no", "not", "n", "false","f","ñ","falso","0"
                        };
                    if (trueValues.Contains(blockedCell))
                    {
                        gradByCPF.Blocked = true;
                    }
                    else if (falseValues.Contains(blockedCell))
                    {
                        gradByCPF.Blocked = false;
                    }
                }
            }
            var blockTypeCellValue = workSheet.Cells[i, colBlockMode].Value;
            if (blockTypeCellValue == null || string.IsNullOrWhiteSpace(blockTypeCellValue.ToString()))
            {
                gradByCPF.BlockType = "watermark";
            }
            else
            {
                var blockTypeCell = blockTypeCellValue.ToString().ToLower();
                if (blockTypeCell != null && (blockTypeCell as string) != "")
                {
                    var trueValues = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                        {
                            "watermark","marca dagua","marca d'agua","marca d agua","sim", "s", "v", "true", "t","verdadeiro","yes","y", "si","1"
                        };
                    var falseValues = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                        {
                            "acesso negado","acesso_negado","negado","access denied","access_denied","não", "no", "not", "n","nao", "false","f","ñ","falso","0"
                        };
                    if (trueValues.Contains(blockTypeCell))
                    {
                        gradByCPF.BlockType = "WATERMARK";
                    }
                    else if (falseValues.Contains(blockTypeCell))
                    {
                        gradByCPF.BlockType = "ACCESS_DENIED";
                    }
                }
            }

            if (colParticipantId > 0)
            {
                var idValue = workSheet.Cells[i, colParticipantId].Value;
                var idRaw = idValue?.ToString()?.Trim() ?? "";
                if (idRaw != "")
                {
                    long participantId = 0;
                    bool parsedId;
                    if (idValue is double d)
                    {
                        parsedId = d >= 1 && d < 9e15 && d == Math.Floor(d);
                        if (parsedId)
                            participantId = (long)d;
                    }
                    else
                    {
                        parsedId = long.TryParse(idRaw, NumberStyles.None, CultureInfo.InvariantCulture, out participantId) && participantId > 0;
                    }
                    if (!parsedId)
                    {
                        var colExcel = ExcelColumnName(colParticipantId);
                        return $"Excel formatado de forma errada — importação interrompida.\n\n" +
                               $"Linha: {i}\n" +
                               $"Campo: {EditIdsViewModel.ParticipantIdHeader}\n" +
                               $"Coluna (Excel): {colExcel} (#{colParticipantId})\n" +
                               $"Valor encontrado: \"{idRaw}\"\n\n" +
                               "Esta coluna é preenchida pelo sistema e não deve ser alterada. " +
                               "Deixe vazia apenas nas linhas de participantes novos.";
                    }
                    gradByCPF.CompanyCustomersCollectionId = participantId;
                }
            }
            graduates.Add(gradByCPF);
        }

        var duplicateMessage = GraduateByCpfDuplicateChecker.ValidateOrGetMessage(graduates);
        if (duplicateMessage != null)
            return duplicateMessage;

        return null;
    }

    public async Task GenerateAndOpenExcelForGraduatesAsync(
        ObservableCollection<GraduateByCPF> graduates,
        string recFolder,
        bool canEditCpfs,
        string cpfsErrorMessage,
        bool openToEveryone = false)
    {
        if (!canEditCpfs)
        {
            GlobalAppStateViewModel.Instance.ShowDialogOk(cpfsErrorMessage);
            return;
        }

        if (!Directory.Exists(recFolder))
        {
            GlobalAppStateViewModel.Instance.ShowDialogOk(Loc.Tr("Recognition folder dosent exist"));
            return;
        }

        ExcelPackage.LicenseContext = OfficeOpenXml.LicenseContext.NonCommercial;
        using var excel = new ExcelPackage();
        excel.Workbook.Worksheets.Add("Worksheet");
        var excelWorksheet = excel.Workbook.Worksheets["Worksheet"];

        // Modelo sem "Max photos" e sem tratamento (ver GraduateSpreadsheetLayout.ModelColumns).
        var modelColumns = GraduateSpreadsheetLayout.ModelColumns;
        string ModelHeader(GraduateSheetColumn column) => column switch
        {
            GraduateSheetColumn.PhotoName => TranslationHelper.Default.PHOTO_NAME,
            GraduateSheetColumn.Cpf => TranslationHelper.Default.ID,
            GraduateSheetColumn.Name => Loc.Tr("Name"),
            GraduateSheetColumn.Email => "Email",
            GraduateSheetColumn.FreePhotos => TranslationHelper.Default.FREE_PHOTOS_FROM_THIS_CLASS_CODE,
            GraduateSheetColumn.CanViewAll => TranslationHelper.Default.GRADUATE_CAN_VIEW_ALL_PHOTOS_FROM_THIS_CLASS_CODE,
            GraduateSheetColumn.Blocked => TranslationHelper.Default.BLOCKED,
            GraduateSheetColumn.BlockMode => TranslationHelper.Default.BLOCK_MODE,
            _ => throw new InvalidOperationException("Coluna fora do modelo: " + column)
        };
        string ModelValue(GraduateSheetColumn column, GraduateByCPF g) => column switch
        {
            GraduateSheetColumn.PhotoName => g.ShortPath,
            GraduateSheetColumn.Cpf => g.CPF,
            GraduateSheetColumn.Name => g.Name ?? "",
            GraduateSheetColumn.Email => g.Email,
            GraduateSheetColumn.FreePhotos => g.FreePhotosFromThisClassCode.ToString(),
            GraduateSheetColumn.CanViewAll => g.GraduateCanViewAllPhotosFromThisClassCode.ToString(),
            GraduateSheetColumn.Blocked => g.Blocked.ToString(),
            GraduateSheetColumn.BlockMode => g.BlockType!.ToString(),
            _ => throw new InvalidOperationException("Coluna fora do modelo: " + column)
        };

        List<string[]> cellsData = new List<string[]>()
        {
            modelColumns.Select(ModelHeader).ToArray()
        };
        string headerRange = "A1:" + Char.ConvertFromUtf32(cellsData[0].Length + 64) + "1";
        excelWorksheet.Cells[headerRange].Style.Font.Bold = true;
        // Foto larga; CPF, nome e email 30; demais colunas 18 (bloqueio já usava 18).
        for (var c = 1; c <= modelColumns.Count; c++)
        {
            var column = modelColumns[c - 1];
            excelWorksheet.Column(c).Width = column == GraduateSheetColumn.PhotoName ? 100
                : column is GraduateSheetColumn.Cpf or GraduateSheetColumn.Name or GraduateSheetColumn.Email ? 30
                : 18;
        }

        foreach (var g in graduates)
        {
            if (g.BlockType == null)
                g.BlockType = "WATERMARK";
            cellsData.Add(modelColumns.Select(column => ModelValue(column, g)).ToArray());
        }
        excelWorksheet.Cells[1, 1].LoadFromArrays(cellsData);

        var excelFile = new FileInfo(recFolder.TrimEnd('\\', '/') + "/Excel/" +
            DateTime.Now.Year + "-" + DateTime.Now.Month + "-" + DateTime.Now.Day + "-" + DateTime.Now.Hour + "-" + DateTime.Now.Minute + "-" + DateTime.Now.Second + "-" + DateTime.Now.Millisecond + ".xlsx");

        try
        {
            Directory.CreateDirectory(excelFile.Directory!.FullName);
        }
        catch
        {
            GlobalAppStateViewModel.Instance.ShowDialogOk("A pasta " + excelFile.Directory!.FullName + " não pôde ser criada. Verifique se está acessível.");
            return;
        }
        excel.SaveAs(excelFile);

        var importError1 = ImportGraduatesFromExcel(excelFile, graduates, recFolder, canEditCpfs, cpfsErrorMessage, openToEveryone);
        if (importError1 != null)
        {
            GlobalAppStateViewModel.Instance.ShowDialogOk(importError1, "Erro");
            return;
        }

        var p = new Process();
        p.StartInfo = new ProcessStartInfo
        {
            FileName = excelFile.ToString(),
            UseShellExecute = true
        };
        p.Start();

        await Task.Run(() => WaitForProcess(p));

        var importError2 = ImportGraduatesFromExcel(excelFile, graduates, recFolder, canEditCpfs, cpfsErrorMessage, openToEveryone);
        if (importError2 != null)
            GlobalAppStateViewModel.Instance.ShowDialogOk(importError2, "Erro");
    }

    /// <summary>
    /// Ordena a lista GraduatesData alfabeticamente crescente pelo nome da foto (ShortPath)
    /// </summary>
    private void SortGraduatesDataAlphabetically()
    {
        if (GraduatesData == null || GraduatesData.Count == 0)
            return;
            
        var sortedList = GraduatesData.OrderBy(g => g.ShortPath).ToList();
        GraduatesData.Clear();
        foreach (var item in sortedList)
        {
            GraduatesData.Add(item);
        }
    }
    
    public async void GetInfosAboutFreeTrialPeriod()
    {
        try
        {
            if (GlobalAppStateViewModel.lfc != null)
            {
                var result = await GlobalAppStateViewModel.lfc.GetRemainingFreeTrialPhotos2();
                if (result.success)
                {
                    RemainingFreeTrialPhotosResult = result.Content;
                }
            }
            return;
        }
        catch (Exception e)
        {
            return;
        }
    }
    #region RELAY COMMANDS
    [RelayCommand]
    public void BackLasViewCommand()
    {
        // Se estávamos em MessagesView e tinha uma coleção selecionada antes, restaurar
        if (ActiveComponent == ActiveViews.MessagesView && _lastSelectedCollection != null)
        {
            // Restaurar a coleção selecionada antes de mudar a view
            // (evita que OnActiveComponentChanged limpe a referência)
            var collectionToRestore = _lastSelectedCollection;
            _lastSelectedCollection = null;
            
            ActiveComponent = lastActiveComponent;
            SelectedCollection = collectionToRestore;
        }
        else
        {
            ActiveComponent = lastActiveComponent;
        }
    }
    [RelayCommand]
    public void OpenQuickAccessViewCommand()
    {
        // Sempre mostra os combos (QuickAccess) para criar nova coleção
        SelectedCollection = null;
        ActiveComponent = ActiveViews.QuickAccess;
    }
    
    [RelayCommand]
    public void ShowNewsCommand()
    {
        // Sempre mostra as novidades (usado pelo botão Home)
        SelectedCollection = null;
        ActiveComponent = ActiveViews.NewsView;
    }

    [RelayCommand]
    public void OpenNewCollectionViewCommand()
    {
        SelectedCollection = null;
        IsReupload = false;
        IsViewingCollectionConfig = false;
        // [BUG CORRIGIDO] SelectedProfessional.username (sem ?.) explodia com NullReferenceException
        // antes do ?? ter chance de agir, pra company sem nenhum professional cadastrado (tudo feito a
        // nível de company) — SelectedProfessional fica null nesse caso (Professionals vazio, ver
        // LoadProfessionalsAsync), então é SelectedProfessional em si que precisa do fallback, não só
        // .username. Agora cai certo no username da própria company (mesmo comportamento do legado).
        CurrentProfessionalName = DefaultNewCollectionSeparator();
        ScrollComponentNewCollection = 0;
        ActiveComponent = ActiveViews.NewCollection; // Abre a tela de nova coleção personalizada
        _preConfiguredComboAuthority = null;

        GraduatesData.Clear();
        TbCollectionName = GenerateDynamicClassCode();
        ResetFormRecognitionVersion();
        TbEventFolder = string.Empty;
        TbRecFolder = string.Empty;
        CbUploadedPhotosAreAlreadySorted = false;
        CbAllowCPFsToSeeAllPhotos = false;
        CbHDBackup = false;
        CbEnableAutoExclusion = true;
        CbEnablePhotoSales = false;
        CbGraduatesCanViewAllPhotosFromThisClassCode = null;
        CbPhotosCannotHaveWatermarks = false;
        TbPricePerPhotoForSellingOnline = 0;
        TbTotalPhotosForFreePerGraduate = 0;
        TbProfessionalTaskDescription = string.Empty;
        CbEnableAutoTreatment = false;
        CbOcr = false;
        CbShowPhotosWithFacialEnhancementByDefault = null;
        CbShowPhotosWithColorCorrectionByDefault = null;
        
        // Resetar propriedade de combo apenas tratamento
        IsTreatmentOnlyCombo = false;
        
        // Resetar propriedades de bloqueio de CPFs, HD e AutoTreatment
        CanAddCPFs = true;
        CPFsErrorMessage = string.Empty;
        CbHDBackupIsDisabled = false;
        CbHDBackupErrorMessage = string.Empty;
        CbEnableAutoTreatmentIsDisabled = false;
        CbEnableAutoTreatmentErrorMessage = string.Empty;
        CbUploadedPhotosAreAlreadySortedIsDisabled = false;
        
        // Resetar propriedades de armazenamento HD
        IsHDStorageOptionsVisible = false;
        CbHDStorageThreeMonths = false;
        CbHDStorageTwoYears = false;
        CbHDStorageFiveYears = false;

        ExpanderAdvancedOptionsIsEnabled = true;
    }
    [RelayCommand]
    public void OpenNewCollectionPreConfiguredOnlySeparationCommand()
    {
        SelectedCollection = null;
        IsReupload = false;
        IsViewingCollectionConfig = false;
        // [BUG CORRIGIDO] SelectedProfessional.username (sem ?.) explodia com NullReferenceException
        // antes do ?? ter chance de agir, pra company sem nenhum professional cadastrado (tudo feito a
        // nível de company) — SelectedProfessional fica null nesse caso (Professionals vazio, ver
        // LoadProfessionalsAsync), então é SelectedProfessional em si que precisa do fallback, não só
        // .username. Agora cai certo no username da própria company (mesmo comportamento do legado).
        CurrentProfessionalName = DefaultNewCollectionSeparator();
        ScrollComponentNewCollection = 0;
        ActiveComponent = ActiveViews.NewCollectionPreConfigured;
        _preConfiguredComboAuthority = null;

        GraduatesData.Clear();
        TbCollectionName = GenerateDynamicClassCode();
        ResetFormRecognitionVersion();
        TbEventFolder = string.Empty;
        TbRecFolder = string.Empty;
        CbUploadedPhotosAreAlreadySorted = false;
        CbAllowCPFsToSeeAllPhotos = false;
        CbHDBackup = false;
        CbEnableAutoExclusion = true;
        CbEnablePhotoSales = false;
        CbGraduatesCanViewAllPhotosFromThisClassCode = null;
        CbPhotosCannotHaveWatermarks = false;
        TbPricePerPhotoForSellingOnline = 0;
        TbTotalPhotosForFreePerGraduate = 0;
        TbProfessionalTaskDescription = string.Empty;
        CbEnableAutoTreatment = false;
        CbOcr = false;
        CbShowPhotosWithFacialEnhancementByDefault = null;
        CbShowPhotosWithColorCorrectionByDefault = null;
        
        // Resetar propriedade de combo apenas tratamento
        IsTreatmentOnlyCombo = false;
        
        // Resetar propriedades de bloqueio de CPFs, HD e AutoTreatment
        CanAddCPFs = true;
        CPFsErrorMessage = string.Empty;
        CbHDBackupIsDisabled = false;
        CbHDBackupErrorMessage = string.Empty;
        CbEnableAutoTreatmentIsDisabled = false;
        CbEnableAutoTreatmentErrorMessage = string.Empty;
        CbUploadedPhotosAreAlreadySortedIsDisabled = false;
        
        // Resetar propriedades de armazenamento HD
        IsHDStorageOptionsVisible = false;
        CbHDStorageThreeMonths = false;
        CbHDStorageTwoYears = false;
        CbHDStorageFiveYears = false;

        ExpanderAdvancedOptions = false;
        ExpanderAdvancedOptionsIsEnabled = false;
    }

    [RelayCommand]
    public void OpenNewCollectionPreConfigured(CollectionComboOptions options)
    {
        SelectedCollection = null;
        IsReupload = false;
        IsViewingCollectionConfig = false;
        // [BUG CORRIGIDO] SelectedProfessional.username (sem ?.) explodia com NullReferenceException
        // antes do ?? ter chance de agir, pra company sem nenhum professional cadastrado (tudo feito a
        // nível de company) — SelectedProfessional fica null nesse caso (Professionals vazio, ver
        // LoadProfessionalsAsync), então é SelectedProfessional em si que precisa do fallback, não só
        // .username. Agora cai certo no username da própria company (mesmo comportamento do legado).
        CurrentProfessionalName = DefaultNewCollectionSeparator();
        ScrollComponentNewCollection = 0;
        ActiveComponent = ActiveViews.NewCollectionPreConfigured;
        _preConfiguredComboAuthority = options;
        GraduatesData.Clear();
        TbCollectionName = GenerateDynamicClassCode();
        ResetFormRecognitionVersion();
        TbEventFolder = string.Empty;
        TbRecFolder = string.Empty;
        CbUploadedPhotosAreAlreadySorted = options.UploadedPhotosAreAlreadySorted;
        CbAllowCPFsToSeeAllPhotos = options.AllowCPFsToSeeAllPhotos;
        CbHDBackup = options.BackupHd;
        CbEnableAutoExclusion = true;
        CbEnablePhotoSales = options.EnablePhotoSales;
        CbGraduatesCanViewAllPhotosFromThisClassCode = PhotoApprovalRules.CollectionDefault(options.AllowCPFsToSeeAllPhotos, current: null);
        CbPhotosCannotHaveWatermarks = false;
        TbPricePerPhotoForSellingOnline = options.EnablePhotoSales ? MinPhotoSalesPriceReais : 0;
        TbTotalPhotosForFreePerGraduate = 0;
        TbProfessionalTaskDescription = string.Empty;
        CbEnableAutoTreatment = options.AutoTreatment;
        CbOcr = options.Ocr;
        CbAllowDeletedProductionToBeFoundAnyone = options.AllowDeletedProductionToBeFoundAnyone;
        SyncShowPhotosTreatmentDefaultsFromAutoTreatmentState();
        
        // Definir se é um combo apenas tratamento
        IsTreatmentOnlyCombo = options.IsTreatmentOnly;
        
        // Resetar propriedades de bloqueio de CPFs, HD e AutoTreatment
        CanAddCPFs = true;
        CPFsErrorMessage = string.Empty;
        CbHDBackupIsDisabled = false;
        CbHDBackupErrorMessage = string.Empty;
        CbEnableAutoTreatmentIsDisabled = false;
        CbEnableAutoTreatmentErrorMessage = string.Empty;
        
        // Resetar propriedades de armazenamento HD (será atualizado pelo OnCbHDBackupChanged se HD estiver marcado)
        IsHDStorageOptionsVisible = options.BackupHd == true;
        ApplyHdStoragePeriodFromComboOptions(options);

        ExpanderAdvancedOptions = true;
        ExpanderAdvancedOptionsIsEnabled = false;
    }

    /// <summary>
    /// Aplica o prazo de armazenamento definido no combo (meses no backend) aos toggles 3 meses / 2 anos / 5 anos da criação da turma.
    /// </summary>
    private void ApplyHdStoragePeriodFromComboOptions(CollectionComboOptions options)
    {
        CbHDStorageThreeMonths = false;
        CbHDStorageTwoYears = false;
        CbHDStorageFiveYears = false;
        if (options.BackupHd != true)
            return;

        if (options.StorageTimeMonths.HasValue)
        {
            int m = options.StorageTimeMonths.Value;
            int best = new[] { 3, 24, 60 }.OrderBy(b => Math.Abs(b - m)).First();
            if (best == 3)
                CbHDStorageThreeMonths = true;
            else if (best == 24)
                CbHDStorageTwoYears = true;
            else
                CbHDStorageFiveYears = true;
            return;
        }

        // Sem meses explícitos no backend: manter o padrão já usado no app (5 anos quando HD está no combo)
        CbHDStorageFiveYears = true;
    }

    [RelayCommand]
    public async Task OpenAddIdsViewCommand()
    {
        if (SelectedCollection == null || string.IsNullOrWhiteSpace(SelectedCollection.classCode))
            return;

        IsReupload = false;
        IsViewingCollectionConfig = false;

        CurrentProfessionalName = SelectedCollection.professionalLogin;
        ScrollComponentNewCollection = 0;
        ActiveComponent = ActiveViews.AddIds;
        _preConfiguredComboAuthority = null;

        TbCollectionName = SelectedCollection.classCode;

        // Tentar popular a pasta de reconhecimentos local para o seletor de arquivos.
        TbEventFolder = SelectedCollection.originalEventsFolder;
        TbRecFolder = SelectedCollection.originalRecFolder;
        if (string.IsNullOrWhiteSpace(TbRecFolder) || !Directory.Exists(TbRecFolder))
        {
            // Se vier apenas a pasta de eventos, tenta inferir a pasta de reconhecimentos pelo layout da turma.
            CheckPathEventFolder();
        }

        // Regras de CPF/ID: mantém o mesmo bloqueio usado no reupload (outro período + não-HD).
        var canAddCpfs = true;
        var cpfsErrorMessage = string.Empty;
        if (IsCollectionFromDifferentBillingPeriod(SelectedCollection) && (SelectedCollection.UploadHD != true))
        {
            canAddCpfs = false;
            cpfsErrorMessage = Loc.Tr("This collection is from another billing period. CPFs cannot be added or modified during reupload.");
        }

        AddIdsVm = new AddIdsViewModel(
            GlobalAppStateViewModel.lfc,
            SelectedCollection,
            CurrentProfessionalName,
            TbRecFolder,
            canAddCpfs,
            cpfsErrorMessage);

        // Abrir rápido: navega já com título/ID/separador preenchidos e carrega a lista em background.
        _ = AddIdsVm.InitializeAsync();
    }

    [RelayCommand]
    public async Task OpenEditIdsViewCommand()
    {
        if (SelectedCollection == null || string.IsNullOrWhiteSpace(SelectedCollection.classCode))
            return;

        IsReupload = false;
        IsViewingCollectionConfig = false;

        CurrentProfessionalName = SelectedCollection.professionalLogin;
        ScrollComponentNewCollection = 0;
        ActiveComponent = ActiveViews.EditIds;
        _preConfiguredComboAuthority = null;

        TbCollectionName = SelectedCollection.classCode;

        TbEventFolder = SelectedCollection.originalEventsFolder;
        TbRecFolder = SelectedCollection.originalRecFolder;
        if (string.IsNullOrWhiteSpace(TbRecFolder) || !Directory.Exists(TbRecFolder))
            CheckPathEventFolder();

        var canEditCpfs = true;
        var cpfsErrorMessage = string.Empty;
        if (IsCollectionFromDifferentBillingPeriod(SelectedCollection) && (SelectedCollection.UploadHD != true))
        {
            canEditCpfs = false;
            cpfsErrorMessage = Loc.Tr("This collection is from another billing period. CPFs cannot be added or modified during reupload.");
        }

        EditIdsVm = new EditIdsViewModel(
            GlobalAppStateViewModel.lfc,
            SelectedCollection,
            CurrentProfessionalName,
            TbRecFolder,
            canEditCpfs,
            cpfsErrorMessage);

        _ = EditIdsVm.InitializeAsync();
    }

    public void SortGraduatesDataAlphabeticallyForUi() => SortGraduatesDataAlphabetically();

    [RelayCommand]
    public void OpenViewCollectionConfigCommand()
    {
        LoadSelectedCollectionIntoNewCollectionForm(forReupload: false, forViewOnly: true);
    }

    [RelayCommand]
    public void OpenReuploadViewCommand()
    {
        LoadSelectedCollectionIntoNewCollectionForm(forReupload: true, forViewOnly: false);
    }

    /// <summary>
    /// Carrega os dados da coleção selecionada no formulário de New Collection
    /// (reupload editável ou visualização somente leitura).
    /// </summary>
    private void LoadSelectedCollectionIntoNewCollectionForm(bool forReupload, bool forViewOnly)
    {
        if (SelectedCollection == null)
            return;

        // Ativar flag para prevenir que eventos interfiram durante o carregamento
        _isLoadingReuploadData = true;

        try
        {
            CurrentProfessionalName = SelectedCollection.professionalLogin;

            ScrollComponentNewCollection = 0;
            ActiveComponent = ActiveViews.NewCollection;
            _preConfiguredComboAuthority = null;

            ExpanderAdvancedOptions = true;
            // No modo visualização, o formulário fica desabilitado; no reupload, permite editar opções.
            ExpanderAdvancedOptionsIsEnabled = forReupload;

            IsReupload = forReupload;
            IsViewingCollectionConfig = forViewOnly;
            // Também quando já estava em visualização e só a coleção mudou (OnIsViewingCollectionConfigChanged não dispara).
            RefreshViewedCollectionCombo();
            TbCollectionName = SelectedCollection.classCode;
            ShowFormRecognitionVersionOf(SelectedCollection.RecognitionVersion);
            TbEventFolder = SelectedCollection.originalEventsFolder;
            TbRecFolder = SelectedCollection.originalRecFolder;
            CbUploadedPhotosAreAlreadySorted = SelectedCollection.UploadPhotosAreAlreadySorted;
            // Desabilitar a opção de "já estão separados" durante reupload/visualização
            CbUploadedPhotosAreAlreadySortedIsDisabled = true;
            // A marca vai antes e depois: liberar as fotos completa os formandos sem marca com a opção desta coleção
            // (não com a da coleção aberta antes) e poria um padrão onde a coleção nunca escolheu.
            CbGraduatesCanViewAllPhotosFromThisClassCode = SelectedCollection.GraduatesCanViewAllPhotosFromThisClassCode;
            CbAllowCPFsToSeeAllPhotos = SelectedCollection.AllowCPFsToSeeAllPhotos;
            CbGraduatesCanViewAllPhotosFromThisClassCode = SelectedCollection.GraduatesCanViewAllPhotosFromThisClassCode;
            CbEnableAutoExclusion = SelectedCollection.EnableFaceRelevanceDetection;
            CbEnablePhotoSales = SelectedCollection.EnablePhotosSales ?? false;
            CbPhotosCannotHaveWatermarks = SelectedCollection.PhotosCannotHaveWatermarks ?? false;
            TbPricePerPhotoForSellingOnline = ConvertCentsToDecimal(SelectedCollection.PricePerPhotoForSellingOnlineInCents);
            TbTotalPhotosForFreePerGraduate = SelectedCollection.TotalPhotosForFreePerGraduate ?? 0;
            TbProfessionalTaskDescription = SelectedCollection.Description ?? string.Empty;
            CbEnableAutoTreatment = SelectedCollection.AutoTreatment ?? false;
            AutoTreatmentVersion = SelectedCollection.AutoTreatmentVersion;
            if (CbEnableAutoTreatment == true)
            {
                CbShowPhotosWithFacialEnhancementByDefault = SelectedCollection.ShowPhotosWithFacialEnhancementByDefault ?? false;
                CbShowPhotosWithColorCorrectionByDefault = SelectedCollection.ShowPhotosWithColorCorrectionByDefault ?? false;
            }
            else
            {
                CbShowPhotosWithFacialEnhancementByDefault = null;
                CbShowPhotosWithColorCorrectionByDefault = null;
            }
            CbOcr = SelectedCollection.OCR ?? false;
            CbAllowDeletedProductionToBeFoundAnyone = SelectedCollection.AllowDeletedProductionToBeFoundAnyone ?? false;
            
            // IMPORTANTE: Atribuir CbHDBackup ANTES de verificar as regras de CPF
            CbHDBackup = SelectedCollection.UploadHD ?? false;
            
            // Verificar se o HD deve estar desabilitado devido ao período de faturamento
            if (IsCollectionFromDifferentBillingPeriod(SelectedCollection))
            {
                // Em reupload de outro período de faturamento:
                // - Não permitir transformar turma NÃO-HD em HD (desabilita o toggle)
                // - Não permitir habilitar AutoTreatment (está ligado ao HD)
                // - Se a turma já é HD, permitir adicionar/editar CPFs
                CbHDBackupIsDisabled = true;
                CbHDBackupErrorMessage = Loc.Tr("This collection is from another billing period, please create a new collection to perform an HD backup.");
                
                // Bloquear AutoTreatment também (está ligado ao HD)
                CbEnableAutoTreatmentIsDisabled = true;
                CbEnableAutoTreatmentErrorMessage = Loc.Tr("This collection is from another billing period, please create a new collection to enable automatic enhancement.");

                // Não force desabilitar se já for HD; apenas impeça mudar o estado
                // Mantém CbHDBackup como está (true permanece true; false permanece false)

                // Regras de CPF: turmas NÃO-HD não podem adicionar/editar CPF; turmas HD podem
                if (CbHDBackup == true)
                {
                    CanAddCPFs = true;
                    CPFsErrorMessage = string.Empty;
                }
                else
                {
                    CanAddCPFs = false;
                    CPFsErrorMessage = Loc.Tr("This collection is from another billing period. CPFs cannot be added or modified during reupload.");
                }
            }
            else
            {
                CbHDBackupIsDisabled = false;
                CbHDBackupErrorMessage = string.Empty;
                CbEnableAutoTreatmentIsDisabled = false;
                CbEnableAutoTreatmentErrorMessage = string.Empty;
                CanAddCPFs = true;
                CPFsErrorMessage = string.Empty;
                // Manter desabilitado durante reupload/visualização
                CbUploadedPhotosAreAlreadySortedIsDisabled = true;
            }
            
            LoadGraduatesData(SelectedCollection);
        }
        finally
        {
            // Desativar flag após carregar todos os dados
            _isLoadingReuploadData = false;
        }
    }
    [RelayCommand]
    public async Task OpenSelectProfessionalViewCommand()
    {
        // Não limpar SelectedCollection se estiver visualizando uma coleção
        // Isso permite trocar o separador de uma coleção existente
        var wasViewingCollection = SelectedCollection != null && ActiveComponent == ActiveViews.CollectionView;
        
        if (!wasViewingCollection)
        {
            SelectedCollection = null;
        }
        
        _isOpeningSelectProfessionalView = true;
        try
        {
            ActiveComponent = ActiveViews.SelectProfessional;

            if (!_professionalsLoaded)
            {
                LoadProfessionalsIsRunning = true;
                await Task.Yield();
            }

            await LoadProfessionalsAsync();
            
            // Se estiver visualizando uma coleção, selecionar o profissional atual da coleção (sem disparar save)
            if (wasViewingCollection && SelectedCollection != null)
            {
                var currentProfessional = Professionals?.FirstOrDefault(p => p.username == SelectedCollection.professionalLogin);
                if (currentProfessional != null)
                {
                    SelectedProfessional = currentProfessional;
                }
                else if (SelectedProfessional == null && Professionals != null && Professionals.Count > 0)
                {
                    SelectedProfessional = Professionals[0];
                }
            }
            else if (SelectedProfessional == null && Professionals != null && Professionals.Count > 0)
            {
                SelectedProfessional = Professionals[0];
            }
        }
        finally
        {
            _isOpeningSelectProfessionalView = false;
        }
    }
    [RelayCommand]
    public void OpenCancelBillingViewCommand()
    {
        // Não limpar SelectedCollection para manter a coleção selecionada na tela de cancelamento
        ActiveComponent = ActiveViews.CancelBilling;
    }

    /// <summary>
    /// Busca no backend o estado de cobrança da coleção e sincroniza listas + seleção na UI.
    /// </summary>
    private async Task RefreshBillingCancelledFromServerAsync(string classCode)
    {
        if (string.IsNullOrEmpty(classCode) || GlobalAppStateViewModel.lfc == null)
            return;

        var updatedCollection = await GlobalAppStateViewModel.lfc.GetProfessionalTask(classCode);
        if (updatedCollection == null)
            return;

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            UpdateCollectionInList(updatedCollection, classCode);
            var collectionInList = FindCollectionInAnyList(classCode);
            if (collectionInList != null && SelectedCollection?.classCode == classCode)
            {
                if (SelectedCollection != collectionInList)
                {
                    _isUpdatingSelectedCollection = true;
                    SelectedCollection = collectionInList;
                    _isUpdatingSelectedCollection = false;
                }
                else
                    OnPropertyChanged(nameof(SelectedCollection));
            }

            if (SelectedCollection?.classCode == classCode)
            {
                SelectedCollectionIsCanceled = SelectedCollection.BillingCancelled == true;
                NotifyDeletedCollectionViewState();
            }
        });
    }

    private ProfessionalTask? FindCollectionInAnyList(string classCode)
    {
        if (string.IsNullOrEmpty(classCode))
            return null;
        return CollectionsList?.FirstOrDefault(c => c.classCode == classCode)
               ?? ExpiredCollectionsList.FirstOrDefault(c => c.classCode == classCode)
               ?? DeletedCollectionsList.FirstOrDefault(c => c.classCode == classCode);
    }

    private static void CopyProfessionalTaskFields(ProfessionalTask target, ProfessionalTask source)
    {
        target.professionalLogin = source.professionalLogin;
        target.ScheduledDeletionDate = source.ScheduledDeletionDate;
        target.BillingCancelled = source.BillingCancelled;
        target.UploadComplete = source.UploadComplete;
        target.UploadHD = source.UploadHD;
        target.AutoTreatment = source.AutoTreatment;
        target.OCR = source.OCR;
        target.EnablePhotosSales = source.EnablePhotosSales;
        target.PhotosCannotHaveWatermarks = source.PhotosCannotHaveWatermarks;
        target.PricePerPhotoForSellingOnlineInCents = source.PricePerPhotoForSellingOnlineInCents;
        target.TotalPhotosForFreePerGraduate = source.TotalPhotosForFreePerGraduate;
        target.GraduatesCanViewAllPhotosFromThisClassCode = source.GraduatesCanViewAllPhotosFromThisClassCode;
        target.Status = source.Status;
        target.StorageLocation = source.StorageLocation;
        target.CreationDate = source.CreationDate;
        target.DeletionDate = source.DeletionDate;
        target.EnqueuedForDeletion = source.EnqueuedForDeletion;
        target.IsDeleted = source.IsDeleted;
        target.recognitionPhotos = source.recognitionPhotos;
        target.eventPhotos = source.eventPhotos;
        target.photosSeparatedByProfessional = source.photosSeparatedByProfessional;
        // Campos lidos pela tela de configuracao da colecao: sem eles, apos salvar ela reabria com o valor antigo.
        target.ShowPhotosWithColorCorrectionByDefault = source.ShowPhotosWithColorCorrectionByDefault;
        target.ShowPhotosWithFacialEnhancementByDefault = source.ShowPhotosWithFacialEnhancementByDefault;
        target.AutoTreatmentVersion = source.AutoTreatmentVersion;
        target.Description = source.Description;
        target.AllowCPFsToSeeAllPhotos = source.AllowCPFsToSeeAllPhotos;
        target.UploadPhotosAreAlreadySorted = source.UploadPhotosAreAlreadySorted;
        target.EnableFaceRelevanceDetection = source.EnableFaceRelevanceDetection;
        target.AllowDeletedProductionToBeFoundAnyone = source.AllowDeletedProductionToBeFoundAnyone;
        target.PhotosDistribution = source.PhotosDistribution;
    }

    /// <summary>
    /// Atualiza um objeto ProfessionalTask na lista com os dados atualizados do servidor
    /// Mantém a referência do objeto para evitar problemas de seleção na UI
    /// </summary>
    private void UpdateCollectionInList(ProfessionalTask updatedCollection, string classCode)
    {
        if (updatedCollection == null || string.IsNullOrEmpty(classCode))
            return;

        void UpdateInList(IEnumerable<ProfessionalTask> list)
        {
            var item = list.FirstOrDefault(c => c.classCode == classCode);
            if (item != null)
                CopyProfessionalTaskFields(item, updatedCollection);
        }

        if (CollectionsList != null)
            UpdateInList(CollectionsList);

        UpdateInList(ExpiredCollectionsList);
        UpdateInList(DeletedCollectionsList);

        ApplyLocalFilterAllSources(FilterClassCode ?? string.Empty, FilterProfessionalText ?? string.Empty);
    }

    public async Task OpenChangeDeletionDateDialogCommand()
    {
        if (SelectedCollection == null || GlobalAppStateViewModel.lfc == null)
            return;

        // Salvar o classCode antes de abrir o diálogo
        var currentClassCode = SelectedCollection.classCode;

        try
        {
            var viewModel = new ChangeDeletionDateViewModel(
                GlobalAppStateViewModel.lfc,
                SelectedCollection,
                async () =>
                {
                    try
                    {
                        // Busca a coleção atualizada do servidor
                        var updatedCollection = await GlobalAppStateViewModel.lfc.GetProfessionalTask(currentClassCode);
                        if (updatedCollection != null)
                        {
                            // Atualizar o objeto na lista com os dados do servidor
                            // Isso mantém a referência do objeto, evitando problemas de seleção
                            UpdateCollectionInList(updatedCollection, currentClassCode);
                            
                            // Garantir que SelectedCollection ainda aponta para o objeto na lista
                            // Se o classCode ainda corresponde, manter a referência atual
                            if (SelectedCollection?.classCode == currentClassCode)
                            {
                                // Encontrar o objeto atualizado na lista
                                var collectionInList = CollectionsList.FirstOrDefault(c => c.classCode == currentClassCode);
                                if (collectionInList != null && SelectedCollection != collectionInList)
                                {
                                    // Atualizar a referência apenas se for diferente
                                    // Isso notifica a UI sem perder a seleção
                                    _isUpdatingSelectedCollection = true;
                                    SelectedCollection = collectionInList;
                                    _isUpdatingSelectedCollection = false;
                                }
                                else if (collectionInList != null)
                                {
                                    // Se já é a mesma referência, apenas notificar mudanças nas propriedades
                                    // Isso força a UI a atualizar sem perder a seleção
                                    OnPropertyChanged(nameof(SelectedCollection));
                                }
                            }
                            
                            // Atualizar a view da coleção selecionada de forma síncrona
                            await Dispatcher.UIThread.InvokeAsync(() =>
                            {
                                UpdateCollectionViewSelected();
                                
                                // Notificar mudanças nas propriedades relacionadas à data de deleção
                                OnPropertyChanged(nameof(IsDeletionDatePassed));
                                OnPropertyChanged(nameof(IsDeletionDateNear));
                                OnPropertyChanged(nameof(DeletionDateForeground));
                                OnPropertyChanged(nameof(ShowDeletionDateAlertIcon));
                                OnPropertyChanged(nameof(DeletionDateFontWeight));
                            });
                        }
                    }
                    catch (Exception ex)
                    {
                        await Dispatcher.UIThread.InvokeAsync(() =>
                        {
                            GlobalAppStateViewModel.Instance.ShowDialogOk($"Erro ao atualizar a coleção: {ex.Message}", Loc.Tr("Error"));
                        });
                    }
                }
            );

            var dialog = new ChangeDeletionDateWindow
            {
                DataContext = viewModel
            };
            
            viewModel.SetWindow(dialog);

            // Carrega o preço após o modal estar carregado
            _ = viewModel.LoadInitialPriceAsync();

            await dialog.ShowDialog(MainWindow.instance);
        }
        catch (Exception ex)
        {
            GlobalAppStateViewModel.Instance.ShowDialogOk(ex.Message, Loc.Tr("Error"));
        }
    }
    
    [RelayCommand]
    public async Task DeleteClassCommand()
    {
        if (SelectedCollection == null || string.IsNullOrEmpty(SelectedCollection.classCode))
            return;
        var confirmed = await GlobalAppStateViewModel.Instance.ShowDialogYesNo(
            Loc.Tr("Do you really want to request the deletion of this collection? This action can be cancelled later from the deleted collections list.", "Deseja realmente solicitar a exclusão desta coleção? Esta ação pode ser cancelada depois na lista de coleções deletadas."),
            Loc.Tr("Delete collection", "Excluir coleção"));
        if (!confirmed)
            return;
        try
        {
            var result = await GlobalAppStateViewModel.lfc.RequestDeleteCollection(SelectedCollection.classCode);
            if (result?.loginFailed == true)
            {
                GlobalAppStateViewModel.Instance.ShowDialogOk(result.message ?? Loc.Tr("Login failed.", "Falha no login."), Loc.Tr("Error", "Erro"));
                return;
            }
            if (result?.success != true)
            {
                GlobalAppStateViewModel.Instance.ShowDialogOk(result?.message ?? Loc.Tr("Could not request deletion.", "Não foi possível solicitar a exclusão."), Loc.Tr("Error", "Erro"));
                return;
            }
            await UpdateProfessionalTasksList(null);
            await LoadDeletedCollectionsAsync();
            // Atualiza a lista de vencidas para remover a coleção da UI se o usuário estava nessa aba
            await LoadExpiredCollectionsAsync();
        }
        catch (Exception ex)
        {
            GlobalAppStateViewModel.Instance.ShowDialogOk(ex.Message, Loc.Tr("Error", "Erro"));
        }
    }

    /// <summary>True se a lista de deletadas já foi carregada nesta sessão (carrega só na primeira vez ao abrir a aba).</summary>
    private bool _deletedListLoadedOnce;
    /// <summary>True se a lista de vencidas já foi carregada nesta sessão.</summary>
    private bool _expiredListLoadedOnce;

    /// <summary>Seleciona a aba da lista de coleções (Normal, Expired, Deleted). Comando usado pelos botões de aba com CommandParameter.</summary>
    [RelayCommand]
    public void SelectCollectionsTab(object parameter)
    {
        if (parameter is string s && Enum.TryParse<CollectionsTabKind>(s, true, out var tab))
            SelectedCollectionsTab = tab;
    }

    /// <summary>Garante que os dados da aba ativa foram carregados (na primeira vez que o usuário entra na aba).</summary>
    private async void EnsureTabDataLoadedAsync(CollectionsTabKind tab)
    {
        if (tab == CollectionsTabKind.Expired && !_expiredListLoadedOnce)
        {
            _expiredListLoadedOnce = true;
            await LoadExpiredCollectionsAsync();
        }
        else if (tab == CollectionsTabKind.Deleted && !_deletedListLoadedOnce)
        {
            _deletedListLoadedOnce = true;
            await LoadDeletedCollectionsAsync();
        }
    }

    /// <summary>Carrega a lista de coleções vencidas (prazo de armazenamento expirado).</summary>
    public async Task LoadExpiredCollectionsAsync()
    {
        if (GlobalAppStateViewModel.lfc == null) return;
        try
        {
            ExpiredCollectionsListIsLoading = true;
            var list = await GlobalAppStateViewModel.lfc.getExpiredCompanyProfessionalTasks();
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                ExpiredCollectionsList.Clear();
                if (list != null)
                {
                    foreach (var pt in list)
                    {
                        if (pt != null && !string.IsNullOrEmpty(pt.classCode))
                            ExpiredCollectionsList.Add(pt);
                    }
                }
                ApplyLocalFilterAllSources(FilterClassCode ?? string.Empty, FilterProfessionalText ?? string.Empty);
                OnPropertyChanged(nameof(VisibleCollectionsList));
            });
        }
        catch (Exception ex)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
                GlobalAppStateViewModel.Instance.ShowDialogOk(ex.Message, Loc.Tr("Error", "Erro")));
        }
        finally
        {
            ExpiredCollectionsListIsLoading = false;
        }
    }

    /// <summary>Carrega a lista de coleções com solicitação de exclusão pendente (mesmo formato da lista normal: ProfessionalTask).</summary>
    public async Task LoadDeletedCollectionsAsync()
    {
        if (GlobalAppStateViewModel.lfc == null) return;
        try
        {
            DeletedCollectionsListIsLoading = true;
            var result = await GlobalAppStateViewModel.lfc.GetCollectionsRequestedToDeletion();
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                DeletedCollectionsList.Clear();
                if (result?.Content != null)
                {
                    foreach (var pt in result.Content)
                    {
                        if (pt != null && !string.IsNullOrEmpty(pt.classCode))
                            DeletedCollectionsList.Add(pt);
                    }
                }
                ApplyLocalFilterAllSources(FilterClassCode ?? string.Empty, FilterProfessionalText ?? string.Empty);
                OnPropertyChanged(nameof(VisibleCollectionsList));
            });
        }
        catch (Exception ex)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
                GlobalAppStateViewModel.Instance.ShowDialogOk(ex.Message, Loc.Tr("Error", "Erro")));
        }
        finally
        {
            DeletedCollectionsListIsLoading = false;
        }
    }

    /// <summary>Item cujo menu de ações (três pontinhos) foi aberto; usado pelo dropdown para Cancelar deleção.</summary>
    [ObservableProperty] private ProfessionalTask pendingItemForCancelDeletion;

    /// <summary>Cancela a solicitação de exclusão da coleção em PendingItemForCancelDeletion (chamado pelo menu dropdown).</summary>
    [RelayCommand]
    public async Task CancelDeleteCollectionFromPendingCommand()
    {
        await CancelDeleteCollectionCommand(PendingItemForCancelDeletion);
    }

    /// <summary>Cancela a solicitação de exclusão da coleção e reintegra na lista normal.</summary>
    [RelayCommand]
    public async Task CancelDeleteCollectionCommand(ProfessionalTask item)
    {
        if (item == null || string.IsNullOrEmpty(item.classCode)) return;
        var confirmed = await GlobalAppStateViewModel.Instance.ShowDialogYesNo(
            Loc.Tr("Do you want to cancel the deletion request for this collection? It will be restored to your recent collections list or expired list, depending on its expiration date.", "Deseja cancelar a solicitação de exclusão desta coleção? Ela voltará para a lista de coleções recentes ou para a lista de vencidas, conforme a data de vencimento."),
            Loc.Tr("Cancel deletion", "Cancelar deleção"));
        if (!confirmed) return;
        try
        {
            var result = await GlobalAppStateViewModel.lfc.CancelRequestDeleteCollection(item.classCode);
            if (result?.loginFailed == true)
            {
                GlobalAppStateViewModel.Instance.ShowDialogOk(result.message ?? Loc.Tr("Login failed.", "Falha no login."), Loc.Tr("Error", "Erro"));
                return;
            }
            if (result?.success != true)
            {
                GlobalAppStateViewModel.Instance.ShowDialogOk(result?.message ?? Loc.Tr("Could not cancel deletion.", "Não foi possível cancelar a deleção."), Loc.Tr("Error", "Erro"));
                return;
            }
            await LoadDeletedCollectionsAsync();
            var pt = await GlobalAppStateViewModel.lfc.GetProfessionalTask(item.classCode);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (pt != null)
                {
                    // Coleção vencida: data de deleção já passou → vai para a lista de vencidas
                    bool isExpired = pt.ScheduledDeletionDate.HasValue && pt.ScheduledDeletionDate.Value <= DateTimeOffset.Now;
                    if (isExpired)
                    {
                        if (!ExpiredCollectionsList.Any(c => c.classCode == pt.classCode))
                            ExpiredCollectionsList.Insert(0, pt);
                        SelectedCollectionsTab = CollectionsTabKind.Expired;
                        SelectedCollection = ExpiredCollectionsList.First(c => c.classCode == pt.classCode);
                    }
                    else
                    {
                        if (!CollectionsList.Any(c => c.classCode == pt.classCode))
                            CollectionsList.Insert(0, pt);
                        SelectedCollectionsTab = CollectionsTabKind.Normal;
                        SelectedCollection = CollectionsList.First(c => c.classCode == pt.classCode);
                    }
                }
                ApplyLocalFilterAllSources(FilterClassCode ?? string.Empty, FilterProfessionalText ?? string.Empty);
                OnPropertyChanged(nameof(VisibleCollectionsList));
                NotifyDeletedCollectionViewState();
            });
        }
        catch (Exception ex)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
                GlobalAppStateViewModel.Instance.ShowDialogOk(ex.Message, Loc.Tr("Error", "Erro")));
        }
    }

    private async Task SaveCollectionSettingsWithoutUploadAsync(ProfessionalTask pt)
    {
        if (SelectedCollection != null)
        {
            if (string.IsNullOrWhiteSpace(pt.originalClassFolder))
                pt.originalClassFolder = SelectedCollection.originalClassFolder?.TrimEnd('\\', '/');
        }

        if (!IsTreatmentOnlyCombo)
        {
            var graduateDuplicateMessage = GraduateByCpfDuplicateChecker.ValidateOrGetMessage(GraduatesData);
            if (graduateDuplicateMessage != null)
            {
                GlobalAppStateViewModel.Instance.ShowDialogOk(graduateDuplicateMessage, "Formandos duplicados");
                return;
            }
        }

        var graduatesDataToUpload = GraduatesData.ToList();
        graduatesDataToUpload.RemoveAll(x => x.CPF == "" || x.CPF == null);

        if (graduatesDataToUpload.Count > 0)
        {
            pt.PhotosDistribution = true;
            pt.UploadHD = true;
        }
        else
        {
            pt.PhotosDistribution = false;
        }

        if (_preConfiguredComboAuthority != null)
            PreConfiguredComboProfessionalTaskAuthority.Apply(_preConfiguredComboAuthority, pt);

        var r = await GlobalAppStateViewModel.lfc.UpdateOrCreateProfessionalTaskAsync(pt, new List<string>(), new List<string>());
        if (r == null || !r.success)
        {
            await GlobalAppStateViewModel.Instance.ShowCollectionCreationSupportDialogAsync(r?.message);
            return;
        }

        foreach (var g in graduatesDataToUpload)
        {
            g.ClassCode = pt.classCode;
            g.Company = pt.companyUsername;
            g.GraduateCanViewAllPhotosFromThisClassCode = PhotoApprovalRules.GraduateToSave(
                pt.AllowCPFsToSeeAllPhotos == true, g.GraduateCanViewAllPhotosFromThisClassCode);
        }
        if (graduatesDataToUpload.Count > 0)
            await GlobalAppStateViewModel.lfc.RegisterGraduatesCPFsAndEmails(graduatesDataToUpload);

        var updatedCollection = await GlobalAppStateViewModel.lfc.GetProfessionalTask(pt.classCode);
        if (updatedCollection != null)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                UpdateCollectionInList(updatedCollection, pt.classCode);
                var collectionInList = FindCollectionInAnyList(pt.classCode);
                if (collectionInList != null)
                    SelectedCollection = collectionInList;
                ActiveComponent = ActiveViews.CollectionView;
            });
        }
        else
        {
            ActiveComponent = ActiveViews.CollectionView;
        }

        GlobalAppStateViewModel.Instance.ShowDialogOk(
            Loc.Tr("Collection settings saved", "Configurações da coleção salvas."));
    }

    [RelayCommand]
    public Task CreateCollectionCommand() => SubmitCollectionAsync(saveOnly: false);

    [RelayCommand]
    public Task SaveCollectionSettingsCommand() => SubmitCollectionAsync(saveOnly: true);

    private async Task SubmitCollectionAsync(bool saveOnly)
    {
        if (IsViewingCollectionConfig)
            return;

        string attempClassCode = TbCollectionName;
        try
        {



            IsCreatingCollection = true;
            bool requireFolders = CollectionSubmitRules.RequiresLocalPhotoFolders(saveOnly);
            
            // Valida o diretório de downloads PRIMEIRO, antes de qualquer outra validação
            // Esta validação DEVE bloquear a criação se o diretório não estiver válido
            if (requireFolders)
            {
            var (isValid, errorMessage) = GlobalAppStateViewModel.Instance.ValidateDownloadDirectory();
            if (!isValid)
            {
                // Se o diretório não estiver válido, mostra o diálogo e força a seleção
                await GlobalAppStateViewModel.Instance.ValidateAndPromptDownloadDirectoryIfNeeded();
                
                // Verifica NOVAMENTE após o diálogo - se ainda não estiver válido, BLOQUEIA
                (isValid, errorMessage) = GlobalAppStateViewModel.Instance.ValidateDownloadDirectory();
                if (!isValid)
                {
                    // Se ainda não estiver válido após o diálogo, mostra erro e bloqueia a criação
                    // Isso garante que a coleção NUNCA será criada sem um diretório válido
                    GlobalAppStateViewModel.Instance.ShowDialogOk(errorMessage + "\n\n" + "Não é possível criar a coleção sem um diretório de downloads válido.");
                    return;
                }
            }
            }
            
            if (string.IsNullOrWhiteSpace(TbCollectionName))
            {
                ValidateCollectionName();
                GlobalAppStateViewModel.Instance.ShowDialogOk(Loc.Tr("Collection ID is required", "O ID da coleção é obrigatório."));
                return;
            }
            if ((TbCollectionName?.Trim().Length ?? 0) < MinCollectionIdLength)
            {
                ValidateCollectionName();
                GlobalAppStateViewModel.Instance.ShowDialogOk(Loc.Tr("Collection ID must have at least 3 characters", "O ID da coleção deve ter no mínimo 3 caracteres."));
                return;
            }
            if (!IsTextAllowed(TbCollectionName))
            {
                ValidateCollectionName();
                GlobalAppStateViewModel.Instance.ShowDialogOk(Loc.Tr("The class code can only contain letters and numbers"));
                return;
            }
            if (!saveOnly && IsCreatingNewCollectionId && NewCollectionClassCodeRules.HasForbiddenChar(TbCollectionName))
            {
                ValidateCollectionName();
                GlobalAppStateViewModel.Instance.ShowDialogOk(Loc.Tr("The collection ID cannot contain slashes"));
                return;
            }
            if (CollectionCreationQueue.Contains(TbCollectionName))
            {
                GlobalAppStateViewModel.Instance.ShowDialogOk(Loc.Tr("This class is already being created in the system."));
                return;

            }
            // Só validar pasta de reconhecimento se não for um combo apenas tratamento
            if (requireFolders)
            {
            if (!IsTreatmentOnlyCombo && !Directory.Exists(TbRecFolder))
            {
                GlobalAppStateViewModel.Instance.ShowDialogOk(Loc.Tr("Acknowledgments folder not found"));
                return;
            }
            if (!Directory.Exists(TbEventFolder))
            {
                GlobalAppStateViewModel.Instance.ShowDialogOk(Loc.Tr("Events folder not found"));
                return;
            }
            // Fotos em pasta de nuvem (OneDrive ou Google Drive) não são enviadas: o aviso pede pasta local.
            var blockedPhotoFolder = CloudFolderGuard.CreateDefault().FindFirstBlocked(
                new[] { IsTreatmentOnlyCombo ? null : TbRecFolder, TbEventFolder });
            if (blockedPhotoFolder != null)
            {
                await GlobalAppStateViewModel.Instance.ShowUnsupportedPhotoFolderDialogAsync(blockedPhotoFolder);
                return;
            }
            }
            if (!TryValidatePhotoSalesPrice())
                return;
            if (CollectionSubmitRules.StartsUploadApp(saveOnly) && CheckIfClassAlreadyExists(TbCollectionName))
            {
                var dialog = new ReuploadWarningDialog();
                if (MainWindow.instance != null)
                {
                    await dialog.ShowDialog(MainWindow.instance);
                    if (dialog.Result != true)
                        return;
                }
                else
                {
                    var result = await GlobalAppStateViewModel.Instance.ShowDialogYesNo(Loc.Tr("This contract name already exists...", "This contract name already exists, do you want to update it?"));
                    if(result != true)
                        return;
                }
            }

            // Antes de gravar: coleção nova nasce em WebP; reenvio mantém o formato que já tem.
            _formIsNewCollection = FindCollectionInAnyList(TbCollectionName?.Trim()) == null && !CheckIfClassAlreadyExists(TbCollectionName);

            CollectionCreationQueue.Enqueue(TbCollectionName);
            
            // CORREÇÃO: Normalizar os paths removendo barras finais para evitar duplicação no backend
            var normalizedEventFolder = TbEventFolder?.TrimEnd('\\', '/') ?? string.Empty;
            var normalizedRecFolder = IsTreatmentOnlyCombo ? string.Empty : (TbRecFolder?.TrimEnd('\\', '/') ?? string.Empty);
            if (saveOnly)
            {
                if (string.IsNullOrWhiteSpace(normalizedEventFolder))
                    normalizedEventFolder = SelectedCollection?.originalEventsFolder?.TrimEnd('\\', '/') ?? string.Empty;
                if (!IsTreatmentOnlyCombo && string.IsNullOrWhiteSpace(normalizedRecFolder))
                    normalizedRecFolder = SelectedCollection?.originalRecFolder?.TrimEnd('\\', '/') ?? string.Empty;
            }
            
            ProfessionalTask pt = new ProfessionalTask()
            {
                professionalLogin = CurrentProfessionalName,
                originalClassFolder = GlobalAppStateViewModel.options.DefaultPathToDownloadProfessionalTaskFiles,
                classCode = TbCollectionName,
                UploadOnTestSystem = CbUploadOnTestSystem ?? false,
                companyUsername = GlobalAppStateViewModel.lfc.loginResult.User.company,
                originalEventsFolder = normalizedEventFolder,
                originalRecFolder = normalizedRecFolder,
                EnableFaceRelevanceDetection = CbEnableAutoExclusion,
                AutoTreatment = CbEnableAutoTreatment,
                UploadPhotosAreAlreadySorted = CbUploadedPhotosAreAlreadySorted,
                AllowCPFsToSeeAllPhotos = CbAllowCPFsToSeeAllPhotos,
                UploadHD = CbHDBackup,
                UploadComplete = saveOnly ? (SelectedCollection?.UploadComplete ?? true) : false,
                Description = string.IsNullOrWhiteSpace(TbProfessionalTaskDescription) ? null : TbProfessionalTaskDescription.Trim(),
                EnablePhotosSales = CbEnablePhotoSales,
                PhotosCannotHaveWatermarks = CbPhotosCannotHaveWatermarks,
                PricePerPhotoForSellingOnlineInCents = ConvertDecimalToCents(TbPricePerPhotoForSellingOnline),
                TotalPhotosForFreePerGraduate = (int)(TbTotalPhotosForFreePerGraduate ?? 0.0),
                GraduatesCanViewAllPhotosFromThisClassCode = PhotoApprovalRules.CollectionToSave(
                    CbAllowCPFsToSeeAllPhotos == true,
                    CbGraduatesCanViewAllPhotosFromThisClassCode,
                    stored: saveOnly || IsReupload ? SelectedCollection?.GraduatesCanViewAllPhotosFromThisClassCode : null),
                OCR = CbOcr,
                AllowDeletedProductionToBeFoundAnyone = CbAllowDeletedProductionToBeFoundAnyone,
                ShowPhotosWithFacialEnhancementByDefault = CbEnableAutoTreatment == true ? (CbShowPhotosWithFacialEnhancementByDefault ?? false) : null,
                ShowPhotosWithColorCorrectionByDefault = CbEnableAutoTreatment == true ? (CbShowPhotosWithColorCorrectionByDefault ?? false) : null,

                 IsTreatmentOnly = IsTreatmentOnlyCombo,
            };
            // Coleção nova: a versão escolhida no seletor (travado; Ctrl+Shift+Y destrava), ou o padrão. Coleção existente: mantém
            // a que tem (antes gravava sempre o padrão e desfazia uma coleção passada para outra versão).
            pt.RecognitionVersion = RecognitionVersionForSubmit(pt.classCode);
            if (CbEnableAutoTreatment == true)
            {
                pt.AutoTreatmentVersion = "2.0";
            }

            // Definir data de deleção agendada baseada na opção de armazenamento HD selecionada
            if (CbHDBackup == true && SelectedHdStorageDate.HasValue)
            {
                // Armazenar a data de deleção com 5 horas a mais, para manter 05:00 em vez de 00:00
                pt.ScheduledDeletionDate = SelectedHdStorageDate.Value.ToUniversalTime().AddHours(5);
            }

            if (saveOnly)
            {
                await SaveCollectionSettingsWithoutUploadAsync(pt);
                // Coleção nova salva sem envio também nasce em WebP.
                if (await ApplyNewCollectionPhotoStorageFormatAsync(pt.classCode))
                    _formIsNewCollection = false;
                return;
            }

            if (!FileHelper.TryGetFilesWithExtensionsAndFilters(pt.originalEventsFolder, out var eventFiles, out var deniedEventsPath, out var eventsErr))
            {
                if (eventsErr is UnauthorizedAccessException)
                    await GlobalAppStateViewModel.Instance.ShowFolderAccessDeniedDialogAsync(pt.originalEventsFolder, deniedEventsPath ?? pt.originalEventsFolder, eventsErr);
                else
                    GlobalAppStateViewModel.Instance.ShowDialogOk($"Não foi possível ler as fotos da pasta de eventos.\n\n{eventsErr?.Message}");
                return;
            }

            List<FileInfo> recFiles;
            string deniedRecPath = null;
            Exception recErr = null;
            if (IsTreatmentOnlyCombo)
            {
                recFiles = new List<FileInfo>();
            }
            else if (!FileHelper.TryGetFilesWithExtensionsAndFilters(pt.originalRecFolder, out recFiles, out deniedRecPath, out recErr))
            {
                if (recErr is UnauthorizedAccessException)
                    await GlobalAppStateViewModel.Instance.ShowFolderAccessDeniedDialogAsync(pt.originalRecFolder, deniedRecPath ?? pt.originalRecFolder, recErr);
                else
                    GlobalAppStateViewModel.Instance.ShowDialogOk($"Não foi possível ler as fotos da pasta de reconhecimentos.\n\n{recErr?.Message}");
                return;
            }
            var checkIfClassCanBeCreated = CheckIfClassCanBeCreated(pt, eventFiles, recFiles);
            if (checkIfClassCanBeCreated.response == false)
            {
                GlobalAppStateViewModel.Instance.ShowDialogOk(checkIfClassCanBeCreated.message);
                return;
            }

            if (!IsTreatmentOnlyCombo)
            {
                var graduateDuplicateMessage = GraduateByCpfDuplicateChecker.ValidateOrGetMessage(GraduatesData);
                if (graduateDuplicateMessage != null)
                {
                    GlobalAppStateViewModel.Instance.ShowDialogOk(graduateDuplicateMessage, "Formandos duplicados");
                    return;
                }
            }

            var graduatesDataToUpload = GraduatesData.ToList();
            graduatesDataToUpload.RemoveAll(x => x.CPF == "" || x.CPF == null);

            if (graduatesDataToUpload.Count > 0)
            {
                pt.PhotosDistribution = true;
                // this is a double check. The UI already prevents this case from happening by setting the checkbox to true and disabling it when the GraduatesData collection changes.
                // Check GraduatesData_CollectionChanged
                pt.UploadHD = true; // in order to distribute photos with decent quality, UploadHD is set to true whenever there are CPFs.
            }
            else
            {
                pt.PhotosDistribution = false;
                //pt.UploadHD = false; -> this line was removed when implementing the change to let users make backups without CPFs.
            }

            if (_preConfiguredComboAuthority != null)
                PreConfiguredComboProfessionalTaskAuthority.Apply(_preConfiguredComboAuthority, pt);

            // CORREÇÃO: Normalizar os paths base removendo barra final para garantir que shortPaths comecem com \
            // O Beta não tem barra final no originalEventsFolder, então os shortPaths ficam com \ no início
            // O Alpha tinha barra final, então os shortPaths ficavam sem \ no início, causando duplicação no backend
            var eventsBase = pt.originalEventsFolder.TrimEnd('\\', '/');
            var recBase = string.IsNullOrEmpty(pt.originalRecFolder) ? "" : pt.originalRecFolder.TrimEnd('\\', '/');
            
            var eventFilesShortPaths = eventFiles.Select(x => x.FullName.Substring(eventsBase.Length)).ToList();
            var recFilesShortPaths = string.IsNullOrEmpty(recBase) 
                ? new List<string>() 
                : recFiles.Select(x => x.FullName.Substring(recBase.Length)).ToList();

            // Impedir criar coleção se existirem fotos com o mesmo nome em Eventos e Reconhecimentos
            // Se o usuário corrigir os nomes, ao clicar em "Já corrigi, continuar" recarregamos os arquivos e repetimos a verificação.
            while (true)
            {
                var duplicates = GetDuplicatePhotoNamesBetweenEventsAndRec(eventsBase, recBase, eventFilesShortPaths, recFilesShortPaths);
                if (duplicates.Count == 0)
                    break;

                const int maxShow = 15;
                var intro = "Existem fotos com o mesmo nome na pasta de Eventos e na pasta de Reconhecimentos. " +
                    "Para evitar conflitos, renomeie as fotos duplicadas (em uma das pastas) e tente novamente." +
                    "\n\n— Fotos com o mesmo nome —";
                var moreCount = duplicates.Count > maxShow ? duplicates.Count - maxShow : 0;

                var dialog = new DuplicatePhotosWarningWindow();
                dialog.SetContent(intro, duplicates, maxShow, moreCount);

                var owner = MainWindow.instance;
                await (owner != null ? dialog.ShowDialog(owner) : dialog.ShowDialog(null!));

                if (!dialog.ContinueRequested)
                    return;

                // Recarrega as pastas para refletir os renomeios feitos durante o diálogo
                if (!FileHelper.TryGetFilesWithExtensionsAndFilters(pt.originalEventsFolder, out eventFiles, out deniedEventsPath, out eventsErr))
                {
                    if (eventsErr is UnauthorizedAccessException)
                        await GlobalAppStateViewModel.Instance.ShowFolderAccessDeniedDialogAsync(pt.originalEventsFolder, deniedEventsPath ?? pt.originalEventsFolder, eventsErr);
                    else
                        GlobalAppStateViewModel.Instance.ShowDialogOk($"Não foi possível reler as fotos da pasta de eventos.\n\n{eventsErr?.Message}");
                    return;
                }

                if (IsTreatmentOnlyCombo)
                {
                    recFiles = new List<FileInfo>();
                }
                else if (!FileHelper.TryGetFilesWithExtensionsAndFilters(pt.originalRecFolder, out recFiles, out deniedRecPath, out recErr))
                {
                    if (recErr is UnauthorizedAccessException)
                        await GlobalAppStateViewModel.Instance.ShowFolderAccessDeniedDialogAsync(pt.originalRecFolder, deniedRecPath ?? pt.originalRecFolder, recErr);
                    else
                        GlobalAppStateViewModel.Instance.ShowDialogOk($"Não foi possível reler as fotos da pasta de reconhecimentos.\n\n{recErr?.Message}");
                    return;
                }

                var checkIfClassCanBeCreatedAgain = CheckIfClassCanBeCreated(pt, eventFiles, recFiles);
                if (checkIfClassCanBeCreatedAgain.response == false)
                {
                    GlobalAppStateViewModel.Instance.ShowDialogOk(checkIfClassCanBeCreatedAgain.message);
                    return;
                }

                eventFilesShortPaths = eventFiles.Select(x => x.FullName.Substring(eventsBase.Length)).ToList();
                recFilesShortPaths = string.IsNullOrEmpty(recBase)
                    ? new List<string>()
                    : recFiles.Select(x => x.FullName.Substring(recBase.Length)).ToList();
            }

            bool shouldNotifyPipedriveAboutFirstUse = false;
            bool shouldNotifyPipedriveAboutFreeTrial50PercentReached = false;
            bool shouldNotifyPipedriveAboutFreeTrialLimitReached = false;
            if (RemainingFreeTrialPhotosResult.IsFreeTrialActive)
            {
                //VERIFICA SE É O PRIMEIRO USO DO SISTEMA
                if(RemainingFreeTrialPhotosResult.IsFirstUse)
                    shouldNotifyPipedriveAboutFirstUse = true;

                int totalCollectionPhotos = recFilesShortPaths.Count + eventFilesShortPaths.Count;
                // Em reupload, a cota do teste deve considerar apenas as fotos NOVAS (diferença vs. o que já existe na coleção).
                int existingCollectionPhotos = 0;
                if (IsReupload && SelectedCollection != null)
                    existingCollectionPhotos = (SelectedCollection.recognitionPhotos ?? 0) + (SelectedCollection.eventPhotos ?? 0);
                int photosToConsumeFromFreeTrial = IsReupload
                    ? Math.Max(0, totalCollectionPhotos - existingCollectionPhotos)
                    : totalCollectionPhotos;

                //VERIFICA SE A QUOTA DE TESTE ESTÁ PASSANDO DE 50%
                if(RemainingFreeTrialPhotosResult.HalfQuotaRemainingPhotos > 0 && photosToConsumeFromFreeTrial > RemainingFreeTrialPhotosResult.HalfQuotaRemainingPhotos)
                    shouldNotifyPipedriveAboutFreeTrial50PercentReached = true;

                //VERIFICA SE A QUOTA DE TESTE ESTÁ SENDO EXCEDIDA
                if (RemainingFreeTrialPhotosResult.RemainingFreeTrialPhotos > 0
                    && photosToConsumeFromFreeTrial > 0
                    && photosToConsumeFromFreeTrial > RemainingFreeTrialPhotosResult.RemainingFreeTrialPhotos)
                {
                    shouldNotifyPipedriveAboutFreeTrialLimitReached = true;
                    var msg = $"**Você atingiu o limite de fotos grátis do teste.**\n\n" +
                              $"Neste envio, **{photosToConsumeFromFreeTrial}** foto(s) serão contabilizadas na cota grátis.\n" +
                              $"Saldo grátis disponível: **{RemainingFreeTrialPhotosResult.RemainingFreeTrialPhotos}** foto(s).\n\n" +
                              $"A partir de agora, as fotos adicionais desta turma (e de turmas futuras) poderão estar sujeitas a cobrança.";
                    await GlobalAppStateViewModel.Instance.ShowDialogEntendi(msg, "Limite de fotos grátis do teste atingido");
                }
            }

            var r = await GlobalAppStateViewModel.lfc.UpdateOrCreateProfessionalTaskAsync(pt, recFilesShortPaths, eventFilesShortPaths);
            if (r != null && r.success)
            {
                foreach (var g in graduatesDataToUpload)
                {
                    g.ClassCode = pt.classCode;
                    g.Company = pt.companyUsername;
                    g.GraduateCanViewAllPhotosFromThisClassCode = PhotoApprovalRules.GraduateToSave(
                        pt.AllowCPFsToSeeAllPhotos == true, g.GraduateCanViewAllPhotosFromThisClassCode);
                }
                if (graduatesDataToUpload.Count > 0)
                    await GlobalAppStateViewModel.lfc.RegisterGraduatesCPFsAndEmails(graduatesDataToUpload);

            // O pt acima é montado do formulário e não traz o formato (JPEG/WebP): vem do servidor antes do Uploader.
            if (CollectionSubmitRules.StartsUploadApp(saveOnly) && await PreparePhotoStorageFormatForUploadAsync(pt))
            {
                Action<int> callback = MainWindowViewModel.Instance != null
                    ? MainWindowViewModel.Instance.UpdateProgressBarUpdateComponent
                    : _ => { };
                App.StartUploadConcurrentApp(pt, callback);
            }

                await UpdateProfessionalTasksList();
                var currentPt = CollectionsListFiltered.FirstOrDefault(x => x.classCode == pt.classCode);
                if (currentPt != null)
                    SelectedCollection = currentPt;
                ActiveComponent = ActiveViews.CollectionView;

                if(RemainingFreeTrialPhotosResult.IsFreeTrialActive == true)
                    GetInfosAboutFreeTrialPeriod();

            }
            else
            {
                await GlobalAppStateViewModel.Instance.ShowCollectionCreationSupportDialogAsync(r?.message);
            }

            // PipeDrive notifications are now handled server-side

        }
        catch(Exception ex)
        {
            //var bbox = MessageBoxManager
            //    .GetMessageBoxStandard("", $"{ex.Message} | {ex.StackTrace}");
            //var result = bbox.ShowWindowDialogAsync(MainWindow.instance);

            GlobalAppStateViewModel.Instance.ShowDialogOk($"{ex.Message}");
        }
        finally
        {
            CollectionCreationQueue.TryDequeue(out attempClassCode!); // ! instruction for silence compilator becase warning not null here
            IsCreatingCollection = false;

            // Atualiza mensagens do servidor (ex.: limite atingido, erro de cota) sem abrir o componente
            if (MainWindowViewModel.Instance != null)
                _ = MainWindowViewModel.Instance.LoadUserMessagesAsync(forceReload: true);
        }
    }

    /// <summary>
    /// Devolve as fotos que têm o mesmo nome na pasta de Eventos e na de Reconhecimentos (comparação case-insensitive).
    /// Cada entrada contém o nome do ficheiro e os caminhos completos em cada pasta para exibir ao utilizador.
    /// </summary>
    private static List<(string fileName, string eventFullPath, string recFullPath)> GetDuplicatePhotoNamesBetweenEventsAndRec(
        string eventsBase,
        string recBase,
        List<string> eventFilesShortPaths,
        List<string> recFilesShortPaths)
    {
        if (string.IsNullOrEmpty(recBase) || recFilesShortPaths.Count == 0)
            return new List<(string, string, string)>();

        var recByFileName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in recFilesShortPaths)
        {
            var fn = Path.GetFileName(p);
            if (!string.IsNullOrEmpty(fn))
                recByFileName[fn] = Path.Combine(recBase, p.TrimStart('\\', '/'));
        }

        var duplicates = new List<(string fileName, string eventFullPath, string recFullPath)>();
        foreach (var eventShort in eventFilesShortPaths)
        {
            var fn = Path.GetFileName(eventShort);
            if (string.IsNullOrEmpty(fn) || !recByFileName.TryGetValue(fn, out var recFullPath))
                continue;
            var eventFullPath = Path.Combine(eventsBase, eventShort.TrimStart('\\', '/'));
            duplicates.Add((fn, eventFullPath, recFullPath));
        }

        return duplicates;
    }

    /// <summary>
    /// Escreve uma mensagem de erro no arquivo log.txt
    /// </summary>
    private void WriteToLogFile(string message)
    {
        try
        {
            string logFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "log.txt");
            string logMessage = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}\n";
            File.AppendAllText(logFilePath, logMessage);
        }
        catch (Exception ex)
        {
            // Se não conseguir escrever no log, apenas ignora silenciosamente
            System.Diagnostics.Debug.WriteLine($"Erro ao escrever no log: {ex.Message}");
        }
    }

    /// <summary>
    /// Verifica se o total de fotos da coleção corresponde ao total de fotos reconhecidas no servidor.
    /// Se houver divergência, atualiza a contagem de fotos via endpoint UpdateCollectionPhotoCount.
    /// </summary>
    /// <returns>True se pode prosseguir com a operação, False se houve erro na atualização</returns>
    private async Task<bool> VerifyAndUpdatePhotoCountIfNeeded()
    {
        if (SelectedCollection == null || ServerProgressValues == null)
            return true;

        // Total de fotos da coleção (somatório de fotos de reconhecimento + eventos)
        int collectionTotalPhotos = (SelectedCollection.recognitionPhotos ?? 0) + (SelectedCollection.eventPhotos ?? 0);
        
        // Total de fotos do reconhecimento no servidor (ServerProgress.total)
        int serverTotalPhotos = ServerProgressValues.total ?? 0;

        // Se os valores são iguais, segue o fluxo normal
        if (collectionTotalPhotos == serverTotalPhotos)
            return true;

        // Valores diferentes - precisa atualizar a contagem de fotos
        try
        {
            var result = await GlobalAppStateViewModel.lfc.UpdateCollectionPhotoCount(SelectedCollection.classCode);
            
            if (result != null && result.success)
            {
                // Atualização bem-sucedida - atualiza a lista de coleções para refletir as mudanças
                var classCodeToUpdate = SelectedCollection.classCode;
                await UpdateProfessionalTasksList();
                
                // Restaurar a coleção selecionada após atualizar a lista
                if (!string.IsNullOrEmpty(classCodeToUpdate))
                {
                    var updatedCollection = CollectionsListFiltered.FirstOrDefault(x => x.classCode == classCodeToUpdate);
                    if (updatedCollection != null)
                    {
                        SelectedCollection = updatedCollection;
                    }
                }
                
                // Atualiza os valores locais e as barras de progresso
                await UpdateProgressBars();
                return true;
            }
            else
            {
                // Não foi possível atualizar a contagem - registra no log
                var message = result?.message;
                if (string.IsNullOrEmpty(message))
                {
                    message = "Não foi possível sincronizar a contagem de fotos automaticamente.";
                }
                
                WriteToLogFile($"VerifyAndUpdatePhotoCountIfNeeded - Falha ao atualizar contagem: {message}");
                return true; // Continua o fluxo mesmo se não conseguiu atualizar
            }
        }
        catch (Exception ex)
        {
            // Em caso de exceção, registra no log
            WriteToLogFile($"VerifyAndUpdatePhotoCountIfNeeded - Exceção: {ex.Message}\nStackTrace: {ex.StackTrace}");
            return true; // Continua o fluxo mesmo em caso de erro
        }
    }

    /// <summary>
    /// Retorna a pasta Save para usar no TagSort (baixar separacao.hermes da nuvem).
    /// Se o usuário configurou diretório de downloads diferente de Documents, usa esse path para não criar pasta em Documents antes do Download Manager rodar.
    /// </summary>
    private static string GetSaveFolderForTagSort(string classCode)
    {
        var opts = GlobalAppStateViewModel.options?.DefaultPathToDownloadProfessionalTaskFiles;
        var docsPath = SharedClientSide.Helpers.Constants.SeparationFolder.FullName.TrimEnd('\\', '/');
        if (!string.IsNullOrWhiteSpace(opts) && Directory.Exists(opts))
        {
            var optsNorm = System.IO.Path.GetFullPath(opts.TrimEnd('\\', '/'));
            var docsNorm = System.IO.Path.GetFullPath(docsPath);
            if (!string.Equals(optsNorm, docsNorm, StringComparison.OrdinalIgnoreCase))
                return System.IO.Path.Combine(optsNorm, classCode, "Save");
        }
        return SharedClientSide.Helpers.Constants.GetSaveFolder(classCode);
    }

    [RelayCommand]
    public async Task TagSortCommand() 
    {
        try
        {
            SharedClientSide.Helpers.AppInstaller.MsixLog("TagSortCommand INICIADO");
            // Validação: verificar se SelectedCollection não é null antes de usar
            if (SelectedCollection == null)
            {
                GlobalAppStateViewModel.Instance.ShowDialogOk("Nenhuma coleção selecionada. Por favor, selecione uma coleção antes de usar Tag/Sort.");
                return;
            }

            BtTagSortIsRunning = true;

            // Verificar se o total de fotos da coleção corresponde ao total de fotos reconhecidas no servidor
            if (!TempAllowTagSortWithoutRules && !await VerifyAndUpdatePhotoCountIfNeeded())
                return;

            if (SelectedSeparationFile != null)
            {
                BtTagSortIsEnabled = false;
                // Usar o path das opções quando o usuário escolheu diretório diferente de Documents, para não criar Save em Documents antes do Download Manager rodar
                var saveFolderPath = GetSaveFolderForTagSort(SelectedCollection.classCode);
                var sepFile = new FileInfo(Path.Combine(saveFolderPath, "separacao.hermes"));

                if (SelectedSeparationFile.FileLocationType == SharedClientSide.ClassSeparationFile.FileLocationTypes.CLOUD)
                {
                    if (sepFile.Exists)
                    {
                        var msgBoxResult = await GlobalAppStateViewModel.Instance.ShowDialogYesNo(Loc.Tr("You're about to open a file from the cloud...", Loc.Tr("Confirmation")));
                        if (msgBoxResult != true)
                            return;
                    }
                    var classSeparationFile = SelectedSeparationFile;

                    var ur = await LesserFunctionClient.DefaultClient.GetBlobBytesFromUserFolderInClassesContainer(classSeparationFile.FilePathInCloudCompanyFolder, classSeparationFile.StorageLocation);
                    if (ur != null && ur.success)
                    {
                        var bytes = ur.Content;
                        if(sepFile.Directory == null)
                            return;
                        if (sepFile.Directory.Exists == false)
                            sepFile.Directory.Create();
                        SeparationFileSharedManagement.performBackup(SeparationFileSharedManagement.GetSeparationDocumentPath(SelectedCollection.classCode), SeparationFileSharedManagement.GetBackupsFolderPath(SelectedCollection.classCode));
                        File.WriteAllBytes(sepFile.FullName, bytes);
                    }

                    var ur2 = await LesserFunctionClient.DefaultClient.GetBlobBytesFromUserFolderInClassesContainer(classSeparationFile.SeparationProgressPathCloudCompanyFolder, classSeparationFile.StorageLocation);
                    if (ur2 != null && ur2.success)
                    {
                        var localProgressFile = new FileInfo(Path.Combine(saveFolderPath, "separationProgress.txt"));
                        File.WriteAllBytes(localProgressFile.FullName, ur2.Content);
                    }
                }
            }
            Action<int> callback = MainWindowViewModel.Instance != null
                ? MainWindowViewModel.Instance.UpdateProgressBarUpdateComponent
                : _ => { };
            SharedClientSide.Helpers.AppInstaller.MsixLog("TagSortCommand chamando App.StartDownloadApp");
            App.StartDownloadApp(SelectedCollection, callback);
        }
        catch(Exception ex)
        {
            GlobalAppStateViewModel.Instance.ShowDialogOk(ex.Message + ex.StackTrace);
        }
        finally
        {
            await Task.Delay(500);
            BtTagSortIsEnabled = true;
            BtTagSortIsRunning = false;
        }
    }
    [RelayCommand]
    public async Task ExportCommand()
    {
        try
        {
            BtExportIsRunning = true;
            BtExportIsEnabled = false;
            await Task.Delay(200);
            if (!Directory.Exists(AppInstaller.AppRootFolder))
                Directory.CreateDirectory(AppInstaller.AppRootFolder);
            File.WriteAllText(AppInstaller.ClassToExportTxtFilePath, JsonConvert.SerializeObject(SelectedCollection, Formatting.Indented));
            File.WriteAllText(AppInstaller.ClassSeparationFileTxtFilePath, JsonConvert.SerializeObject(SelectedSeparationFile, Formatting.Indented));

            Action<int> callback = MainWindowViewModel.Instance != null
                ? MainWindowViewModel.Instance.UpdateProgressBarUpdateComponent
                : _ => { };
            App.StartOrganizeApp(callback);
        }
        catch
        {
            GlobalAppStateViewModel.Instance.ShowDialogOk("Não foi possível preencher os dados automaticamente. " +
                "Será necessário inserir manualmente o nome da pasta e inserir o arquivo separacao.hermes no local correto manualmente.");
        }
        finally
        {
            // Delay para permitir que o InstallerRunner inicie antes de reabilitar o botão
            await Task.Delay(500);
            BtExportIsEnabled = true;
            BtExportIsRunning = false;
        }
    }
    [RelayCommand]
    public async Task DownloadHDCommand()
    {
        try
        {
            BtDownloadHdIsEnabled = false;
            BtDownloadHdIsRunning = true;
            if (!Directory.Exists(AppInstaller.AppRootFolder))
                Directory.CreateDirectory(AppInstaller.AppRootFolder);
            File.WriteAllText(AppInstaller.ClassToDownloadHDTxtFilePath, JsonConvert.SerializeObject(SelectedCollection, Formatting.Indented));

            Action<int> callback = MainWindowViewModel.Instance != null
                ? MainWindowViewModel.Instance.UpdateProgressBarUpdateComponent
                : _ => { };
            
            // Usar InstallerRunner para executar em background e evitar travada da UI
            LesserDashboardClient.Helpers.InstallerRunner.RunInBackground(
                appName: "download-hd",
                onUiProgress: callback,
                args: "",
                onUiDone: () => callback?.Invoke(100),
                onUiError: msg => 
                {
                    GlobalAppStateViewModel.Instance.ShowDialogOk($"Erro na instalação: {msg}");
                }
            );
        }
        catch (Exception ex)
        {
            GlobalAppStateViewModel.Instance.ShowDialogOk(ex.Message + ex.StackTrace);
        }
        finally
        {
            // Delay para permitir que o InstallerRunner inicie antes de reabilitar o botão
            await Task.Delay(500);
            BtDownloadHdIsEnabled = true;
            BtDownloadHdIsRunning = false;
        }
    }
    [RelayCommand]
    public async Task ReEnqueueCommand()
    {
        try
        {
            BtReEnqueueIsEnabled = false;
            BtReenqueueIsRunning = true;
            var r = await GlobalAppStateViewModel.lfc.ReenqueueClassHttpTrigger(SelectedCollection.classCode);
            if (!string.IsNullOrEmpty(r.message))
            {
                GlobalAppStateViewModel.Instance.ShowDialogOk(r.message);
            }
        }
        catch
        {
            GlobalAppStateViewModel.Instance.ShowDialogOk("Ocorreu um erro ao colocar as imagens na fila para reconhecimento novamente.");
        }
        finally
        {
            BtReEnqueueIsEnabled = true;
            BtReenqueueIsRunning = false;
        }
    }
    [RelayCommand]
    public async Task RequestManualTreatmentAllCollectionCommand()
    {
        try
        {
            BtRequestManualTreatmentAllCollectionIsEnabled = false;
            BtRequestManualTreatmentAllCollectionIsRunning = true;
            bool dialog = await GlobalAppStateViewModel.Instance.ShowDialogYesNo("Tem certeza que deseja solicitar o tratamento manual de todas as imagens da sua coleção? \n Ação Irreversível", "Atenção");

            if (dialog == true)
            {
                var r = await GlobalAppStateViewModel.lfc.RequestTreatmentOfEntireCollection(SelectedCollection.classCode);
            }
        }
        catch
        {
            GlobalAppStateViewModel.Instance.ShowDialogOk("Ocorreu um erro ao colocar as imagens na fila para reconhecimento novamente.");
        }
        finally
        {
            BtRequestManualTreatmentAllCollectionIsEnabled = true;
            BtRequestManualTreatmentAllCollectionIsRunning = false;
        }
    }
    [RelayCommand]
    public void InsertDataBasedOnRecFolderCommand()
    {
        // Se for apenas tratamento, não buscar dados de reconhecimento
        if (IsTreatmentOnlyCombo)
        {
            return;
        }

        // Verificar se pode adicionar CPFs (bloqueado para turmas de outro período no reupload)
        if (!CanAddCPFs)
        {
            GlobalAppStateViewModel.Instance.ShowDialogOk(CPFsErrorMessage);
            return;
        }
        
        if (Directory.Exists(TbRecFolder) == false)
        {
            //MessageBox.Show("A pasta de reconhecimentos especificada não existe.");
            return;
        }
        if (!FileHelper.TryGetFilesWithExtensionsAndFilters(TbRecFolder, out var gradPhotos, out var deniedPath, out var err))
        {
            if (err is UnauthorizedAccessException)
            {
                // Este comando não é async; mostrar diálogo sem bloquear.
                _ = GlobalAppStateViewModel.Instance.ShowFolderAccessDeniedDialogAsync(TbRecFolder, deniedPath ?? TbRecFolder, err);
            }
            else
            {
                GlobalAppStateViewModel.Instance.ShowDialogOk($"Não foi possível ler as fotos da pasta de reconhecimentos.\n\n{err?.Message}");
            }
            return;
        }

        string getShortpathFromImagePath(string fullPath)
        {
            var shortPath = fullPath.Substring(TbRecFolder.Length, fullPath.Length - TbRecFolder.Length);
            shortPath = shortPath.Substring(1, shortPath.Length - 1);
            return shortPath;
        }

        foreach (var im in gradPhotos)
        {
            var shortPath = getShortpathFromImagePath(im.FullName);
            if (GraduatesData.ToList().Find(x => x.ShortPath.ToLower() == shortPath.ToLower()) != null)
                continue;
            GraduatesData.Add(new GraduateByCPF()
            {
                ShortPath = shortPath,
                Name = "",
            });

        }

        for (var i = 0; i < GraduatesData.Count; i++)
        {
            var grad = GraduatesData[i];
            if (gradPhotos.Find(x => getShortpathFromImagePath(x.FullName).ToLower() == grad.ShortPath.ToLower()) == null)
            {
                GraduatesData.RemoveAt(i);
                i--;
            }
        }
        SortGraduatesDataAlphabetically();
    }
    [RelayCommand]
    public async Task GenerateExcelBasedOnDataCommand()
    {
        if (IsTreatmentOnlyCombo)
            return;

        try
        {
            ComponentNewCollectionIsEnabled = false;
            await GenerateAndOpenExcelForGraduatesAsync(GraduatesData, TbRecFolder, CanAddCPFs, CPFsErrorMessage, CbAllowCPFsToSeeAllPhotos == true);
            SortGraduatesDataAlphabetically();
        }
        catch (Exception e)
        {
            GlobalAppStateViewModel.Instance.ShowDialogOk(e.Message);
        }
        finally
        {
            ComponentNewCollectionIsEnabled = true;
        }
    }

    [RelayCommand]
    public void ToggleViewReportsContainer()
    {
        ReportsContainerIsVisible = !ReportsContainerIsVisible;
    }
    [RelayCommand]
    public async Task CancelBillingCommand()
    {
        try 
        {
            CancelBillingIsRunning = true;
            if (SelectedCollection == null)
            {
                GlobalAppStateViewModel.Instance.ShowDialogOk("Selecione uma coleção para continuar.");
                return;
            }
            
            if (SelectedCollectionForCancelBilling == null)
            {
                GlobalAppStateViewModel.Instance.ShowDialogOk("Selecione uma item para para continuar.");
                return;
            }

            var repeatedClass = SelectedCollectionForCancelBilling.classCode;
            var result = await GlobalAppStateViewModel.lfc.CheckAndCancelBillingForRepeatedClass(SelectedCollection.classCode + "?" + repeatedClass);
            if (result != null && result.success == false)
            {
                GlobalAppStateViewModel.Instance.ShowDialogOk(result.message);
            }
            else
            {
                var cancelledClassCode = SelectedCollection.classCode;
                await RefreshBillingCancelledFromServerAsync(cancelledClassCode);
                GlobalAppStateViewModel.Instance.ShowDialogOk(
                    Loc.Tr("Contract billing was canceled successfully.", "Cobrança do contrato cancelada com sucesso."));
                SelectedCollectionForCancelBilling = null;
                UpdateCollectionViewSelected();
            }

        }
        finally
        {
            CancelBillingIsRunning = false;
        }
    }
    [RelayCommand]
    public void GeneralReportCommand()
    {
        try
        {
            GeneratingGeneralReport = true;
            if (SeparationProgressValue == null)
            {
                GlobalAppStateViewModel.Instance.ShowDialogOk("Não foram encontrados dados no servidor sobre esta turma, ou houve problema na conexão. O profissional já separou esta turma?");
                return;
            }
            var photographers = SeparationProgressValue.photographers;
            var stringList = new List<string>() { "Dados sobre a turma " + SeparationProgressValue.code, "Fotógrafo,Total de fotos,Fotos aproveitadas" };
            foreach (Photographer p in photographers)
            {
                stringList.Add(p.name + ";" + p.totalPhotos + ";" + p.totalPhotosUtilized);
            }
            string text = string.Join("\r\n", stringList);
            byte[] bytes = Encoding.UTF8.GetBytes(text);

            string fileName = System.IO.Path.GetTempFileName() + ".csv";

            File.WriteAllBytes(fileName, bytes);

            var proc = new System.Diagnostics.Process();
            proc.StartInfo = new System.Diagnostics.ProcessStartInfo
            {
                FileName = fileName,
                UseShellExecute = true // <- necessário para abrir com o aplicativo padrão
            };
            proc.Start();
        }
        finally
        {
            GeneratingGeneralReport = false;
        }
    }
    [RelayCommand]
    public async Task ReportPerGraduatesCommand()
    {
        try
        {
            GeneratingReportPerGraduate = true;
            var lfc = GlobalAppStateViewModel.lfc;

            string fileAddress = await lfc.GetClassProgressFileAddress(SelectedCollection.classCode, "separacao.hermes");

            using (WebClient wc = new WebClient())
            {
                wc.DownloadDataAsync(new Uri(fileAddress));

                wc.DownloadDataCompleted += (s, ev) =>
                {
                    string str = Encoding.UTF8.GetString(ev.Result);
                    var lines = str.Split(new string[] { "\r\n" }, StringSplitOptions.None).ToList();


                    List<Graduate> graduates = new List<Graduate>();
                    bool success; string message;
                    var photosLoad = new PhotosInfoLoad();
                    (success, message) = photosLoad.loadGraduatesAndPhotosInfoFromStringList(lines, "", graduates, true);

                    var reports = new Dictionary<string, GraduateReportInfo>();
                    foreach (Graduate g in graduates)
                    {
                        if (g.Deleted)
                            continue;
                        if (!reports.ContainsKey(g.Name)) // in case the user somehow created two graduates with the same name. This has happened before.
                            reports.Add(g.Name, new GraduateReportInfo() { Name = g.Name });
                    }
                    foreach (PhotoInfo pi in photosLoad.photosInfo)
                    {
                        foreach (Tag tag in pi.tags)
                        {
                            if (!reports.ContainsKey(tag.graduate.Name))
                                continue;
                            if (tag.color == "AZUL")
                                reports[tag.graduate.Name].BlueTags++;
                            else
                                reports[tag.graduate.Name].RedTags++;
                        }
                    }
                    var file = new FileInfo(System.IO.Path.GetTempFileName() + ".xlsx");
                    ExcelPackage.LicenseContext = OfficeOpenXml.LicenseContext.NonCommercial;
                    using (ExcelPackage package = new ExcelPackage())
                    {
                        ExcelWorksheet ws = package.Workbook.Worksheets.Add(Loc.Tr("Report"));
                        ws.SetValue(1, 1, Loc.Tr("Name"));
                        ws.SetValue(1, 2, Loc.Tr("Approved"));
                        ws.SetValue(1, 3, Loc.Tr("Rejected"));
                        ws.SetValue(1, 4, Loc.Tr("Total"));
                        int line = 1;
                        foreach (var g in reports)
                        {

                            line++;
                            var r = g.Value;
                            ws.SetValue(line, 1, r.Name);
                            ws.SetValue(line, 2, r.BlueTags);
                            ws.SetValue(line, 3, r.RedTags);
                            ws.SetValue(line, 4, r.TotalTags);
                        }
                        package.SaveAs(file);

                        var p = new System.Diagnostics.Process();
                        p.StartInfo = new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = file.FullName,
                            UseShellExecute = true // <- necessário para abrir com o aplicativo padrão
                        };
                        p.Start();
                    }
                };
            }
        }
        catch (Exception exception)
        {
            GlobalAppStateViewModel.Instance.ShowDialogOk(exception.Message);
        }
        finally
        {
            GeneratingReportPerGraduate = false;
        }
    }
    [RelayCommand]
    public void OpenLinkToUpgradePlanCommand()
    {
        try
        {
            var p = new System.Diagnostics.Process();
            p.StartInfo = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "https://www.lesser.biz/lesser-system-helpers/pricing-page/index.html",
                UseShellExecute = true // <- necessário para abrir com o aplicativo padrão
            };
            p.Start();
        }
        catch { }
    }

    public async Task LoadCompanyDetailsAsync()
    {
        try
        {
            if (GlobalAppStateViewModel.lfc == null)
                return;

            var result = await GlobalAppStateViewModel.lfc.GetCompanyDetails();
            if (result == null || result.loginFailed == true || result.success != true || result.Content == null)
                return;

            _cachedCompanyForShare = result.Content;
            _companyShareUsername = CollectionViewerLinkService.ResolveCompanyUsername(result.Content);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"LoadCompanyDetailsAsync: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task OpenShareCollectionDialogAsync(ProfessionalTask? professionalTask)
    {
        var collection = professionalTask ?? SelectedCollection;
        if (collection == null || !CollectionShareRules.CanShare(collection.EnablePhotosSales, collection.PhotosDistribution, collection.classCode))
            return;

        if (string.IsNullOrWhiteSpace(_companyShareUsername))
            await LoadCompanyDetailsAsync();

        if (string.IsNullOrWhiteSpace(_companyShareUsername))
        {
            GlobalAppStateViewModel.Instance.ShowDialogOk(
                Loc.Tr("Could not load company data to build the share link."),
                Loc.Tr("Error", "Erro"));
            return;
        }

        try
        {
            var dialog = new ShareCollectionDialog
            {
                DataContext = new ShareCollectionDialogViewModel(
                    collection.classCode,
                    _companyShareUsername,
                    _cachedCompanyForShare,
                    canRegisterParticipants: SessionPermissions.Can("IdManagement", "POST"))
            };

            if (MainWindow.instance != null)
                await dialog.ShowDialog(MainWindow.instance);
        }
        catch (Exception ex)
        {
            GlobalAppStateViewModel.Instance.ShowDialogOk(
                $"Erro ao abrir compartilhamento: {ex.Message}",
                Loc.Tr("Error", "Erro"));
        }
    }

    // Add New Professional Commands
    private AddNewProfessionalDialog? _addNewProfessionalDialog;
    private bool _addProfessionalFromUsersTabForThisDialog;
    
    [RelayCommand]
    public async Task OpenAddNewProfessionalDialogCommand()
    {
        try
        {
            // Quem chama pela aba Usuários liga _addProfessionalFromUsersTab logo antes; os demais caminhos, não.
            _addProfessionalFromUsersTabForThisDialog = _addProfessionalFromUsersTab;
            _addProfessionalFromUsersTab = false;

            // Limpar campos e mensagens
            TbNewProfessionalSurname = "";
            TbNewProfessionalUsername = "";
            TbNewProfessionalEmail = "";
            TbNewProfessionalConfirmEmail = "";
            CreateProfessionalErrorMessage = "";
            CreateProfessionalSuccessMessage = "";

            // Catálogo de permissões (CollectionsViewModel.ProfessionalPermissions.cs); carrega enquanto o dialog abre.
            ResetNewProfessionalPermissions();
            _ = LoadNewProfessionalUsernameSuffixAsync();

            // Criar e mostrar o dialog
            _addNewProfessionalDialog = new Views.Collections.AddNewProfessionalDialog
            {
                DataContext = this
            };
            
            if (MainWindow.instance != null)
            {
                await _addNewProfessionalDialog.ShowDialog(MainWindow.instance);
            }
        }
        catch (Exception ex)
        {
            GlobalAppStateViewModel.Instance.ShowDialogOk($"Erro ao abrir o formulário: {ex.Message}");
        }
    }

    [RelayCommand]
    public async Task CreateNewProfessionalCommand()
    {
        try
        {
            CreateProfessionalIsRunning = true;
            CreateProfessionalErrorMessage = "";
            CreateProfessionalSuccessMessage = "";

            // Validações
            // O login final é "{digitado}@{company}" (Helpers/ProfessionalUsernameSuffix); as regras valem para a
            // parte digitada. O sufixo da tela é refeito aqui com os dados da empresa logo abaixo.
            var typedUsername = ProfessionalUsernameSuffix.TypedPart(NewProfessionalUsernameSuffix, TbNewProfessionalUsername);
            if (!ProfessionalUsernameSuffix.HasMinLength(typedUsername))
            {
                CreateProfessionalErrorMessage = $"Nome de usuário deve ter pelo menos {ProfessionalUsernameSuffix.MinLength} caracteres.";
                return;
            }
            if (!ProfessionalUsernameSuffix.HasMaxLength(typedUsername))
            {
                CreateProfessionalErrorMessage = $"Nome de usuário deve ter no máximo {ProfessionalUsernameSuffix.MaxLength} caracteres (antes do @empresa).";
                return;
            }
            if (!ProfessionalUsernameSuffix.StartsWithLetterOrDigit(typedUsername))
            {
                CreateProfessionalErrorMessage = "Nome de usuário deve começar com uma letra ou um número.";
                return;
            }
            // O '@' é só o separador do sufixo, não pode ser digitado
            if (!ProfessionalUsernameSuffix.HasOnlyAllowedCharacters(typedUsername))
            {
                CreateProfessionalErrorMessage = "Nome de usuário com caractere não permitido (" + string.Join(" ", ProfessionalUsernameSuffix.InvalidCharacters(typedUsername))
                    + "). Use só letras sem acento, números, ponto (.), hífen (-) e underscore (_).";
                return;
            }

            // Validar email
            if (string.IsNullOrWhiteSpace(TbNewProfessionalEmail) || !IsValidEmail(TbNewProfessionalEmail))
            {
                CreateProfessionalErrorMessage = "Email inválido.";
                return;
            }

            // Validar confirmação de email
            if (TbNewProfessionalEmail.Trim().ToLower() != TbNewProfessionalConfirmEmail.Trim().ToLower())
            {
                CreateProfessionalErrorMessage = "Confirmação de email não confere.";
                return;
            }

            // Empresa: do resultado do Login (ResolveCompanyUsernameForNewProfessional), sem depender do ss-visualizer.
            var companyUsername = ResolveCompanyUsernameForNewProfessional();
            if (string.IsNullOrEmpty(companyUsername))
            {
                CreateProfessionalErrorMessage = "Não foi possível obter dados da empresa.";
                return;
            }

            var suffix = ProfessionalUsernameSuffix.FromCompany(companyUsername);
            if (string.IsNullOrEmpty(suffix))
            {
                CreateProfessionalErrorMessage = "Não foi possível montar o login: o nome da empresa não tem caracteres válidos.";
                return;
            }
            NewProfessionalUsernameSuffix = suffix;

            // Criar objeto Professional
            var professional = new SharedClientSide.ServerInteraction.Users.Professionals.Professional
            {
                username = ProfessionalUsernameSuffix.Build(suffix, typedUsername),
                surname = string.IsNullOrWhiteSpace(TbNewProfessionalSurname) ? null : TbNewProfessionalSurname.Trim(),
                company = companyUsername,
                contactMail = TbNewProfessionalEmail.Trim().ToLower()
            };

            // Chamar API para registrar profissional
            var result = await GlobalAppStateViewModel.lfc.RegisterProfessional(professional, BuildNewProfessionalAuthorization());

            if (result != null && result.success)
            {
                // A mensagem do servidor avisa quando o e-mail da senha provisória falhou.
                CreateProfessionalSuccessMessage = string.IsNullOrWhiteSpace(result.message) ? "Profissional criado com sucesso!" : result.message;
                
                // Recarregar lista de profissionais
                await LoadProfessionalsAsync(forceReload: true);
                
                // Selecionar o novo profissional (só no seletor de separador; na aba Usuários isso trocaria o
                // separador da coleção selecionada)
                var newProf = Professionals.FirstOrDefault(p => p.username == professional.username);
                if (newProf != null && !_addProfessionalFromUsersTabForThisDialog)
                {
                    SelectedProfessional = newProf;
                }

                // Fechar dialog após 1.5 segundos
                await Task.Delay(1500);
                _addNewProfessionalDialog?.Close();
            }
            else
            {
                // result nulo: a rota não respondeu JSON (ex.: ambiente sem RegisterProfessional).
                CreateProfessionalErrorMessage = result?.message ?? "Erro ao criar profissional.";
            }
        }
        catch (Exception ex)
        {
            CreateProfessionalErrorMessage = $"Erro ao criar profissional: {ex.Message}";
            Console.WriteLine($"Erro ao criar profissional: {ex.Message}\n{ex.StackTrace}");
        }
        finally
        {
            CreateProfessionalIsRunning = false;
        }
    }

    [RelayCommand]
    public void CancelAddNewProfessionalCommand()
    {
        _addNewProfessionalDialog?.Close();
    }

    public async Task RemoveProfessionalAsync(Professional professional, bool fromUsersTab = false)
    {
        if (professional == null || string.IsNullOrWhiteSpace(professional.username))
            return;

        if (RemoveProfessionalIsRunning)
            return;

        if (string.Equals(_removeInFlightUsername, professional.username, StringComparison.OrdinalIgnoreCase))
            return;

        RemoveProfessionalIsRunning = true;

        try
        {
            var displayName = professional.DisplayName;
            var confirmed = await GlobalAppStateViewModel.Instance.ShowDialogYesNo(
                string.Format(
                    Loc.Tr("Remove professional confirmation", "Deseja remover o profissional \"{0}\" da sua empresa?\n\nEsta ação não pode ser desfeita."),
                    displayName),
                Loc.Tr("Remove professional", "Remover profissional"));

            if (!confirmed)
                return;

            var usernameToRemove = professional.username;
            _removeInFlightUsername = usernameToRemove;

            var result = await GlobalAppStateViewModel.lfc.RemoveCompanyProfessional(usernameToRemove);

            if (result != null && result.success)
            {
                RemoveProfessionalFromLocalLists(usernameToRemove, fromUsersTab);
                _ = ShowProfessionalToastAsync(
                    Loc.Tr("Professional removed successfully", "Profissional removido com sucesso."));
            }
            else
            {
                GlobalAppStateViewModel.Instance.ShowDialogOk(
                    result?.message ?? Loc.Tr("Could not remove professional.", "Não foi possível remover o profissional."),
                    Loc.Tr("Error", "Erro"));
            }
        }
        catch (Exception ex)
        {
            GlobalAppStateViewModel.Instance.ShowDialogOk(
                string.Format(Loc.Tr("Error removing professional: {0}", "Erro ao remover profissional: {0}"), ex.Message),
                Loc.Tr("Error", "Erro"));
        }
        finally
        {
            _removeInFlightUsername = null;
            RemoveProfessionalIsRunning = false;
        }
    }

    private bool IsValidEmail(string email)
    {
        try
        {
            var emailRegex = new System.Text.RegularExpressions.Regex(@"^[^\s@]+@[^\s@]+\.[^\s@]+$");
            return emailRegex.IsMatch(email);
        }
        catch
        {
            return false;
        }
    }
    
    /// <summary>
    /// Verifica se a coleção foi criada em um período de faturamento diferente do atual
    /// </summary>
    /// <param name="collection">A coleção a ser verificada</param>
    /// <returns>True se a coleção é de outro período de faturamento</returns>
    private bool IsCollectionFromDifferentBillingPeriod(ProfessionalTask collection)
    {
        try
        {
            if (collection?.CreationDate == null)
                return false;
                
            var currentDate = DateTime.UtcNow;
            var creationDate = collection.CreationDate.Value.DateTime;
            
            // Verificar se o mês ou ano são diferentes (mesma lógica do backend)
            // Isso garante que períodos de faturamento diferentes sejam respeitados
            return currentDate.Month != creationDate.Month || currentDate.Year != creationDate.Year;
        }
        catch
        {
            return false;
        }
    }
    
    #endregion

    #region Dynamic Pricing

    /// <summary>
    /// Carrega combos dinamicamente do servidor
    /// </summary>
    private async void LoadDynamicCombos()
    {
        try
        {
            // Verificar se o cliente está inicializado
            if (GlobalAppStateViewModel.lfc == null)
            {
                // Aguardar um pouco e tentar novamente
                await Task.Delay(2000);
                if (GlobalAppStateViewModel.lfc == null)
                {
                    LoadStaticCombos();
                    return;
                }
            }
            
            // Carregar combos dinamicamente
            var serverCombos = await ComboPriceService.GetDynamicCombosAsync();
            
            // Notificar mudanças na UI thread
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                // Limpar combos antigos
                DynamicCombos.Clear();
                
                // Adicionar novos combos
                foreach (var combo in serverCombos)
                {
                    DynamicCombos.Add(combo);
                }

                // Só combos do servidor servem para descobrir o combo das coleções (ver CollectionsViewModel.CollectionCombo.cs).
                CombosForCollectionMatching = new List<CollectionComboOptions>(serverCombos);

                // Notificar que a coleção mudou
                OnPropertyChanged(nameof(DynamicCombos));
                OnPropertyChanged(nameof(HasCombos));
                OnPropertyChanged(nameof(NoCombosAvailable));
            });
        }
        catch (Exception ex)
        {
            // Em caso de erro, usar combos estáticos
            LoadStaticCombos();
        }
    }

    /// <summary>
    /// Carrega os combos estáticos como fallback
    /// </summary>
    private void LoadStaticCombos()
    {
        DynamicCombos.Clear();
        
        // Adicionar os combos estáticos
        DynamicCombos.Add(NewCollection_Combo0);
        DynamicCombos.Add(NewCollection_Combo1);
        DynamicCombos.Add(NewCollection_Combo2);
        DynamicCombos.Add(NewCollection_Combo3);
        DynamicCombos.Add(NewCollection_Combo4);
        DynamicCombos.Add(NewCollection_Combo5);
        DynamicCombos.Add(NewCollection_Combo6);
        
        OnPropertyChanged(nameof(DynamicCombos));
        OnPropertyChanged(nameof(HasCombos));
        OnPropertyChanged(nameof(NoCombosAvailable));
    }

    /// <summary>
    /// Recarrega os combos dinâmicos (útil para refresh manual)
    /// </summary>
    [RelayCommand]
    public void RefreshPrices()
    {
        ComboPriceService.ClearCache();
        LoadDynamicCombos();
    }

    [RelayCommand]
    public async Task LoadMoreTasksCommand()
    {
        await LoadAllTasksFromLastFiveYears();
    }

    #endregion
}



