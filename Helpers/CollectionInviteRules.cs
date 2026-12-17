using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace LesserDashboardClient.Helpers;

/// <summary>
/// Envio do link da coleção por e-mail (janela Compartilhar): leitura dos e-mails colados, lotes e textos de status.
/// O ss-visualizer manda os e-mails um por vez; lotes pequenos mantêm cada chamada longe do limite de 100 s do
/// balanceador.
/// </summary>
public static class CollectionInviteRules
{
    public const int BatchSize = 10;

    private static readonly Regex EmailRegex = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly char[] Separators = { ',', ';', '\n', '\r', '\t', ' ' };

    public sealed record ParsedEmails(IReadOnlyList<string> Valid, IReadOnlyList<string> Invalid, int Duplicates);

    /// <summary>
    /// E-mails separados por vírgula, ponto e vírgula, espaço ou quebra de linha (coluna colada do Excel).
    /// Repetidos contam uma vez (sem diferenciar maiúsculas); a ordem do primeiro aparecimento é mantida.
    /// </summary>
    public static ParsedEmails ParseEmails(string? text)
    {
        var valid = new List<string>();
        var invalid = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int duplicates = 0;
        foreach (var raw in (text ?? string.Empty).Split(Separators, StringSplitOptions.RemoveEmptyEntries))
        {
            var email = raw.Trim().Trim('<', '>', '"', '\'');
            if (email.Length == 0)
                continue;
            if (!seen.Add(email))
            {
                duplicates++;
                continue;
            }
            if (IsValidEmail(email))
                valid.Add(email);
            else
                invalid.Add(email);
        }
        return new ParsedEmails(valid, invalid, duplicates);
    }

    /// <summary>
    /// E-mails válidos e sem repetição (sem diferenciar maiúsculas), na ordem do primeiro aparecimento:
    /// os participantes já cadastrados podem compartilhar o mesmo e-mail.
    /// </summary>
    public static List<string> DistinctValidEmails(IEnumerable<string?> emails)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var raw in emails)
        {
            var email = raw?.Trim();
            if (IsValidEmail(email) && seen.Add(email!))
                result.Add(email!);
        }
        return result;
    }

    /// <summary>
    /// Filtro da lista de participantes cadastrados: o texto aparece em algum campo (sem diferenciar
    /// maiúsculas) ou, só com os dígitos, no CPF ("123.456" acha "12345678900").
    /// </summary>
    public static bool MatchesFilter(string? filter, string? name, string? cpf, string? email)
    {
        var f = filter?.Trim();
        if (string.IsNullOrEmpty(f))
            return true;
        foreach (var field in new[] { name, cpf, email })
            if (!string.IsNullOrEmpty(field) && field.Contains(f, StringComparison.OrdinalIgnoreCase))
                return true;
        var digits = new string(f.Where(char.IsDigit).ToArray());
        if (digits.Length == 0 || string.IsNullOrEmpty(cpf))
            return false;
        return new string(cpf.Where(char.IsDigit).ToArray()).Contains(digits, StringComparison.Ordinal);
    }

    public static bool IsValidEmail(string? email) => !string.IsNullOrWhiteSpace(email) && EmailRegex.IsMatch(email.Trim());

    public static IEnumerable<IReadOnlyList<T>> Batches<T>(IReadOnlyList<T> items, int size = BatchSize)
    {
        for (int i = 0; i < items.Count; i += size)
            yield return items.Skip(i).Take(size).ToList();
    }

    /// <summary>Chave de tradução (en-US) do status de um destinatário.</summary>
    public static string StatusKey(string? status) => status switch
    {
        "SENT" => "Invite status SENT",
        "FAILED" => "Invite status FAILED",
        "SKIPPED_UNSUBSCRIBED" => "Invite status SKIPPED_UNSUBSCRIBED",
        "SKIPPED_WAIT" => "Invite status SKIPPED_WAIT",
        "SKIPPED_MAX" => "Invite status SKIPPED_MAX",
        "INVALID_EMAIL" => "Invite status INVALID_EMAIL",
        "DUPLICATE" => "Invite status DUPLICATE",
        "REGISTERED" => "Invite status REGISTERED",
        "EMAIL_DIFFERS_FROM_REGISTERED" => "Invite status EMAIL_DIFFERS_FROM_REGISTERED",
        _ => "Invite status unknown"
    };

    /// <summary>Texto da situação no histórico: o descadastro vale mais que o status do último envio.</summary>
    public static string HistoryStatusKey(string? status, DateTimeOffset? unsubscribedAt) =>
        unsubscribedAt.HasValue ? "Invite history unsubscribed" : StatusKey(status);

    /// <summary>
    /// A lista de envios some da tela (em vez de mostrar erro) enquanto a rota não existe no ss-visualizer
    /// ou o nosso serviço não está liberado lá.
    /// </summary>
    public static bool HidesHistory(string? errorCode) => errorCode is "COLLECTION_INVITES_UNAVAILABLE" or "SERVICE_UNAUTHORIZED";

    public static bool IsSuccess(string? status) => status is "SENT" or "REGISTERED";

    /// <summary>Chave de tradução do erro do pedido inteiro; null = usar a mensagem do servidor.</summary>
    public static string? ErrorKey(string? errorCode) => errorCode switch
    {
        "TOO_MANY_RECIPIENTS" => "Invite error TOO_MANY_RECIPIENTS",
        "MISSING_CPF" => "Invite error MISSING_CPF",
        "COLLECTION_NOT_FOUND" => "Invite error COLLECTION_NOT_FOUND",
        "COMPANY_BLOCKED" => "Invite error COMPANY_BLOCKED",
        "FORBIDDEN" => "Invite error FORBIDDEN",
        "COLLECTION_INVITES_UNAVAILABLE" => "Invite error UNAVAILABLE",
        "SERVICE_UNAUTHORIZED" => "Invite error UNAVAILABLE",
        "STORAGE_ERROR" => "Invite error UNAVAILABLE",
        "SERVICE_UNREACHABLE" => "Invite error SERVICE_UNREACHABLE",
        _ => null
    };
}
