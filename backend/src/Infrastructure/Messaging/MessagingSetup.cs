using AnaliseDocumentos.Application.Common.Messaging;
using AnaliseDocumentos.Infrastructure.Configuration;
using AnaliseDocumentos.Infrastructure.Persistence;
using MassTransit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AnaliseDocumentos.Infrastructure.Messaging;

public static class MessagingSetup
{
    /// <summary>
    /// Barramento RabbitMQ. Na API as mensagens passam pela outbox no SQL Server (UseBusOutbox):
    /// ficam gravadas na mesma transação dos dados e um serviço em segundo plano as entrega.
    /// </summary>
    public static IServiceCollection AddPlatformMessaging(
        this IServiceCollection services,
        IConfiguration configuration,
        bool useOutbox,
        Action<IBusRegistrationConfigurator>? consumers = null,
        Action<IBusRegistrationContext, IRabbitMqBusFactoryConfigurator>? bus = null)
    {
        services.AddMassTransit(x =>
        {
            x.SetKebabCaseEndpointNameFormatter();
            consumers?.Invoke(x);

            if (useOutbox)
            {
                x.AddEntityFrameworkOutbox<AppDbContext>(o =>
                {
                    o.UseSqlServer();
                    o.UseBusOutbox();
                    o.QueryDelay = TimeSpan.FromSeconds(1);
                });
            }

            x.UsingRabbitMq((context, cfg) =>
            {
                var connection = configuration.GetConnectionString("RabbitMq");
                if (!string.IsNullOrWhiteSpace(connection))
                {
                    cfg.Host(new Uri(connection));
                }

                bus?.Invoke(context, cfg);
                cfg.ConfigureEndpoints(context);
            });
        });

        services.AddScoped<IMessagePublisher, MassTransitPublisher>();
        return services;
    }

    private sealed class MassTransitPublisher(IPublishEndpoint endpoint) : IMessagePublisher
    {
        public Task PublishAsync<T>(T message, CancellationToken cancellationToken)
            where T : class => endpoint.Publish(message, cancellationToken);
    }
}
