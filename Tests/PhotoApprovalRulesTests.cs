using LesserDashboardClient.Helpers;
using NUnit.Framework;

namespace LesserDashboardClient.Tests;

/// <summary>
/// A tela pergunta "precisa de aprovação?"; o servidor guarda "pode ver todas as fotos?". Um é o contrário do outro.
/// </summary>
[TestFixture]
public class PhotoApprovalRulesTests
{
    [TestCase(true, false, TestName = "Pode ver todas: opcao desmarcada")]
    [TestCase(false, true, TestName = "Nao pode ver todas: opcao marcada")]
    [TestCase(null, false, TestName = "Nunca escolhido: opcao desmarcada")]
    public void Valor_salvo_aparece_invertido_na_tela(bool? canViewAll, bool expectedChecked)
    {
        Assert.That(PhotoApprovalRules.RequiresApproval(canViewAll), Is.EqualTo(expectedChecked));
    }

    [TestCase(true, false, TestName = "Marcar grava que nao pode ver todas")]
    [TestCase(false, true, TestName = "Desmarcar grava que pode ver todas")]
    [TestCase(null, true, TestName = "Sem marca grava que pode ver todas")]
    public void Escolha_da_tela_e_gravada_invertida(bool? requiresApproval, bool expectedCanViewAll)
    {
        Assert.That(PhotoApprovalRules.CanViewAll(requiresApproval), Is.EqualTo(expectedCanViewAll));
    }

    [Test]
    public void Liberar_para_todos_numa_colecao_nova_nasce_sem_exigir_aprovacao()
    {
        var value = PhotoApprovalRules.CollectionDefault(openToEveryone: true, current: null);

        Assert.That(value, Is.True);
        Assert.That(PhotoApprovalRules.RequiresApproval(value), Is.False);
    }

    [Test]
    public void Liberar_para_todos_nao_desfaz_a_escolha_ja_feita()
    {
        Assert.That(PhotoApprovalRules.CollectionDefault(openToEveryone: true, current: false), Is.False);
    }

    [Test]
    public void Com_a_opcao_escondida_nada_novo_e_gravado()
    {
        Assert.That(PhotoApprovalRules.CollectionDefault(openToEveryone: false, current: false), Is.Null);
        Assert.That(PhotoApprovalRules.CollectionToSave(openToEveryone: false, current: false, stored: null), Is.Null);
        Assert.That(PhotoApprovalRules.GraduateToSave(openToEveryone: false, graduate: false), Is.Null);
    }

    /// <summary>O servidor copia até os campos vazios por cima: mandar nulo apagaria o que já estava salvo.</summary>
    [TestCase(null)]
    [TestCase(true)]
    [TestCase(false)]
    public void Com_a_opcao_escondida_a_colecao_mantem_o_valor_que_ja_estava_salvo(bool? stored)
    {
        Assert.That(PhotoApprovalRules.CollectionToSave(openToEveryone: false, current: true, stored), Is.EqualTo(stored));
    }

    [TestCase(null)]
    [TestCase(true)]
    [TestCase(false)]
    public void Salvar_colecao_sem_mexer_na_opcao_nao_passa_a_exigir_aprovacao(bool? stored)
    {
        Assert.That(PhotoApprovalRules.CollectionToSave(openToEveryone: true, current: stored, stored), Is.EqualTo(stored));
    }

    /// <summary>Copiar a opção da coleção deixaria o formando preso às próprias fotos depois que a empresa a desmarcasse.</summary>
    [TestCase(null, TestName = "Formando sem marca continua sem marca")]
    [TestCase(false, TestName = "Formando restrito as proprias fotos continua restrito")]
    [TestCase(true, TestName = "Formando liberado continua liberado")]
    public void Marca_do_formando_e_so_dele_e_nunca_copia_a_da_colecao(bool? graduate)
    {
        Assert.That(PhotoApprovalRules.GraduateToSave(true, graduate), Is.EqualTo(graduate));
    }
}
