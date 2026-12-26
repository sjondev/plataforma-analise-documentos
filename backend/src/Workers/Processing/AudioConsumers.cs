using AnaliseDocumentos.Application.Audio;
using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Domain.Documents;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AnaliseDocumentos.Workers.Processing;

/// <summary>Gera o áudio baixável com a voz local (worker de PDF: sem internet; fala só com o container "tts").</summary>
public sealed class GenerateDocumentAudioConsumer(AudioGenerator generator, IOptions<WorkerOptions> workerOptions) : IConsumer<GenerateDocumentAudio>
{
    public Task Consume(ConsumeContext<GenerateDocumentAudio> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return AudioJob.RunAsync(generator, workerOptions.Value, context, context.Message.AudioId, context.Message.OwnerId);
    }
}

/// <summary>Gera o áudio baixável com uma voz online (paga ou serviço de voz externo): worker de IA, que tem internet.</summary>
public sealed class GenerateOnlineDocumentAudioConsumer(AudioGenerator generator, IOptions<WorkerOptions> workerOptions) : IConsumer<GenerateOnlineDocumentAudio>
{
    public Task Consume(ConsumeContext<GenerateOnlineDocumentAudio> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return AudioJob.RunAsync(generator, workerOptions.Value, context, context.Message.AudioId, context.Message.OwnerId);
    }
}

/// <summary>Esgotadas as tentativas (serviço de voz fora do ar, tempo esgotado): marca o áudio como falho.</summary>
public sealed class GenerateDocumentAudioFaultConsumer(IAppDbContext db, TimeProvider clock) : IConsumer<Fault<GenerateDocumentAudio>>
{
    public Task Consume(ConsumeContext<Fault<GenerateDocumentAudio>> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return AudioJob.FailAsync(db, clock, context, context.Message.Message.AudioId, context.Message.Exceptions);
    }
}

public sealed class GenerateOnlineDocumentAudioFaultConsumer(IAppDbContext db, TimeProvider clock) : IConsumer<Fault<GenerateOnlineDocumentAudio>>
{
    public Task Consume(ConsumeContext<Fault<GenerateOnlineDocumentAudio>> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return AudioJob.FailAsync(db, clock, context, context.Message.Message.AudioId, context.Message.Exceptions);
    }
}

internal static class AudioJob
{
    public static async Task RunAsync(AudioGenerator generator, WorkerOptions options, ConsumeContext context, Guid audioId, Guid ownerId)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken);
        timeout.CancelAfter(options.AudioJobTimeout);
        await generator.RunAsync(audioId, ownerId, a => context.Publish(a.ToChangedMessage(), timeout.Token), timeout.Token);
    }

    public static async Task FailAsync(IAppDbContext db, TimeProvider clock, ConsumeContext context, Guid id, ExceptionInfo[] exceptions)
    {
        var audio = await db.DocumentAudios.SingleOrDefaultAsync(a => a.Id == id, context.CancellationToken);
        if (audio is null || audio.Status == AudioStatus.Ready)
        {
            return;
        }

        var timedOut = exceptions.Any(e => e.ExceptionType.Contains("OperationCanceled", StringComparison.Ordinal)
            || e.ExceptionType.Contains("TaskCanceled", StringComparison.Ordinal));
        var unavailable = exceptions.Any(e => e.ExceptionType.Contains(nameof(TextToSpeechUnavailableException), StringComparison.Ordinal));
        audio.Fail(
            timedOut ? "O áudio demorou demais para ficar pronto. Tente gerar por capítulos ou por intervalo de páginas."
            : unavailable ? "O serviço de voz não respondeu. Toque em tentar de novo em alguns minutos."
            : "Não foi possível gerar o áudio. Toque em tentar de novo; se continuar, gere por capítulos.",
            clock.GetUtcNow());
        await db.SaveChangesAsync(context.CancellationToken);
        await context.Publish(audio.ToChangedMessage(), context.CancellationToken);
    }
}

public sealed class AudioJobDefinition<TConsumer> : ConsumerDefinition<TConsumer>
    where TConsumer : class, IConsumer
{
    private readonly TimeSpan consumerTimeout;

    public AudioJobDefinition(IOptions<WorkerOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ConcurrentMessageLimit = options.Value.ConcurrentAudioJobs;
        consumerTimeout = AudioJobTiming.ConsumerTimeout(options.Value.AudioJobTimeout);
    }

    protected override void ConfigureConsumer(
        IReceiveEndpointConfigurator endpointConfigurator,
        IConsumerConfigurator<TConsumer> consumerConfigurator,
        IRegistrationContext context)
    {
        ArgumentNullException.ThrowIfNull(endpointConfigurator);
        if (endpointConfigurator is IRabbitMqReceiveEndpointConfigurator rabbit)
        {
            // Argumento da fila (RabbitMQ 3.12+): vale só para as filas de áudio, sem mudar o padrão das outras.
            rabbit.SetQueueArgument("x-consumer-timeout", (long)consumerTimeout.TotalMilliseconds);
        }

        // Só erro temporário do serviço de voz é repetido; o resto (texto recusado, bug) falha de uma vez.
        endpointConfigurator.UseMessageRetry(r =>
        {
            r.Intervals(AudioJobTiming.RetryIntervals);
            r.Handle<TextToSpeechUnavailableException>();
        });
    }
}

/// <summary>Tempos da fila de áudio: tentativas e quanto o RabbitMQ espera a confirmação.</summary>
public static class AudioJobTiming
{
    /// <summary>Intervalos entre as tentativas quando o serviço de voz está fora do ar.</summary>
    public static readonly TimeSpan[] RetryIntervals = [TimeSpan.FromSeconds(15), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5)];

    /// <summary>
    /// Quanto tempo o RabbitMQ espera a confirmação da mensagem. O padrão dele é 30 min: um áudio mais longo que isso
    /// tinha o canal fechado e a mensagem devolvida à fila, recomeçando sem fim. Cobre todas as tentativas (cada uma
    /// com até <see cref="WorkerOptions.AudioJobTimeout"/>), os intervalos entre elas e uma folga.
    /// </summary>
    public static TimeSpan ConsumerTimeout(TimeSpan audioJobTimeout)
    {
        var waits = RetryIntervals.Aggregate(TimeSpan.Zero, (total, wait) => total + wait);
        return (audioJobTimeout * (RetryIntervals.Length + 1)) + waits + TimeSpan.FromMinutes(15);
    }
}
