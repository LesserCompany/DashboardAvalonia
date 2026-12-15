using System.Collections.Generic;
using System.Linq;

namespace LesserDashboardClient.Helpers;

/// <summary>
/// Versão de reconhecimento facial enviada na criação/atualização de coleção.
///
/// Desde 2026-12-15 o padrão é "3.0" (V1 com os pesos finetuned do Lucas). Antes era "1.0" (fix de emergência de
/// 2026-09-22, porque o 2.0/deepface não fechou a calibração) e o servidor trocava para "3.0" por uma liberação
/// gradual (PgService.RecognitionV3Rollout), que sai do servidor junto com esta mudança: a partir daqui quem decide
/// a versão da coleção nova é o Dashboard.
/// </summary>
public static class CollectionRecognitionVersion
{
    public const string Current = "3.0";

    /// <summary>Versões do seletor nos formulários de coleção nova. O seletor fica visível, mas travado; Ctrl+Shift+Y destrava
    /// (ver CollectionsViewModel.RecognitionVersion.cs). "3.1" (2026-12-15) = serviço unificado face-unified (FaceNet e
    /// FaceRecognition numa chamada, porta 8089 nas VMs); vetores de FaceRecognition incompatíveis com os do 3.0/1.0.</summary>
    public static IReadOnlyList<string> Options { get; } = new[] { "1.0", "2.0", "3.0", "3.1" };

    /// <summary>Versão gravada no envio do formulário. Coleção nova: a escolhida (ou <see cref="Current"/> se inválida).
    /// Coleção que já existe: mantém a que tem, porque os vetores de cada versão são incompatíveis entre si e trocar
    /// no meio misturaria os dois na mesma coleção.</summary>
    public static string ForSubmit(bool isNewCollection, string? chosen, string? existingVersion)
    {
        if (isNewCollection)
            return chosen != null && Options.Contains(chosen) ? chosen : Current;
        return string.IsNullOrWhiteSpace(existingVersion) ? Current : existingVersion;
    }
}
