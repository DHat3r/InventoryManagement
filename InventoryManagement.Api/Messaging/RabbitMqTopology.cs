using RabbitMQ.Client;

namespace InventoryManagement.Api.Messaging;

/// <summary>
/// Exchange y colas. Lo declaran el publicador y el consumidor (declarar es idempotente),
/// así ningún mensaje se publica antes de que exista una cola que lo reciba.
/// </summary>
internal static class RabbitMqTopology
{
    public const string Exchange = "inventory.events";
    public const string OrdersQueue = "inventory.orders";
    public const string FailedQueue = "inventory.orders.failed";

    public static ConnectionFactory CreateFactory(MessagingOptions options) => new()
    {
        HostName = options.Host,
        Port = options.Port,
        UserName = options.UserName,
        Password = options.Password,
        // La reconexión la manejan el publicador y el consumidor, recreando todo
        AutomaticRecoveryEnabled = false
    };

    public static async Task DeclareAsync(IChannel channel, CancellationToken ct)
    {
        await channel.ExchangeDeclareAsync(Exchange, ExchangeType.Topic, durable: true, autoDelete: false,
            cancellationToken: ct);

        await channel.QueueDeclareAsync(FailedQueue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?> { ["x-queue-type"] = "quorum" }, cancellationToken: ct);

        await channel.QueueDeclareAsync(OrdersQueue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-queue-type"] = "quorum",
                ["x-delivery-limit"] = 5,
                // Exchange por defecto: enruta directo a la cola con ese nombre
                ["x-dead-letter-exchange"] = "",
                ["x-dead-letter-routing-key"] = FailedQueue
            }, cancellationToken: ct);

        await channel.QueueBindAsync(OrdersQueue, Exchange, OrderConfirmed.Type, cancellationToken: ct);
    }
}
