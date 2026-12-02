using AnaliseDocumentos.Application.Documents;
using AnaliseDocumentos.Application.Export;
using AnaliseDocumentos.Domain.Documents;
using AnaliseDocumentos.Domain.Study;
using AnaliseDocumentos.Infrastructure.Export;
using UglyToad.PdfPig;

namespace AnaliseDocumentos.UnitTests;

public sealed class StudyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    private static Flashcard Card() => new(Guid.NewGuid(), Guid.NewGuid(), "Pergunta?", "Resposta.", 1, "Tema", FlashcardSource.Manual, null, Now);

    [Fact]
    public void Flashcard_novo_ja_esta_para_revisar_e_acertos_aumentam_o_intervalo()
    {
        var card = Card();
        card.DueAt.Should().Be(Now);

        card.Review(ReviewGrade.Good, Now);
        card.IntervalDays.Should().Be(1);
        card.Review(ReviewGrade.Good, Now.AddDays(1));
        card.IntervalDays.Should().Be(6);
        card.Review(ReviewGrade.Good, Now.AddDays(7));
        card.IntervalDays.Should().Be(15, "6 dias x facilidade 2,5");
        card.DueAt.Should().Be(Now.AddDays(22));
        card.Ease.Should().BeApproximately(2.5, 0.0001);
        card.ReviewCount.Should().Be(3);
    }

    [Fact]
    public void Errar_reinicia_o_cartao_em_10_minutos_e_reduz_a_facilidade_sem_passar_do_minimo()
    {
        var card = Card();
        card.Review(ReviewGrade.Easy, Now);
        card.IntervalDays.Should().Be(4);

        for (var i = 0; i < 10; i++)
        {
            card.Review(ReviewGrade.Again, Now.AddDays(i));
        }

        card.Repetitions.Should().Be(0);
        card.LapseCount.Should().Be(10);
        card.Ease.Should().Be(Flashcard.MinEase);
        card.DueAt.Should().Be(Now.AddDays(9).AddMinutes(10));
    }

    [Fact]
    public void Questionario_recusa_alternativa_correta_inexistente_e_verdadeiro_ou_falso_com_mais_de_duas_opcoes()
    {
        var quiz = new Quiz(Guid.NewGuid(), Guid.NewGuid(), "Teste", null, "modelo", "quiz@1", Now);
        var act = () => quiz.AddQuestion(QuestionKind.MultipleChoice, "Q?", ["A", "B"], 2, "Porque.", 1);
        act.Should().Throw<ArgumentOutOfRangeException>();
        var tf = () => quiz.AddQuestion(QuestionKind.TrueFalse, "Q?", ["V", "F", "Talvez"], 0, "Porque.", 1);
        tf.Should().Throw<ArgumentException>();

        quiz.AddQuestion(QuestionKind.TrueFalse, "Q?", ["Verdadeiro", "Falso"], 1, "Porque.", 0);
        quiz.Questions.Should().ContainSingle().Which.Page.Should().BeNull("página 0 não existe");
    }

    [Fact]
    public void Comparacao_exige_de_2_a_5_documentos_diferentes()
    {
        var one = Guid.NewGuid();
        var act = () => new Comparison(Guid.NewGuid(), [one, one], null, Now);
        act.Should().Throw<ArgumentException>();
        var ok = new Comparison(Guid.NewGuid(), [one, Guid.NewGuid(), Guid.NewGuid()], " prazos ", Now);
        ok.Documents.Select(d => d.Ordinal).Should().Equal(1, 2, 3);
        ok.Instruction.Should().Be("prazos");
    }

    [Fact]
    public void Destaque_sem_trecho_precisa_de_anotacao()
    {
        var act = () => new Highlight(Guid.NewGuid(), Guid.NewGuid(), 1, null, null, "yellow", "  ", Now);
        act.Should().Throw<ArgumentException>();
        var color = () => new Highlight(Guid.NewGuid(), Guid.NewGuid(), 1, "[]", null, "black", null, Now);
        color.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Trecho_da_busca_mostra_o_termo_sem_diferenciar_maiusculas_e_acentos()
    {
        var text = new string('x', 300) + " A Cláusula de reajuste anual " + new string('y', 300);
        var snippet = LibraryService.Snippet(text, "clausula");
        snippet.Should().Contain("Cláusula de reajuste").And.StartWith("… ").And.EndWith(" …");
        snippet.Length.Should().BeLessThan(260);
    }

    [Fact]
    public void PDF_exportado_tem_acentos_tabelas_e_listas()
    {
        var markdown = """
            # Análise crítica
            ## Inconsistências
            - **Prazo** de 30 dias na página 2 e 60 dias na página 5 [p. 2] [p. 5]
              1. Sub-item com ação e decisão
            > Conteúdo gerado por IA.

            | Região | Receita |
            |---|---|
            | Sul | R$ 120 mil |

            Emoji 😀 e URL https://exemplo.com.br/um/caminho/muito/longo/que/nao/cabe/numa/linha/sem/quebrar/nunca/mesmo/de/jeito/nenhum
            """ + string.Concat(Enumerable.Repeat("\nParágrafo longo para gerar mais de uma página de PDF com quebra automática de linhas.", 120));
        var bytes = new PdfExporter().Render("Análise", markdown);

        using var pdf = PdfDocument.Open(bytes);
        pdf.NumberOfPages.Should().BeGreaterThan(1);
        var text = string.Join(" ", pdf.GetPages().Select(p => p.Text));
        text.Should().Contain("Análise crítica").And.Contain("Inconsistências").And.Contain("Região").And.Contain("R$ 120 mil")
            .And.Contain("Prazo de 30 dias").And.NotContain("**").And.NotContain("|---");
        pdf.Information.Title.Should().Be("Análise");
    }

    [Fact]
    public void PDF_exportado_desenha_tabela_em_grade_e_escreve_simbolos_sem_interrogacao()
    {
        var rows = string.Concat(Enumerable.Range(1, 60).Select(i => $"\n| Região {i} | R$ {i * 10} mil | Texto longo de observação que precisa quebrar dentro da célula para caber na coluna {i} |"));
        var markdown = "# Tabela\n\n| Região | Receita | Observação |\n|---|---:|---|" + rows + """


            Concluído ✅ · Atenção ⚠️ · Meta ★ · Erro ❌ · Seta → · ≥ 10 · Fixado 📌 · Sorriso 😀 · Pipe \| escapado
            """;
        var bytes = new PdfExporter().Render("Tabela", markdown);
        if (Environment.GetEnvironmentVariable("PDF_AMOSTRA") is { Length: > 0 } sample)
        {
            File.WriteAllBytes(sample, bytes);
        }

        using var pdf = PdfDocument.Open(bytes);
        pdf.NumberOfPages.Should().BeGreaterThan(1, "60 linhas não cabem numa página");
        var pages = pdf.GetPages().ToList();
        var text = string.Join(" ", pages.Select(p => p.Text));
        text.Should().NotContain("?").And.NotContain("|  ").And.Contain("✔").And.Contain("⚠").And.Contain("★").And.Contain("✘").And.Contain("→").And.Contain("≥");

        // Cabeçalho repetido no topo da segunda página e grade desenhada (retângulos das células).
        string.Concat(pages[1].GetWords().Take(6).Select(w => w.Text)).Should().StartWith("RegiãoReceitaObservação");
        pages[0].Paths.Should().HaveCountGreaterThan(30);

        // A célula longa quebrou dentro da coluna: nenhuma palavra passa da margem direita.
        pages.SelectMany(p => p.GetWords()).Where(w => w.BoundingBox.Bottom > 56).Should().OnlyContain(w => w.BoundingBox.Right <= 595 - 56 + 1);
    }

    [Fact]
    public void Nome_do_arquivo_exportado_nao_tem_caracteres_perigosos()
    {
        ExportService.SafeFileName("Resumo: \"contrato\"/2024\\..\r\n").Should().Be("Resumo contrato2024..");
        ExportService.SafeFileName("???").Should().Be("exportacao");
    }
}
