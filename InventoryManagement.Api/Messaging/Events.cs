using System.Text.Json;
using InventoryManagement.Api.Models;

namespace InventoryManagement.Api.Messaging;

/// <summary>Evento: alguien pidió confirmar un pedido.</summary>
public record OrderConfirmed(int OrderId)
{
    public const string Type = "pedido.confirmado";

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static OutboxMessage ToOutbox(int orderId) => new()
    {
        Type = Type,
        Payload = JsonSerializer.Serialize(new OrderConfirmed(orderId), Json)
    };
}
