using System;
using System.Threading.Tasks;
using Avalonia.Threading;
using CodingSeb.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LesserDashboardClient.Helpers;
using LesserDashboardClient.Models;
using LesserDashboardClient.Views;
using LesserDashboardClient.Views.Collections;
using Newtonsoft.Json;
using SharedClientSide.ServerInteraction.Users;
using SharedClientSide.ServerInteraction.Users.Professionals;

namespace LesserDashboardClient.ViewModels.Collections;

// Profissionais: tela "Gerenciar profissionais", sufixo do login no cadastro e permissões (RBAC) no cadastro e na
// edição. A grade de permissões é ProfessionalPermissionsEditorViewModel (componente ProfessionalPermissionsEditor).
public partial class CollectionsViewModel
{
    // ---- O que o usuário logado pode fazer nesta aba ----
    // Company: tudo. Professional: conforme as policies dele (Helpers/DashboardPermissions).
    private DashboardPermissions? _sessionPermissions;
    private DashboardPermissions SessionPermissions => _sessionPermissions ??= DashboardPermissions.From(
        GlobalAppStateViewModel.lfc?.loginResult?.User?.userType,
        GlobalAppStateViewModel.lfc?.loginResult?.User?.Authorization);

    public bool CanCreateCollection => SessionPermissions.CanCreateCollection;

    // Separador padrão de coleção nova: professional logado = ele mesmo; company = selecionado na lista ou a
    // própria company (Helpers/NewCollectionSeparator).
    private string DefaultNewCollectionSeparator() => NewCollectionSeparator.Default(
        SessionPermissions.IsCompany,
        GlobalAppStateViewModel.lfc?.loginResult?.User?.username,
        SelectedProfessional?.username,
        GlobalAppStateViewModel.lfc?.loginResult?.User?.company);
    public bool CanManageProfessionals => SessionPermissions.CanManageProfessionals;

    // ---- Gerenciar profissionais ----

    // Aba "Usuários" da janela principal (Views/Collections/SelectProfessional com IsUsersTab=true). A mesma tela
    // aberta pelo "Separador:" da coleção é um seletor: trocar SelectedProfessional grava o separador da coleção
    // selecionada (OnSelectedProfessionalChanged). Por isso nada que parte da aba Usuários mexe em SelectedProfessional:
    // carregar a lista, cadastrar e remover usam os caminhos abaixo.

    // Abriu/voltou para a aba: carrega a lista se ainda não veio (não escolhe ninguém).
    public async Task LoadProfessionalsForUsersTabAsync()
    {
        if (!_professionalsLoaded)
        {
            LoadProfessionalsIsRunning = true;
            await Task.Yield();
        }
        await LoadProfessionalsAsync();
    }

    // Diálogo de cadastro aberto pela aba Usuários: ao criar, não seleciona o novo como separador.
    private bool _addProfessionalFromUsersTab;

    public Task OpenAddNewProfessionalDialogFromUsersTabAsync()
    {
        _addProfessionalFromUsersTab = true;
        return OpenAddNewProfessionalDialogCommand();
    }

    // ---- Cadastro: sufixo do login ----

    // Sufixo do login = "@" + nome da company (Helpers/ProfessionalUsernameSuffix). Vazio até a company carregar.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NewProfessionalFinalUsername), nameof(HasNewProfessionalUsernameSuffix))]
    private string newProfessionalUsernameSuffix = string.Empty;

    public bool HasNewProfessionalUsernameSuffix => !string.IsNullOrEmpty(NewProfessionalUsernameSuffix);

    /// <summary>Login que será criado (digitado + sufixo), mostrado embaixo do campo.</summary>
    public string NewProfessionalFinalUsername => ProfessionalUsernameSuffix.Build(NewProfessionalUsernameSuffix, TbNewProfessionalUsername);

    // Regras do nome (Helpers/ProfessionalUsernameSuffix, mesmas do servidor), mostradas na tela enquanto a pessoa digita.
    private string NewProfessionalTypedPart => ProfessionalUsernameSuffix.TypedPart(NewProfessionalUsernameSuffix, TbNewProfessionalUsername);
    public bool HasNewProfessionalUsernameTyped => NewProfessionalTypedPart.Length > 0;
    public bool NewProfessionalUsernameHasMinLength => ProfessionalUsernameSuffix.HasMinLength(NewProfessionalTypedPart);
    public bool NewProfessionalUsernameHasMaxLength => ProfessionalUsernameSuffix.HasMaxLength(NewProfessionalTypedPart);
    public bool NewProfessionalUsernameHasValidLength => NewProfessionalUsernameHasMinLength && NewProfessionalUsernameHasMaxLength;
    // "12/30" ao lado da regra de tamanho.
    public string NewProfessionalUsernameLengthText => $"{NewProfessionalTypedPart.Length}/{ProfessionalUsernameSuffix.MaxLength}";
    public bool NewProfessionalUsernameStartsWithLetterOrDigit => ProfessionalUsernameSuffix.StartsWithLetterOrDigit(NewProfessionalTypedPart);
    public bool NewProfessionalUsernameHasOnlyAllowedCharacters => ProfessionalUsernameSuffix.HasOnlyAllowedCharacters(NewProfessionalTypedPart);
    public bool IsNewProfessionalUsernameValid => ProfessionalUsernameSuffix.IsValidTypedPart(NewProfessionalTypedPart);

