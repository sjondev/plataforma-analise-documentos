using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Channels;
using AnaliseDocumentos.Domain.Documents;
using AnaliseDocumentos.Infrastructure.Persistence;
using AnaliseDocumentos.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AnaliseDocumentos.IntegrationTests;

[Collection(PlatformTestGroup.Name)]
public sealed class ProcessingTests(PlatformFactory factory)
{
    [Fact]
    public async Task Navegador_recebe_o_progresso_em_tempo_real_so_dos_proprios_documentos()
    {
        var cookies = new CookieContainer();
        var http = factory.CreateDefaultClient(new CookieContainerHandler(cookies));
        var client = new AuthClient(http, factory.Emails);
        var email = AuthClient.NewEmail();
        await client.RegisterConfirmedAsync(email);
        (await client.LoginAsync(email)).EnsureSuccessStatusCode();

        var received = Channel.CreateUnbounded<JsonElement>();
        await using var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, "/api/hubs/documents"), o =>
            {
                o.Transports = HttpTransportType.LongPolling;
                o.HttpMessageHandlerFactory = _ => new CookieContainerHandler(cookies) { InnerHandler = factory.Server.CreateHandler() };
            })
            .Build();
        hub.On<JsonElement>("documentProgress", m => received.Writer.TryWrite(m));
        await hub.StartAsync();

        // Documento de outra pessoa não pode aparecer neste canal.
        var other = await DocumentClient.NewUserAsync(factory);
        var foreign = await other.UploadOkAsync(TestPdf.Create("alheio"));

        var created = await client.UploadOkAsync(TestPdf.Create("um", "dois", "tres", "quatro"));
        var statuses = new List<string>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await foreach (var message in received.Reader.ReadAllAsync(timeout.Token))
        {
            message.GetProperty("documentId").GetGuid().Should().NotBe(foreign.Id());
            if (message.GetProperty("documentId").GetGuid() != created.Id())
            {
                continue;
            }

            statuses.Add(message.GetProperty("status").GetString()!);
            if (statuses[^1] == "Ready")
            {
                message.GetProperty("progressPercent").GetInt32().Should().Be(100);
                message.GetProperty("pageCount").GetInt32().Should().Be(4);
                break;
            }
        }

        statuses.Should().Contain("Processing").And.EndWith("Ready");
    }

    [Fact]
    public async Task Reprocessar_retoma_sem_refazer_paginas_prontas()
    {
        var client = await DocumentClient.NewUserAsync(factory);
        var created = await client.UploadOkAsync(TestPdf.Create("pagina um", "pagina dois", "pagina tres"));
        var id = created.Id();
        await client.WaitProcessedAsync(id);

        // Simula uma queda no meio: página 1 pronta (com texto marcado), páginas 2 e 3 pendentes, documento com falha.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.DocumentPages.Where(p => p.DocumentId == id && p.Number == 1)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Text, "JA PROCESSADA"));
            await db.DocumentPages.Where(p => p.DocumentId == id && p.Number > 1)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PageStatus.Pending).SetProperty(p => p.Text, (string?)null));
            await db.Documents.Where(d => d.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, DocumentStatus.Failed).SetProperty(d => d.PagesProcessed, 1));
        }

        (await client.SendJsonAsync(HttpMethod.Post, $"/api/v1/documents/{id}/reprocess")).StatusCode.Should().Be(HttpStatusCode.Accepted);
        var doc = await client.WaitProcessedAsync(id);
        doc.GetProperty("status").GetString().Should().Be("Ready");

        var pages = (await client.Http.GetFromJsonAsync<JsonElement[]>($"/api/v1/documents/{id}/pages"))!;
        pages.Select(p => p.GetProperty("text").GetString()).Should().Equal("JA PROCESSADA", "pagina dois", "pagina tres");

        (await client.SendJsonAsync(HttpMethod.Post, $"/api/v1/documents/{id}/reprocess")).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }
}
