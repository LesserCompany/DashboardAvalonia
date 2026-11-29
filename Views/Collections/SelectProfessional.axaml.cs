using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input;
using LesserDashboardClient.ViewModels.Collections;
using SharedClientSide.ServerInteraction.Users.Professionals;

namespace LesserDashboardClient.Views.Collections;

// Duas formas de uso:
//  - seletor de separador (CollectionsControl, "Separador:" da coleção): clicar num profissional escolhe o separador;
//  - aba "Usuários" da janela principal (IsUsersTab = true): só gerenciar (cadastrar, editar, remover). Nunca mexe em
//    SelectedProfessional, porque isso gravaria o separador da coleção selecionada.
public partial class SelectProfessional : UserControl
{
    public static readonly StyledProperty<bool> IsUsersTabProperty =
        AvaloniaProperty.Register<SelectProfessional, bool>(nameof(IsUsersTab));

    public bool IsUsersTab
    {
        get => GetValue(IsUsersTabProperty);
        set => SetValue(IsUsersTabProperty, value);
    }

    public SelectProfessional()
    {
        InitializeComponent();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (IsUsersTab)
            _ = CollectionsViewModel.Instance?.LoadProfessionalsForUsersTabAsync();
    }

    private async void AddProfessionalButton_OnClick(object? sender, RoutedEventArgs e)
    {
        var vm = CollectionsViewModel.Instance;
        if (vm == null)
            return;

        if (IsUsersTab)
            await vm.OpenAddNewProfessionalDialogFromUsersTabAsync();
        else
            await vm.OpenAddNewProfessionalDialogCommand();
    }

    private void ProfessionalCard_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border { Tag: Professional professional })
            return;

        var vm = CollectionsViewModel.Instance;
        if (vm == null)
            return;

        // Aba Usuários: o card não escolhe separador.
        if (IsUsersTab)
            return;

        vm.SelectedProfessional = professional;
        e.Handled = true;
    }

    private void DeleteProfessionalButton_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // Impede o clique de "subir" e selecionar o card.
        e.Handled = true;
    }

    private async void DeleteProfessionalButton_OnClick(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;

        if (sender is not Button { Tag: Professional professional })
            return;

        var vm = CollectionsViewModel.Instance;
        if (vm == null || vm.RemoveProfessionalIsRunning)
            return;

        await vm.RemoveProfessionalAsync(professional, fromUsersTab: IsUsersTab);
    }
}