    // "Não pode: ã, espaço" — vazio quando não há caractere proibido.
    public string NewProfessionalUsernameInvalidCharactersText
    {
        get
        {
            var invalid = ProfessionalUsernameSuffix.InvalidCharacters(NewProfessionalTypedPart);
            return invalid.Length == 0 ? string.Empty : Loc.Tr("Not allowed:", "Não pode:") + " " + string.Join("  ", invalid);
        }
    }

    partial void OnTbNewProfessionalUsernameChanged(string value) => NotifyNewProfessionalUsernameRules();

    partial void OnNewProfessionalUsernameSuffixChanged(string value) => NotifyNewProfessionalUsernameRules();

    private void NotifyNewProfessionalUsernameRules()
    {
        OnPropertyChanged(nameof(NewProfessionalFinalUsername));
        OnPropertyChanged(nameof(HasNewProfessionalUsernameTyped));
        OnPropertyChanged(nameof(NewProfessionalUsernameHasMinLength));
        OnPropertyChanged(nameof(NewProfessionalUsernameHasMaxLength));
        OnPropertyChanged(nameof(NewProfessionalUsernameHasValidLength));
        OnPropertyChanged(nameof(NewProfessionalUsernameLengthText));
        OnPropertyChanged(nameof(NewProfessionalUsernameStartsWithLetterOrDigit));
        OnPropertyChanged(nameof(NewProfessionalUsernameHasOnlyAllowedCharacters));
        OnPropertyChanged(nameof(IsNewProfessionalUsernameValid));
        OnPropertyChanged(nameof(NewProfessionalUsernameInvalidCharactersText));
    }

    private async Task LoadNewProfessionalUsernameSuffixAsync()
    {
        var suffix = ProfessionalUsernameSuffix.FromCompany(ResolveCompanyUsernameForNewProfessional());
        await Dispatcher.UIThread.InvokeAsync(() => NewProfessionalUsernameSuffix = suffix);
    }

    // Username da company dona do professional novo, tirado do resultado do Login (quem entrou), sem rede.
    // Antes vinha de GetCompanyDetails_v2, que também lê o ss-visualizer e responde falha quando ele está fora:
    // o preview do login ficava só com o "username". User.company da company = o username dela; company antiga
    // com o campo vazio usa o próprio username (só a company cadastra professionals). null = sessão sem usuário.
    private static string? ResolveCompanyUsernameForNewProfessional()
    {
        var user = GlobalAppStateViewModel.lfc?.loginResult?.User;
        return user == null ? null : ProfessionalUsernameSuffix.CompanyFromLogin(user.company, user.userType, user.username);
    }

    // ---- Cadastro: permissões iniciais ----

    // Catálogo + caixas do cadastro; o que for marcado vai junto no RegisterProfessional_v2.
    [ObservableProperty] private ProfessionalPermissionsEditorViewModel newProfessionalPermissions = new();

    private void ResetNewProfessionalPermissions()
    {
        NewProfessionalPermissions = new ProfessionalPermissionsEditorViewModel();
        _ = NewProfessionalPermissions.LoadAsync(current: null);
    }

    // null quando o catálogo não carregou: o cadastro segue sem permissões (e funciona também no legado).
    private UserAuthorizationConfig? BuildNewProfessionalAuthorization() => NewProfessionalPermissions.Build();

    // ---- Editar profissional existente (apelido, e-mail, senha, permissões) ----
    // Tudo num gravar só: UpdateCompanyProfessional_v2. O login (username) não muda: as coleções guardam o login
    // do separador.

    private EditProfessionalPermissionsDialog? _editProfessionalPermissionsDialog;
    private UserAuthorizationConfig? _editingProfessionalCurrentAuth;

    [ObservableProperty] private Professional? editingProfessional;
    [ObservableProperty] private ProfessionalPermissionsEditorViewModel editProfessionalPermissions = new();
    [ObservableProperty] private string editProfessionalSurname = string.Empty;
    [ObservableProperty] private string editProfessionalEmail = string.Empty;
    [ObservableProperty] private string editProfessionalNewPassword = string.Empty;
    [ObservableProperty] private string editProfessionalConfirmPassword = string.Empty;
    [ObservableProperty] private bool isSavingProfessionalPermissions;
    [ObservableProperty] private string? editProfessionalPermissionsError;
    [ObservableProperty] private string? editProfessionalPermissionsSuccess;

