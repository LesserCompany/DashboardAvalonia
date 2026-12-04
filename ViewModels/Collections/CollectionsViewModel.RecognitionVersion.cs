using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using LesserDashboardClient.Helpers;

namespace LesserDashboardClient.ViewModels.Collections;

// Versão do reconhecimento facial da coleção (1.0 / 2.0 / 3.0). Escolha escondida: Ctrl+Shift+Y nos formulários de
// coleção nova (NewCollection e NewCollectionPreConfigured) mostra o seletor, para testar o 3.0 (pesos finetuned) em
// alpha sem mudar nada para os outros usuários. Sem o atalho, vale CollectionRecognitionVersion.Current.
// Só coleção NOVA recebe a versão escolhida. Coleção que já existe mantém a versão que tem: os vetores dos rostos de
// cada versão são incompatíveis entre si, e trocar a versão no meio misturaria os dois na mesma coleção.
public partial class CollectionsViewModel
{
    public static IReadOnlyList<string> RecognitionVersionOptions => CollectionRecognitionVersion.Options;

    [ObservableProperty] private bool isFormRecognitionVersionOptionVisible;
    [ObservableProperty] private string formRecognitionVersion = CollectionRecognitionVersion.Current;

    public void ToggleFormRecognitionVersionOption()
        => IsFormRecognitionVersionOptionVisible = !IsFormRecognitionVersionOptionVisible;

    // Chamado ao abrir um formulário de coleção nova: esconde o seletor e volta ao padrão.
    private void ResetFormRecognitionVersion()
    {
        IsFormRecognitionVersionOptionVisible = false;
        FormRecognitionVersion = CollectionRecognitionVersion.Current;
    }

    // Versão gravada no envio do formulário (regra em CollectionRecognitionVersion.ForSubmit).
    private string RecognitionVersionForSubmit(string classCode)
        => CollectionRecognitionVersion.ForSubmit(_formIsNewCollection, FormRecognitionVersion, FindCollectionInAnyList(classCode)?.RecognitionVersion);
}
