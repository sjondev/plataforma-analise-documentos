using AnaliseDocumentos.Application.Analysis;
using AnaliseDocumentos.Application.Audio;
using AnaliseDocumentos.Application.Chat;
using AnaliseDocumentos.Application.Dashboard;
using AnaliseDocumentos.Application.Export;
using AnaliseDocumentos.Application.Study;
using AnaliseDocumentos.Application.Documents;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AnaliseDocumentos.Application;

public static class DependencyInjection
{
    /// <summary>Casos de uso da API (dependem do usuário logado).</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDocumentOptions(configuration);
        services.AddScoped<DocumentUploadService>();
        services.AddScoped<LibraryService>();
        services.AddScoped<ContentSearch>();
        services.AddScoped<FolderService>();
        services.AddScoped<ReadingService>();
        services.AddScoped<ChatRetriever>();
        services.AddScoped<ChatService>();
        services.AddScoped<InsightsService>();
        services.AddScoped<CategoryService>();
        services.AddScoped<HighlightService>();
        services.AddScoped<StudyService>();
        services.AddScoped<Privacy.ConfidentialModeService>();
        services.AddScoped<ComparisonService>();
        services.AddScoped<ExportService>();
        services.AddScoped<HistoryService>();
        services.AddScoped<DashboardService>();
        services.AddScoped<AudioService>();
        return services;
    }

    /// <summary>Serviços de análise usados pelos workers (índice, análise visual, modos de análise).</summary>
    public static IServiceCollection AddAnalysisProcessing(this IServiceCollection services)
    {
        services.AddScoped<DocumentIndexer>();
        services.AddScoped<VisualAnalyzer>();
        services.AddScoped<DocumentContentBuilder>();
        services.AddScoped<AnalysisRunner>();
        services.AddScoped<StudyGenerator>();
        services.AddScoped<ComparisonRunner>();
        services.AddScoped<AudioGenerator>();
        return services;
    }

    /// <summary>Só as opções de documentos (o worker usa isto, sem os casos de uso ligados ao usuário).</summary>
    public static IServiceCollection AddDocumentOptions(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<DocumentOptions>().Bind(configuration.GetSection(DocumentOptions.Section))
            .ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<AudioOptions>().Bind(configuration.GetSection(AudioOptions.Section))
            .ValidateDataAnnotations().ValidateOnStart();
        return services;
    }
}
