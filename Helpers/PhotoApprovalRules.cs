namespace LesserDashboardClient.Helpers;

/// <summary>
/// Opção "Formando precisa de aprovação para ver as fotos desta turma". O servidor guarda o contrário dela
/// (GraduatesCanViewAllPhotosFromThisClassCode, "pode ver todas as fotos"), então a inversão mora só aqui.
/// Só existe quando a coleção libera as fotos para qualquer pessoa (AllowCPFsToSeeAllPhotos, modo híbrido); não
/// depende da venda de fotos.
/// Nulo quer dizer "ninguém escolheu".
/// </summary>
public static class PhotoApprovalRules
{
    public static bool RequiresApproval(bool? canViewAll) => canViewAll == false;

    public static bool CanViewAll(bool? requiresApproval) => requiresApproval != true;

    /// <summary>Valor inicial ao liberar as fotos para qualquer pessoa: nasce sem exigir aprovação.</summary>
    public static bool? CollectionDefault(bool openToEveryone, bool? current) =>
        openToEveryone ? current ?? true : null;

    /// <summary>
    /// Nulo continua nulo: salvar sem mexer na opção não pode mudar quem vê as fotos. Com a opção escondida vai o
    /// valor já salvo, porque o servidor copia até os campos vazios por cima.
    /// </summary>
    public static bool? CollectionToSave(bool openToEveryone, bool? current, bool? stored) =>
        openToEveryone ? current : stored;

    /// <summary>
    /// Marca de um formando ("Só vê as próprias fotos"): não é aprovação, só tira dele a aba com as fotos da turma.
    /// Nunca copia a da coleção: copiada, deixaria o formando preso às próprias fotos depois que a empresa
    /// desmarcasse a opção da turma. Nulo não altera a marca que já está no servidor.
    /// </summary>
    public static bool? GraduateToSave(bool openToEveryone, bool? graduate) => openToEveryone ? graduate : null;
}
