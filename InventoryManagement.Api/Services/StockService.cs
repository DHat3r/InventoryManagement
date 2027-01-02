using Microsoft.EntityFrameworkCore;
using InventoryManagement.Api.Common.Exceptions;
using InventoryManagement.Api.Models;

namespace InventoryManagement.Api.Services;

/// <summary>
/// Único punto que aplica movimientos de stock bloqueando la fila del producto.
/// </summary>
public interface IStockService
{
    /// <summary>
    /// Registra el movimiento y actualiza el stock. Exige una transacción abierta por quien llama.
    /// <paramref name="userId"/> es para procesos en segundo plano, donde no hay usuario de la petición.
    /// </summary>
    Task<StockMovement> ApplyAsync(int productId, MovementType type, int quantity, decimal? unitCost,
        string? reason, string? reference, int? userId = null, CancellationToken ct = default);
}

public class StockService : IStockService
{
    private readonly InventoryDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public StockService(InventoryDbContext db, ICurrentUserService currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<StockMovement> ApplyAsync(int productId, MovementType type, int quantity, decimal? unitCost,
        string? reason, string? reference, int? userId = null, CancellationToken ct = default)
    {
        // Sin transacción el bloqueo FOR UPDATE se soltaría apenas termina el SELECT
        if (_db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("StockService.ApplyAsync requiere una transacción abierta");

        // Bloquea la fila hasta el commit: otro movimiento del mismo producto espera aquí
        await _db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM products WHERE \"Id\" = {productId} FOR UPDATE", ct);

        var product = await _db.Products.FindAsync(new object[] { productId }, ct)
            ?? throw new NotFoundException("Product", productId);

        // El Reload es obligatorio: el validador ya cargó el producto en este mismo DbContext y
        // FindAsync devolvería esa copia, con el stock leído antes de obtener el bloqueo.
        await _db.Entry(product).ReloadAsync(ct);

        // Calcular stock anterior y nuevo según tipo de movimiento
        int previousStock = product.StockQuantity;
        int newStock;

        switch (type)
        {
            case MovementType.Entrada:
                newStock = previousStock + quantity;
                // UnitCost requerido para valoración de entrada
                if (!unitCost.HasValue) unitCost = product.Cost;
                break;

            case MovementType.Salida:
                if (previousStock < quantity)
                    throw new BusinessRuleException("STOCK_INSUFICIENTE",
                        $"Stock insuficiente. Disponible: {previousStock}, Solicitado: {quantity}");
                newStock = previousStock - quantity;
                // Para salidas usamos costo promedio actual si no se provee
                unitCost ??= product.Cost;
                break;

            case MovementType.Ajuste:
                // Ajuste: Quantity positivo = entrada, negativo = salida
                // Usamos UnitCost como indicador: si tiene valor = entrada, si no = salida
                if (unitCost.HasValue)
                {
                    newStock = previousStock + quantity;
                }
                else
                {
                    if (previousStock < quantity)
                        throw new BusinessRuleException("STOCK_INSUFICIENTE",
                            $"Stock insuficiente para ajuste negativo. Disponible: {previousStock}");
                    newStock = previousStock - quantity;
                }
                unitCost ??= product.Cost;
                break;

            default:
                throw new BusinessRuleException("TIPO_MOVIMIENTO_INVALIDO", "Tipo de movimiento no reconocido");
        }

        var author = userId ?? _currentUser.UserId;
        var movement = new StockMovement
        {
            ProductId = productId,
            Type = type,
            Quantity = quantity,
            Reason = reason,
            Reference = reference,
            CreatedAt = DateTime.UtcNow,
            UnitCost = unitCost,
            PreviousStock = previousStock,
            NewStock = newStock,
            UserId = author // Auditoría: quién registró el movimiento
        };
        _db.StockMovements.Add(movement);

        // Actualizar stock del producto
        product.StockQuantity = newStock;
        product.UpdatedAt = DateTime.UtcNow;
        product.ModifiedBy = author;

        await _db.SaveChangesAsync(ct);
        return movement;
    }
}
