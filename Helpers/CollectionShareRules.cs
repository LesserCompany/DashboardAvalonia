namespace LesserDashboardClient.Helpers;

/// <summary>
/// Quando a coleção pode ser compartilhada (link e QR code do visualizador).
/// Tem acesso ao visualizador a coleção com venda de fotos ou com distribuição de fotos
/// (galeria inteligente e combos que a incluem).
/// </summary>
public static class CollectionShareRules
{
    /// <summary>Endereço padrão do visualizador, usado quando a empresa não escolhe um domínio próprio.</summary>
    public const string DefaultViewerBaseUrl = "https://visualizador.letspic.com.br";

    public static bool HasViewerAccess(bool? enablePhotosSales, bool? photosDistribution) =>
        enablePhotosSales == true || photosDistribution == true;

    public static bool CanShare(bool? enablePhotosSales, bool? photosDistribution, string? classCode) =>
        HasViewerAccess(enablePhotosSales, photosDistribution) && !string.IsNullOrWhiteSpace(classCode);
}
