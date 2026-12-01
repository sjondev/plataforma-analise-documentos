using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AnaliseDocumentos.Application.Common.Storage;
using AnaliseDocumentos.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace AnaliseDocumentos.IntegrationTests;

[Collection(PlatformTestGroup.Name)]
public sealed class DocumentsTests(PlatformFactory factory)
{
    private static readonly string[] TagsToSet = ["prova", "Prova", "bio"];

    [Fact]
    public async Task Upload_processa_todas_as_paginas_e_marca_pagina_sem_texto()
    {
        var client = await DocumentClient.NewUserAsync(factory);
        var created = await client.UploadOkAsync(TestPdf.Create("Primeira pagina do contrato", string.Empty, "Clausula terceira"), "Contrato_de_aluguel.pdf");

        created.GetProperty("title").GetString().Should().Be("Contrato de aluguel");
        created.GetProperty("status").GetString().Should().BeOneOf("Queued", "Processing", "Ready");

        var doc = await client.WaitProcessedAsync(created.Id());
        doc.GetProperty("status").GetString().Should().Be("Ready");
        doc.GetProperty("pageCount").GetInt32().Should().Be(3);
        doc.GetProperty("progressPercent").GetInt32().Should().Be(100);
        doc.GetProperty("pagesWithoutText").GetInt32().Should().Be(1);

        var pages = (await client.Http.GetFromJsonAsync<JsonElement[]>($"/api/v1/documents/{created.Id()}/pages"))!;
        pages.Should().HaveCount(3);
        pages[0].GetProperty("text").GetString().Should().Be("Primeira pagina do contrato");
        pages[0].GetProperty("status").GetString().Should().Be("Done");
        pages[1].GetProperty("status").GetString().Should().Be("NoText");
        pages[1].GetProperty("limitation").GetString().Should().Contain("OCR");
        pages[2].GetProperty("text").GetString().Should().Be("Clausula terceira");
    }

    [Fact]
    public async Task Mesmo_arquivo_de_novo_avisa_duplicado_e_permite_enviar_mesmo_assim()
    {
        var client = await DocumentClient.NewUserAsync(factory);
        var pdf = TestPdf.Create($"Arquivo unico {Guid.NewGuid()}");
        var first = await client.UploadOkAsync(pdf);

        var duplicate = await client.UploadAsync(pdf);
        duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var problem = await duplicate.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("code").GetString().Should().Be("duplicate");
        problem.GetProperty("existingDocumentId").GetGuid().Should().Be(first.Id());

        (await client.UploadAsync(pdf, query: "?allowDuplicate=true")).StatusCode.Should().Be(HttpStatusCode.Created);

        // Outro usuário pode enviar o mesmo arquivo: duplicado é por usuário.
        var other = await DocumentClient.NewUserAsync(factory);
        (await other.UploadAsync(pdf)).StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Arquivo_que_nao_e_pdf_e_recusado()
    {
        var client = await DocumentClient.NewUserAsync(factory);
        var response = await client.UploadAsync(Encoding.UTF8.GetBytes("<html><script>alert(1)</script></html>"), "falso.pdf");
        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await response.Content.ReadAsStringAsync()).Should().Contain("não é um PDF");

        var empty = await client.UploadAsync([], "vazio.pdf");
        empty.StatusCode.Should().BeOneOf(HttpStatusCode.UnprocessableEntity, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Arquivo_com_virus_de_teste_eicar_e_bloqueado_pelo_antivirus()
    {
        var eicar = "X5O!P%@AP[4\\PZX54(P^)7CC)7}$EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*"u8.ToArray();

        // Antivírus real: o arquivo de teste EICAR é detectado.
        var scanner = factory.Services.GetRequiredService<IMalwareScanner>();
        using (var stream = new MemoryStream(eicar))
        {
            var result = await scanner.ScanAsync(stream, CancellationToken.None);
            result.Verdict.Should().Be(MalwareScanVerdict.Infected);
        }

        // Enviado com nome .pdf: o antivírus roda antes de qualquer outra checagem e barra o arquivo.
        var client = await DocumentClient.NewUserAsync(factory);
        var response = await client.UploadAsync(eicar, "malicioso.pdf");
        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await response.Content.ReadAsStringAsync()).Should().Contain("verificação de segurança");

        var list = await client.Http.GetFromJsonAsync<JsonElement>("/api/v1/documents");
        list.GetProperty("totalCount").GetInt32().Should().Be(0);
    }

    [Fact]
    public async Task Pdf_corrompido_falha_com_motivo_sem_repetir()
    {
        var client = await DocumentClient.NewUserAsync(factory);
        var broken = Encoding.ASCII.GetBytes("%PDF-1.7\n" + new string('x', 4000));
        var created = await client.UploadOkAsync(broken, "quebrado.pdf");

        var doc = await client.WaitProcessedAsync(created.Id());
        doc.GetProperty("status").GetString().Should().Be("Failed");
        doc.GetProperty("failureReason").GetString().Should().Contain("corrompido");

        // Reprocessar é permitido para documentos com falha.
        var again = await client.SendJsonAsync(HttpMethod.Post, $"/api/v1/documents/{created.Id()}/reprocess");
        again.StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await client.WaitProcessedAsync(created.Id())).GetProperty("status").GetString().Should().Be("Failed");
    }

