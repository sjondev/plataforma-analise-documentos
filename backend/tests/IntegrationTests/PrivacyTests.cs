using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AnaliseDocumentos.Application.Common.Storage;
using AnaliseDocumentos.Infrastructure.Persistence;
using AnaliseDocumentos.Infrastructure.Privacy;
using AnaliseDocumentos.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AnaliseDocumentos.IntegrationTests;

/// <summary>LGPD: baixar todos os dados, excluir a conta (com tudo) e apagar o que passou do prazo de guarda.</summary>
[Collection(PlatformTestGroup.Name)]
public sealed class PrivacyTests(PlatformFactory factory)
{
    [Fact]
    public async Task Exportar_meus_dados_gera_zip_com_conta_documentos_pdf_e_estudo()
    {
        var client = await DocumentClient.NewUserAsync(factory);
        var id = (await client.UploadOkAsync(TestPdf.Create("Contrato de aluguel", "Clausula de multa"), "contrato.pdf")).Id();
        await client.WaitProcessedAsync(id);
        (await client.SendJsonAsync(HttpMethod.Post, $"/api/v1/documents/{id}/flashcards", new { front = "Qual a multa?", back = "10%", page = 1 })).EnsureSuccessStatusCode();

        // Outra pessoa, para conferir que nada dela entra no arquivo.
        var other = await DocumentClient.NewUserAsync(factory);
        var otherId = (await other.UploadOkAsync(TestPdf.Create("Segredo da outra pessoa"), "outra.pdf")).Id();

        var response = await client.Http.GetAsync("/api/v1/account/export");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/zip");
        await using var body = await response.Content.ReadAsStreamAsync();
        using var zip = new ZipArchive(body, ZipArchiveMode.Read);
        var names = zip.Entries.Select(e => e.FullName).ToList();
        names.Should().Contain(["LEIA-ME.txt", "conta.json", "documentos.json", "flashcards.json", "registro-de-atividades.json", $"documentos/{id:N}/contrato.pdf", $"documentos/{id:N}/paginas.json"]);
        names.Should().NotContain(n => n.Contains(otherId.ToString("N"), StringComparison.Ordinal));

        string Read(string name)
        {
            using var reader = new StreamReader(zip.GetEntry(name)!.Open());
            return reader.ReadToEnd();
        }

        Read("conta.json").Should().Contain("\"Email\"");
        Read("flashcards.json").Should().Contain("Qual a multa?");
        Read($"documentos/{id:N}/paginas.json").Should().Contain("Clausula de multa");
        Read("registro-de-atividades.json").Should().Contain("auth.login_succeeded");
        using var pdf = zip.GetEntry($"documentos/{id:N}/contrato.pdf")!.Open();
        var header = new byte[5];
        await pdf.ReadExactlyAsync(header);
        header.Should().Equal("%PDF-"u8.ToArray());
    }

    [Fact]
    public async Task Excluir_conta_pede_a_senha_e_apaga_tudo_inclusive_os_arquivos()
    {
        var email = AuthClient.NewEmail();
        var client = new AuthClient(factory.CreateClient(), factory.Emails);
        await client.RegisterConfirmedAsync(email);
        (await client.LoginAsync(email)).EnsureSuccessStatusCode();
        var me = await client.Http.GetFromJsonAsync<JsonElement>("/api/v1/auth/me");
        var userId = me.GetProperty("id").GetGuid();
        var id = (await client.UploadOkAsync(TestPdf.Create("apagar a conta"))).Id();
        await client.WaitProcessedAsync(id);
        (await client.SendJsonAsync(HttpMethod.Post, $"/api/v1/documents/{id}/highlights", new { page = 1, note = "minha nota", color = "yellow" })).EnsureSuccessStatusCode();
        var key = $"users/{userId:N}/documents/{id:N}.pdf";

        var other = await DocumentClient.NewUserAsync(factory);
        var otherId = (await other.UploadOkAsync(TestPdf.Create("continua aqui"))).Id();

        var wrong = await client.SendJsonAsync(HttpMethod.Delete, "/api/v1/account", new { password = "senha-errada" });
        wrong.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.Http.GetAsync($"/api/v1/documents/{id}")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await client.SendJsonAsync(HttpMethod.Delete, "/api/v1/account", new { password = "senha-forte-123" })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Sessão encerrada, login não funciona mais, e nada da pessoa sobra no banco.
        (await client.Http.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var again = new AuthClient(factory.CreateClient(), factory.Emails);
        (await again.LoginAsync(email)).IsSuccessStatusCode.Should().BeFalse();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Users.AnyAsync(u => u.Id == userId)).Should().BeFalse();
            (await db.Documents.AnyAsync(d => d.OwnerId == userId)).Should().BeFalse();
            (await db.DocumentPages.AnyAsync(p => p.DocumentId == id)).Should().BeFalse();
            (await db.Highlights.AnyAsync(h => h.OwnerId == userId)).Should().BeFalse();
            (await db.UserSessions.AnyAsync(s => s.UserId == userId)).Should().BeFalse();
            (await db.AuditEvents.AnyAsync(a => a.UserId == userId && a.Type == "privacy.account_deleted")).Should().BeTrue();
        }

