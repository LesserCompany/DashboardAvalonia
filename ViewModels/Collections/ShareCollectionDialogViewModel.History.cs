using CodingSeb.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LesserDashboardClient.Helpers;
using SharedClientSide.ServerInteraction.Users.Companies;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;

namespace LesserDashboardClient.ViewModels.Collections;

/// <summary>Uma linha da lista "Já enviados".</summary>
public sealed class CollectionInviteHistoryRow
{
    public string Recipient { get; init; } = string.Empty;
    public string StatusText { get; init; } = string.Empty;
    public bool IsSuccess { get; init; }
    public string Details { get; init; } = string.Empty;
}

// Lista "Já enviados" da janela Compartilhar: os e-mails já mandados na coleção (rota v2 ListCollectionInvites;
// o histórico fica no ss-visualizer). Carrega ao abrir e depois de cada envio. Enquanto a rota não existir lá
// (COLLECTION_INVITES_UNAVAILABLE), a seção fica escondida, sem erro na tela.
public partial class ShareCollectionDialogViewModel
{
    private readonly Dictionary<string, CollectionInviteHistoryItem> _historyByEmail = new(StringComparer.OrdinalIgnoreCase);

    public ObservableCollection<CollectionInviteHistoryRow> HistoryItems { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowHistoryEmpty))]
    private bool isHistoryAvailable;

    [ObservableProperty] private bool isLoadingHistory;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHistoryError))]
    private string historyErrorText = string.Empty;

    [ObservableProperty] private string historyTruncatedText = string.Empty;

    public bool HasHistoryError => !string.IsNullOrEmpty(HistoryErrorText);
    public bool ShowHistorySection => IsHistoryAvailable || HasHistoryError;
    public bool ShowHistoryEmpty => IsHistoryAvailable && HistoryItems.Count == 0;
    public bool HasHistoryItems => HistoryItems.Count > 0;
    public bool HasHistoryTruncated => !string.IsNullOrEmpty(HistoryTruncatedText);
    public string HistoryHeaderText => HistoryItems.Count > 0
        ? string.Format(Loc.Tr("Already sent ({0})"), HistoryItems.Count)
        : Loc.Tr("Already sent");

    partial void OnIsHistoryAvailableChanged(bool value) => OnPropertyChanged(nameof(ShowHistorySection));
    partial void OnHistoryErrorTextChanged(string value) => OnPropertyChanged(nameof(ShowHistorySection));
    partial void OnHistoryTruncatedTextChanged(string value) => OnPropertyChanged(nameof(HasHistoryTruncated));

    [RelayCommand]
    private async Task LoadHistoryAsync()
    {
        var lfc = GlobalAppStateViewModel.lfc;
        if (lfc == null || IsLoadingHistory)
            return;

        IsLoadingHistory = true;
        try
        {
            var r = await lfc.ListCollectionInvites(_classCode);
            if (r == null || r.success != true || r.Content == null)
            {
                if (CollectionInviteRules.HidesHistory(r?.errorCode))
                {
                    IsHistoryAvailable = false;
                    HistoryErrorText = string.Empty;
                }
                else
                {
                    var key = CollectionInviteRules.ErrorKey(r?.errorCode);
                    HistoryErrorText = Loc.Tr("Could not load the sent emails.") + " "
                        + (key != null ? Loc.Tr(key) : (r?.message ?? string.Empty));
                }
                return;
            }

            HistoryErrorText = string.Empty;
            FillHistory(r.Content);
            IsHistoryAvailable = true;
        }
        catch (Exception ex)
        {
            // Falha de rede: só mostra erro se a lista já apareceu antes (com a rota no ar).
            if (IsHistoryAvailable)
                HistoryErrorText = Loc.Tr("Could not load the sent emails.") + " (" + ex.Message + ")";
        }
        finally
        {
            IsLoadingHistory = false;
        }
    }

    private void FillHistory(ListCollectionInvitesResult content)
    {
        var items = (content.invites ?? new List<CollectionInviteHistoryItem>())
            .Where(i => i != null && !string.IsNullOrWhiteSpace(i.email))
            .OrderByDescending(i => i.lastSentAt ?? i.createdAt ?? DateTimeOffset.MinValue)
            .ToList();

        HistoryItems.Clear();
        _historyByEmail.Clear();
        foreach (var item in items)
        {
            _historyByEmail[item.email.Trim()] = item;
            HistoryItems.Add(new CollectionInviteHistoryRow
            {
                Recipient = string.IsNullOrWhiteSpace(item.name) ? item.email : $"{item.name} · {item.email}",
                StatusText = Loc.Tr(CollectionInviteRules.HistoryStatusKey(item.status, item.unsubscribedAt)),
                IsSuccess = item.unsubscribedAt == null && CollectionInviteRules.IsSuccess(item.status),
                Details = HistoryDetails(item)
            });
        }

        int total = content.total ?? items.Count;
        HistoryTruncatedText = total > items.Count
            ? string.Format(Loc.Tr("Showing the {0} most recent of {1}."), items.Count, total)
            : string.Empty;

        OnPropertyChanged(nameof(HasHistoryItems));
        OnPropertyChanged(nameof(ShowHistoryEmpty));
        OnPropertyChanged(nameof(HistoryHeaderText));
        ApplyHistoryToRegistered();
    }

    private static string HistoryDetails(CollectionInviteHistoryItem item)
    {
        var parts = new List<string>
        {
            item.sendCount == 1 ? Loc.Tr("1 send") : string.Format(Loc.Tr("{0} sends"), item.sendCount)
        };
        var last = item.lastSentAt ?? item.createdAt;
        if (last.HasValue)
            parts.Add(string.Format(Loc.Tr("last on {0}"), last.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm")));
        if (!string.IsNullOrWhiteSpace(item.sentBy))
            parts.Add(string.Format(Loc.Tr("by {0}"), item.sentBy));
        return string.Join(" · ", parts);
    }

    /// <summary>Na aba "Já cadastrado", marca quem já recebeu o link.</summary>
    private void ApplyHistoryToRegistered()
    {
        foreach (var row in _registeredAll)
        {
            if (row.HasEmail && _historyByEmail.TryGetValue(row.Email.Trim(), out var item))
            {
                var last = item.lastSentAt ?? item.createdAt;
                row.SentInfo = last.HasValue
                    ? string.Format(Loc.Tr("Already sent on {0}"), last.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm"))
                    : Loc.Tr("Already sent");
            }
            else
            {
                row.SentInfo = string.Empty;
            }
        }
    }
}
