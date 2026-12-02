using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AnaliseDocumentos.IntegrationTests.Infrastructure;
using UglyToad.PdfPig;

namespace AnaliseDocumentos.IntegrationTests;

/// <summary>
/// Fase 4: modo estudo, flashcards com revisão espaçada, questionários com correção, destaques, categorias, busca por
/// conteúdo, comparação, exportação, painel e histórico. Só a IA é simulada (<see cref="FakeAiChatClient"/>).
/// </summary>
[Collection(PlatformTestGroup.Name)]
public sealed class StudyTests(PlatformFactory factory)
{
    private static readonly TimeSpan Slow = TimeSpan.FromMinutes(3);

    private static byte[] Report(string extra = "") => RichPdf.Create(
        [
            new Heading("Relatorio de Receita 2024"),
            new Paragraph("Este relatorio apresenta a receita da empresa por regiao no ano de 2024. A regiao Sul teve o melhor desempenho. As metas para 2025 incluem expandir a operacao no Norte e reduzir custos logisticos. " + extra),
        ],
        [
            new Paragraph("A equipe financeira acompanhou os indicadores mensalmente e revisou as projecoes trimestrais com a diretoria."),
        ]);

    [Fact]
    public async Task Modo_estudo_gera_material_e_a_analise_pode_ser_exportada_em_Markdown_e_PDF()
    {
        var client = await DocumentClient.NewUserAsync(factory);
        var id = (await client.UploadOkAsync(Report())).Id();
        await client.WaitProcessedAsync(id, Slow);

        var response = await client.SendJsonAsync(HttpMethod.Post, $"/api/v1/documents/{id}/analyses", new { mode = "Study", instruction = "receita" });
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var analysisId = (await response.Content.ReadFromJsonAsync<JsonElement>()).Id();
        var analysis = await WaitAsync(client, $"/api/v1/documents/{id}/analyses/{analysisId}", a => a.GetProperty("status").GetString() is "Done" or "Failed");
        analysis.GetProperty("status").GetString().Should().Be("Done", analysis.ToString());
        analysis.GetProperty("instruction").GetString().Should().Be("receita");
        analysis.GetProperty("promptVersion").GetString().Should().Be("analysis@3");
        analysis.GetProperty("result").GetString().Should().Contain("Glossário");
        factory.Ai.Requests.Should().Contain(r => r.System.Contains("MATERIAL DE ESTUDO", StringComparison.Ordinal) && r.User.Contains("<assunto>\nreceita", StringComparison.Ordinal));
        factory.Ai.Requests.Should().Contain(r => r.System.Contains("\"## Gabarito\"", StringComparison.Ordinal), "o modo estudo pede o gabarito das perguntas de autoavaliação");
        analysis.GetProperty("result").GetString().Should().Contain("## Gabarito");

        var md = await client.Http.GetAsync($"/api/v1/documents/{id}/analyses/{analysisId}/export?format=Md");
        md.StatusCode.Should().Be(HttpStatusCode.OK);
        md.Content.Headers.ContentType!.MediaType.Should().Be("text/markdown");
        md.Content.Headers.ContentDisposition!.FileNameStar.Should().EndWith(".md");
        var markdown = await md.Content.ReadAsStringAsync();
        markdown.Should().Contain("# Material de estudo: relatorio").And.Contain("- Assunto: receita").And.Contain("analysis@3").And.Contain("## Glossário");

        var pdf = await client.Http.GetAsync($"/api/v1/documents/{id}/analyses/{analysisId}/export?format=Pdf");
        pdf.StatusCode.Should().Be(HttpStatusCode.OK);
        pdf.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        var bytes = await pdf.Content.ReadAsByteArrayAsync();
        using var parsed = PdfDocument.Open(bytes);
        var text = string.Join(" ", parsed.GetPages().Select(p => p.Text));
        text.Should().Contain("Glossário").And.Contain("Material de estudo");

        (await client.Http.GetAsync($"/api/v1/documents/{id}/analyses/{analysisId}/export?format=Docx")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Flashcards_gerados_pela_IA_seguem_revisao_espacada_e_podem_ser_editados()
    {
        var client = await DocumentClient.NewUserAsync(factory);
        var id = (await client.UploadOkAsync(Report())).Id();
        await client.WaitProcessedAsync(id, Slow);

        var generation = await GenerateAsync(client, id, "Flashcards", 5, null);
        generation.GetProperty("status").GetString().Should().Be("Done", generation.ToString());
        generation.GetProperty("created").GetInt32().Should().Be(2, "o cartão sem resposta é descartado");
        generation.GetProperty("promptVersion").GetString().Should().Be("flashcards@1");

        var cards = await client.Http.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{id}/flashcards");
        cards.GetArrayLength().Should().Be(2);
        cards.EnumerateArray().Should().Contain(c => c.GetProperty("page").ValueKind == JsonValueKind.Null, "página 99 não existe no documento");
        cards.EnumerateArray().Should().OnlyContain(c => c.GetProperty("source").GetString() == "Ai" && c.GetProperty("isDue").GetBoolean());

        var due = await client.Http.GetFromJsonAsync<JsonElement>("/api/v1/flashcards/due");
        due.GetProperty("dueCount").GetInt32().Should().Be(2);
        due.GetProperty("cards")[0].GetProperty("documentTitle").GetString().Should().StartWith("relatorio");

        // Acertou: volta em 1 dia. Errou: volta em 10 minutos e conta como lapso.
        var first = due.GetProperty("cards")[0].GetProperty("card").Id();
        var good = await (await client.SendJsonAsync(HttpMethod.Post, $"/api/v1/flashcards/{first}/review", new { grade = "Good" })).Content.ReadFromJsonAsync<JsonElement>();
        good.GetProperty("intervalDays").GetInt32().Should().Be(1);
        good.GetProperty("isDue").GetBoolean().Should().BeFalse();
        good.GetProperty("dueAt").GetDateTimeOffset().Should().BeCloseTo(DateTimeOffset.UtcNow.AddDays(1), TimeSpan.FromMinutes(5));

        var second = due.GetProperty("cards")[1].GetProperty("card").Id();
        var again = await (await client.SendJsonAsync(HttpMethod.Post, $"/api/v1/flashcards/{second}/review", new { grade = "Again" })).Content.ReadFromJsonAsync<JsonElement>();
        again.GetProperty("lapseCount").GetInt32().Should().Be(1);
        again.GetProperty("dueAt").GetDateTimeOffset().Should().BeCloseTo(DateTimeOffset.UtcNow.AddMinutes(10), TimeSpan.FromMinutes(2));
        (await client.Http.GetFromJsonAsync<JsonElement>($"/api/v1/flashcards/due?documentId={id}")).GetProperty("dueCount").GetInt32().Should().Be(0);

        (await client.SendJsonAsync(HttpMethod.Post, $"/api/v1/flashcards/{first}/review", new { grade = "Bad" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Cada revisão fica registrada: histórico do cartão, estatística e linha do histórico de estudos com acertos.
        (await client.SendJsonAsync(HttpMethod.Post, $"/api/v1/flashcards/{second}/review", new { grade = "Easy" })).EnsureSuccessStatusCode();
        var secondReviews = await client.Http.GetFromJsonAsync<JsonElement>($"/api/v1/flashcards/{second}/reviews");
        secondReviews.EnumerateArray().Select(r => r.GetProperty("grade").GetString()).Should().Equal("Easy", "Again");
        var stats = await client.Http.GetFromJsonAsync<JsonElement>($"/api/v1/flashcards/stats?documentId={id}&days=7");
        stats.GetProperty("totalReviews").GetInt32().Should().Be(3);
        stats.GetProperty("remembered").GetInt32().Should().Be(2);
        stats.GetProperty("rememberedPercent").GetInt32().Should().Be(67);
        stats.GetProperty("cardsReviewed").GetInt32().Should().Be(2);
        stats.GetProperty("streakDays").GetInt32().Should().Be(1);
        stats.GetProperty("byGrade").GetProperty("Again").GetInt32().Should().Be(1);
        stats.GetProperty("perDay").GetArrayLength().Should().Be(1);
        stats.GetProperty("perDay")[0].GetProperty("reviews").GetInt32().Should().Be(3);
        (await client.Http.GetFromJsonAsync<JsonElement>("/api/v1/history")).GetProperty("items").EnumerateArray()
            .Should().Contain(i => i.GetProperty("kind").GetString() == "FlashcardsReviewed" && i.GetProperty("description").GetString() == "3 flashcards revisados, lembrou de 2");

        // Manual: criar, editar e apagar.
        var created = await client.SendJsonAsync(HttpMethod.Post, $"/api/v1/documents/{id}/flashcards", new { front = "O que é receita?", back = "Total vendido.", page = 1, topic = "Conceitos" });
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var manual = (await created.Content.ReadFromJsonAsync<JsonElement>()).Id();
        var edited = await client.SendJsonAsync(HttpMethod.Put, $"/api/v1/documents/{id}/flashcards/{manual}", new { front = "O que é receita bruta?", back = "Total vendido antes de descontos.", page = 2, topic = "Conceitos" });
        (await edited.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("front").GetString().Should().Be("O que é receita bruta?");
        (await client.SendJsonAsync(HttpMethod.Post, $"/api/v1/documents/{id}/flashcards", new { front = "", back = "x" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.SendJsonAsync(HttpMethod.Delete, $"/api/v1/documents/{id}/flashcards/{manual}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Assunto que o documento não tem: falha com motivo claro, sem cartões inventados.
        var missing = await GenerateAsync(client, id, "Flashcards", 3, "assunto inexistente");
        missing.GetProperty("status").GetString().Should().Be("Failed");
        missing.GetProperty("failureReason").GetString().Should().Contain("não encontrou esse assunto");
        (await client.Http.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{id}/flashcards")).GetArrayLength().Should().Be(2);

        (await client.SendJsonAsync(HttpMethod.Post, $"/api/v1/documents/{id}/study/generations", new { kind = "Flashcards", count = 100 }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Questionario_nao_revela_respostas_antes_e_corrige_com_explicacao_de_cada_questao()
    {
        var client = await DocumentClient.NewUserAsync(factory);
        var id = (await client.UploadOkAsync(Report())).Id();
        await client.WaitProcessedAsync(id, Slow);

        var generation = await GenerateAsync(client, id, "Quiz", 3, "receita");
        generation.GetProperty("status").GetString().Should().Be("Done", generation.ToString());
        generation.GetProperty("created").GetInt32().Should().Be(2, "a questão com alternativa correta inexistente é descartada");
        var quizId = generation.GetProperty("quizId").GetGuid();

        var raw = await client.Http.GetStringAsync($"/api/v1/quizzes/{quizId}");
        raw.Should().NotContain("correctOption").And.NotContain("explanation").And.NotContain("R$ 120 mil");
        var quiz = JsonDocument.Parse(raw).RootElement;
        quiz.GetProperty("title").GetString().Should().Be("Questionário: receita 2024");
        quiz.GetProperty("questions").GetArrayLength().Should().Be(2);
        quiz.GetProperty("questions")[1].GetProperty("options").EnumerateArray().Select(o => o.GetString()).Should().Equal("Verdadeiro", "Falso");

        (await client.SendJsonAsync(HttpMethod.Post, $"/api/v1/quizzes/{quizId}/attempts", new { answers = new int?[] { 1 } }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "falta resposta para uma questão");

        var submitted = await client.SendJsonAsync(HttpMethod.Post, $"/api/v1/quizzes/{quizId}/attempts", new { answers = new int?[] { 1, 1 } });
        submitted.StatusCode.Should().Be(HttpStatusCode.Created);
        var result = await submitted.Content.ReadFromJsonAsync<JsonElement>();
        result.GetProperty("correct").GetInt32().Should().Be(1);
        result.GetProperty("percent").GetInt32().Should().Be(50);
        var corrections = result.GetProperty("questions");
        corrections[0].GetProperty("isCorrect").GetBoolean().Should().BeTrue();
        corrections[0].GetProperty("explanation").GetString().Should().Contain("[p. 2]");
        corrections[0].GetProperty("page").GetInt32().Should().Be(2);
        corrections[1].GetProperty("isCorrect").GetBoolean().Should().BeFalse();
        corrections[1].GetProperty("correctOption").GetInt32().Should().Be(0);

        await client.SendJsonAsync(HttpMethod.Post, $"/api/v1/quizzes/{quizId}/attempts", new { answers = new int?[] { 1, 0 } });
        var list = await client.Http.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{id}/quizzes");
        list[0].GetProperty("attempts").GetInt32().Should().Be(2);
        list[0].GetProperty("bestCorrect").GetInt32().Should().Be(2);
        (await client.Http.GetFromJsonAsync<JsonElement>($"/api/v1/quizzes/{quizId}/attempts")).GetArrayLength().Should().Be(2);

        // Histórico e painel refletem o estudo.
        var history = await client.Http.GetFromJsonAsync<JsonElement>("/api/v1/history");
        history.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("kind").GetString()).Should().Contain(["Quiz"]);
        var dashboard = await client.Http.GetFromJsonAsync<JsonElement>("/api/v1/dashboard");
        dashboard.GetProperty("totalDocuments").GetInt32().Should().Be(1);
        dashboard.GetProperty("byStatus").EnumerateArray().Should().ContainSingle(s => s.GetProperty("status").GetString() == "Ready" && s.GetProperty("count").GetInt32() == 1);
        dashboard.GetProperty("storageBytes").GetInt64().Should().BePositive();
        dashboard.GetProperty("study").GetProperty("quizzes").GetInt32().Should().Be(1);
        dashboard.GetProperty("study").GetProperty("quizAttemptsLast30Days").GetInt32().Should().Be(2);
        dashboard.GetProperty("study").GetProperty("averageQuizPercentLast30Days").GetInt32().Should().Be(75);
        dashboard.GetProperty("recentActivity").GetArrayLength().Should().BePositive();

        (await client.SendJsonAsync(HttpMethod.Delete, $"/api/v1/quizzes/{quizId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.Http.GetAsync($"/api/v1/quizzes/{quizId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Destaques_e_anotacoes_ficam_presos_ao_trecho_e_sao_validados()
    {
        var client = await DocumentClient.NewUserAsync(factory);
        var id = (await client.UploadOkAsync(Report())).Id();
        await client.WaitProcessedAsync(id, Slow);

        var created = await client.SendJsonAsync(HttpMethod.Post, $"/api/v1/documents/{id}/highlights", new
        {
            page = 1,
            rects = new[] { new { x = 0.1, y = 0.2, w = 0.5, h = 0.02 }, new { x = 0.1, y = 0.225, w = 0.3, h = 0.02 } },
            quote = "A regiao Sul teve o melhor desempenho.",
            color = "yellow",
            note = "Importante para a prova",
        });
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var highlight = await created.Content.ReadFromJsonAsync<JsonElement>();
        highlight.GetProperty("rects").GetArrayLength().Should().Be(2);
        highlight.GetProperty("rects")[0].GetProperty("w").GetDouble().Should().Be(0.5);

        var pageNote = await client.SendJsonAsync(HttpMethod.Post, $"/api/v1/documents/{id}/highlights", new { page = 2, color = "blue", note = "Revisar esta página" });
        pageNote.StatusCode.Should().Be(HttpStatusCode.Created);

        (await client.SendJsonAsync(HttpMethod.Post, $"/api/v1/documents/{id}/highlights", new { page = 2, color = "blue" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "nota de página sem texto");
        (await client.SendJsonAsync(HttpMethod.Post, $"/api/v1/documents/{id}/highlights", new { page = 1, rects = new[] { new { x = 0.9, y = 0.1, w = 0.5, h = 0.1 } }, color = "yellow" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "retângulo fora da página");
        (await client.SendJsonAsync(HttpMethod.Post, $"/api/v1/documents/{id}/highlights", new { page = 9, note = "x", color = "yellow" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "página fora do documento");
        (await client.SendJsonAsync(HttpMethod.Post, $"/api/v1/documents/{id}/highlights", new { page = 1, note = "x", color = "black" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var updated = await client.SendJsonAsync(HttpMethod.Put, $"/api/v1/documents/{id}/highlights/{highlight.Id()}", new { color = "green", note = (string?)null });
        (await updated.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("color").GetString().Should().Be("green");

        (await client.Http.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{id}/highlights")).GetArrayLength().Should().Be(2);
        (await client.Http.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{id}/highlights?page=2")).GetArrayLength().Should().Be(1);

        var stranger = await DocumentClient.NewUserAsync(factory);
        (await stranger.Http.GetAsync($"/api/v1/documents/{id}/highlights")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await stranger.SendJsonAsync(HttpMethod.Delete, $"/api/v1/documents/{id}/highlights/{highlight.Id()}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await client.SendJsonAsync(HttpMethod.Delete, $"/api/v1/documents/{id}/highlights/{highlight.Id()}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.Http.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{id}/highlights")).GetArrayLength().Should().Be(1);
    }

    [Fact]
    public async Task Categorias_filtram_a_biblioteca_e_a_busca_mostra_a_pagina_e_o_trecho()
    {
        var client = await DocumentClient.NewUserAsync(factory);
        var first = (await client.UploadOkAsync(Report("Clausula de reajuste anual pelo IPCA."), "contrato.pdf")).Id();
        var second = (await client.UploadOkAsync(Report("Sem clausulas especiais."), "relatorio.pdf")).Id();
        await client.WaitProcessedAsync(first, Slow);
        await client.WaitProcessedAsync(second, Slow);

        var category = await client.SendJsonAsync(HttpMethod.Post, "/api/v1/categories", new { name = "Contratos", color = "blue" });
        category.StatusCode.Should().Be(HttpStatusCode.Created);
        var categoryId = (await category.Content.ReadFromJsonAsync<JsonElement>()).Id();
        (await client.SendJsonAsync(HttpMethod.Post, "/api/v1/categories", new { name = "contratos", color = "red" })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await client.SendJsonAsync(HttpMethod.Post, "/api/v1/categories", new { name = "Outra", color = "black" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var assigned = await client.SendJsonAsync(HttpMethod.Put, $"/api/v1/documents/{first}/category", new { categoryId });
        (await assigned.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("categoryId").GetGuid().Should().Be(categoryId);

        var filtered = await client.Http.GetFromJsonAsync<JsonElement>($"/api/v1/documents?categoryId={categoryId}");
        filtered.GetProperty("items").EnumerateArray().Select(d => d.Id()).Should().Equal(first);
        var uncategorized = await client.Http.GetFromJsonAsync<JsonElement>("/api/v1/documents?uncategorized=true");
        uncategorized.GetProperty("items").EnumerateArray().Select(d => d.Id()).Should().Equal(second);
        (await client.Http.GetFromJsonAsync<JsonElement>("/api/v1/categories"))[0].GetProperty("documentCount").GetInt32().Should().Be(1);

        var stranger = await DocumentClient.NewUserAsync(factory);
        (await stranger.SendJsonAsync(HttpMethod.Put, $"/api/v1/documents/{first}/category", new { categoryId })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var foreignCategory = (await (await stranger.SendJsonAsync(HttpMethod.Post, "/api/v1/categories", new { name = "Minha", color = "green" })).Content.ReadFromJsonAsync<JsonElement>()).Id();
        (await client.SendJsonAsync(HttpMethod.Put, $"/api/v1/documents/{second}/category", new { categoryId = foreignCategory })).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Busca por conteúdo: página e trecho, só nos documentos do usuário.
        await client.WaitIndexedAsync(first);
        await client.WaitIndexedAsync(second);
        var search = await client.Http.GetFromJsonAsync<JsonElement>("/api/v1/search?q=reajuste");
        search.GetProperty("meaningAvailable").GetBoolean().Should().BeTrue();
        var hit = search.GetProperty("hits")[0];
        hit.GetProperty("documentId").GetGuid().Should().Be(first);
        hit.GetProperty("page").GetInt32().Should().Be(1);
        hit.GetProperty("match").GetString().Should().Be("Exact");
        hit.GetProperty("snippet").GetString().Should().Contain("reajuste anual");
        search.GetProperty("hits").EnumerateArray().Where(h => h.GetProperty("match").GetString() != "Meaning").Should().ContainSingle("só uma página tem a palavra");

        // Sem acento e fora de ordem: acha as palavras; a frase exata vem antes.
        var words = await client.Http.GetFromJsonAsync<JsonElement>("/api/v1/search?q=IPCA%20reajuste");
        words.GetProperty("hits")[0].GetProperty("match").GetString().Should().Be("Words");
        words.GetProperty("hits")[0].GetProperty("documentId").GetGuid().Should().Be(first);

        // Pelo sentido: nenhuma dessas palavras está no texto, mas o assunto está.
        var meaning = await client.Http.GetFromJsonAsync<JsonElement>("/api/v1/search?q=previs%C3%B5es%20a%20cada%20trimestre");
        meaning.GetProperty("hits").EnumerateArray().Should().NotBeEmpty()
            .And.OnlyContain(h => h.GetProperty("match").GetString() == "Meaning" && h.GetProperty("page").GetInt32() == 1);

        // Assunto que não está em nenhum documento: nada, em vez do "menos distante".
        (await client.Http.GetFromJsonAsync<JsonElement>("/api/v1/search?q=futebol")).GetProperty("hits").GetArrayLength().Should().Be(0);
        (await client.Http.GetFromJsonAsync<JsonElement>("/api/v1/search?q=projecoes")).GetProperty("hits").GetArrayLength().Should().Be(2);
        (await client.Http.GetFromJsonAsync<JsonElement>($"/api/v1/search?q=projecoes&documentId={second}")).GetProperty("hits").GetArrayLength().Should().Be(1);
        (await stranger.Http.GetFromJsonAsync<JsonElement>("/api/v1/search?q=reajuste")).GetProperty("hits").GetArrayLength().Should().Be(0);
        (await client.Http.GetAsync("/api/v1/search?q=a")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Apagar a categoria não apaga documentos.
        (await client.SendJsonAsync(HttpMethod.Delete, $"/api/v1/categories/{categoryId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.Http.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{first}")).GetProperty("categoryId").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Comparacao_de_documentos_traz_referencias_por_documento_e_some_quando_um_documento_e_apagado()
    {
        var client = await DocumentClient.NewUserAsync(factory);
        var first = (await client.UploadOkAsync(Report("Prazo de 30 dias."), "a.pdf")).Id();
        var second = (await client.UploadOkAsync(Report("Prazo de 60 dias."), "b.pdf")).Id();
        await client.WaitProcessedAsync(first, Slow);
        await client.WaitProcessedAsync(second, Slow);

        (await client.SendJsonAsync(HttpMethod.Post, "/api/v1/comparisons", new { documentIds = new[] { first } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var stranger = await DocumentClient.NewUserAsync(factory);
        (await stranger.SendJsonAsync(HttpMethod.Post, "/api/v1/comparisons", new { documentIds = new[] { first, second } })).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var response = await client.SendJsonAsync(HttpMethod.Post, "/api/v1/comparisons", new { documentIds = new[] { first, second }, instruction = "prazos" });
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var comparisonId = (await response.Content.ReadFromJsonAsync<JsonElement>()).Id();
        var comparison = await WaitAsync(client, $"/api/v1/comparisons/{comparisonId}", c => c.GetProperty("status").GetString() is "Done" or "Failed");
        comparison.GetProperty("status").GetString().Should().Be("Done", comparison.ToString());
        comparison.GetProperty("result").GetString().Should().Contain("[D1 p. 1]").And.Contain("[D2 p. 1]");
        comparison.GetProperty("documents").EnumerateArray().Select(d => d.GetProperty("label").GetString()).Should().Equal("D1", "D2");
        var sent = factory.Ai.Requests.Last(r => r.System.Contains("Você compara documentos", StringComparison.Ordinal));
        sent.User.Should().Contain("id=\"D1\"").And.Contain("id=\"D2\"").And.Contain("Prazo de 30 dias").And.Contain("Prazo de 60 dias").And.Contain("<pedido>\nprazos");

        var md = await client.Http.GetStringAsync($"/api/v1/comparisons/{comparisonId}/export?format=Md");
        md.Should().Contain("# Comparação de documentos").And.Contain("- D1: a").And.Contain("- Foco: prazos");
        (await stranger.Http.GetAsync($"/api/v1/comparisons/{comparisonId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await client.SendJsonAsync(HttpMethod.Delete, $"/api/v1/documents/{second}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.Http.GetAsync($"/api/v1/comparisons/{comparisonId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Outra_pessoa_nao_acessa_flashcards_questionarios_nem_gera_estudo_em_documento_alheio()
    {
        var owner = await DocumentClient.NewUserAsync(factory);
        var id = (await owner.UploadOkAsync(Report())).Id();
        await owner.WaitProcessedAsync(id, Slow);
        var card = (await (await owner.SendJsonAsync(HttpMethod.Post, $"/api/v1/documents/{id}/flashcards", new { front = "P?", back = "R." })).Content.ReadFromJsonAsync<JsonElement>()).Id();

        var stranger = await DocumentClient.NewUserAsync(factory);
        (await stranger.Http.GetAsync($"/api/v1/documents/{id}/flashcards")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await stranger.SendJsonAsync(HttpMethod.Post, $"/api/v1/flashcards/{card}/review", new { grade = "Easy" })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await stranger.SendJsonAsync(HttpMethod.Put, $"/api/v1/documents/{id}/flashcards/{card}", new { front = "x", back = "y" })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await stranger.SendJsonAsync(HttpMethod.Post, $"/api/v1/documents/{id}/study/generations", new { kind = "Quiz", count = 5 })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await stranger.Http.GetAsync($"/api/v1/documents/{id}/quizzes")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await stranger.Http.GetFromJsonAsync<JsonElement>("/api/v1/flashcards/due")).GetProperty("totalCount").GetInt32().Should().Be(0);
        (await stranger.Http.GetAsync($"/api/v1/flashcards/{card}/reviews")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await stranger.Http.GetAsync($"/api/v1/flashcards/stats?documentId={id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await stranger.Http.GetFromJsonAsync<JsonElement>("/api/v1/flashcards/stats")).GetProperty("totalReviews").GetInt32().Should().Be(0);
        (await stranger.Http.GetFromJsonAsync<JsonElement>("/api/v1/history")).GetProperty("items").GetArrayLength().Should().Be(0);
    }

    private static async Task<JsonElement> GenerateAsync(AuthClient client, Guid documentId, string kind, int count, string? topic)
    {
        var response = await client.SendJsonAsync(HttpMethod.Post, $"/api/v1/documents/{documentId}/study/generations", new { kind, count, topic });
        response.StatusCode.Should().Be(HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync());
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).Id();
        var list = await WaitAsync(client, $"/api/v1/documents/{documentId}/study/generations",
            l => l.EnumerateArray().Any(g => g.Id() == id && g.GetProperty("status").GetString() is "Done" or "Failed"));
        return list.EnumerateArray().Single(g => g.Id() == id);
    }

    private static async Task<JsonElement> WaitAsync(AuthClient client, string url, Func<JsonElement, bool> done)
    {
        var deadline = DateTime.UtcNow + Slow;
        while (true)
        {
            var value = await client.Http.GetFromJsonAsync<JsonElement>(url);
            if (done(value))
            {
                return value;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException(value.ToString());
            }

            await Task.Delay(300);
        }
    }
}
