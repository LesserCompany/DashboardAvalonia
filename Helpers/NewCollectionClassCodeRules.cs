namespace LesserDashboardClient.Helpers;

/// <summary>
/// Regras do ID (classCode) de uma coleção NOVA, além do conjunto de caracteres de RegexHelper.RegexToClassCode.
/// "/" e "\\" viram separadores de pasta no caminho dos arquivos no bucket ({company}/{classCode}/...) e já
/// quebraram a finalização do upload direto (hbformaturas, "ECE135-16/12/2026", 17/12/2026).
/// Coleções antigas que já têm esses caracteres continuam funcionando: a regra só vale na criação.
/// </summary>
public static class NewCollectionClassCodeRules
{
    public static readonly char[] ForbiddenChars = { '/', '\\' };

    public static bool IsForbiddenChar(char c) => System.Array.IndexOf(ForbiddenChars, c) >= 0;

    public static bool HasForbiddenChar(string? classCode) =>
        !string.IsNullOrEmpty(classCode) && classCode.IndexOfAny(ForbiddenChars) >= 0;
}
