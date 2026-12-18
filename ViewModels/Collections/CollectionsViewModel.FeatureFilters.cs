using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LesserDashboardClient.Helpers;
using SharedClientSide.ServerInteraction;
using System;
using System.Collections.Generic;
using System.Linq;

namespace LesserDashboardClient.ViewModels.Collections;

// Filtros por recurso na lista de coleções (chips abaixo das abas): HD, tratamento parcial, tratamento completo e
// venda de fotos. Somam-se ao filtro de ID/separador em ApplyLocalFilterAllSources e valem nas três abas. Só
// filtram o que já foi carregado na lista.
public partial class CollectionsViewModel
{
    [ObservableProperty] private bool filterHd;
    [ObservableProperty] private bool filterPartialTreatment;
    [ObservableProperty] private bool filterFullTreatment;
    [ObservableProperty] private bool filterPhotoSales;
    [ObservableProperty] private bool showNoFeatureMatches;

    private CollectionFeatureFilter CurrentFeatureFilter =>
        new(FilterHd, FilterPartialTreatment, FilterFullTreatment, FilterPhotoSales);

    public bool HasActiveFeatureFilters => CurrentFeatureFilter.IsActive;

    partial void OnFilterHdChanged(bool value) => OnFeatureFilterChanged();
    partial void OnFilterPartialTreatmentChanged(bool value) => OnFeatureFilterChanged();
    partial void OnFilterFullTreatmentChanged(bool value) => OnFeatureFilterChanged();
    partial void OnFilterPhotoSalesChanged(bool value) => OnFeatureFilterChanged();

    partial void OnPartialAutoTreatmentClassCodesChanged(ISet<string> value)
    {
        // O conjunto de coleções com lote chega depois da lista: refiltra se o chip estiver marcado.
        if (FilterPartialTreatment)
            FilterProfessionalTasks(FilterClassCode, FilterProfessionalText);
    }

    private void OnFeatureFilterChanged()
    {
        OnPropertyChanged(nameof(HasActiveFeatureFilters));
        FilterProfessionalTasks(FilterClassCode, FilterProfessionalText);
    }

    [RelayCommand]
    private void ClearFeatureFilters()
    {
        filterHd = filterPartialTreatment = filterFullTreatment = filterPhotoSales = false;
        OnPropertyChanged(nameof(FilterHd));
        OnPropertyChanged(nameof(FilterPartialTreatment));
        OnPropertyChanged(nameof(FilterFullTreatment));
        OnPropertyChanged(nameof(FilterPhotoSales));
        OnFeatureFilterChanged();
    }

    private bool MatchesFeatureFilters(ProfessionalTask task)
    {
        var f = CurrentFeatureFilter;
        if (!f.IsActive)
            return true;
        bool hasPartial = PartialAutoTreatmentFeature.ShowInList(hasBatch: true)
            && !string.IsNullOrEmpty(task.classCode)
            && (PartialAutoTreatmentClassCodes?.Contains(task.classCode) ?? false);
        return f.Matches(task.UploadHD == true, hasPartial, task.AutoTreatment == true, task.EnablePhotosSales == true);
    }

    private void UpdateNoFeatureMatches() =>
        // Com texto no ID, a lista vazia vira busca no servidor, que tem a própria mensagem.
        ShowNoFeatureMatches = HasActiveFeatureFilters && string.IsNullOrWhiteSpace(FilterClassCode) && !VisibleCollectionsList.Any();
}
