using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AnaliseDocumentos.Application.Common.Storage;
using AnaliseDocumentos.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace AnaliseDocumentos.IntegrationTests;

/// <summary>
/// Áudio baixável do "Ouvir" (melhoria da Fase 8): voz real (Piper no container "tts"), storage real e worker real.
/// </summary>
[Collection(PlatformTestGroup.Name)]
public sealed class AudioTests(PlatformFactory factory)
{
    private static readonly TimeSpan Slow = TimeSpan.FromMinutes(3);

    private static byte[] Book() => TestPdf.Create(
        "Capitulo um. A plataforma le o documento em voz alta para voce ouvir sem precisar parar o que esta fazendo. " +
        "Cada frase vira fala em portugues do Brasil, com uma voz gratuita que roda no proprio servidor.",
        string.Empty,
        "Capitulo dois. O audio fica guardado e pode ser baixado para ouvir offline quantas vezes quiser. " +
        "Documentos longos podem ser gerados por capitulo, para ficar mais rapido.");

    [Fact]
    public async Task Gera_audio_do_documento_inteiro_baixa_com_range_e_reaproveita_pedido_igual()
    {
        var client = await DocumentClient.NewUserAsync(factory);
        var doc = await client.UploadOkAsync(Book(), "livro.pdf");
        (await client.WaitProcessedAsync(doc.Id(), Slow)).GetProperty("status").GetString().Should().Be("Ready");

        var status = await client.Http.GetFromJsonAsync<JsonElement>("/api/v1/audio/status");
        status.GetProperty("available").GetBoolean().Should().BeTrue(status.ToString());
        status.GetProperty("provider").GetString().Should().Be("Local");
        status.GetProperty("voices").EnumerateArray().Select(v => v.GetProperty("id").GetString())
            .Should().Contain("pt_BR-cadu-medium");

        var response = await client.SendJsonAsync(HttpMethod.Post, $"/api/v1/documents/{doc.Id()}/audios", new { });
        response.StatusCode.Should().Be(HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync());
        var audio = await response.Content.ReadFromJsonAsync<JsonElement>();
        audio.GetProperty("pageStart").GetInt32().Should().Be(1);
        audio.GetProperty("pageEnd").GetInt32().Should().Be(3);
        audio.GetProperty("voice").GetString().Should().Be("pt_BR-cadu-medium");

        var ready = await WaitAudioAsync(client, doc.Id(), audio.Id());
        ready.GetProperty("status").GetString().Should().Be("Ready", ready.ToString());
        ready.GetProperty("durationSeconds").GetDouble().Should().BeGreaterThan(10, "o texto tem várias frases");

        // A biblioteca vê o áudio do documento inteiro numa chamada só (botão "Baixar áudio").
        var library = await client.Http.GetFromJsonAsync<JsonElement>("/api/v1/audio/library");
        var item = library.EnumerateArray().Single(i => i.GetProperty("documentId").GetGuid() == doc.Id());
        item.GetProperty("audioId").GetGuid().Should().Be(audio.Id());
        item.GetProperty("status").GetString().Should().Be("Ready");
        ready.GetProperty("skippedPages").GetInt32().Should().Be(1, "a página 2 não tem texto");
        var size = ready.GetProperty("sizeBytes").GetInt64();
        size.Should().BeGreaterThan(10_000);

        // Arquivo inteiro, como anexo, com nome do documento.
        var url = $"/api/v1/documents/{doc.Id()}/audios/{audio.Id()}/file";
        using (var file = await client.Http.GetAsync(url))
        {
            file.StatusCode.Should().Be(HttpStatusCode.OK);
            file.Content.Headers.ContentType!.MediaType.Should().Be("audio/mpeg");
            file.Content.Headers.ContentDisposition!.DispositionType.Should().Be("attachment");
            file.Content.Headers.ContentDisposition.FileNameStar.Should().Be("livro.mp3");
            var bytes = await file.Content.ReadAsByteArrayAsync();
            bytes.LongLength.Should().Be(size);
            // Começa com um quadro MP3 (sincronismo 0xFFE).
            (bytes[0] == 0xFF && (bytes[1] & 0xE0) == 0xE0).Should().BeTrue("o arquivo deve ser um MP3");
        }

        // Parte do arquivo (o player pula para o meio sem baixar tudo).
        using (var request = new HttpRequestMessage(HttpMethod.Get, url + "?download=false"))
        {
            request.Headers.Range = new RangeHeaderValue(100, 199);
            using var partial = await client.Http.SendAsync(request);
            partial.StatusCode.Should().Be(HttpStatusCode.PartialContent);
            partial.Content.Headers.ContentDisposition!.DispositionType.Should().Be("inline");
            (await partial.Content.ReadAsByteArrayAsync()).Should().HaveCount(100);
            partial.Content.Headers.ContentRange!.ToString().Should().Be($"bytes 100-199/{size}");
        }

        // Pedir de novo o mesmo áudio não gera outro: devolve o que já existe.
        var again = await client.SendJsonAsync(HttpMethod.Post, $"/api/v1/documents/{doc.Id()}/audios", new { pageStart = 1, pageEnd = 3 });
        again.StatusCode.Should().Be(HttpStatusCode.OK);
        (await again.Content.ReadFromJsonAsync<JsonElement>()).Id().Should().Be(audio.Id());

        // Outra pessoa não vê nem baixa.
        var other = await DocumentClient.NewUserAsync(factory);
        (await other.Http.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await other.Http.GetAsync($"/api/v1/documents/{doc.Id()}/audios")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Apagar o documento apaga o MP3 guardado.
        var key = await StorageKeyAsync(audio.Id());
        (await client.SendJsonAsync(HttpMethod.Delete, $"/api/v1/documents/{doc.Id()}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await WaitDeletedAsync(key);
    }

    [Fact]
    public async Task Capitulo_por_paginas_tem_nome_proprio_e_pode_ser_apagado()
    {
        var client = await DocumentClient.NewUserAsync(factory);
        var doc = await client.UploadOkAsync(Book(), "livro.pdf");
        await client.WaitProcessedAsync(doc.Id(), Slow);

        var response = await client.SendJsonAsync(HttpMethod.Post, $"/api/v1/documents/{doc.Id()}/audios",
            new { pageStart = 3, pageEnd = 3, title = "Capítulo 2", speed = 1.5 });
        response.StatusCode.Should().Be(HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync());
        var audio = await response.Content.ReadFromJsonAsync<JsonElement>();
        var ready = await WaitAudioAsync(client, doc.Id(), audio.Id());
        ready.GetProperty("status").GetString().Should().Be("Ready", ready.ToString());
        ready.GetProperty("speed").GetDouble().Should().Be(1.5);
        ready.GetProperty("title").GetString().Should().Be("Capítulo 2");

        using (var file = await client.Http.GetAsync($"/api/v1/documents/{doc.Id()}/audios/{audio.Id()}/file"))
        {
            file.Content.Headers.ContentDisposition!.FileNameStar.Should().Be("livro - Capítulo 2.mp3");
        }

        var list = await client.Http.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{doc.Id()}/audios");
        list.GetArrayLength().Should().Be(1);

        var key = await StorageKeyAsync(audio.Id());
        (await client.SendJsonAsync(HttpMethod.Delete, $"/api/v1/documents/{doc.Id()}/audios/{audio.Id()}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.Http.GetAsync($"/api/v1/documents/{doc.Id()}/audios/{audio.Id()}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        await WaitDeletedAsync(key);
    }

    [Fact]
    public async Task Pedido_invalido_e_paginas_sem_texto_sao_explicados()
    {
        var client = await DocumentClient.NewUserAsync(factory);
        var doc = await client.UploadOkAsync(Book(), "livro.pdf");
        await client.WaitProcessedAsync(doc.Id(), Slow);
        var url = $"/api/v1/documents/{doc.Id()}/audios";

        (await client.SendJsonAsync(HttpMethod.Post, url, new { pageStart = 9 })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.SendJsonAsync(HttpMethod.Post, url, new { pageStart = 3, pageEnd = 2 })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.SendJsonAsync(HttpMethod.Post, url, new { speed = 5 })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.SendJsonAsync(HttpMethod.Post, url, new { voice = "nao-existe" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Página só com imagem: falha com explicação, sem travar a fila.
        var response = await client.SendJsonAsync(HttpMethod.Post, url, new { pageStart = 2, pageEnd = 2 });
        var audio = await response.Content.ReadFromJsonAsync<JsonElement>();
        var failed = await WaitAudioAsync(client, doc.Id(), audio.Id());
        failed.GetProperty("status").GetString().Should().Be("Failed");
        failed.GetProperty("failureReason").GetString().Should().Contain("texto");

        // Sem login, nada.
        var anonymous = factory.CreateClient();
        (await anonymous.GetAsync("/api/v1/audio/status")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Voz_paga_vai_para_o_worker_de_ia_e_respeita_a_cota_do_mes()
    {
        var client = await DocumentClient.NewUserAsync(factory);
        var doc = await client.UploadOkAsync(Book(), "livro.pdf");
        (await client.WaitProcessedAsync(doc.Id(), Slow)).GetProperty("status").GetString().Should().Be("Ready");

        // As vozes pagas aparecem marcadas, mas a padrão continua a grátis.
        var status = await client.Http.GetFromJsonAsync<JsonElement>("/api/v1/audio/status");
        var voices = status.GetProperty("voices").EnumerateArray().ToList();
        voices.Single(v => v.GetProperty("isDefault").GetBoolean()).GetProperty("id").GetString().Should().Be("pt_BR-cadu-medium");
        var paid = voices.Single(v => v.GetProperty("id").GetString() == "azure:pt-BR-FranciscaNeural");
        paid.GetProperty("isPaid").GetBoolean().Should().BeTrue();
        status.GetProperty("paidQuota").GetProperty("usedCharacters").GetInt32().Should().Be(0);
        status.GetProperty("paidQuota").GetProperty("limitCharacters").GetInt32().Should().Be(300);

        var url = $"/api/v1/documents/{doc.Id()}/audios";
        var response = await client.SendJsonAsync(HttpMethod.Post, url, new { pageStart = 1, pageEnd = 1, voice = "azure:pt-BR-FranciscaNeural", speed = 1.25 });
        response.StatusCode.Should().Be(HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync());
        var audio = await response.Content.ReadFromJsonAsync<JsonElement>();
        audio.GetProperty("isPaid").GetBoolean().Should().BeTrue();
        audio.GetProperty("provider").GetString().Should().Be("Azure");

        var ready = await WaitAudioAsync(client, doc.Id(), audio.Id());
        ready.GetProperty("status").GetString().Should().Be("Ready", ready.ToString());
        ready.GetProperty("sizeBytes").GetInt64().Should().BeGreaterThan(5_000);
        factory.Azure.Requests.Should().Contain(s => s.Contains("<voice name=\"pt-BR-FranciscaNeural\">", StringComparison.Ordinal)
            && s.Contains("rate=\"+25%\"", StringComparison.Ordinal) && s.Contains("plataforma", StringComparison.Ordinal));

        // O que foi gasto entra na cota; outro trecho passaria do limite do mês (300 caracteres no teste).
        status = await client.Http.GetFromJsonAsync<JsonElement>("/api/v1/audio/status");
        var used = status.GetProperty("paidQuota").GetProperty("usedCharacters").GetInt32();
        used.Should().BeGreaterThan(100);

        // Apagar o áudio não devolve a cota: a voz paga já cobrou pelo que foi enviado.
        (await client.SendJsonAsync(HttpMethod.Delete, $"{url}/{audio.Id()}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        status = await client.Http.GetFromJsonAsync<JsonElement>("/api/v1/audio/status");
        status.GetProperty("paidQuota").GetProperty("usedCharacters").GetInt32().Should().Be(used);
        var over = await client.SendJsonAsync(HttpMethod.Post, url, new { pageStart = 3, pageEnd = 3, voice = "azure:pt-BR-FranciscaNeural" });
        over.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await over.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString().Should().Be("tts_quota_exceeded");

        // A voz grátis não tem cota.
        (await client.SendJsonAsync(HttpMethod.Post, url, new { pageStart = 3, pageEnd = 3 })).StatusCode.Should().Be(HttpStatusCode.Accepted);
    }

    private static async Task<JsonElement> WaitAudioAsync(AuthClient client, Guid documentId, Guid audioId)
    {
        var deadline = DateTime.UtcNow + Slow;
        while (true)
        {
            var audio = await client.Http.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{documentId}/audios/{audioId}");
            if (audio.GetProperty("status").GetString() is "Ready" or "Failed")
            {
                return audio;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"Áudio ainda em {audio.GetProperty("status").GetString()}.");
            }

            await Task.Delay(300);
        }
    }

    private async Task<string> StorageKeyAsync(Guid audioId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AnaliseDocumentos.Infrastructure.Persistence.AppDbContext>();
        var audio = await db.DocumentAudios.FindAsync(audioId);
        return audio!.StorageKey!;
    }

    private async Task WaitDeletedAsync(string key)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (true)
        {
            using var scope = factory.WorkerServices.CreateScope();
            var storage = scope.ServiceProvider.GetRequiredService<IObjectStorage>();
            await using var file = await storage.OpenReadAsync(key, null, CancellationToken.None);
            if (file is null)
            {
                return;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"O arquivo {key} não foi apagado.");
            }

            await Task.Delay(300);
        }
    }
}
