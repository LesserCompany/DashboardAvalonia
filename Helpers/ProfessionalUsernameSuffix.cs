using System;
using System.Linq;

namespace LesserDashboardClient.Helpers
{
    // Login do professional NOVO criado pelo dashboard = "{nome}@{company}" em minúsculas (ex.: joao@euphoria), para
    // ficar claro de qual empresa ele é e não colidir com logins de outras empresas. Mesmas regras do servidor
    // (PgService.NormalizeNewProfessionalUsername, RegisterProfessional_v2), que é quem decide; aqui elas servem para
    // mostrar na tela, enquanto a pessoa digita, o que pode e o que não pode. Cadastros antigos (ex.: "euphoria@joao",
    // com maiúsculas) continuam valendo: as regras só valem para cadastro novo.
    public static class ProfessionalUsernameSuffix
    {
        public const string Separator = "@";
        public const int MinLength = 4;
        public const int MaxLength = 30;   // mesmo valor de PgService.ProfessionalUsernameMaxLength

        // Caracteres aceitos no nome: letras sem acento, números, '.', '-', '_'.
        public static bool IsAllowed(char c) => char.IsAsciiLetterOrDigit(c) || c == '.' || c == '-' || c == '_';

        // Sufixo a partir do username da company, sem os caracteres que o username não aceita, em minúsculas.
        // Vazio se não sobrar nada.
        public static string FromCompany(string? companyUsername)
        {
            var clean = new string((companyUsername ?? string.Empty).Trim().Where(IsAllowed).ToArray()).ToLowerInvariant();
            return clean.Length == 0 ? string.Empty : Separator + clean;
        }

        // Company do usuário logado, a partir do resultado do Login: User.company (na company = o username dela);
        // company antiga com o campo vazio usa o próprio username. null = não dá para saber.
        public static string? CompanyFromLogin(string? company, string? userType, string? username)
        {
            if (!string.IsNullOrWhiteSpace(company))
                return company.Trim();
            if (userType == "companies" && !string.IsNullOrWhiteSpace(username))
                return username.Trim();
            return null;
        }

        // Junta o digitado e o sufixo, em minúsculas. Se a pessoa já digitou o sufixo, não repete.
        public static string Build(string suffix, string? typed)
        {
            var t = TypedPart(suffix, typed);
            return t.Length == 0 ? string.Empty : t + suffix;
        }

        // Parte escolhida pela pessoa, sem o sufixo e em minúsculas (é ela que passa pelas regras).
        public static string TypedPart(string suffix, string? typed)
        {
            var t = (typed ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(suffix) && t.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                t = t.Substring(0, t.Length - suffix.Length);
            return t.ToLowerInvariant();
        }

        // ---- Regras, uma a uma (a tela mostra cada uma marcada ou não) ----

        public static bool HasMinLength(string typedPart, int minLength = MinLength) => typedPart.Length >= minLength;

        public static bool HasMaxLength(string typedPart, int maxLength = MaxLength) => typedPart.Length <= maxLength;

        public static bool StartsWithLetterOrDigit(string typedPart) =>
            typedPart.Length > 0 && char.IsAsciiLetterOrDigit(typedPart[0]);

        public static bool HasOnlyAllowedCharacters(string typedPart) => typedPart.All(IsAllowed);

        public static bool IsValidTypedPart(string typedPart, int minLength = MinLength) =>
            HasMinLength(typedPart, minLength) && HasMaxLength(typedPart) && StartsWithLetterOrDigit(typedPart) && HasOnlyAllowedCharacters(typedPart);

        // Caracteres digitados que não são aceitos, sem repetir, do jeito que aparecem na tela
        // (espaço vira "espaço"). Vazio se está tudo certo.
        public static string[] InvalidCharacters(string? typedPart) =>
            (typedPart ?? string.Empty).Where(c => !IsAllowed(c)).Distinct()
                .Select(c => c == ' ' ? "espaço" : c.ToString()).ToArray();
    }
}