        // O PDF sai do armazenamento (worker, pela fila).
        using var workerScope = factory.WorkerServices.CreateScope();
        var storage = workerScope.ServiceProvider.GetRequiredService<IObjectStorage>();
        var deadline = DateTime.UtcNow.AddSeconds(30);
        StoredObject? file;
        while ((file = await storage.OpenReadAsync(key, null, CancellationToken.None)) is not null && DateTime.UtcNow < deadline)
        {
            await file.DisposeAsync();
            await Task.Delay(250);
        }

        file.Should().BeNull();

        // A outra pessoa não foi afetada.
        (await other.Http.GetAsync($"/api/v1/documents/{otherId}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Termo_do_modo_sigiloso_grava_aceite_com_versao_e_data_e_recusa_versao_antiga()
    {
        var client = await DocumentClient.NewUserAsync(factory);
        var term = await client.Http.GetFromJsonAsync<JsonElement>("/api/v1/account/terms/confidential-mode");
        term.GetProperty("needsAcceptance").GetBoolean().Should().BeTrue();
        term.GetProperty("acceptedVersion").ValueKind.Should().Be(JsonValueKind.Null);
        term.GetProperty("text").GetString().Should().Contain("não é enviado ao servidor");
        var version = term.GetProperty("version").GetInt32();

        var stale = await client.SendJsonAsync(HttpMethod.Post, "/api/v1/account/terms/confidential-mode/acceptances", new { version = version + 1 });
        stale.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var accepted = await client.SendJsonAsync(HttpMethod.Post, "/api/v1/account/terms/confidential-mode/acceptances", new { version });
        accepted.StatusCode.Should().Be(HttpStatusCode.OK);
        var after = await client.Http.GetFromJsonAsync<JsonElement>("/api/v1/account/terms/confidential-mode");
        after.GetProperty("needsAcceptance").GetBoolean().Should().BeFalse();
        after.GetProperty("acceptedVersion").GetInt32().Should().Be(version);
        after.GetProperty("acceptedAt").GetDateTimeOffset().Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));

        // Outra conta continua precisando aceitar.
        var other = await DocumentClient.NewUserAsync(factory);
        (await other.Http.GetFromJsonAsync<JsonElement>("/api/v1/account/terms/confidential-mode")).GetProperty("needsAcceptance").GetBoolean().Should().BeTrue();

        // O aceite entra no arquivo de "baixar meus dados" e no registro de atividades.
        await using var body = await client.Http.GetStreamAsync("/api/v1/account/export");
        using var zip = new ZipArchive(body, ZipArchiveMode.Read);
        using var reader = new StreamReader(zip.GetEntry("termos-aceitos.json")!.Open());
        var terms = await reader.ReadToEndAsync();
        terms.Should().Contain("modo-sigiloso");
        using var audit = new StreamReader(zip.GetEntry("registro-de-atividades.json")!.Open());
        (await audit.ReadToEndAsync()).Should().Contain("privacy.term_accepted");

        (await factory.CreateClient().GetAsync("/api/v1/account/terms/confidential-mode")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Retencao_apaga_contas_nao_confirmadas_antigas_e_auditoria_vencida()
    {
        var pending = new AuthClient(factory.CreateClient(), factory.Emails);
        var email = AuthClient.NewEmail();
        (await pending.RegisterAsync(email)).EnsureSuccessStatusCode();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.SingleAsync(u => u.Email == email);
        user.CreatedAt = DateTimeOffset.UtcNow.AddDays(-8);
        db.AuditEvents.Add(new AnaliseDocumentos.Domain.Auditing.AuditEvent("teste.antigo", user.Id, DateTimeOffset.UtcNow.AddDays(-181)));
        await db.SaveChangesAsync();

        var result = await scope.ServiceProvider.GetRequiredService<RetentionService>().RunOnceAsync(CancellationToken.None);

        result.UnconfirmedAccounts.Should().BeGreaterThanOrEqualTo(1);
        result.AuditEvents.Should().BeGreaterThanOrEqualTo(1);
        (await db.Users.AnyAsync(u => u.Email == email)).Should().BeFalse();
        (await db.AuditEvents.AnyAsync(a => a.Type == "teste.antigo")).Should().BeFalse();
    }
}
