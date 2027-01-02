using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using InventoryManagement.Api.Endpoints;
using InventoryManagement.Api.Models;
using InventoryManagement.Api.Services;

namespace InventoryManagement.Api.Messaging;

/// <summary>
/// Descuenta el stock de un pedido confirmado. Es idempotente: el mismo mensaje puede llegar
/// más de una vez y el stock se descuenta una sola.
/// </summary>
public class OrderConfirmedHandler
{
    private const string Consumer = "pedidos-stock";

    private readonly InventoryDbContext _db;
    private readonly IStockService _stock;
    private readonly ILogger<OrderConfirmedHandler> _logger;

    public OrderConfirmedHandler(InventoryDbContext db, IStockService stock, ILogger<OrderConfirmedHandler> logger)
    {
        _db = db;
        _stock = stock;
        _logger = logger;
    }

    public async Task HandleAsync(Guid messageId, string payload, CancellationToken ct = default)
    {
        var orderId = JsonSerializer.Deserialize<OrderConfirmed>(payload, OrderConfirmed.Json)?.OrderId
            ?? throw new JsonException("Evento vacío");

        await using var transaction = await _db.Database.BeginTransactionAsync(ct);

        // La marca va en la misma transacción que el descuento: o quedan los dos, o ninguno.
        // Una entrega simultánea del mismo mensaje espera aquí y luego no inserta nada.
        var inserted = await _db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO processed_messages (\"MessageId\", \"Consumer\", \"ProcessedAt\") VALUES ({messageId}, {Consumer}, {DateTime.UtcNow}) ON CONFLICT DO NOTHING", ct);
        if (inserted == 0) return;

        var order = await _db.Orders.AnyAsync(o => o.Id == orderId, ct)
            ? await OrderEndpoints.LockOrderAsync(_db, orderId, ct)
            : null;

        if (order is null || order.Status != OrderStatus.EnProceso)
        {
            // Reintentar no lo arregla: se marca como procesado y se deja constancia
            _logger.LogWarning("Evento {MessageId} ignorado: el pedido {OrderId} no está en proceso", messageId, orderId);
            await transaction.CommitAsync(ct);
            return;
        }

        // Primero se bloquean todos (en orden de ProductId, como en las recepciones) y se revisa;
        // solo si todo alcanza se descuenta
        var problems = new List<string>();
        foreach (var item in order.Items.OrderBy(i => i.ProductId))
        {
            await _db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM products WHERE \"Id\" = {item.ProductId} FOR UPDATE", ct);

            var product = await _db.Products.AsNoTracking()
                .Where(p => p.Id == item.ProductId)
                .Select(p => new
                {
                    p.Name,
                    p.StockQuantity,
                    p.ApprovalStatus,
                    p.Lifecycle,
                    Withdrawing = p.ChangeRequests.Any(r => r.Type == ChangeRequestType.Retiro
                        && r.Status == ChangeRequestStatus.Pendiente)
                })
                .SingleAsync(ct);

            if (product.ApprovalStatus != ProductApprovalStatus.Aprobado
                || product.Lifecycle != ProductLifecycle.Activo || product.Withdrawing)
                problems.Add($"{product.Name}: ya no está a la venta");
            else if (product.StockQuantity < item.Quantity)
                problems.Add($"{product.Name}: se pidieron {item.Quantity} y hay {product.StockQuantity}");
        }

        var now = DateTime.UtcNow;
        if (problems.Count > 0)
        {
            var reason = string.Join("; ", problems);
            order.Status = OrderStatus.SinStock;
            order.StatusReason = reason.Length > 1000 ? reason[..997] + "..." : reason;
        }
        else
        {
            foreach (var item in order.Items.OrderBy(i => i.ProductId))
                await _stock.ApplyAsync(item.ProductId, MovementType.Salida, item.Quantity, null,
                    "Pedido de venta", $"PED-{order.Id}", order.ConfirmedBy, ct);

            order.Status = OrderStatus.Confirmado;
            order.ConfirmedAt = now;
        }

        order.UpdatedAt = now;
        await _db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
