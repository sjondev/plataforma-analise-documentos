using AnaliseDocumentos.Domain.Documents;

namespace AnaliseDocumentos.UnitTests;

public sealed class DocumentTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Owner = Guid.NewGuid();

    private static Document NewDocument() => new(Owner, "Meu_relatorio final.pdf", 1000, "abc123", Now);

    [Fact]
    public void Titulo_vem_do_nome_do_arquivo_e_chave_fica_na_pasta_do_dono()
    {
        var doc = NewDocument();
        doc.Title.Should().Be("Meu relatorio final");
        doc.Sha256.Should().Be("ABC123");
        doc.StorageKey.Should().Be($"users/{Owner:N}/documents/{doc.Id:N}.pdf");
        doc.Status.Should().Be(DocumentStatus.Uploaded);
    }

    [Fact]
    public void Progresso_conta_paginas_concluidas_e_retomada_nao_recria_paginas()
    {
        var doc = NewDocument();
        doc.StartProcessing(Now);
        doc.SetPageCount(4, Now);
        var pages = doc.Pages.OrderBy(p => p.Number).ToList();
        pages[0].SetText("texto da primeira");
        pages[1].SetText("   ");
        doc.PageCompleted(Now);

        doc.ProgressPercent.Should().Be(50);
        pages[1].Status.Should().Be(PageStatus.NoText);
        pages[1].Limitation.Should().Contain("texto selecionável");

        // Nova tentativa: mantém as páginas prontas.
        doc.Fail("queda", Now);
        doc.StartProcessing(Now);
        doc.SetPageCount(4, Now);
        doc.Pages.Should().HaveCount(4);
        doc.PagesProcessed.Should().Be(2);
        doc.ProcessingAttempts.Should().Be(2);

        var completing = () => doc.Complete(Now);
        completing.Should().Throw<InvalidOperationException>();

        foreach (var page in doc.Pages.Where(p => p.Status == PageStatus.Pending))
        {
            page.SetText("ok");
        }

        doc.Complete(Now);
        doc.Status.Should().Be(DocumentStatus.Ready);
        doc.ProgressPercent.Should().Be(100);
        doc.Invoking(d => d.StartProcessing(Now)).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Etiqueta_de_outro_usuario_e_recusada()
    {
        var doc = NewDocument();
        var foreign = new Tag(Guid.NewGuid(), "alheia");
        doc.Invoking(d => d.SetTags([foreign], Now)).Should().Throw<InvalidOperationException>();

        var mine = new Tag(Owner, "minha");
        doc.SetTags([mine, mine], Now);
        doc.Tags.Should().ContainSingle();
        doc.SetTags([], Now);
        doc.Tags.Should().BeEmpty();
    }

    [Fact]
    public void Progresso_de_leitura_fica_dentro_do_documento()
    {
        var progress = new ReadingProgress(Guid.NewGuid(), Owner);
        progress.Update(50, 3, 10, Now);
        progress.CurrentPage.Should().Be(10);
        progress.MaxPageReached.Should().Be(10);
        progress.Update(2, -1, 10, Now);
        progress.CurrentPage.Should().Be(2);
        progress.ListeningSentence.Should().BeNull();
        progress.MaxPageReached.Should().Be(10);
    }
}
