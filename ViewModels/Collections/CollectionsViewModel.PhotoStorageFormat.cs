using System;
using System.Linq;
using System.Threading.Tasks;
using SharedClientSide.ServerInteraction;

namespace LesserDashboardClient.ViewModels.Collections;

// Formato em que o Uploader grava as fotos da coleção. Não há escolha para o usuário: coleção NOVA é sempre WebP
// (gravado no servidor por SetCollectionPhotoStorageFormat_v2 logo depois de a coleção ser criada); coleção que já
// existe mantém o formato que tem (as coleções JPEG antigas continuam recebendo JPEG).
// Todo envio pelo Uploader lê o formato do servidor (PreparePhotoStorageFormatForUploadAsync): o formulário monta a
// coleção do zero e não traz o campo.
public partial class CollectionsViewModel
{
    // Definido em SubmitCollectionAsync antes de gravar: true = o código não existia em nenhuma lista (coleção nova).
    private bool _formIsNewCollection;

    // Coleção nova: grava WebP no servidor. Coleção que já existe: não grava nada. false = falhou (já avisou).
    private async Task<bool> ApplyNewCollectionPhotoStorageFormatAsync(string classCode)
    {
        if (!_formIsNewCollection)
            return true;

        const string format = ProfessionalTask.PHOTO_STORAGE_FORMAT_WEBP;
        try
        {
            var r = await GlobalAppStateViewModel.lfc.SetCollectionPhotoStorageFormat(classCode, format);
            if (r?.success == true)
                return true;
            GlobalAppStateViewModel.Instance.ShowDialogOk("Não foi possível gravar o formato das fotos (" + format + "): " + (r?.message ?? "sem resposta do servidor"));
        }
        catch (Exception e)
        {
            GlobalAppStateViewModel.Instance.ShowDialogOk("Não foi possível gravar o formato das fotos (" + format + "): " + e.Message);
        }
        return false;
    }

    // Antes de abrir o Uploader: grava o formato da coleção nova e copia para pt o formato salvo no servidor, que é o
    // que o Uploader usa. false = não abrir o Uploader (o formato da coleção nova não foi gravado).
    private async Task<bool> PreparePhotoStorageFormatForUploadAsync(ProfessionalTask pt)
    {
        try
        {
            if (!await ApplyNewCollectionPhotoStorageFormatAsync(pt.classCode))
                return false;

            try
            {
                var server = await GlobalAppStateViewModel.lfc.GetProfessionalTask(pt.classCode);
                pt.PhotoStorageFormat = server?.PhotoStorageFormat;
            }
            catch
            {
                // Sem resposta: coleção nova acabou de ser gravada como WebP; a que já existia fica com o formato da lista.
                pt.PhotoStorageFormat = _formIsNewCollection
                    ? ProfessionalTask.PHOTO_STORAGE_FORMAT_WEBP
                    : FindCollectionInAnyList(pt.classCode)?.PhotoStorageFormat;
            }

            // Mantém a lista em dia (o próximo envio lê dela quando o servidor não responde).
            foreach (var c in CollectionsList.Where(c => c.classCode == pt.classCode && !ReferenceEquals(c, pt)))
                c.PhotoStorageFormat = pt.PhotoStorageFormat;
            return true;
        }
        finally
        {
            _formIsNewCollection = false;
        }
    }
}
