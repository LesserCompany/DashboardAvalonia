using LesserDashboardClient.Helpers;
using NUnit.Framework;

namespace LesserDashboardClient.Tests;

// AppInstaller da máquina × publicado: decide se a tela "Reinstale em 3 passos" abre para quem roda pelo AppInstaller.
[TestFixture]
public class AppInstallerVersionCheckTests
{
    [TestCase("2.0", "3.0", true)]
    [TestCase("2.9", "3.0", true)]
    [TestCase("3.0", "3.0", false)]
    [TestCase("3", "3.0", false)]
    [TestCase("3.0.0", "3.0", false)]
    [TestCase("3.1", "3.0", false)]
    [TestCase("10.0", "9.0", false)]
    [TestCase("9.0", "10.0", true)]
    [TestCase(" v3.0 ", "3.0", false)]
    public void Compara_instalado_com_publicado(string installed, string published, bool obsolete)
    {
        Assert.That(AppInstallerVersionCheck.IsObsolete(installed, published), Is.EqualTo(obsolete));
    }

    // Sem entrada do Inno Setup no registro = instalador web antigo: obsoleto.
    [TestCase(null)]
    [TestCase("")]
    [TestCase("lixo")]
    public void Sem_versao_instalada_valida_e_obsoleto(string? installed)
    {
        Assert.That(AppInstallerVersionCheck.IsObsolete(installed, "3.0"), Is.True);
    }

    // Sem saber a versão publicada (sem rede, JSON ausente ou inválido), o aviso não abre.
    [TestCase(null)]
    [TestCase("")]
    [TestCase("abc")]
    public void Sem_versao_publicada_valida_nao_da_para_saber(string? published)
    {
        Assert.That(AppInstallerVersionCheck.IsObsolete("2.0", published), Is.Null);
        Assert.That(AppInstallerVersionCheck.IsObsolete(null, published), Is.Null);
    }

    [Test]
    public void Le_a_versao_do_json_publicado()
    {
        Assert.That(AppInstallerVersionCheck.ParsePublishedVersion("{\"version\":\"3.0\"}"), Is.EqualTo("3.0"));
        Assert.That(AppInstallerVersionCheck.ParsePublishedVersion("{\"version\": 3.1, \"notes\": \"x\"}"), Is.EqualTo("3.1"));
        Assert.That(AppInstallerVersionCheck.ParsePublishedVersion("{\"outro\":\"3.0\"}"), Is.Null);
        Assert.That(AppInstallerVersionCheck.ParsePublishedVersion("não é json"), Is.Null);
        Assert.That(AppInstallerVersionCheck.ParsePublishedVersion(null), Is.Null);
    }

    [Test]
    public void Chave_do_registro_e_a_do_AppId_do_inno_setup()
    {
        Assert.That(AppInstallerVersionCheck.UninstallKeyName, Is.EqualTo("{A9243311-C829-47EC-9B79-A916D249D165}_is1"));
    }

    // Aberto pelo AppInstaller: a tela só abre se o AppInstaller estiver obsoleto.
    [Test]
    public void Aberto_pelo_appinstaller_obsoleto_abre_a_tela_de_reinstalar_com_mais_tarde()
    {
        var d = UpdateInstructionsPolicy.Decide(InstallSource.LegacyWeb, StoreUpdateState.None, appInstallerObsolete: true);

        Assert.That(d.Mode, Is.EqualTo(UpdateInstructionsMode.ReinstallFromZip));
        Assert.That(d.IsBlocking, Is.False);
        Assert.That(d.CanPostpone, Is.True);
    }

    [Test]
    public void Aberto_pelo_appinstaller_em_dia_nao_abre_nada()
    {
        Assert.That(UpdateInstructionsPolicy.Decide(InstallSource.LegacyWeb, StoreUpdateState.None, appInstallerObsolete: false).ShouldShow, Is.False);
    }

    [Test]
    public void Aberto_pelo_appinstaller_sem_saber_a_versao_publicada_nao_abre_nada()
    {
        Assert.That(UpdateInstructionsPolicy.Decide(InstallSource.LegacyWeb, StoreUpdateState.None, appInstallerObsolete: null).ShouldShow, Is.False);
    }
}