    // Permissões salvas do professional (Users.Authorization no Postgres, JSON de UserAuthorizationConfig, vem em
    // GetCompanyProfessionals_v2). Vazio/ilegível = nenhuma.
    public static UserAuthorizationConfig ParseAuthorization(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new UserAuthorizationConfig();
        try
        {
            var auth = JsonConvert.DeserializeObject<UserAuthorizationConfig>(json) ?? new UserAuthorizationConfig();
            auth.Roles ??= new();
            auth.Policies ??= new();
            return auth;
        }
        catch
        {
            return new UserAuthorizationConfig();
        }
    }

    [RelayCommand]
    private async Task OpenEditProfessionalPermissions(Professional? professional)
    {
        if (professional == null || string.IsNullOrWhiteSpace(professional.username))
            return;

        try
        {
            EditingProfessional = professional;
            EditProfessionalSurname = professional.surname ?? string.Empty;
            EditProfessionalEmail = professional.contactMail ?? string.Empty;
            EditProfessionalNewPassword = string.Empty;
            EditProfessionalConfirmPassword = string.Empty;
            _editingProfessionalCurrentAuth = ParseAuthorization(professional.Authorization);
            EditProfessionalPermissionsError = null;
            EditProfessionalPermissionsSuccess = null;
            EditProfessionalPermissions = new ProfessionalPermissionsEditorViewModel();
            _ = EditProfessionalPermissions.LoadAsync(_editingProfessionalCurrentAuth);

            _editProfessionalPermissionsDialog = new EditProfessionalPermissionsDialog { DataContext = this };
            if (MainWindow.instance != null)
                await _editProfessionalPermissionsDialog.ShowDialog(MainWindow.instance);
        }
        catch (Exception ex)
        {
            GlobalAppStateViewModel.Instance.ShowDialogOk(Loc.Tr("Could not open the professional.") + " " + ex.Message);
        }
    }

    [RelayCommand]
    private async Task SaveProfessionalPermissions()
    {
        var professional = EditingProfessional;
        if (professional == null || IsSavingProfessionalPermissions)
            return;

        var fields = ProfessionalEditChanges.Compute(professional.surname, professional.contactMail,
            EditProfessionalSurname, EditProfessionalEmail, EditProfessionalNewPassword, EditProfessionalConfirmPassword);
        if (fields.Error != null)
        {
            EditProfessionalPermissionsError = fields.Error;
            return;
        }

        // Sem catálogo (ambiente sem o endpoint) as permissões ficam como estão; os outros campos ainda podem mudar.
        var chosen = EditProfessionalPermissions.Build();
        var diff = chosen == null
            ? new ProfessionalPermissionsDiff()
            : ProfessionalPermissionsDiff.Compute(_editingProfessionalCurrentAuth, chosen,
                EditProfessionalPermissions.CatalogRoles, EditProfessionalPermissions.CatalogPolicies);

        if (diff.IsEmpty && !fields.HasFieldChanges)
        {
            CancelEditProfessionalPermissions();
            return;
        }

        IsSavingProfessionalPermissions = true;
        EditProfessionalPermissions.IsEnabled = false;
        EditProfessionalPermissionsError = null;
        try
        {
            var r = await GlobalAppStateViewModel.lfc.UpdateCompanyProfessional(professional.username,
                fields.SurName, fields.ContactMail, fields.NewPassword,
                diff.RolesToAdd, diff.RolesToRemove, diff.PoliciesToAdd, diff.PoliciesToRemove);

            if (r?.success == true)
            {
                // Mesma instância da lista de profissionais: o card e a próxima abertura já mostram o que foi salvo.
                if (fields.SurName != null)
                    professional.surname = fields.SurName.Length == 0 ? null : fields.SurName;
                if (fields.ContactMail != null)
                    professional.contactMail = fields.ContactMail;
                if (r.Content != null)
                {
                    professional.Authorization = JsonConvert.SerializeObject(r.Content);
                    _editingProfessionalCurrentAuth = r.Content;
                }
                EditProfessionalNewPassword = string.Empty;
                EditProfessionalConfirmPassword = string.Empty;
                EditProfessionalPermissionsSuccess = fields.NewPassword != null
                    ? Loc.Tr("Saved. The professional was signed out and must log in with the new password.")
                    : Loc.Tr("Saved.");
                await ApplyProfessionalFilterAsync(System.Threading.CancellationToken.None);
                await Task.Delay(fields.NewPassword != null ? 2500 : 1000);
                CancelEditProfessionalPermissions();
            }
            else
            {
                EditProfessionalPermissionsError = string.IsNullOrWhiteSpace(r?.message) ? Loc.Tr("Could not save the professional.") : r.message;
            }
        }
        catch (Exception ex)
        {
            EditProfessionalPermissionsError = Loc.Tr("Could not save the professional.") + " " + ex.Message;
        }
        finally
        {
            IsSavingProfessionalPermissions = false;
            EditProfessionalPermissions.IsEnabled = true;
        }
    }

    [RelayCommand]
    private void CancelEditProfessionalPermissions()
    {
        _editProfessionalPermissionsDialog?.Close();
        _editProfessionalPermissionsDialog = null;
        EditProfessionalNewPassword = string.Empty;
        EditProfessionalConfirmPassword = string.Empty;
    }
}

