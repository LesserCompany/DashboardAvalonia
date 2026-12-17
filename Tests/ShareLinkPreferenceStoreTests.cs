using LesserDashboardClient.Helpers;
using NUnit.Framework;
using System.IO;

namespace LesserDashboardClient.Tests;

// Endereço preferido do link de compartilhar, por empresa (b2rub tem 3 domínios).
[TestFixture]
public class ShareLinkPreferenceStoreTests
{
    private string _dir = null!;
    private string _file = null!;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "share-pref-" + System.Guid.NewGuid().ToString("N"));
        _file = Path.Combine(_dir, "app", "share-link-preferences.json");
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, true);
    }

    [Test]
    public void Grava_e_le_por_empresa_sem_diferenciar_maiusculas()
    {
        var store = new ShareLinkPreferenceStore(_file);
        Assert.That(store.GetPreferredHost("b2rub"), Is.Null, "sem arquivo");

        store.SetPreferredHost("b2rub", "rubfotos.com.br");
        store.SetPreferredHost("euphoria", "euphotos.com.br");

        var reopened = new ShareLinkPreferenceStore(_file);
        Assert.That(reopened.GetPreferredHost("B2RUB"), Is.EqualTo("rubfotos.com.br"));
        Assert.That(reopened.GetPreferredHost("euphoria"), Is.EqualTo("euphotos.com.br"));
        Assert.That(reopened.GetPreferredHost("pop"), Is.Null);

        reopened.SetPreferredHost("b2rub", "visualizador.letspic.com.br");
        Assert.That(new ShareLinkPreferenceStore(_file).GetPreferredHost("b2rub"), Is.EqualTo("visualizador.letspic.com.br"));
    }

    [Test]
    public void Arquivo_corrompido_nao_quebra_e_e_regravado()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        File.WriteAllText(_file, "{ isto não é json");
        var store = new ShareLinkPreferenceStore(_file);
        Assert.That(store.GetPreferredHost("b2rub"), Is.Null);
        store.SetPreferredHost("b2rub", "studiovfoto.com.br");
        Assert.That(store.GetPreferredHost("b2rub"), Is.EqualTo("studiovfoto.com.br"));
    }

    [Test]
    public void Indice_preferido_ou_padrao_quando_nao_ha_ou_sumiu()
    {
        var hosts = new[] { "visualizador.letspic.com.br", "fotosseparadas.com.br", "rubfotos.com.br", "studiovfoto.com.br" };
        Assert.That(ShareLinkPreferenceStore.PreferredIndex(hosts, "RUBFOTOS.com.br"), Is.EqualTo(2));
        Assert.That(ShareLinkPreferenceStore.PreferredIndex(hosts, null), Is.EqualTo(0));
        Assert.That(ShareLinkPreferenceStore.PreferredIndex(hosts, "dominio-removido.com.br"), Is.EqualTo(0));
        Assert.That(ShareLinkPreferenceStore.PreferredIndex(new string[0], "x"), Is.EqualTo(0));
    }
}