    [Fact]
    public async Task Arquivo_acima_do_limite_e_recusado()
    {
        using var small = factory.WithWebHostBuilder(b => b.UseSetting("Documents:MaxFileSizeBytes", "2048"));
        var client = new AuthClient(small.CreateClient(), factory.Emails);
        var email = AuthClient.NewEmail();
        await client.RegisterConfirmedAsync(email);
        await client.LoginAsync(email);

        var pdf = TestPdf.Create(new string('a', 3000));
        var response = await client.UploadAsync(pdf);
        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await response.Content.ReadAsStringAsync()).Should().Contain("limite");

        // Corpo muito acima do limite (+1 MB de folga) é cortado antes de chegar ao serviço.
        var huge = TestPdf.Create(new string('a', 1_200_000));
        var tooLarge = await client.UploadAsync(huge);
        tooLarge.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
    }

    [Fact]
    public async Task Arquivo_e_entregue_inteiro_ou_por_intervalo()
    {
        var client = await DocumentClient.NewUserAsync(factory);
        var pdf = TestPdf.Create("Leitor de PDF");
        var created = await client.UploadOkAsync(pdf);

        var full = await client.Http.GetAsync($"/api/v1/documents/{created.Id()}/file");
        full.StatusCode.Should().Be(HttpStatusCode.OK);
        full.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        full.Headers.AcceptRanges.Should().Contain("bytes");
        (await full.Content.ReadAsByteArrayAsync()).Should().Equal(pdf);

        using var partial = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/documents/{created.Id()}/file");
        partial.Headers.Range = new RangeHeaderValue(10, 19);
        var part = await client.Http.SendAsync(partial);
        part.StatusCode.Should().Be(HttpStatusCode.PartialContent);
        part.Content.Headers.ContentRange!.ToString().Should().Be($"bytes 10-19/{pdf.Length}");
        (await part.Content.ReadAsByteArrayAsync()).Should().Equal(pdf[10..20]);

        using var outside = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/documents/{created.Id()}/file");
        outside.Headers.Range = new RangeHeaderValue(pdf.Length + 10, null);
        (await client.Http.SendAsync(outside)).StatusCode.Should().Be(HttpStatusCode.RequestedRangeNotSatisfiable);
    }

    [Fact]
    public async Task Outro_usuario_nao_ve_nem_altera_o_documento()
    {
        var owner = await DocumentClient.NewUserAsync(factory);
        var created = await owner.UploadOkAsync(TestPdf.Create("Segredo"));
        var id = created.Id();
        var intruder = await DocumentClient.NewUserAsync(factory);

        (await intruder.Http.GetAsync($"/api/v1/documents/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await intruder.Http.GetAsync($"/api/v1/documents/{id}/file")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await intruder.Http.GetAsync($"/api/v1/documents/{id}/pages")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await intruder.Http.GetAsync($"/api/v1/documents/{id}/progress")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await intruder.Http.GetAsync($"/api/v1/documents/{id}/bookmarks")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await intruder.SendJsonAsync(HttpMethod.Put, $"/api/v1/documents/{id}/title", new { title = "invadido" })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await intruder.SendJsonAsync(HttpMethod.Put, $"/api/v1/documents/{id}/favorite", new { isFavorite = true })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await intruder.SendJsonAsync(HttpMethod.Put, $"/api/v1/documents/{id}/progress", new { currentPage = 1 })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await intruder.SendJsonAsync(HttpMethod.Post, $"/api/v1/documents/{id}/bookmarks", new { page = 1 })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await intruder.SendJsonAsync(HttpMethod.Delete, $"/api/v1/documents/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Pasta de outra pessoa também não serve de destino.
        var folder = await (await owner.SendJsonAsync(HttpMethod.Post, "/api/v1/folders", new { name = "Privada" })).Content.ReadFromJsonAsync<JsonElement>();
        var mine = await intruder.UploadOkAsync(TestPdf.Create("meu"));
        (await intruder.SendJsonAsync(HttpMethod.Put, $"/api/v1/documents/{mine.Id()}/folder", new { folderId = folder.Id() }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await intruder.SendJsonAsync(HttpMethod.Delete, $"/api/v1/folders/{folder.Id()}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var list = await intruder.Http.GetFromJsonAsync<JsonElement>("/api/v1/documents");
        list.GetProperty("items").EnumerateArray().Select(d => d.Id()).Should().NotContain(id);

        (await owner.Http.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{id}")).GetProperty("title").GetString().Should().NotBe("invadido");
    }

    [Fact]
    public async Task Sem_login_e_sem_csrf_as_rotas_sao_bloqueadas()
    {
        var anonymous = factory.CreateClient();
        (await anonymous.GetAsync("/api/v1/documents")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var client = await DocumentClient.NewUserAsync(factory);
        client.Http.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        using var form = new MultipartFormDataContent { { new ByteArrayContent(TestPdf.Create("x")), "file", "a.pdf" } };
        (await client.Http.PostAsync("/api/v1/documents", form)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Biblioteca_organiza_filtra_busca_e_exclui()
    {
        var client = await DocumentClient.NewUserAsync(factory);
        var folder = await (await client.SendJsonAsync(HttpMethod.Post, "/api/v1/folders", new { name = "Faculdade" })).Content.ReadFromJsonAsync<JsonElement>();
        (await client.SendJsonAsync(HttpMethod.Post, "/api/v1/folders", new { name = "faculdade " })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var a = await client.UploadOkAsync(TestPdf.Create("Fotossintese e clorofila"), "biologia.pdf", folder.Id());
        var b = await client.UploadOkAsync(TestPdf.Create("Equacoes de segundo grau"), "matematica.pdf");
        await client.WaitProcessedAsync(a.Id());
        await client.WaitProcessedAsync(b.Id());

        (await client.SendJsonAsync(HttpMethod.Put, $"/api/v1/documents/{b.Id()}/title", new { title = "Álgebra" })).EnsureSuccessStatusCode();
        (await client.SendJsonAsync(HttpMethod.Put, $"/api/v1/documents/{b.Id()}/favorite", new { isFavorite = true })).EnsureSuccessStatusCode();
        var tagged = await (await client.SendJsonAsync(HttpMethod.Put, $"/api/v1/documents/{a.Id()}/tags", new { tags = TagsToSet }))
            .Content.ReadFromJsonAsync<JsonElement>();
        tagged.GetProperty("tags").EnumerateArray().Select(t => t.GetString()).Should().BeEquivalentTo("bio", "prova");

        async Task<Guid[]> Ids(string query) =>
            (await client.Http.GetFromJsonAsync<JsonElement>($"/api/v1/documents{query}")).GetProperty("items").EnumerateArray().Select(d => d.Id()).ToArray();

        (await Ids("?favorite=true")).Should().Equal(b.Id());
        (await Ids("?tag=PROVA")).Should().Equal(a.Id());
        (await Ids($"?folderId={folder.Id()}")).Should().Equal(a.Id());
        (await Ids("?unfiled=true")).Should().Equal(b.Id());
        (await Ids("?search=clorofila")).Should().Equal(a.Id()); // busca no texto das páginas
        (await Ids("?search=lgebra")).Should().Equal(b.Id());
        (await Ids("?sort=Title")).Should().Equal(b.Id(), a.Id());
        (await client.Http.GetAsync("/api/v1/documents?pageSize=1000")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var tags = await client.Http.GetFromJsonAsync<JsonElement[]>("/api/v1/tags");
        tags!.Select(t => t.GetProperty("name").GetString()).Should().Equal("bio", "prova");

        // Apagar a pasta não apaga documentos.
        (await client.SendJsonAsync(HttpMethod.Delete, $"/api/v1/folders/{folder.Id()}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Ids("?unfiled=true")).Should().HaveCount(2);

        // Excluir remove o registro e, pelo worker, o arquivo guardado.
        (await client.SendJsonAsync(HttpMethod.Delete, $"/api/v1/documents/{a.Id()}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.Http.GetAsync($"/api/v1/documents/{a.Id()}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Excluir_apaga_o_arquivo_do_armazenamento()
    {
        var client = await DocumentClient.NewUserAsync(factory);
        var created = await client.UploadOkAsync(TestPdf.Create("apagar"));
        await client.WaitProcessedAsync(created.Id());
        var me = await client.Http.GetFromJsonAsync<JsonElement>("/api/v1/auth/me");
        var key = $"users/{me.GetProperty("id").GetGuid():N}/documents/{created.Id():N}.pdf";

        using var scope = factory.WorkerServices.CreateScope();
        var storage = scope.ServiceProvider.GetRequiredService<IObjectStorage>();
        (await storage.OpenReadAsync(key, null, CancellationToken.None)).Should().NotBeNull();

        (await client.SendJsonAsync(HttpMethod.Delete, $"/api/v1/documents/{created.Id()}")).EnsureSuccessStatusCode();

        var deadline = DateTime.UtcNow.AddSeconds(30);
        StoredObject? file;
        while ((file = await storage.OpenReadAsync(key, null, CancellationToken.None)) is not null && DateTime.UtcNow < deadline)
        {
            await file.DisposeAsync();
            await Task.Delay(250);
        }

        file.Should().BeNull();
    }

    [Fact]
    public async Task Progresso_e_marcadores_alimentam_continuar_lendo()
    {
        var client = await DocumentClient.NewUserAsync(factory);
        var created = await client.UploadOkAsync(TestPdf.Create("um", "dois", "tres"));
        await client.WaitProcessedAsync(created.Id());
        var id = created.Id();

        (await client.Http.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{id}/progress")).GetProperty("currentPage").GetInt32().Should().Be(1);
        (await client.Http.GetFromJsonAsync<JsonElement[]>("/api/v1/documents/recent"))!.Should().BeEmpty();

        var saved = await (await client.SendJsonAsync(HttpMethod.Put, $"/api/v1/documents/{id}/progress", new { currentPage = 99, listeningSentence = 4 }))
            .Content.ReadFromJsonAsync<JsonElement>();
        saved.GetProperty("currentPage").GetInt32().Should().Be(3); // limitado ao total de páginas
        saved.GetProperty("listeningSentence").GetInt32().Should().Be(4);

        var recent = await client.Http.GetFromJsonAsync<JsonElement[]>("/api/v1/documents/recent");
        recent!.Select(d => d.Id()).Should().Equal(id);

        var bookmark = await (await client.SendJsonAsync(HttpMethod.Post, $"/api/v1/documents/{id}/bookmarks", new { page = 2, label = "Parte importante" }))
            .Content.ReadFromJsonAsync<JsonElement>();
        (await client.SendJsonAsync(HttpMethod.Post, $"/api/v1/documents/{id}/bookmarks", new { page = 9 })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var bookmarks = await client.Http.GetFromJsonAsync<JsonElement[]>($"/api/v1/documents/{id}/bookmarks");
        bookmarks!.Should().ContainSingle().Which.GetProperty("label").GetString().Should().Be("Parte importante");
        (await client.SendJsonAsync(HttpMethod.Delete, $"/api/v1/documents/{id}/bookmarks/{bookmark.Id()}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }
}
