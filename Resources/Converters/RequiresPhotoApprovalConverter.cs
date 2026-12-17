using Avalonia.Data.Converters;
using LesserDashboardClient.Helpers;
using System;
using System.Globalization;

namespace LesserDashboardClient.Resources.Converters;

/// <summary>Mostra "pode ver todas as fotos" (valor salvo) como "precisa de aprovação" (opção da tela).</summary>
public sealed class RequiresPhotoApprovalConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        PhotoApprovalRules.RequiresApproval(value as bool?);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        PhotoApprovalRules.CanViewAll(value as bool?);
}
