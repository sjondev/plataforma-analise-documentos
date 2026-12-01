using AnaliseDocumentos.Application;
using AnaliseDocumentos.Infrastructure;
using AnaliseDocumentos.Infrastructure.Messaging;

namespace AnaliseDocumentos.Workers.Processing;

public static class WorkerSetup
{
    /// <summary>Tudo que o worker precisa. Usado pelo Program e pelos testes de integração (que sobem o worker de verdade).</summary>
    public static IServiceCollection AddDocumentWorker(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDocumentOptions(configuration);
        services.AddInfrastructureCore(configuration);
        services.AddOptions<WorkerOptions>().Bind(configuration.GetSection(WorkerOptions.Section))
            .ValidateDataAnnotations().ValidateOnStart();
        services.AddPlatformMessaging(
            configuration,
            useOutbox: false,
            consumers: x =>
            {
                x.AddConsumer<ProcessDocumentConsumer>(typeof(ProcessDocumentConsumerDefinition));
                x.AddConsumer<ProcessDocumentFaultConsumer>();
                x.AddConsumer<DeleteStoredFileConsumer>(typeof(DeleteStoredFileConsumerDefinition));
            });
        return services;
    }
}
