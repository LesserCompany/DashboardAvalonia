using LesserDashboardClient.Helpers;
using NUnit.Framework;

namespace LesserDashboardClient.Tests;

public class CollectionFeatureFilterTests
{
    [Test]
    public void Sem_filtro_mostra_tudo()
    {
        var f = new CollectionFeatureFilter();
        Assert.That(f.IsActive, Is.False);
        Assert.That(f.Matches(false, false, false, false), Is.True);
    }

    [Test]
    public void Um_filtro()
    {
        var hd = new CollectionFeatureFilter(Hd: true, false, false, false);
        Assert.That(hd.IsActive, Is.True);
        Assert.That(hd.Matches(uploadHd: true, false, false, false), Is.True);
        Assert.That(hd.Matches(uploadHd: false, true, true, true), Is.False);

        var vendas = new CollectionFeatureFilter(false, false, false, PhotoSales: true);
        Assert.That(vendas.Matches(false, false, false, photoSales: true), Is.True);
        Assert.That(vendas.Matches(true, true, true, photoSales: false), Is.False);
    }

    [Test]
    public void Varios_filtros_exigem_todos()
    {
        var f = new CollectionFeatureFilter(Hd: true, PartialTreatment: true, false, false);
        Assert.That(f.Matches(uploadHd: true, hasPartialTreatment: true, false, false), Is.True);
        Assert.That(f.Matches(uploadHd: true, hasPartialTreatment: false, false, false), Is.False);
        Assert.That(new CollectionFeatureFilter(false, false, FullTreatment: true, false).Matches(true, true, autoTreatment: false, true), Is.False);
    }
}
