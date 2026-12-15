using LesserDashboardClient.Helpers;
using NUnit.Framework;

namespace LesserDashboardClient.Tests;

// Seletor do reconhecimento (travado, Ctrl+Shift+Y destrava): só coleção nova recebe a versão escolhida.
public class CollectionRecognitionVersionForSubmitTests
{
    [TestCase("1.0")]
    [TestCase("2.0")]
    [TestCase("3.0")]
    [TestCase("3.1")]
    public void ColecaoNova_GravaAVersaoEscolhida(string escolhida)
        => Assert.That(CollectionRecognitionVersion.ForSubmit(true, escolhida, null), Is.EqualTo(escolhida));

    [TestCase(null)]
    [TestCase("")]
    [TestCase("4.0")]
    public void ColecaoNova_ValorInvalido_UsaOPadrao(string? escolhida)
        => Assert.That(CollectionRecognitionVersion.ForSubmit(true, escolhida, null), Is.EqualTo(CollectionRecognitionVersion.Current));

    [TestCase("1.0")]
    [TestCase("2.0")]
    [TestCase("3.0")]
    [TestCase("3.1")]
    public void ColecaoExistente_MantemAVersaoQueTem_MesmoComOutraEscolhida(string atual)
        => Assert.That(CollectionRecognitionVersion.ForSubmit(false, "3.0" == atual ? "1.0" : "3.0", atual), Is.EqualTo(atual));

    [TestCase(null)]
    [TestCase("")]
    public void ColecaoExistenteSemVersao_UsaOPadrao(string? atual)
        => Assert.That(CollectionRecognitionVersion.ForSubmit(false, "3.0", atual), Is.EqualTo(CollectionRecognitionVersion.Current));

    [Test]
    public void OpcoesDoSeletor()
        => Assert.That(CollectionRecognitionVersion.Options, Is.EqualTo(new[] { "1.0", "2.0", "3.0", "3.1" }));
}
