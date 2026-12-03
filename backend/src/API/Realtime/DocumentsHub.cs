using System.Security.Claims;
using AnaliseDocumentos.Application.Documents;
using MassTransit;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace AnaliseDocumentos.Api.Realtime;

/// <summary>
/// Canal em tempo real (SignalR) em /api/hubs/documents. Só envia do servidor para o navegador:
/// cada conexão entra no grupo do próprio usuário e recebe "documentProgress" dos documentos dele.
/// </summary>
[Authorize]
public sealed class DocumentsHub : Hub
{
    public const string Path = "/api/hubs/documents";
    public const string ProgressMethod = "documentProgress";
    public const string InsightsMethod = "documentInsights";
    public const string AnalysisMethod = "analysisProgress";
    public const string StudyMethod = "studyProgress";
    public const string AudioMethod = "audioProgress";

    public static string GroupFor(Guid userId) => $"user:{userId:N}";

    public override async Task OnConnectedAsync()
    {
        var id = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(id, out var userId))
        {
            Context.Abort();
            return;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, GroupFor(userId));
        await base.OnConnectedAsync();
    }
}

/// <summary>Recebe o andamento publicado pelo worker e repassa ao dono. Com o backplane Redis, chega em qualquer instância da API.</summary>
public sealed class DocumentProgressConsumer(IHubContext<DocumentsHub> hub) : IConsumer<DocumentProgressChanged>
{
    public Task Consume(ConsumeContext<DocumentProgressChanged> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var message = context.Message;
        return hub.Clients.Group(DocumentsHub.GroupFor(message.OwnerId))
            .SendAsync(DocumentsHub.ProgressMethod, message, context.CancellationToken);
    }
}

/// <summary>Índice de busca e análise visual: repassa "documentInsights" ao dono.</summary>
public sealed class DocumentInsightsConsumer(IHubContext<DocumentsHub> hub) : IConsumer<AnaliseDocumentos.Application.Analysis.DocumentInsightsChanged>
{
    public Task Consume(ConsumeContext<AnaliseDocumentos.Application.Analysis.DocumentInsightsChanged> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return hub.Clients.Group(DocumentsHub.GroupFor(context.Message.OwnerId))
            .SendAsync(DocumentsHub.InsightsMethod, context.Message, context.CancellationToken);
    }
}

/// <summary>Andamento das análises: repassa "analysisProgress" ao dono.</summary>
public sealed class AnalysisProgressConsumer(IHubContext<DocumentsHub> hub) : IConsumer<AnaliseDocumentos.Application.Analysis.AnalysisProgressChanged>
{
    public Task Consume(ConsumeContext<AnaliseDocumentos.Application.Analysis.AnalysisProgressChanged> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return hub.Clients.Group(DocumentsHub.GroupFor(context.Message.OwnerId))
            .SendAsync(DocumentsHub.AnalysisMethod, context.Message, context.CancellationToken);
    }
}

/// <summary>Geração de flashcards/questionário e comparações: repassa "studyProgress" ao dono.</summary>
public sealed class StudyProgressConsumer(IHubContext<DocumentsHub> hub) : IConsumer<AnaliseDocumentos.Application.Study.StudyJobChanged>
{
    public Task Consume(ConsumeContext<AnaliseDocumentos.Application.Study.StudyJobChanged> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return hub.Clients.Group(DocumentsHub.GroupFor(context.Message.OwnerId))
            .SendAsync(DocumentsHub.StudyMethod, context.Message, context.CancellationToken);
    }
}

/// <summary>Andamento do áudio baixável: repassa "audioProgress" ao dono.</summary>
public sealed class AudioProgressConsumer(IHubContext<DocumentsHub> hub) : IConsumer<AnaliseDocumentos.Application.Audio.DocumentAudioChanged>
{
    public Task Consume(ConsumeContext<AnaliseDocumentos.Application.Audio.DocumentAudioChanged> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return hub.Clients.Group(DocumentsHub.GroupFor(context.Message.OwnerId))
            .SendAsync(DocumentsHub.AudioMethod, context.Message, context.CancellationToken);
    }
}
