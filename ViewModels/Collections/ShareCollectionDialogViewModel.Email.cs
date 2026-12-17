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

/// <summary>Uma linha do resultado do envio por e-mail.</summary>
public sealed class CollectionInviteResultRow
{
    public string Recipient { get; init; } = string.Empty;
    public string StatusText { get; init; } = string.Empty;
    public bool IsSuccess { get; init; }
}

// Seção "Enviar por e-mail" da janela Compartilhar: avulso (só e-mails, quem vê coleções) e participante
// (CPF + nome + e-mail, cadastra o formando; só quem gerencia IDs). Rota v2 SendCollectionInvites; o
// ss-visualizer monta o link (com o domínio da empresa) e manda os e-mails.
public partial class ShareCollectionDialogViewModel
{
    public bool CanRegisterParticipants { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LooseValidCount), nameof(LooseSummaryText), nameof(HasLooseSummary), nameof(SendLooseButtonText), nameof(CanSendLoose))]
    private string looseEmailsText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSendParticipant), nameof(ParticipantEmailInvalid))]
    private string participantCpf = string.Empty;

    [ObservableProperty]
    private string participantName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSendParticipant), nameof(ParticipantEmailInvalid))]
    private string participantEmail = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSendLoose), nameof(CanSendParticipant))]
    private bool isSendingEmails;

    [ObservableProperty] private string emailProgressText = string.Empty;
    [ObservableProperty] private string emailErrorText = string.Empty;
    [ObservableProperty] private string emailResultsSummary = string.Empty;

    public ObservableCollection<CollectionInviteResultRow> EmailResults { get; } = new();
    public bool HasEmailResults => EmailResults.Count > 0;
    public bool HasEmailError => !string.IsNullOrEmpty(EmailErrorText);

    partial void OnEmailErrorTextChanged(string value) => OnPropertyChanged(nameof(HasEmailError));

    private CollectionInviteRules.ParsedEmails ParsedLoose => CollectionInviteRules.ParseEmails(LooseEmailsText);

    public int LooseValidCount => ParsedLoose.Valid.Count;

    public bool HasLooseSummary => !string.IsNullOrWhiteSpace(LooseEmailsText);

    public string LooseSummaryText
    {
        get
        {
            var p = ParsedLoose;
            var parts = new List<string> { string.Format(Loc.Tr("{0} valid"), p.Valid.Count) };
            if (p.Duplicates > 0)
                parts.Add(string.Format(Loc.Tr("{0} repeated"), p.Duplicates));
            if (p.Invalid.Count > 0)
                parts.Add(string.Format(Loc.Tr("{0} invalid ({1})"), p.Invalid.Count, string.Join(", ", p.Invalid.Take(3)) + (p.Invalid.Count > 3 ? "…" : "")));
            if (p.Valid.Count > SendCollectionInvitesRequest.MaxRecipients)
                parts.Add(string.Format(Loc.Tr("maximum {0} per send"), SendCollectionInvitesRequest.MaxRecipients));
            return string.Join(" · ", parts);
        }
    }

    public string SendLooseButtonText => string.Format(Loc.Tr("Send ({0})"), LooseValidCount);

    public bool CanSendLoose => !IsSendingEmails && LooseValidCount > 0 && LooseValidCount <= SendCollectionInvitesRequest.MaxRecipients;

    public bool ParticipantEmailInvalid => !string.IsNullOrWhiteSpace(ParticipantEmail) && !CollectionInviteRules.IsValidEmail(ParticipantEmail);

    public bool CanSendParticipant => CanRegisterParticipants && !IsSendingEmails
        && !string.IsNullOrWhiteSpace(ParticipantCpf) && !ParticipantEmailInvalid;

    [RelayCommand]
    private async Task SendLooseAsync()
    {
        if (!CanSendLoose)
            return;
        var emails = ParsedLoose.Valid;
        var recipients = emails.Select(e => new CollectionInviteRecipient { email = e }).ToList();
        var ok = await SendInBatchesAsync(SendCollectionInvitesRequest.KindLoose, recipients);
        if (ok)
            LooseEmailsText = string.Empty;
    }

    [RelayCommand]
    private async Task SendParticipantAsync()
    {
        if (!CanSendParticipant)
            return;
        var recipient = new CollectionInviteRecipient
        {
            cpf = ParticipantCpf.Trim(),
            name = string.IsNullOrWhiteSpace(ParticipantName) ? null : ParticipantName.Trim(),
            email = string.IsNullOrWhiteSpace(ParticipantEmail) ? null : ParticipantEmail.Trim()
        };
        var ok = await SendInBatchesAsync(SendCollectionInvitesRequest.KindParticipant, new List<CollectionInviteRecipient> { recipient });
        if (ok)
        {
            ParticipantCpf = string.Empty;
            ParticipantName = string.Empty;
            ParticipantEmail = string.Empty;
        }
    }

    /// <summary>Manda em lotes; para no primeiro erro do pedido inteiro. True quando todos os lotes foram aceitos.</summary>
    private async Task<bool> SendInBatchesAsync(string kind, IReadOnlyList<CollectionInviteRecipient> recipients)
    {
        var lfc = GlobalAppStateViewModel.lfc;
        if (lfc == null || recipients.Count == 0)
            return false;

        IsSendingEmails = true;
        EmailErrorText = string.Empty;
        EmailResults.Clear();
        OnPropertyChanged(nameof(HasEmailResults));
        int done = 0, sent = 0, notSent = 0;
        try
        {
            foreach (var batch in CollectionInviteRules.Batches(recipients))
            {
                EmailProgressText = string.Format(Loc.Tr("Sending {0} of {1}…"), done + batch.Count, recipients.Count);
                var request = new SendCollectionInvitesRequest { classCode = _classCode, kind = kind, recipients = batch.ToList() };

                SharedClientSide.ServerInteraction.Users.UserResult<SendCollectionInvitesResult>? r;
                try
                {
                    r = await lfc.SendCollectionInvites(request);
                }
                catch (Exception ex)
                {
                    EmailErrorText = Loc.Tr("Invite error SERVICE_UNREACHABLE") + " (" + ex.Message + ")";
                    return false;
                }

                if (r == null || r.success != true || r.Content == null)
                {
                    var key = CollectionInviteRules.ErrorKey(r?.errorCode);
                    EmailErrorText = key != null ? Loc.Tr(key) : (string.IsNullOrWhiteSpace(r?.message) ? Loc.Tr("Invite error unknown") : r!.message);
                    if (done > 0)
                        EmailErrorText += " " + string.Format(Loc.Tr("The first {0} were processed."), done);
                    return false;
                }

                foreach (var item in r.Content.results ?? new List<CollectionInviteRecipientResult>())
                {
                    var source = item.index >= 0 && item.index < batch.Count ? batch[item.index] : null;
                    var who = FirstNonEmpty(item.email, source?.email, item.cpf, source?.cpf);
                    var success = CollectionInviteRules.IsSuccess(item.status);
                    if (item.status == "SENT") sent++; else notSent++;
                    EmailResults.Add(new CollectionInviteResultRow
                    {
                        Recipient = who,
                        StatusText = Loc.Tr(CollectionInviteRules.StatusKey(item.status)),
                        IsSuccess = success
                    });
                }
                OnPropertyChanged(nameof(HasEmailResults));
                done += batch.Count;
            }
            return true;
        }
        finally
        {
            IsSendingEmails = false;
            EmailProgressText = string.Empty;
            EmailResultsSummary = EmailResults.Count == 0 ? string.Empty
                : string.Format(Loc.Tr("{0} sent · {1} not sent"), sent, notSent);
            // Atualiza "Já enviados" (e o aviso na aba "Já cadastrado") com o que acabou de sair.
            if (EmailResults.Count > 0)
                _ = LoadHistoryAsync();
        }
    }

    private static string FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? string.Empty;
}
