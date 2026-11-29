using System;
using System.Net.Http;
using System.Threading.Tasks;
using LesserDashboardClient.Helpers;
using Microsoft.Win32;
using SharedClientSide.Helpers;
using SharedClientSide.ServerInteraction;

namespace LesserDashboardClient.Services;

/// <summary>
/// Versões do AppInstaller para a checagem de instalador obsoleto (Helpers/AppInstallerVersionCheck):
/// a instalada (registro do Windows, entrada de desinstalação do Inno Setup) e a publicada (installerVersion do
/// VersioningParams.json do AppInstaller na pasta de apps do ambiente do usuário).
/// </summary>
public static class AppInstallerVersionService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

    /// <summary>
    /// DisplayVersion da entrada "{AppId}_is1". O Inno instala em modo 32 bits (sem ArchitecturesInstallIn64BitMode),
    /// por isso a chave costuma estar em WOW6432Node; com "instalar só para mim" (PrivilegesRequiredOverridesAllowed)
    /// fica em HKCU. Procura nas quatro combinações. null = não instalado pelo Inno (instalador web antigo).
    /// </summary>
    public static string? GetInstalledVersion()
    {
        const string uninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + AppInstallerVersionCheck.UninstallKeyName;
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        {
            foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                    using var key = baseKey.OpenSubKey(uninstallPath);
                    if (key?.GetValue("DisplayVersion") is string version && !string.IsNullOrWhiteSpace(version))
                        return version.Trim();
                }
                catch (Exception ex)
                {
                    AppInstaller.MsixLog($"AppInstallerVersion: ler registro {hive}/{view} falhou: {ex.Message}");
                }
            }
        }
        return null;
    }

    /// <summary>
    /// installerVersion publicado no ambiente do usuário. A pasta de apps vem do GetTargetEnvironment, igual aos outros
    /// apps (SharedClientSide AppInstaller.ResolveAppsFolderUrl); sem resposta do servidor, a de produção.
    /// null se não der para ler.
    /// </summary>
    public static async Task<string?> GetPublishedVersionAsync()
    {
        try
        {
            await LesserFunctionClient.WaitUntilTargetEnvironmentResolvedAsync(null).ConfigureAwait(false);
            var env = LesserFunctionClient.GetCachedTargetEnvironment();
            var appsFolder = AppInstaller.ResolveAppsFolderUrl(env?.AppsDownloadBaseUrl, env?.FolderDownloadApps);

            // Sem cache: o bucket pode servir versão antiga por até 1 h com o cache público padrão.
            var url = AppInstallerVersionCheck.VersioningParamsUrl(appsFolder) + "?t=" + DateTime.UtcNow.Ticks;
            var json = await Http.GetStringAsync(url).ConfigureAwait(false);
            return AppInstallerVersionCheck.ParsePublishedVersion(json);
        }
        catch (Exception ex)
        {
            AppInstaller.MsixLog($"AppInstallerVersion: ler versão publicada falhou: {ex.Message}");
            return null;
        }
    }

    /// <summary>true = obsoleto, false = em dia, null = não deu para saber (ver AppInstallerVersionCheck.IsObsolete).</summary>
    public static async Task<(bool? obsolete, string? installed, string? published)> CheckAsync()
    {
        var installed = GetInstalledVersion();
        var published = await GetPublishedVersionAsync().ConfigureAwait(false);
        return (AppInstallerVersionCheck.IsObsolete(installed, published), installed, published);
    }
}
