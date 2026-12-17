using LesserDashboardClient.Helpers;
using NUnit.Framework;
using System;
using System.Linq;

namespace LesserDashboardClient.Tests;

// Compartilhar coleção por e-mail: e-mails colados, lotes e textos.
[TestFixture]
public class CollectionInviteRulesTests
{
    [Test]
    public void Le_emails_por_virgula_ponto_e_virgula_e_coluna_do_Excel()
    {
        var parsed = CollectionInviteRules.ParseEmails("ana@x.com, bia@x.com;carla@x.com\r\ndani@x.com\n\tEDU@x.com ");
        Assert.That(parsed.Valid, Is.EqualTo(new[] { "ana@x.com", "bia@x.com", "carla@x.com", "dani@x.com", "EDU@x.com" }));
        Assert.That(parsed.Invalid, Is.Empty);
        Assert.That(parsed.Duplicates, Is.EqualTo(0));
    }

    [Test]
    public void Repetidos_contam_uma_vez_e_invalidos_ficam_separados()
    {
        var parsed = CollectionInviteRules.ParseEmails("ana@x.com\nANA@X.COM\nsem-arroba\n<bia@x.com>\nana@x.com\nfulano@semponto");
        Assert.That(parsed.Valid, Is.EqualTo(new[] { "ana@x.com", "bia@x.com" }));
        Assert.That(parsed.Invalid, Is.EqualTo(new[] { "sem-arroba", "fulano@semponto" }));
        Assert.That(parsed.Duplicates, Is.EqualTo(2));
    }

    [Test]
    public void Texto_vazio()
    {
        var parsed = CollectionInviteRules.ParseEmails(null);
        Assert.That(parsed.Valid, Is.Empty);
        Assert.That(CollectionInviteRules.ParseEmails(" ,;\n ").Valid, Is.Empty);
    }

    [Test]
    public void Lotes_de_10()
    {
        var items = Enumerable.Range(1, 23).ToList();
        var batches = CollectionInviteRules.Batches(items).ToList();
        Assert.That(batches.Select(b => b.Count), Is.EqualTo(new[] { 10, 10, 3 }));
        Assert.That(batches.SelectMany(b => b), Is.EqualTo(items));
        Assert.That(CollectionInviteRules.Batches(new int[0]).Count(), Is.EqualTo(0));
    }

    [Test]
    public void Textos_de_status_e_erro()
    {
        Assert.That(CollectionInviteRules.StatusKey("SENT"), Is.EqualTo("Invite status SENT"));
        Assert.That(CollectionInviteRules.StatusKey("NOVO_STATUS"), Is.EqualTo("Invite status unknown"));
        Assert.That(CollectionInviteRules.IsSuccess("REGISTERED"), Is.True);
        Assert.That(CollectionInviteRules.IsSuccess("SKIPPED_WAIT"), Is.False);
        Assert.That(CollectionInviteRules.ErrorKey("SERVICE_UNAUTHORIZED"), Is.EqualTo("Invite error UNAVAILABLE"));
        Assert.That(CollectionInviteRules.ErrorKey("PARTICIPANT_REGISTRATION_FAILED"), Is.Null, "usa a mensagem do servidor");
    }

    [Test]
    public void Emails_dos_cadastrados_sem_repetir()
    {
        var emails = CollectionInviteRules.DistinctValidEmails(new[] { " a@x.com ", null, "", "A@X.com", "invalido", "b@x.com" });
        Assert.That(emails, Is.EqualTo(new[] { "a@x.com", "b@x.com" }));
    }

    [Test]
    public void Filtro_dos_cadastrados()
    {
        Assert.That(CollectionInviteRules.MatchesFilter("", null, null, null), Is.True);
        Assert.That(CollectionInviteRules.MatchesFilter("maria", "Maria Silva", "12345678900", null), Is.True);
        Assert.That(CollectionInviteRules.MatchesFilter("GMAIL", null, null, "x@gmail.com"), Is.True);
        Assert.That(CollectionInviteRules.MatchesFilter("123.456", "Maria", "12345678900", null), Is.True);
        Assert.That(CollectionInviteRules.MatchesFilter("999", "Maria", "12345678900", null), Is.False);
        Assert.That(CollectionInviteRules.MatchesFilter("joão", "Maria", "12345678900", "m@x.com"), Is.False);
    }

    [Test]
    public void Historico_status_e_quando_esconder()
    {
        Assert.That(CollectionInviteRules.HistoryStatusKey("SENT", null), Is.EqualTo("Invite status SENT"));
        Assert.That(CollectionInviteRules.HistoryStatusKey("SENT", DateTimeOffset.UtcNow), Is.EqualTo("Invite history unsubscribed"));
        Assert.That(CollectionInviteRules.HidesHistory("COLLECTION_INVITES_UNAVAILABLE"), Is.True);
        Assert.That(CollectionInviteRules.HidesHistory("SERVICE_UNAUTHORIZED"), Is.True);
        Assert.That(CollectionInviteRules.HidesHistory("COLLECTION_NOT_FOUND"), Is.False);
        Assert.That(CollectionInviteRules.HidesHistory(null), Is.False);
    }
}
