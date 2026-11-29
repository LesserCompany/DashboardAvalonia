using LesserDashboardClient.Helpers;
using NUnit.Framework;

namespace LesserDashboardClient.Tests;

// Login do professional criado pelo dashboard: "{nome escolhido}@{company}" (ex.: joao@euphoria), igual ao dashboard Svelte.
[TestFixture]
public class ProfessionalUsernameSuffixTests
{
    [Test]
    public void Sufixo_e_arroba_mais_o_nome_da_company()
    {
        Assert.That(ProfessionalUsernameSuffix.FromCompany("euphoria"), Is.EqualTo("@euphoria"));
        Assert.That(ProfessionalUsernameSuffix.FromCompany("  Claudio Denner "), Is.EqualTo("@claudiodenner"), "espaço não é aceito no login; minúsculas");
        Assert.That(ProfessionalUsernameSuffix.FromCompany("ação@x"), Is.EqualTo("@aox"), "acento e @ saem do sufixo");
        Assert.That(ProfessionalUsernameSuffix.FromCompany("   "), Is.Empty);
        Assert.That(ProfessionalUsernameSuffix.FromCompany(null), Is.Empty);
    }

    [Test]
    public void Login_final_junta_nome_e_sufixo_sem_repetir()
    {
        Assert.That(ProfessionalUsernameSuffix.Build("@teste", "Luiz"), Is.EqualTo("luiz@teste"));
        Assert.That(ProfessionalUsernameSuffix.Build("@euphoria", " joao.silva "), Is.EqualTo("joao.silva@euphoria"));
        Assert.That(ProfessionalUsernameSuffix.Build("@euphoria", "joao@Euphoria"), Is.EqualTo("joao@euphoria"), "sufixo já digitado não duplica");
        Assert.That(ProfessionalUsernameSuffix.Build("@euphoria", ""), Is.Empty);
        Assert.That(ProfessionalUsernameSuffix.Build("", "joao"), Is.EqualTo("joao"));
    }

    [Test]
    public void Validacao_vale_para_a_parte_escolhida()
    {
        Assert.That(ProfessionalUsernameSuffix.IsValidTypedPart(ProfessionalUsernameSuffix.TypedPart("@euphoria", "joao"), 4), Is.True);
        Assert.That(ProfessionalUsernameSuffix.IsValidTypedPart(ProfessionalUsernameSuffix.TypedPart("@euphoria", "joao@euphoria"), 4), Is.True);
        Assert.That(ProfessionalUsernameSuffix.IsValidTypedPart(ProfessionalUsernameSuffix.TypedPart("@euphoria", "jo"), 4), Is.False, "curto");
        Assert.That(ProfessionalUsernameSuffix.IsValidTypedPart(ProfessionalUsernameSuffix.TypedPart("@euphoria", "jo@ao"), 4), Is.False, "@ só como separador");
        Assert.That(ProfessionalUsernameSuffix.IsValidTypedPart(ProfessionalUsernameSuffix.TypedPart("@euphoria", "joão"), 4), Is.False, "acento");
        Assert.That(ProfessionalUsernameSuffix.IsValidTypedPart(ProfessionalUsernameSuffix.TypedPart("@euphoria", "Luiz@teste"), 4), Is.False, "não dá para escolher outra company");
    }

    [Test]
    public void CompanyFromLogin_usa_company_do_login_e_username_da_company_como_reserva()
    {
        Assert.That(ProfessionalUsernameSuffix.CompanyFromLogin(" euphoria ", "companies", "euphoria"), Is.EqualTo("euphoria"));
        Assert.That(ProfessionalUsernameSuffix.CompanyFromLogin(null, "companies", "Euphoria"), Is.EqualTo("Euphoria"), "company antiga sem o campo");
        Assert.That(ProfessionalUsernameSuffix.CompanyFromLogin("euphoria", "professionals", "joao@euphoria"), Is.EqualTo("euphoria"));
        Assert.That(ProfessionalUsernameSuffix.CompanyFromLogin(null, "professionals", "joao"), Is.Null, "professional sem company não vira sufixo");
        Assert.That(ProfessionalUsernameSuffix.CompanyFromLogin("  ", null, null), Is.Null);
    }

    [Test]
    public void Regras_do_login_novo_iguais_ao_servidor()
    {
        Assert.That(ProfessionalUsernameSuffix.FromCompany("Euphoria"), Is.EqualTo("@euphoria"), "sufixo em minúsculas");
        Assert.That(ProfessionalUsernameSuffix.Build("@euphoria", "Joao.Silva"), Is.EqualTo("joao.silva@euphoria"), "login novo em minúsculas");
        Assert.That(ProfessionalUsernameSuffix.IsValidTypedPart("1joao"), Is.True);
        Assert.That(ProfessionalUsernameSuffix.StartsWithLetterOrDigit("....") , Is.False);
        Assert.That(ProfessionalUsernameSuffix.IsValidTypedPart("...."), Is.False, "só símbolos");
        Assert.That(ProfessionalUsernameSuffix.IsValidTypedPart("-joao"), Is.False);
        Assert.That(ProfessionalUsernameSuffix.IsValidTypedPart("_joao"), Is.False);
        Assert.That(ProfessionalUsernameSuffix.IsValidTypedPart(ProfessionalUsernameSuffix.TypedPart("@euphoria", "euphoria@joao")), Is.False, "formato antigo");
        Assert.That(ProfessionalUsernameSuffix.InvalidCharacters("jo ão@x"), Is.EqualTo(new[] { "espaço", "ã", "@" }));
        Assert.That(ProfessionalUsernameSuffix.InvalidCharacters("joao"), Is.Empty);
        Assert.That(ProfessionalUsernameSuffix.IsValidTypedPart(new string('a', ProfessionalUsernameSuffix.MaxLength)), Is.True, "no máximo");
        Assert.That(ProfessionalUsernameSuffix.IsValidTypedPart(new string('a', ProfessionalUsernameSuffix.MaxLength + 1)), Is.False, "longo");
        Assert.That(ProfessionalUsernameSuffix.MaxLength, Is.EqualTo(30), "mesmo valor do servidor (PgService.ProfessionalUsernameMaxLength)");
    }
}
