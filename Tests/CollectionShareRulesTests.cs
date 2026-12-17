using LesserDashboardClient.Helpers;
using NUnit.Framework;

namespace LesserDashboardClient.Tests;

[TestFixture]
public class CollectionShareRulesTests
{
    [TestCase(true, null, true, TestName = "Venda de fotos ligada: compartilha")]
    [TestCase(null, true, true, TestName = "Distribuicao de fotos (visualizador) ligada, sem venda: compartilha")]
    [TestCase(false, true, true, TestName = "Venda desligada e distribuicao ligada: compartilha")]
    [TestCase(true, true, true, TestName = "Venda e distribuicao ligadas: compartilha")]
    [TestCase(false, false, false, TestName = "Sem venda e sem distribuicao: nao compartilha")]
    [TestCase(null, null, false, TestName = "Sem informacao: nao compartilha")]
    public void Colecao_com_acesso_ao_visualizador_mostra_o_compartilhar(bool? enablePhotosSales, bool? photosDistribution, bool expected)
    {
        Assert.That(CollectionShareRules.HasViewerAccess(enablePhotosSales, photosDistribution), Is.EqualTo(expected));
    }

    [Test]
    public void Sem_codigo_da_turma_nao_ha_link_para_compartilhar()
    {
        Assert.That(CollectionShareRules.CanShare(true, true, " "), Is.False);
        Assert.That(CollectionShareRules.CanShare(true, true, null), Is.False);
        Assert.That(CollectionShareRules.CanShare(null, true, "ABC123"), Is.True);
    }

    [Test]
    public void Link_padrao_usa_o_dominio_letspic()
    {
        Assert.That(CollectionShareRules.DefaultViewerBaseUrl, Is.EqualTo("https://visualizador.letspic.com.br"));
    }
}
