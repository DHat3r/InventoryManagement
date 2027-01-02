using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace InventoryManagement.Api.Messaging;

/// <summary>
/// Consume la cola de pedidos. El ack va después del commit; si el broker se cae, vuelve a conectar.
/// </summary>
public class RabbitMqConsumer : BackgroundService
{
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(5);

    private readonly IServiceScopeFactory _scopes;
    private readonly MessagingOptions _options;
    private readonly ILogger<RabbitMqConsumer> _logger;

    public RabbitMqConsumer(IServiceScopeFactory scopes, IOptions<MessagingOptions> options,
        ILogger<RabbitMqConsumer> logger)
    {
        _scopes = scopes;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield(); // la API arranca aunque el broker no esté

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ConsumeAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Sin conexión con RabbitMQ; se reintenta");
            }
            catch (OperationCanceledException) { return; }

            try { await Task.Delay(ReconnectDelay, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    // Vuelve cuando la conexión o el consumo se pierden
    private async Task ConsumeAsync(CancellationToken ct)
    {
        await using var connection = await RabbitMqTopology.CreateFactory(_options).CreateConnectionAsync(ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);
        await RabbitMqTopology.DeclareAsync(channel, ct);
        await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 10, global: false, cancellationToken: ct);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += (_, delivery) => OnMessageAsync(channel, delivery, ct);
        await channel.BasicConsumeAsync(RabbitMqTopology.OrdersQueue, autoAck: false, consumer, ct);

        while (channel.IsOpen && consumer.IsRunning)
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
    }

    private async Task OnMessageAsync(IChannel channel, BasicDeliverEventArgs delivery, CancellationToken ct)
    {
        try
        {
            if (!Guid.TryParse(delivery.BasicProperties.MessageId, out var messageId))
                throw new JsonException("Mensaje sin MessageId válido");
            var payload = Encoding.UTF8.GetString(delivery.Body.Span);

            await using var scope = _scopes.CreateAsyncScope();
            var handler = scope.ServiceProvider.GetRequiredService<OrderConfirmedHandler>();
            await handler.HandleAsync(messageId, payload, ct);

            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, ct);
        }
        catch (JsonException ex)
        {
            // Mal formado: reintentar no lo arregla, directo a la cola de fallidos
            _logger.LogError(ex, "Mensaje mal formado, enviado a {Queue}", RabbitMqTopology.FailedQueue);
            await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: false, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Vuelve a la cola; al superar x-delivery-limit el broker lo manda a la cola de fallidos.
            // Se usa reject y no nack: en RabbitMQ 4 el nack con requeue no cuenta para ese límite.
            _logger.LogWarning(ex, "Error al procesar el mensaje {MessageId}", delivery.BasicProperties.MessageId);
            await Task.Delay(_options.RetryDelayMs, ct);
            await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: true, ct);
        }
    }
}
