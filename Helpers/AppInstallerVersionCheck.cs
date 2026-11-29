using System;
using Newtonsoft.Json.Linq;

namespace LesserDashboardClient.Helpers;

/// <summary>
/// Compara o AppInstaller instalado na máquina com o publicado, para a tela "Reinstale em 3 passos"
/// (UpdateInstructionsPolicy) só abrir para quem está com o instalador obsoleto.
/// - Instalado: o Inno Setup (AppInstaller/innusetup_config.iss, AppId abaixo) grava AppVersion = MyAppVersion como
///   DisplayVersion na entrada de desinstalação "{AppId}_is1". Sem entrada = instalador web antigo (não é Inno).
/// - Publicado: JSON público no bucket (PublishedVersionUrl), ex.: {"version":"3.0"}.
/// </summary>
public static class AppInstallerVersionCheck
{
    /// <summary>AppId do innusetup_config.iss (lá escrito com "{{", que o Inno lê como "{").</summary>
    public const string InnoAppId = "{A9243311-C829-47EC-9B79-A916D249D165}";

    /// <summary>Nome da chave em ...\CurrentVersion\Uninstall que o Inno Setup cria.</summary>
    public const string UninstallKeyName = InnoAppId + "_is1";

    /// <summary>Versão publicada do instalador. Atualizar ao publicar um instalador novo (mesmo valor do MyAppVersion).</summary>
    public const string PublishedVersionUrl = "https://storage.googleapis.com/letspic-branding/apps/AppInstaller/InstallerVersion.json";

    /// <summary>
    /// true = obsoleto (mostrar o aviso); false = em dia; null = não dá para saber (versão publicada ausente ou
    /// inválida): na dúvida o aviso não abre.
    /// Sem versão instalada (instalador web antigo, sem entrada do Inno) conta como obsoleto.
    /// </summary>
    public static bool? IsObsolete(string? installedVersion, string? publishedVersion)
    {
        if (!TryParse(publishedVersion, out var published))
            return null;
        if (!TryParse(installedVersion, out var installed))
            return true;
        return installed < published;
    }

    /// <summary>"3" vira 3.0; aceita "3.0", "3.0.1", "v3.0" e espaços. Componentes ausentes contam como 0.</summary>
    public static bool TryParse(string? value, out Version version)
    {
        version = new Version(0, 0);
        var v = (value ?? string.Empty).Trim().TrimStart('v', 'V');
        if (v.Length == 0)
            return false;
        if (!v.Contains('.'))
            v += ".0";
        if (!Version.TryParse(v, out var parsed))
            return false;
        version = new Version(parsed.Major, parsed.Minor, Math.Max(parsed.Build, 0), Math.Max(parsed.Revision, 0));
        return true;
    }

    /// <summary>Lê o campo "version" do JSON publicado; null se o JSON for inválido ou não tiver o campo.</summary>
    public static string? ParsePublishedVersion(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            var token = JObject.Parse(json)["version"];
            // Número ("version": 3.1) formatado sem cultura: em pt-BR o ToString() daria "3,1".
            var value = token switch
            {
                null => null,
                JValue v when v.Type == JTokenType.String => v.Value<string>(),
                JValue v => System.Convert.ToString(v.Value, System.Globalization.CultureInfo.InvariantCulture),
                _ => null
            };
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }
        catch
        {
            return null;
        }
    }
}
