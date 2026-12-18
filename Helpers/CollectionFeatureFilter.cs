namespace LesserDashboardClient.Helpers;

/// <summary>
/// Filtros por recurso na lista de coleções (HD, tratamento parcial, tratamento completo, venda de fotos).
/// Com mais de um marcado, a coleção precisa ter todos; nenhum marcado não filtra nada.
/// </summary>
public readonly record struct CollectionFeatureFilter(bool Hd, bool PartialTreatment, bool FullTreatment, bool PhotoSales)
{
    public bool IsActive => Hd || PartialTreatment || FullTreatment || PhotoSales;

    public bool Matches(bool uploadHd, bool hasPartialTreatment, bool autoTreatment, bool photoSales) =>
        (!Hd || uploadHd)
        && (!PartialTreatment || hasPartialTreatment)
        && (!FullTreatment || autoTreatment)
        && (!PhotoSales || photoSales);
}
