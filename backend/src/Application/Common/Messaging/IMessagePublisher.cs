namespace AnaliseDocumentos.Application.Common.Messaging;

/// <summary>
/// Publica mensagens para o worker. Na API as mensagens passam pela outbox: só saem
/// quando o SaveChanges confirma a transação, então nunca há mensagem sem dado salvo (nem o contrário).
/// </summary>
public interface IMessagePublisher
{
    Task PublishAsync<T>(T message, CancellationToken cancellationToken)
        where T : class;
}
