using AnaliseDocumentos.Infrastructure.Ai;
using AnaliseDocumentos.Api.Authorization;
using AnaliseDocumentos.Api.Configuration;
using AnaliseDocumentos.Api.Errors;
using AnaliseDocumentos.Api.Health;
using AnaliseDocumentos.Api.Security;
using AnaliseDocumentos.Api.Validation;
using AnaliseDocumentos.Api.Realtime;
using AnaliseDocumentos.Application;
using AnaliseDocumentos.Application.Auth;
using AnaliseDocumentos.Infrastructure.Messaging;
using AnaliseDocumentos.Infrastructure.Storage;
using FluentValidation;
using AnaliseDocumentos.Infrastructure;
using AnaliseDocumentos.Infrastructure.Identity;
using AnaliseDocumentos.Infrastructure.Persistence;
using System.Globalization;
using Asp.Versioning;
using AnaliseDocumentos.Infrastructure.Observability;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using Serilog;
using Serilog.Formatting.Compact;

Log.Logger = new LoggerConfiguration().WriteTo.Console(formatProvider: CultureInfo.InvariantCulture).CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    builder.Host.UseSerilog((context, services, logger) =>
    {
        logger.ReadFrom.Configuration(context.Configuration)
            .ReadFrom.Services(services)
            .Enrich.FromLogContext()
            .Enrich.WithProperty("Application", "AnaliseDocumentos.Api")
            .WriteToOtlpIfEnabled(context.Configuration, "analise-documentos-api");

        if (context.HostingEnvironment.IsDevelopment())
        {
            logger.WriteTo.Console(formatProvider: CultureInfo.InvariantCulture);
        }
        else
        {
            logger.WriteTo.Console(new RenderedCompactJsonFormatter());
        }
    });

    builder.Services.AddControllers(options =>
    {
        options.Filters.Add<ValidationFilter>();
        // Toda requisição que altera dados exige o token antiforgery (proteção CSRF para o cookie de sessão).
        options.Filters.Add<ValidateAntiforgeryFilter>();
    }).AddJsonOptions(options =>
        // Enums como texto ("Ready", "Title"), legíveis no contrato e no frontend.
        options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
    builder.Services.AddValidatorsFromAssemblyContaining<RegisterRequestValidator>();
    builder.Services.AddProblemDetails(options =>
        options.CustomizeProblemDetails = ctx =>
        {
            ctx.ProblemDetails.Instance = $"{ctx.HttpContext.Request.Method} {ctx.HttpContext.Request.Path}";
            ctx.ProblemDetails.Extensions["traceId"] = ctx.HttpContext.TraceIdentifier;
        });
    builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

    builder.Services
        .AddApiVersioning(options =>
        {
            options.DefaultApiVersion = new ApiVersion(1.0);
            options.ReportApiVersions = true;
            options.ApiVersionReader = new UrlSegmentApiVersionReader();
        })
        .AddMvc()
        .AddApiExplorer(options =>
        {
            options.GroupNameFormat = "'v'VVV";
            options.SubstituteApiVersionInUrl = true;
        });

    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddSwaggerGen();
    builder.Services.ConfigureOptions<SwaggerSetup>();

    builder.Services.AddApplication(builder.Configuration);
    builder.Services.AddInfrastructure(builder.Configuration);
    builder.Services.AddPlatformObservability(
        builder.Configuration,
        "analise-documentos-api",
        tracing: t => t.AddAspNetCoreInstrumentation(o => o.Filter = ctx => !ctx.Request.Path.StartsWithSegments("/health", StringComparison.Ordinal)),
        metrics: m => m.AddAspNetCoreInstrumentation());
    builder.Services.AddAiInfrastructure(builder.Configuration);
    builder.Services.AddPlatformMessaging(
        builder.Configuration,
        useOutbox: true,
        consumers: x =>
        {
            x.AddConsumer<DocumentProgressConsumer>();
            x.AddConsumer<DocumentInsightsConsumer>();
            x.AddConsumer<AnalysisProgressConsumer>();
            x.AddConsumer<StudyProgressConsumer>();
            x.AddConsumer<AudioProgressConsumer>();
        });
    builder.Services.AddSignalR(options => options.MaximumReceiveMessageSize = 8 * 1024)
        .AddStackExchangeRedis(builder.Configuration.GetConnectionString("Redis") ?? string.Empty, options =>
            options.Configuration.ChannelPrefix = StackExchange.Redis.RedisChannel.Literal("analise-documentos"));
    builder.Services.AddPlatformHealthChecks(builder.Configuration);
    builder.Services.AddPlatformAuthentication(builder.Environment);
    builder.Services.AddPlatformAuthorization();
    builder.Services.AddHttpSecurity(builder.Configuration);

    var app = builder.Build();

    // Valida a configuração antes de tocar no banco, para o erro dizer o que falta.
    app.Services.GetRequiredService<Microsoft.Extensions.Options.IStartupValidator>().Validate();
    if (args.Contains("--migrar"))
    {
        // Modo do deploy: só aplica as migrações e sai (código 0 = sucesso). A API não sobe.
        var applied = await app.Services.MigrateAsync();
        Log.Information("Migrações aplicadas: {Count} {Migrations}", applied.Count, string.Join(", ", applied));
        return;
    }

    await app.Services.ApplyMigrationsIfEnabledAsync();
    await app.Services.EnsureRolesAsync();
    await app.Services.GetRequiredService<StorageBucketInitializer>().EnsureBucketAsync(CancellationToken.None);

    app.UseTrustedProxies();
    app.UseExceptionHandler();
    app.UseStatusCodePages();
    app.UseSerilogRequestLogging();
    app.UseHttpSecurity();

    if (app.Environment.IsDevelopment())
    {
        app.UseSwagger();
        app.UseSwaggerUI(options =>
        {
            foreach (var description in app.DescribeApiVersions())
            {
                options.SwaggerEndpoint($"/swagger/{description.GroupName}/swagger.json", description.GroupName.ToUpperInvariant());
            }
        });
    }

    app.UseAuthentication();
    app.UseAppSessionValidation();
    app.UseRateLimiter();
    app.UseAuthorization();

    app.MapControllers();
    // Reconexão com estado: mensagens enviadas durante uma queda curta são reentregues ao voltar.
    app.MapHub<DocumentsHub>(DocumentsHub.Path, options => options.AllowStatefulReconnects = true);
    app.MapPlatformHealthChecks();

    await app.RunAsync();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, "A API parou por um erro na inicialização");
    throw;
}
finally
{
    await Log.CloseAndFlushAsync();
}

/// <summary>Exposto para os testes de integração (WebApplicationFactory).</summary>
public partial class Program;
