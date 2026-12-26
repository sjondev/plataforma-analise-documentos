using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Reflection;
using AnaliseDocumentos.Application.Common.Observability;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using Serilog.Sinks.OpenTelemetry;

namespace AnaliseDocumentos.Infrastructure.Observability;

/// <summary>
/// OpenTelemetry: traces, métricas e logs enviados por OTLP para um coletor (ex.: Grafana, Azure Monitor, CloudWatch).
/// Desligado quando <c>Observability:OtlpEndpoint</c> está vazio: nada é coletado nem enviado.
/// </summary>
public static class ObservabilitySetup
{
    public const string EndpointKey = "Observability:OtlpEndpoint";

    public static bool IsEnabled(IConfiguration configuration) => !string.IsNullOrWhiteSpace(configuration[EndpointKey]);

    public static IServiceCollection AddPlatformObservability(
        this IServiceCollection services,
        IConfiguration configuration,
        string serviceName,
        Action<TracerProviderBuilder>? tracing = null,
        Action<MeterProviderBuilder>? metrics = null)
    {
        if (!IsEnabled(configuration))
        {
            return services;
        }

        var endpoint = new Uri(configuration[EndpointKey]!);
        void Exporter(OtlpExporterOptions o)
        {
            o.Endpoint = endpoint;
            o.Protocol = OtlpExportProtocol.Grpc;
        }

        services.AddOpenTelemetry()
            .ConfigureResource(r => r
                .AddService(serviceName, serviceVersion: Version)
                .AddAttributes([new("deployment.environment", configuration["ASPNETCORE_ENVIRONMENT"] ?? configuration["DOTNET_ENVIRONMENT"] ?? "Production")]))
            .WithTracing(t =>
            {
                t.AddSource(Telemetry.Name)
                    .AddSource("MassTransit")
                    .AddHttpClientInstrumentation()
                    .AddSqlClientInstrumentation();
                tracing?.Invoke(t);
                t.AddOtlpExporter(Exporter);
            })
            .WithMetrics(m =>
            {
                m.AddMeter(Telemetry.Name, ProcessMetrics.Name, "MassTransit")
                    .AddRuntimeInstrumentation()
                    .AddHttpClientInstrumentation();
                metrics?.Invoke(m);
                m.AddOtlpExporter(Exporter);
            });
        ProcessMetrics.Start();
        return services;
    }

    /// <summary>Envia os logs do Serilog para o mesmo coletor, com o id do trace (liga log e requisição).</summary>
    public static LoggerConfiguration WriteToOtlpIfEnabled(this LoggerConfiguration logger, IConfiguration configuration, string serviceName)
    {
        ArgumentNullException.ThrowIfNull(logger);
        if (!IsEnabled(configuration))
        {
            return logger;
        }

        return logger.WriteTo.OpenTelemetry(o =>
        {
            o.Endpoint = configuration[EndpointKey]!;
            o.Protocol = OtlpProtocol.Grpc;
            o.ResourceAttributes = new Dictionary<string, object> { ["service.name"] = serviceName, ["service.version"] = Version };
        });
    }

    private static string Version => Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "0.0.0";

    /// <summary>CPU e memória do próprio processo (o que o container usa de verdade).</summary>
    private static class ProcessMetrics
    {
        public const string Name = "AnaliseDocumentos.Processo";
        private static readonly Meter Meter = new(Name);
        private static int _started;

        public static void Start()
        {
            if (Interlocked.Exchange(ref _started, 1) == 1)
            {
                return;
            }

            Meter.CreateObservableCounter("processo.cpu.tempo", () => Process.GetCurrentProcess().TotalProcessorTime.TotalSeconds, "s", "Tempo de CPU usado pelo processo.");
            Meter.CreateObservableGauge("processo.memoria", () => Process.GetCurrentProcess().WorkingSet64, "By", "Memória física usada pelo processo.");
            Meter.CreateObservableGauge("processo.cpu.nucleos", () => Environment.ProcessorCount, "{nucleo}", "Núcleos disponíveis para o processo.");
        }
    }
}
