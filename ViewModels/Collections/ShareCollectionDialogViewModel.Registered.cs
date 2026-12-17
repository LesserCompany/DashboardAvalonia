using CodingSeb.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LesserDashboardClient.Helpers;
using SharedClientSide.ServerInteraction.Users.Companies;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;

namespace LesserDashboardClient.ViewModels.Collections;

/// <summary>Um participante já cadastrado na coleção, na aba "Cadastrados" da janela Compartilhar.</summary>
public sealed partial class RegisteredParticipantRow : ObservableObject
{
    public string Name { get; init; } = string.Empty;
    public string Cpf { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    public bool HasEmail => CollectionInviteRules.IsValidEmail(Email);
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Cpf : Name;
    public string Details => HasEmail ? $"{Cpf} · {Email}" : $"{Cpf} · {Loc.Tr("no email registered")}";

    [ObservableProperty] private bool isSelected;
}

// Aba "Cadastrados": participantes que já estão na coleção (GetGraduatesByCPFByClassCode, a mesma rota da
// tela de IDs, com a permissão de coleções). O envio vai como avulso, só com o e-mail: o participante já
// existe, então não há o que cadastrar de novo (e o avulso não exige a permissão de gerenciar IDs).
public partial class ShareCollectionDialogViewModel
{
    private readonly List<RegisteredParticipantRow> _registeredAll = new();
    private bool _registeredLoaded;

    public ObservableCollection<RegisteredParticipantRow> RegisteredVisible { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRegisteredEmpty))]
    private bool isLoadingRegistered;

    [ObservableProperty] private string registeredErrorText = string.Empty;

    [ObservableProperty] private string registeredFilter = string.Empty;

    /// <summary>Índice da aba selecionada; a lista de cadastrados só carrega quando a aba é aberta.</summary>
    [ObservableProperty] private int emailTabIndex;

    public const int RegisteredTabIndex = 2;

    public bool HasRegisteredError => !string.IsNullOrEmpty(RegisteredErrorText);
    public bool ShowRegisteredEmpty => _registeredLoaded && !IsLoadingRegistered && !HasRegisteredError && _registeredAll.Count == 0;
    public bool HasRegisteredList => _registeredAll.Count > 0;

    public string RegisteredCountText
    {
        get
        {
            int withEmail = _registeredAll.Count(r => r.HasEmail);
            return string.Format(Loc.Tr("{0} participants · {1} with email"), _registeredAll.Count, withEmail);
        }
    }

    private List<string> SelectedRegisteredEmails =>
        CollectionInviteRules.DistinctValidEmails(_registeredAll.Where(r => r.IsSelected && r.HasEmail).Select(r => r.Email));

    public int RegisteredSelectedCount => SelectedRegisteredEmails.Count;

    public string SendRegisteredButtonText => string.Format(Loc.Tr("Send ({0})"), RegisteredSelectedCount);

    public bool CanSendRegistered => !IsSendingEmails && RegisteredSelectedCount > 0
        && RegisteredSelectedCount <= SendCollectionInvitesRequest.MaxRecipients;

    public bool RegisteredOverLimit => RegisteredSelectedCount > SendCollectionInvitesRequest.MaxRecipients;

    public string RegisteredOverLimitText => string.Format(Loc.Tr("maximum {0} per send"), SendCollectionInvitesRequest.MaxRecipients);

    partial void OnRegisteredErrorTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasRegisteredError));
        OnPropertyChanged(nameof(ShowRegisteredEmpty));
    }

    partial void OnRegisteredFilterChanged(string value) => ApplyRegisteredFilter();

    partial void OnEmailTabIndexChanged(int value)
    {
        if (value == RegisteredTabIndex && !_registeredLoaded && !IsLoadingRegistered)
            _ = LoadRegisteredAsync();
    }

    partial void OnIsSendingEmailsChanged(bool value) => OnPropertyChanged(nameof(CanSendRegistered));

    [RelayCommand]
    private async Task LoadRegisteredAsync()
    {
        var lfc = GlobalAppStateViewModel.lfc;
        if (lfc == null || IsLoadingRegistered)
            return;

        IsLoadingRegistered = true;
        RegisteredErrorText = string.Empty;
        try
        {
            var result = await lfc.GetGraduatesByCPFByClassCode(_classCode);
            if (result == null || result.success != true)
            {
                RegisteredErrorText = string.IsNullOrWhiteSpace(result?.message) ? Loc.Tr("Could not load the participants.") : result!.message;
                return;
            }

            var selectedBefore = new HashSet<string>(_registeredAll.Where(r => r.IsSelected).Select(r => r.Cpf), StringComparer.Ordinal);
            foreach (var row in _registeredAll)
                row.PropertyChanged -= OnRegisteredRowChanged;
            _registeredAll.Clear();

            var rows = (result.Content ?? new())
                .Where(g => g != null && !string.IsNullOrWhiteSpace(g.CPF))
                .Select(g => new RegisteredParticipantRow
                {
                    Name = g.Name?.Trim() ?? string.Empty,
                    Cpf = g.CPF.Trim(),
                    Email = g.Email?.Trim() ?? string.Empty
                })
                .OrderBy(r => r.HasEmail ? 0 : 1)
                .ThenBy(r => r.DisplayName, StringComparer.CurrentCultureIgnoreCase);

            foreach (var row in rows)
            {
                row.IsSelected = row.HasEmail && selectedBefore.Contains(row.Cpf);
                row.PropertyChanged += OnRegisteredRowChanged;
                _registeredAll.Add(row);
            }
            _registeredLoaded = true;
        }
        catch (Exception ex)
        {
            RegisteredErrorText = Loc.Tr("Could not load the participants.") + " (" + ex.Message + ")";
        }
        finally
        {
            IsLoadingRegistered = false;
            ApplyRegisteredFilter();
            NotifyRegisteredSelection();
            OnPropertyChanged(nameof(HasRegisteredList));
            OnPropertyChanged(nameof(RegisteredCountText));
            OnPropertyChanged(nameof(ShowRegisteredEmpty));
        }
    }

    /// <summary>Marca (ou desmarca, se todos já estão marcados) os participantes visíveis que têm e-mail.</summary>
    [RelayCommand]
    private void ToggleSelectAllRegistered()
    {
        var candidates = RegisteredVisible.Where(r => r.HasEmail).ToList();
        bool select = candidates.Any(r => !r.IsSelected);
        foreach (var row in candidates)
            row.IsSelected = select;
    }

    [RelayCommand]
    private async Task SendRegisteredAsync()
    {
        if (!CanSendRegistered)
            return;
        var recipients = SelectedRegisteredEmails.Select(e => new CollectionInviteRecipient { email = e }).ToList();
        var ok = await SendInBatchesAsync(SendCollectionInvitesRequest.KindLoose, recipients);
        if (ok)
            foreach (var row in _registeredAll)
                row.IsSelected = false;
    }

    private void OnRegisteredRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RegisteredParticipantRow.IsSelected))
            NotifyRegisteredSelection();
    }

    private void NotifyRegisteredSelection()
    {
        OnPropertyChanged(nameof(RegisteredSelectedCount));
        OnPropertyChanged(nameof(SendRegisteredButtonText));
        OnPropertyChanged(nameof(CanSendRegistered));
        OnPropertyChanged(nameof(RegisteredOverLimit));
    }

    private void ApplyRegisteredFilter()
    {
        RegisteredVisible.Clear();
        foreach (var row in _registeredAll)
            if (CollectionInviteRules.MatchesFilter(RegisteredFilter, row.Name, row.Cpf, row.Email))
                RegisteredVisible.Add(row);
    }
}
