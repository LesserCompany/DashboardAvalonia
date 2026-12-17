using LesserDashboardClient.Helpers;
using NUnit.Framework;

namespace LesserDashboardClient.Tests;

// "/" no ID da coleção quebrou o upload direto da hbformaturas ("ECE135-16/12/2026", 17/12/2026).
[TestFixture]
public class NewCollectionClassCodeRulesTests
{
    [TestCase("ECE135-16/12/2026", true)]
    [TestCase("A\\B", true)]
    [TestCase("/", true)]
    [TestCase("ECE135-16-12-2026", false)]
    [TestCase("17_12_2026__11_48_", false)]
    [TestCase("turma.2026'A", false)]
    [TestCase("", false)]
    [TestCase(null, false)]
    public void Barra_ou_contrabarra_bloqueiam_o_ID(string? classCode, bool forbidden)
    {
        Assert.That(NewCollectionClassCodeRules.HasForbiddenChar(classCode), Is.EqualTo(forbidden));
    }

    [Test]
    public void So_barra_e_contrabarra_sao_proibidas()
    {
        Assert.That(NewCollectionClassCodeRules.IsForbiddenChar('/'), Is.True);
        Assert.That(NewCollectionClassCodeRules.IsForbiddenChar('\\'), Is.True);
        foreach (char c in "aZ09_.-'")
            Assert.That(NewCollectionClassCodeRules.IsForbiddenChar(c), Is.False, c.ToString());
    }
}
