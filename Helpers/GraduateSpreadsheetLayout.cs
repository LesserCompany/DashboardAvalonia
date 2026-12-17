using System;
using System.Collections.Generic;
using System.Linq;

namespace LesserDashboardClient.Helpers
{
    // Colunas das planilhas de formandos (exportadas e importadas). Não há mais coluna de "Max photos" nem de
    // "Max photos for treatment" nas planilhas geradas: o limite de tratamento só se altera no Explorer web
    // e o "Max photos" não é usado por nenhuma regra.
    public enum GraduateSheetColumn
    {
        ParticipantId,
        PhotoName,
        Cpf,
        Name,
        Email,
        FreePhotos,
        CanViewAll,
        Blocked,
        BlockMode
    }

    // Posições resolvidas para ler uma planilha importada. MaxPhotos = -1 significa "a planilha não tem a coluna":
    // quem importa deixa o valor nulo (sem inventar padrão). A coluna de tratamento nunca é lida.
    public readonly struct GraduateImportColumns
    {
        public int MaxPhotos { get; init; }
        public int FreePhotos { get; init; }
        public int CanViewAll { get; init; }
        public int Blocked { get; init; }
        public int BlockMode { get; init; }
    }

    public static class GraduateSpreadsheetLayout
    {
        // Modelo/planilha gerada na tela de formandos (sem "Max photos" e sem tratamento).
        public static readonly IReadOnlyList<GraduateSheetColumn> ModelColumns = new[]
        {
            GraduateSheetColumn.PhotoName,
            GraduateSheetColumn.Cpf,
            GraduateSheetColumn.Name,
            GraduateSheetColumn.Email,
            GraduateSheetColumn.FreePhotos,
            GraduateSheetColumn.CanViewAll,
            GraduateSheetColumn.Blocked,
            GraduateSheetColumn.BlockMode
        };

        // Excel do "Editar IDs": o mesmo modelo, com o Id do participante na frente.
        public static readonly IReadOnlyList<GraduateSheetColumn> ParticipantsExportColumns =
            new[] { GraduateSheetColumn.ParticipantId }.Concat(ModelColumns).ToArray();

        // Número da coluna (base 1) dentro do layout; evita números mágicos ao gravar as células.
        public static int ColumnNumber(IReadOnlyList<GraduateSheetColumn> layout, GraduateSheetColumn column)
        {
            for (var i = 0; i < layout.Count; i++)
                if (layout[i] == column)
                    return i + 1;
            throw new ArgumentException("A coluna " + column + " não existe neste layout.", nameof(column));
        }

        // Resolve as colunas de leitura aceitando as DUAS versões de planilha: a nova (sem "Max photos" nem tratamento)
        // e as antigas que as empresas já têm (com as duas). Os parâmetros "found*" valem -1 quando o cabeçalho
        // não foi achado. "email" já vem com o fallback aplicado.
        //
        // Sem linha de cabeçalho só existe o layout antigo posicional (a planilha nova sempre sai com cabeçalho),
        // então ali "Max photos" e tratamento ocupam as duas posições depois do email.
        //
        // Com cabeçalho, "Max photos" e tratamento só valem se achados pelo nome. O fallback posicional das colunas
        // seguintes parte da última coluna conhecida (email, "Max photos" ou tratamento): assim, quando as duas colunas
        // não existem, "free photos" não é lida da posição que antes era do tratamento.
        public static GraduateImportColumns ResolveImportColumns(
            bool hasHeader,
            int email,
            int foundMaxPhotos,
            int foundMaxTreatment,
            int foundFreePhotos,
            int foundCanViewAll,
            int foundBlocked,
            int foundBlockMode)
        {
            int maxPhotos;
            int anchor;
            if (hasHeader)
            {
                maxPhotos = foundMaxPhotos;
                anchor = Math.Max(email, Math.Max(foundMaxPhotos, foundMaxTreatment));
            }
            else
            {
                maxPhotos = foundMaxPhotos != -1 ? foundMaxPhotos : email + 1;
                var treatment = foundMaxTreatment != -1 ? foundMaxTreatment : maxPhotos + 1;
                anchor = treatment;
            }

            var free = foundFreePhotos != -1 ? foundFreePhotos : anchor + 1;
            var canView = foundCanViewAll != -1 ? foundCanViewAll : free + 1;
            var blocked = foundBlocked != -1 ? foundBlocked : canView + 1;
            var blockMode = foundBlockMode != -1 ? foundBlockMode : blocked + 1;

            return new GraduateImportColumns
            {
                MaxPhotos = maxPhotos,
                FreePhotos = free,
                CanViewAll = canView,
                Blocked = blocked,
                BlockMode = blockMode
            };
        }
    }
}
