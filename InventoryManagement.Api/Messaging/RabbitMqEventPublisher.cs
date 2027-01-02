using System.Text;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using InventoryManagement.Api.Models;

namespace InventoryManagement.Api.Messaging;

/// <summary>Publica en RabbitMQ y espera la confirmación del broker antes de dar el evento por enviado.</summary>
public sealed class RabbitMqEventPublisher : IEventPublisher, IAsyncDisposable
{
    private readonly MessagingOptions _options;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IConnection? _connection;
    private IChannel? _channel;

    public RabbitMqEventPublisher(IOptions<MessagingOptions> options) => _options = options.Value;

    public async Task PublishAsync(OutboxMessage message, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var channel = await GetChannelAsync(ct);
            var properties = new BasicProperties
            {
                MessageId = message.Id.ToString(),
                Type = message.Type,
                ContentType = "application/json",
                Persistent = true
            };

            // mandatory + confirmaciones: si el broker no lo acepta o no hay cola, esto lanza
            await channel.BasicPublishAsync(RabbitMqTopology.Exchange, message.Type, mandatory: true,
                basicProperties: properties, body: Encoding.UTF8.GetBytes(message.Payload), cancellationToken: ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<IChannel> GetChannelAsync(CancellationToken ct)
    {
        if (_channel is { IsOpen: true }) return _channel;

        await CloseAsync();
        _connection = await RabbitMqTopology.CreateFactory(_options).CreateConnectionAsync(ct);
        var channel = await _connection.CreateChannelAsync(new CreateChannelOptions(
            publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true), ct);
        await RabbitMqTopology.DeclareAsync(channel, ct);
        return _channel = channel;
    }

    private async Task CloseAsync()
    {
        if (_channel is not null) await _channel.DisposeAsync();
        if (_connection is not null) await _connection.DisposeAsync();
        _channel = null;
        _connection = null;
    }

    public async ValueTask DisposeAsync() => await CloseAsync();
}
