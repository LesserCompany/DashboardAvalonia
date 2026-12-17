using LesserDashboardClient.Helpers;
using NUnit.Framework;

namespace LesserDashboardClient.Tests;

// Planilhas de formandos: o limite de tratamento e o "Max photos" saíram das planilhas geradas, mas a importação
// precisa continuar aceitando as planilhas antigas que as empresas já têm (com as duas colunas).
// Convenção dos números abaixo: -1 = cabeçalho não encontrado; demais valores = coluna (base 1) achada pelo cabeçalho.
[TestFixture]
public class GraduateSpreadsheetLayoutTests
{
    // ---- Geração ----

    [Test]
    public void Modelo_gerado_nao_tem_max_photos_nem_tratamento()
    {
        Assert.That(GraduateSpreadsheetLayout.ModelColumns, Is.EqualTo(new[]
        {
            GraduateSheetColumn.PhotoName, GraduateSheetColumn.Cpf, GraduateSheetColumn.Name, GraduateSheetColumn.Email,
            GraduateSheetColumn.FreePhotos, GraduateSheetColumn.CanViewAll, GraduateSheetColumn.Blocked, GraduateSheetColumn.BlockMode
        }));
    }

    [Test]
    public void Excel_do_editar_ids_e_o_modelo_com_o_id_do_participante_na_frente()
    {
        Assert.That(GraduateSpreadsheetLayout.ParticipantsExportColumns.First(), Is.EqualTo(GraduateSheetColumn.ParticipantId));
        Assert.That(GraduateSpreadsheetLayout.ParticipantsExportColumns.Skip(1), Is.EqualTo(GraduateSpreadsheetLayout.ModelColumns));
    }

    [Test]
    public void Numeracao_das_colunas_fecha_sem_buraco_onde_estavam_as_duas_removidas()
    {
        var layout = GraduateSpreadsheetLayout.ParticipantsExportColumns;
        Assert.That(GraduateSpreadsheetLayout.ColumnNumber(layout, GraduateSheetColumn.Email), Is.EqualTo(5));
        Assert.That(GraduateSpreadsheetLayout.ColumnNumber(layout, GraduateSheetColumn.FreePhotos), Is.EqualTo(6));
        Assert.That(GraduateSpreadsheetLayout.ColumnNumber(layout, GraduateSheetColumn.BlockMode), Is.EqualTo(9));
    }

    [Test]
    public void Coluna_fora_do_layout_e_erro()
    {
        Assert.Throws<ArgumentException>(() =>
            GraduateSpreadsheetLayout.ColumnNumber(GraduateSpreadsheetLayout.ModelColumns, GraduateSheetColumn.ParticipantId));
    }

    // ---- Importação ----

    [Test]
    public void Planilha_nova_com_cabecalhos_nao_tem_max_photos_e_acha_as_demais_pelo_nome()
    {
        // foto, cpf, nome, email, free(5), canView(6), blocked(7), blockMode(8)
        var c = GraduateSpreadsheetLayout.ResolveImportColumns(true, email: 4, foundMaxPhotos: -1, foundMaxTreatment: -1,
            foundFreePhotos: 5, foundCanViewAll: 6, foundBlocked: 7, foundBlockMode: 8);

        Assert.That(c.MaxPhotos, Is.EqualTo(-1), "sem a coluna, Max photos fica nulo (não lê posição nenhuma)");
        Assert.That((c.FreePhotos, c.CanViewAll, c.Blocked, c.BlockMode), Is.EqualTo((5, 6, 7, 8)));
    }

    [Test]
    public void Planilha_nova_com_cabecalho_so_das_primeiras_colunas_usa_fallback_logo_depois_do_email()
    {
        // Cabeçalhos das colunas finais não reconhecidos: a posição parte do email, e não do lugar do tratamento.
        var c = GraduateSpreadsheetLayout.ResolveImportColumns(true, email: 4, -1, -1, -1, -1, -1, -1);

        Assert.That(c.MaxPhotos, Is.EqualTo(-1));
        Assert.That((c.FreePhotos, c.CanViewAll, c.Blocked, c.BlockMode), Is.EqualTo((5, 6, 7, 8)));
    }

    [Test]
    public void Planilha_antiga_com_as_duas_colunas_le_max_photos_e_ignora_o_tratamento()
    {
        // foto, cpf, nome, email, max(5), tratamento(6), free(7), canView(8), blocked(9), blockMode(10)
        var c = GraduateSpreadsheetLayout.ResolveImportColumns(true, email: 4, foundMaxPhotos: 5, foundMaxTreatment: 6,
            foundFreePhotos: 7, foundCanViewAll: 8, foundBlocked: 9, foundBlockMode: 10);

        Assert.That(c.MaxPhotos, Is.EqualTo(5));
        Assert.That((c.FreePhotos, c.CanViewAll, c.Blocked, c.BlockMode), Is.EqualTo((7, 8, 9, 10)));
    }

    [Test]
    public void Planilha_antiga_com_cabecalho_so_ate_o_tratamento_pula_as_duas_colunas_no_fallback()
    {
        var c = GraduateSpreadsheetLayout.ResolveImportColumns(true, email: 4, foundMaxPhotos: 5, foundMaxTreatment: 6, -1, -1, -1, -1);

        Assert.That(c.MaxPhotos, Is.EqualTo(5));
        Assert.That((c.FreePhotos, c.CanViewAll, c.Blocked, c.BlockMode), Is.EqualTo((7, 8, 9, 10)));
    }

    [Test]
    public void Planilha_com_max_photos_mas_sem_tratamento_continua_lendo_max_photos()
    {
        // Empresa que removeu só a coluna de tratamento: foto, cpf, nome, email, max(5), free(6)...
        var c = GraduateSpreadsheetLayout.ResolveImportColumns(true, email: 4, foundMaxPhotos: 5, foundMaxTreatment: -1,
            foundFreePhotos: 6, foundCanViewAll: 7, foundBlocked: 8, foundBlockMode: 9);

        Assert.That(c.MaxPhotos, Is.EqualTo(5));
        Assert.That((c.FreePhotos, c.CanViewAll, c.Blocked, c.BlockMode), Is.EqualTo((6, 7, 8, 9)));
    }

    [Test]
    public void Planilha_antiga_sem_linha_de_cabecalho_segue_o_layout_posicional_antigo()
    {
        var c = GraduateSpreadsheetLayout.ResolveImportColumns(false, email: 3, -1, -1, -1, -1, -1, -1);

        Assert.That(c.MaxPhotos, Is.EqualTo(4));
        Assert.That((c.FreePhotos, c.CanViewAll, c.Blocked, c.BlockMode), Is.EqualTo((6, 7, 8, 9)));
    }
}
