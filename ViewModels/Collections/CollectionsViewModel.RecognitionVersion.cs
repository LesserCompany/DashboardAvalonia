using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using LesserDashboardClient.Helpers;

namespace LesserDashboardClient.ViewModels.Collections;

// Versão do reconhecimento facial da coleção (1.0 / 2.0 / 3.0), nos formulários de coleção nova (NewCollection e
// NewCollectionPreConfigured). O seletor fica sempre visível, mas travado no padrão (CollectionRecognitionVersion.Current,
// "3.0" desde 2026-12-15). Ctrl+Shift+Y com o formulário aberto destrava/trava o seletor; ao abrir outro formulário ele volta
// a ficar travado.
// Só coleção NOVA recebe a versão escolhida. Coleção que já existe mantém a versão que tem: os vetores dos rostos de
// cada versão são incompatíveis entre si, e trocar a versão no meio misturaria os dois na mesma coleção.
public partial class CollectionsViewModel
{
    public static IReadOnlyList<string> RecognitionVersionOptions => CollectionRecognitionVersion.Options;

    [ObservableProperty] private string formRecognitionVersion = CollectionRecognitionVersion.Current;

    // false = o formulário mostra uma coleção que já existe: o seletor só exibe a versão dela.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeFormRecognitionVersion))]
    private bool isFormRecognitionVersionEditable = true;

    // true só depois de Ctrl+Shift+Y no formulário de coleção nova.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeFormRecognitionVersion))]
    private bool isFormRecognitionVersionUnlocked;

    // O seletor só aceita troca em coleção nova e destravada com Ctrl+Shift+Y.
    public bool CanChangeFormRecognitionVersion => IsFormRecognitionVersionEditable && IsFormRecognitionVersionUnlocked;

    // Ctrl+Shift+Y nos formulários de coleção nova (ver NewCollection.axaml.cs e NewCollectionPreConfigured.axaml.cs).
    public void ToggleFormRecognitionVersionLock()
    {
        if (IsFormRecognitionVersionEditable)
            IsFormRecognitionVersionUnlocked = !IsFormRecognitionVersionUnlocked;
    }

    // Chamado ao abrir um formulário de coleção nova: volta ao padrão, travado.
    private void ResetFormRecognitionVersion()
    {
        FormRecognitionVersion = CollectionRecognitionVersion.Current;
        IsFormRecognitionVersionEditable = true;
        IsFormRecognitionVersionUnlocked = false;
    }

    // Chamado ao abrir o formulário com uma coleção que já existe (ver/reenviar): o seletor mostra a versão dela,
    // sem permitir trocar.
    private void ShowFormRecognitionVersionOf(string? existingVersion)
    {
        FormRecognitionVersion = CollectionRecognitionVersion.ForSubmit(false, null, existingVersion);
        IsFormRecognitionVersionEditable = false;
        IsFormRecognitionVersionUnlocked = false;
    }

    // Versão gravada no envio do formulário (regra em CollectionRecognitionVersion.ForSubmit).
    private string RecognitionVersionForSubmit(string classCode)
        => CollectionRecognitionVersion.ForSubmit(_formIsNewCollection, FormRecognitionVersion, FindCollectionInAnyList(classCode)?.RecognitionVersion);
}
