using LesserDashboardClient.Helpers;
using NUnit.Framework;
using static LesserDashboardClient.Helpers.PartialAutoTreatmentPresentation;

namespace LesserDashboardClient.Tests;

// Redesign do tratamento parcial (2026-12-17): etapa de cada pedido, progresso e fotos não cobradas.
[TestFixture]
public class PartialAutoTreatmentPresentationTests
{
    [TestCase("Queued", 100, 100, BatchStage.Waiting)]
    [TestCase("Queued", 100, 40, BatchStage.Treating)]
    [TestCase("Queued", 100, 0, BatchStage.Done)]
    [TestCase("EnqueueFailed", 100, 100, BatchStage.Failed)]
    [TestCase("Pending", 100, 100, BatchStage.Failed)]
    [TestCase("Superseded", 0, 0, BatchStage.NotQueued)]
    public void Etapa_do_pedido(string status, int billable, int pending, BatchStage expected)
        => Assert.That(GetBatchStage(status, billable, pending), Is.EqualTo(expected));

    [Test]
    public void Progresso_do_pedido()
    {
        Assert.That(TreatedInBatch(100, 40), Is.EqualTo(60));
        Assert.That(BatchPercent(100, 40), Is.EqualTo(60));
        Assert.That(BatchPercent(3, 1), Is.EqualTo(67));
        Assert.That(BatchPercent(0, 0), Is.EqualTo(100));
        // Contagem inconsistente do servidor não vira número negativo nem passa de 100%.
        Assert.That(TreatedInBatch(10, 15), Is.EqualTo(0));
        Assert.That(TreatedInBatch(10, -5), Is.EqualTo(10));
    }

    [Test]
    public void Fotos_nao_cobradas_somam_tratadas_e_ja_pedidas()
    {
        Assert.That(PhotosNotCharged(30, 12), Is.EqualTo(42));
        Assert.That(PhotosNotCharged(0, 0), Is.EqualTo(0));
    }

    [Test]
    public void Apresenta_o_recurso_so_antes_do_primeiro_pedido()
    {
        Assert.That(ShowIntroduction(0, 0), Is.True);
        Assert.That(ShowIntroduction(0, 5), Is.False);
        Assert.That(ShowIntroduction(10, 0), Is.False);
    }
}
