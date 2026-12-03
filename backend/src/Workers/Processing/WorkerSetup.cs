using AnaliseDocumentos.Application;
using AnaliseDocumentos.Infrastructure;
using AnaliseDocumentos.Infrastructure.Ai;
using AnaliseDocumentos.Infrastructure.Messaging;
using AnaliseDocumentos.Workers.Pdf;

namespace AnaliseDocumentos.Workers.Processing;

public static class WorkerSetup
{
    /// <summary>
    /// Tudo que o worker precisa, conforme o papel (Worker:Role): Pdf (lê PDFs, sem internet), Ai (chama a IA) ou All.
    /// Usado pelo Program e pelos testes de integração (que sobem o worker de verdade).
    /// </summary>
    public static IServiceCollection AddDocumentWorker(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddDocumentOptions(configuration);
        services.AddInfrastructureCore(configuration);
        services.AddAiInfrastructure(configuration);
        services.AddAnalysisProcessing();
        services.AddOptions<WorkerOptions>().Bind(configuration.GetSection(WorkerOptions.Section))
            .ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<OcrOptions>().Bind(configuration.GetSection(OcrOptions.Section))
            .ValidateDataAnnotations().ValidateOnStart();
        services.AddSingleton<TesseractOcr>();

        var role = configuration.GetSection(WorkerOptions.Section).GetValue(nameof(WorkerOptions.Role), WorkerRole.All);
        var pdf = role is WorkerRole.All or WorkerRole.Pdf;
        var ai = role is WorkerRole.All or WorkerRole.Ai;

        services.AddPlatformMessaging(
            configuration,
            useOutbox: false,
            consumers: x =>
            {
                if (pdf)
                {
                    x.AddConsumer<ProcessDocumentConsumer>(typeof(ProcessDocumentConsumerDefinition));
                    x.AddConsumer<ProcessDocumentFaultConsumer>();
                    x.AddConsumer<DeleteStoredFileConsumer>(typeof(DeleteStoredFileConsumerDefinition));
                    x.AddConsumer<IndexDocumentConsumer>(typeof(IndexJobDefinition<IndexDocumentConsumer>));
                    x.AddConsumer<IndexDocumentFaultConsumer>();
                    x.AddConsumer<DeleteDocumentIndexConsumer>(typeof(IndexJobDefinition<DeleteDocumentIndexConsumer>));
                    x.AddConsumer<GenerateDocumentAudioConsumer>(typeof(AudioJobDefinition<GenerateDocumentAudioConsumer>));
                    x.AddConsumer<GenerateDocumentAudioFaultConsumer>();
                }

                if (ai)
                {
                    x.AddConsumer<AnalyzeDocumentVisualsConsumer>(typeof(AiJobDefinition<AnalyzeDocumentVisualsConsumer>));
                    x.AddConsumer<AnalyzeDocumentVisualsFaultConsumer>();
                    x.AddConsumer<RunDocumentAnalysisConsumer>(typeof(AiJobDefinition<RunDocumentAnalysisConsumer>));
                    x.AddConsumer<RunDocumentAnalysisFaultConsumer>();
                    x.AddConsumer<RunStudyGenerationConsumer>(typeof(AiJobDefinition<RunStudyGenerationConsumer>));
                    x.AddConsumer<RunStudyGenerationFaultConsumer>();
                    x.AddConsumer<RunComparisonConsumer>(typeof(AiJobDefinition<RunComparisonConsumer>));
                    x.AddConsumer<RunComparisonFaultConsumer>();
                    // Áudio com voz online (paga ou serviço externo): precisa de internet, por isso fica no worker de IA.
                    x.AddConsumer<GenerateOnlineDocumentAudioConsumer>(typeof(AudioJobDefinition<GenerateOnlineDocumentAudioConsumer>));
                    x.AddConsumer<GenerateOnlineDocumentAudioFaultConsumer>();
                }
            });
        return services;
    }
}
