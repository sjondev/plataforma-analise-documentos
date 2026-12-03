using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace AnaliseDocumentos.IntegrationTests.Infrastructure;

/// <summary>Ações de biblioteca feitas como o frontend faria (com CSRF e sessão).</summary>
internal static class DocumentClient
{
    public static async Task<AuthClient> NewUserAsync(PlatformFactory factory)
    {
        var client = new AuthClient(factory.CreateClient(), factory.Emails);
        var email = AuthClient.NewEmail();
        await client.RegisterConfirmedAsync(email);
        (await client.LoginAsync(email)).EnsureSuccessStatusCode();
        return client;
    }

    public static async Task<HttpResponseMessage> UploadAsync(this AuthClient client, byte[] content, string fileName = "relatorio.pdf", string query = "", Guid? folderId = null)
    {
        await client.RefreshCsrfAsync();
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "file", fileName);
        if (folderId is not null)
        {
            form.Add(new StringContent(folderId.Value.ToString()), "folderId");
        }

        return await client.Http.PostAsync($"/api/v1/documents{query}", form);
    }

    public static async Task<JsonElement> UploadOkAsync(this AuthClient client, byte[] content, string fileName = "relatorio.pdf", Guid? folderId = null)
    {
        var response = await client.UploadAsync(content, fileName, "?allowDuplicate=true", folderId);
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>Espera o worker terminar (Ready ou Failed).</summary>
    public static async Task<JsonElement> WaitProcessedAsync(this AuthClient client, Guid id, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(60));
        while (true)
        {
            var doc = await client.Http.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{id}");
            var status = doc.GetProperty("status").GetString();
            if (status is "Ready" or "Failed")
            {
                return doc;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"Documento ainda em {status}.");
            }

            await Task.Delay(250);
        }
    }

    /// <summary>Espera o índice de busca (trechos e embeddings) ficar pronto.</summary>
    public static async Task WaitIndexedAsync(this AuthClient client, Guid id, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromMinutes(2));
        while (true)
        {
            var doc = await client.Http.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{id}");
            var index = doc.GetProperty("indexStatus").GetString();
            if (index is "Indexed" or "Failed")
            {
                return;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"Índice ainda em {index}.");
            }

            await Task.Delay(250);
        }
    }

    public static async Task<HttpResponseMessage> SendJsonAsync(this AuthClient client, HttpMethod method, string url, object? body = null)
    {
        await client.RefreshCsrfAsync();
        using var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await client.Http.SendAsync(request);
    }

    public static Guid Id(this JsonElement element) => element.GetProperty("id").GetGuid();
}
