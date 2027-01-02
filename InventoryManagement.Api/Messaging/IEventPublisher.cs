using InventoryManagement.Api.Models;

namespace InventoryManagement.Api.Messaging;

/// <summary>Publica un evento del outbox. Si no puede garantizar la entrega, lanza.</summary>
public interface IEventPublisher
{
    Task PublishAsync(OutboxMessage message, CancellationToken ct);
}

/// <summary>Sin RabbitMQ: entrega el evento al mismo manejador, dentro de la API.</summary>
public class InProcessEventPublisher : IEventPublisher
{
    private readonly IServiceScopeFactory _scopes;

    public InProcessEventPublisher(IServiceScopeFactory scopes) => _scopes = scopes;

    public async Task PublishAsync(OutboxMessage message, CancellationToken ct)
    {
        // Alcance propio: el manejador usa su DbContext y su transacción, como si fuera otro proceso
        await using var scope = _scopes.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetRequiredService<OrderConfirmedHandler>();
        await handler.HandleAsync(message.Id, message.Payload, ct);
    }
}
