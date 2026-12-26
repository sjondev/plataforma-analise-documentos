using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AnaliseDocumentos.Api.Security;

public sealed class HttpSecurityOptions
{
    public const string Section = "Security";

    /// <summary>Origens do frontend que podem chamar a API com cookie (ex.: https://app.exemplo.com).</summary>
    [MinLength(1, ErrorMessage = "Security:AllowedOrigins precisa ter pelo menos uma origem.")]
    public string[] AllowedOrigins { get; set; } = [];

    /// <summary>Requisições por minuto por usuário (ou por IP, sem login).</summary>
    [Range(1, 100_000)]
    public int RequestsPerMinute { get; set; } = 300;

    /// <summary>Tentativas por minuto por IP em cadastro, login e recuperação de senha.</summary>
    [Range(1, 10_000)]
    public int AuthAttemptsPerMinute { get; set; } = 10;

    /// <summary>Perguntas ao chat e pedidos de análise por usuário por minuto.</summary>
    [Range(1, 1000)]
    public int AiRequestsPerMinute { get; set; } = 20;

    /// <summary>
    /// Redes (CIDR) dos proxies na frente da API, como o nginx do app web e o Caddy do servidor. Só deles o
    /// X-Forwarded-For é aceito para saber o IP real de quem acessa (limites por IP e registro de atividades).
    /// Vazio = usa o IP da conexão. Só configure redes que ninguém de fora alcança diretamente.
    /// </summary>
    public string[] TrustedProxies { get; set; } = [];
}

/// <summary>Limites de uso, CORS restrito e cabeçalhos de segurança.</summary>
public static class HttpSecuritySetup
{
    public const string CorsPolicy = "Frontend";
    public const string AuthRateLimit = "auth";

    /// <summary>Rotas que chamam a IA (custo por chamada): limite por usuário.</summary>
    public const string AiRateLimit = "ai";

    public static IServiceCollection AddHttpSecurity(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<HttpSecurityOptions>().Bind(configuration.GetSection(HttpSecurityOptions.Section))
            .ValidateDataAnnotations().ValidateOnStart();
        var options = configuration.GetSection(HttpSecurityOptions.Section).Get<HttpSecurityOptions>() ?? new();

        services.Configure<ForwardedHeadersOptions>(forwarded =>
        {
            forwarded.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            forwarded.KnownNetworks.Clear();
            forwarded.KnownProxies.Clear();
            // Sem limite de saltos: percorre o X-Forwarded-For da direita para a esquerda enquanto o IP for de um
            // proxy confiável e para no primeiro que não é (o do cliente).
            forwarded.ForwardLimit = null;
            foreach (var cidr in options.TrustedProxies)
            {
                var network = System.Net.IPNetwork.Parse(cidr);
                forwarded.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(network.BaseAddress, network.PrefixLength));
            }
        });

        services.AddCors(cors => cors.AddPolicy(CorsPolicy, policy => policy
            .WithOrigins(options.AllowedOrigins)
            .AllowCredentials()
            .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE")
            .WithHeaders("Content-Type", AuthenticationSetup.CsrfHeader, "Accept")
            .SetPreflightMaxAge(TimeSpan.FromHours(1))));

        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.OnRejected = async (context, token) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter = ((int)retryAfter.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                await context.HttpContext.Response.WriteAsJsonAsync(
                    new ProblemDetails
                    {
                        Status = StatusCodes.Status429TooManyRequests,
                        Title = "Muitas requisições",
                        Detail = "Você fez muitas requisições em pouco tempo. Aguarde um pouco e tente de novo.",
                    },
                    options: null,
                    contentType: "application/problem+json",
                    cancellationToken: token);
            };

            // Limite geral: por usuário logado, ou por IP para quem não entrou.
            limiter.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
                RateLimitPartition.GetFixedWindowLimiter(PartitionKey(ctx), _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = options.RequestsPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));

            // Limite forte nas rotas de senha, contra tentativa de adivinhar senhas e spam de e-mail.
            limiter.AddPolicy(AuthRateLimit, ctx =>
                RateLimitPartition.GetFixedWindowLimiter("ip:" + ClientIp(ctx), _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = options.AuthAttemptsPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));

            limiter.AddPolicy(AiRateLimit, ctx =>
                RateLimitPartition.GetFixedWindowLimiter("ai:" + PartitionKey(ctx), _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = options.AiRequestsPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));
        });

        services.AddHsts(hsts =>
        {
            hsts.MaxAge = TimeSpan.FromDays(365);
            hsts.IncludeSubDomains = true;
        });

        return services;
    }

    /// <summary>Primeiro middleware: troca o IP da conexão pelo do cliente quando vem de um proxy confiável.</summary>
    public static IApplicationBuilder UseTrustedProxies(this WebApplication app)
    {
        var options = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<HttpSecurityOptions>>().Value;
        return options.TrustedProxies.Length > 0 ? app.UseForwardedHeaders() : app;
    }

    public static IApplicationBuilder UseHttpSecurity(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
        }

        app.Use(async (context, next) =>
        {
            var headers = context.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
            headers["Cross-Origin-Opener-Policy"] = "same-origin";
            // A API só devolve JSON: nada pode ser executado nem embutido a partir dela.
            // A página do Swagger (só em desenvolvimento) precisa carregar seus scripts.
            if (!context.Request.Path.StartsWithSegments("/swagger"))
            {
                headers.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";
            }

            await next();
        });

        app.UseCors(CorsPolicy);
        return app;
    }

    private static string PartitionKey(HttpContext context) =>
        context.User.FindFirstValue(ClaimTypes.NameIdentifier) is { } userId ? "user:" + userId : "ip:" + ClientIp(context);

    private static string ClientIp(HttpContext context) => context.Connection.RemoteIpAddress?.ToString() ?? "desconhecido";
}
