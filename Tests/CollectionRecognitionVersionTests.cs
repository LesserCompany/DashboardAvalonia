using LesserDashboardClient.Helpers;
using NUnit.Framework;

namespace LesserDashboardClient.Tests;

[TestFixture]
public class CollectionRecognitionVersionTests
{
    // Desde 2026-12-15 o padrão é 3.0: o servidor não troca mais a versão (liberação gradual removida).
    [Test]
    public void Current_e_3_0()
        => Assert.That(CollectionRecognitionVersion.Current, Is.EqualTo("3.0"));
}
