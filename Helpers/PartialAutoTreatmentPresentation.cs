using System;

namespace LesserDashboardClient.Helpers;

/// <summary>
/// Regras de exibição do tratamento parcial (redesign de 2026-12-17): em que etapa está cada pedido, quanto já foi
/// tratado e quantas fotos o cliente deixa de pagar. Sem Avalonia nem tradução, para dar para testar.
/// </summary>
public static class PartialAutoTreatmentPresentation
{
    /// <summary>Etapa de um pedido (lote) mostrada ao cliente.</summary>
    public enum BatchStage
    {
        /// <summary>Na fila, nenhuma foto tratada ainda.</summary>
        Waiting,
        /// <summary>Parte das fotos já tratada.</summary>
        Treating,
        /// <summary>Todas as fotos do pedido tratadas.</summary>
        Done,
        /// <summary>Não chegou à fila (falha ao enfileirar ou processo interrompido).</summary>
        Failed,
        /// <summary>Refeito sem foto nova: nada foi para a fila nem foi cobrado.</summary>
        NotQueued,
    }

    // Status do servidor: Pending, Queued, EnqueueFailed, Superseded.
    public static BatchStage GetBatchStage(string? status, int billablePhotos, int pendingPhotos)
    {
        switch (status)
        {
            case "Superseded":
                return BatchStage.NotQueued;
            case "EnqueueFailed":
            case "Pending":
                return BatchStage.Failed;
        }
        if (billablePhotos <= 0 || pendingPhotos <= 0)
            return BatchStage.Done;
        return pendingPhotos >= billablePhotos ? BatchStage.Waiting : BatchStage.Treating;
    }

    /// <summary>Fotos do pedido já tratadas.</summary>
    public static int TreatedInBatch(int billablePhotos, int pendingPhotos) =>
        Math.Clamp(billablePhotos - Math.Max(pendingPhotos, 0), 0, Math.Max(billablePhotos, 0));

    /// <summary>Percentual (0 a 100) do pedido já tratado.</summary>
    public static int BatchPercent(int billablePhotos, int pendingPhotos) =>
        billablePhotos <= 0 ? 100 : (int)Math.Round(100.0 * TreatedInBatch(billablePhotos, pendingPhotos) / billablePhotos);

    /// <summary>Fotos da seleção que ficam fora do lote e não são cobradas (já tratadas ou já pedidas).</summary>
    public static int PhotosNotCharged(int alreadyTreated, int alreadyRequested) =>
        Math.Max(alreadyTreated, 0) + Math.Max(alreadyRequested, 0);

    /// <summary>
    /// A coleção ainda não tem nenhum pedido nem foto tratada: o painel da coleção apresenta o recurso em vez do
    /// progresso.
    /// </summary>
    public static bool ShowIntroduction(int treatedPhotos, int requestedPhotos) =>
        treatedPhotos <= 0 && requestedPhotos <= 0;
}
