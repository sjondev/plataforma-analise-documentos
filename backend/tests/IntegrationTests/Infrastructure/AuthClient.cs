using System.Net.Http.Json;
using System.Text.Json;

namespace AnaliseDocumentos.IntegrationTests.Infrastructure;

/// <summary>Cliente que se comporta como o frontend: busca o token CSRF e o envia no cabeçalho.</summary>
internal sealed class AuthClient(HttpClient http, CapturingEmailSender? emails = null)
{
    public HttpClient Http { get; } = http;

    public async Task RefreshCsrfAsync()
    {
        var body = await Http.GetFromJsonAsync<JsonElement>("/api/v1/auth/csrf");
        Http.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        Http.DefaultRequestHeaders.Add("X-XSRF-TOKEN", body.GetProperty("token").GetString());
    }

    public async Task<HttpResponseMessage> RegisterAsync(string email, string password = "senha-forte-123", string name = "Maria")
    {
        await RefreshCsrfAsync();
        return await Http.PostAsJsonAsync("/api/v1/auth/register", new { email, password, displayName = name });
    }

    /// <summary>Cadastra e confirma o e-mail pelo link recebido, como um usuário real.</summary>
    public async Task RegisterConfirmedAsync(string email, string password = "senha-forte-123", string name = "Maria")
    {
        (await RegisterAsync(email, password, name)).EnsureSuccessStatusCode();
        var (userId, token, _) = emails!.LastLink(email, "Confirme seu e-mail");
        await RefreshCsrfAsync();
        (await Http.PostAsJsonAsync("/api/v1/auth/confirm-email", new { userId, token })).EnsureSuccessStatusCode();
    }

    public async Task<HttpResponseMessage> PostAsync(string url, object body)
    {
        await RefreshCsrfAsync();
        return await Http.PostAsJsonAsync(url, body);
    }

    public async Task<HttpResponseMessage> LoginAsync(string email, string password = "senha-forte-123")
    {
        await RefreshCsrfAsync();
        var response = await Http.PostAsJsonAsync("/api/v1/auth/login", new { email, password, rememberMe = false });
        await RefreshCsrfAsync(); // o token muda depois do login, como no frontend
        return response;
    }

    public static string NewEmail() => $"{Guid.NewGuid():N}@exemplo.com";
}
