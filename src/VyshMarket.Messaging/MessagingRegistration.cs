using Microsoft.Extensions.DependencyInjection;

namespace VyshMarket.Messaging;

public static class MessagingRegistration
{
    public static void AddMessaging<TMessage, THandler>(this IServiceCollection services, string route)
        where TMessage : class
        where THandler : class, IMessageHandler<TMessage>
    {
        services.AddOptions<RabbitOptions>()
            .BindConfiguration("RabbitMq")
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<IRabbitBus, RabbitBus>();
        services.AddHostedService<OutboxPublisher>();
        services.AddScoped<IMessageHandler<TMessage>, THandler>();
        services.AddHostedService(sp =>
            ActivatorUtilities.CreateInstance<MessageConsumer<TMessage>>(sp, route));
    }
}
