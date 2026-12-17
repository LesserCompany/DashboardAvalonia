using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;

namespace LesserDashboardClient.Helpers;

/// <summary>
/// Preferência local do endereço do link de compartilhar a coleção, por empresa (ex.: b2rub, que tem vários
/// domínios, abre a janela já com o último escolhido). Guarda o host ("rubfotos.com.br" ou
/// "visualizador.letspic.com.br") em Documentos\Separacao\app\share-link-preferences.json, separado do
/// settings.json, que é mesclado com outros apps. Falha de leitura ou gravação só perde a preferência.
/// </summary>
public class ShareLinkPreferenceStore
{
    public static string DefaultFilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Separacao", "app", "share-link-preferences.json");

    private readonly string _filePath;

    public ShareLinkPreferenceStore(string? filePath = null)
    {
        _filePath = filePath ?? DefaultFilePath;
    }

    public string? GetPreferredHost(string? company)
    {
        if (string.IsNullOrWhiteSpace(company))
            return null;
        return Read().TryGetValue(Key(company), out var host) ? host : null;
    }

    public void SetPreferredHost(string? company, string? host)
    {
        if (string.IsNullOrWhiteSpace(company) || string.IsNullOrWhiteSpace(host))
            return;
        try
        {
            var all = Read();
            if (all.TryGetValue(Key(company), out var current) && string.Equals(current, host, StringComparison.OrdinalIgnoreCase))
                return;
            all[Key(company)] = host.Trim();

            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            var tmp = _filePath + ".tmp";
            File.WriteAllText(tmp, JsonConvert.SerializeObject(all, Formatting.Indented));
            File.Move(tmp, _filePath, overwrite: true);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"ShareLinkPreferenceStore: não gravou a preferência: {ex.Message}");
        }
    }

    /// <summary>Posição do host preferido na lista; 0 (visualizador padrão) quando não há preferência ou ela sumiu.</summary>
    public static int PreferredIndex(IReadOnlyList<string> hosts, string? preferredHost)
    {
        if (!string.IsNullOrWhiteSpace(preferredHost))
            for (var i = 0; i < hosts.Count; i++)
                if (string.Equals(hosts[i], preferredHost.Trim(), StringComparison.OrdinalIgnoreCase))
                    return i;
        return 0;
    }

    private static string Key(string company) => company.Trim().ToLowerInvariant();

    private Dictionary<string, string> Read()
    {
        try
        {
            if (File.Exists(_filePath))
            {
                var parsed = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(_filePath));
                if (parsed != null)
                    return new Dictionary<string, string>(parsed, StringComparer.OrdinalIgnoreCase);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"ShareLinkPreferenceStore: arquivo ilegível, ignorado: {ex.Message}");
        }
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }
}
