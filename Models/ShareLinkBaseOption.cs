namespace LesserDashboardClient.Models;

/// <summary>
/// Opção de base/domínio para montar o link de compartilhamento da coleção.
/// </summary>
public class ShareLinkBaseOption
{
    /// <summary>Domínio personalizado; null = visualizador.letspic.com.br.</summary>
    public string? CustomDomain { get; init; }

    /// <summary>Host da opção (ex.: rubfotos.com.br); é o que fica salvo como preferência.</summary>
    public string DisplayHost { get; init; } = string.Empty;

    public string DisplayLabel { get; init; } = string.Empty;

    public override string ToString() => DisplayLabel;
}
