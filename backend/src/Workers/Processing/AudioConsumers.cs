using AnaliseDocumentos.Application.Audio;
using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Domain.Documents;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AnaliseDocumentos.Workers.Processing;

/// <summary>Gera o áudio baixável (worker de PDF: sem internet; fala só com o serviço de voz local na rede interna).</summary>
public sealed class GenerateDocumentAudioConsumer(AudioGenerator generator, IOptions<WorkerOptions> workerOptions) : IConsumer<GenerateDocumentAudio>
{
    public async Task Consume(ConsumeContext<GenerateDocumentAudio> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken);
        timeout.CancelAfter(workerOptions.Value.AudioJobTimeout);
        await generator.RunAsync(context.Message.AudioId, context.Message.OwnerId,
            a => context.Publish(a.ToChangedMessage(), timeout.Token), timeout.Token);
    }
}

/// <summary>Esgotadas as tentativas (serviço de voz fora do ar, tempo esgotado): marca o áudio como falho.</summary>
public sealed class GenerateDocumentAudioFaultConsumer(IAppDbContext db, TimeProvider clock) : IConsumer<Fault<GenerateDocumentAudio>>
{
    public async Task Consume(ConsumeContext<Fault<GenerateDocumentAudio>> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var id = context.Message.Message.AudioId;
        var audio = await db.DocumentAudios.SingleOrDefaultAsync(a => a.Id == id, context.CancellationToken);
        if (audio is null || audio.Status == AudioStatus.Ready)
        {
            return;
        }

        var timedOut = context.Message.Exceptions.Any(e => e.ExceptionType.Contains("OperationCanceled", StringComparison.Ordinal)
            || e.ExceptionType.Contains("TaskCanceled", StringComparison.Ordinal));
        var unavailable = context.Message.Exceptions.Any(e => e.ExceptionType.Contains(nameof(TextToSpeechUnavailableException), StringComparison.Ordinal));
        audio.Fail(
            timedOut ? "O áudio demorou demais para ficar pronto. Tente gerar por capítulos ou por intervalo de páginas."
            : unavailable ? "O serviço de voz não respondeu. Toque em tentar de novo em alguns minutos."
            : "Não foi possível gerar o áudio. Toque em tentar de novo; se continuar, gere por capítulos.",
            clock.GetUtcNow());
        await db.SaveChangesAsync(context.CancellationToken);
        await context.Publish(audio.ToChangedMessage(), context.CancellationToken);
    }
}

public sealed class GenerateDocumentAudioConsumerDefinition : ConsumerDefinition<GenerateDocumentAudioConsumer>
{
    public GenerateDocumentAudioConsumerDefinition(IOptions<WorkerOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ConcurrentMessageLimit = options.Value.ConcurrentAudioJobs;
    }

    protected override void ConfigureConsumer(
        IReceiveEndpointConfigurator endpointConfigurator,
        IConsumerConfigurator<GenerateDocumentAudioConsumer> consumerConfigurator,
        IRegistrationContext context)
    {
        ArgumentNullException.ThrowIfNull(endpointConfigurator);
        // Só erro temporário do serviço de voz é repetido; o resto (texto recusado, bug) falha de uma vez.
        endpointConfigurator.UseMessageRetry(r =>
        {
            r.Intervals(TimeSpan.FromSeconds(15), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5));
            r.Handle<TextToSpeechUnavailableException>();
        });
    }
}
