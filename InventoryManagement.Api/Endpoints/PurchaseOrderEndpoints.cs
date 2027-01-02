using FluentValidation;
using Microsoft.EntityFrameworkCore;
using InventoryManagement.Api.Common;
using InventoryManagement.Api.Common.Exceptions;
using InventoryManagement.Api.DTOs;
using InventoryManagement.Api.Models;
using InventoryManagement.Api.Services;
using static InventoryManagement.Api.Endpoints.EndpointHelpers;

namespace InventoryManagement.Api.Endpoints;

/// <summary>
/// Endpoints de órdenes de compra (/api/purchase-orders).
/// Todo cambio sobre una orden existente bloquea su fila antes de mirar el estado.
/// </summary>
public static class PurchaseOrderEndpoints
{
    private const string WritePolicy = "RequireCompradorOrInventarioOrAdmin";

    public static void MapPurchaseOrderEndpoints(this IEndpointRouteBuilder app)
    {
        var orders = app.MapGroup("/api/purchase-orders").WithTags("PurchaseOrders").RequireAuthorization().RequireRateLimiting("api");

        // GET /api/purchase-orders (paginado, más nuevas primero)
        orders.MapGet("/", async (
            InventoryDbContext db,
            IValidator<PurchaseOrderFilterDto> filterValidator,
            [AsParameters] PurchaseOrderFilterDto filter) =>
        {
            var validation = await filterValidator.ValidateAsync(filter);
            if (!validation.IsValid) return ValidationProblem(validation);

            var query = db.PurchaseOrders.AsQueryable();

            if (filter.Status.HasValue)
                query = query.Where(o => o.Status == filter.Status.Value);

            if (filter.SupplierId.HasValue)
                query = query.Where(o => o.SupplierId == filter.SupplierId.Value);

            var total = await query.CountAsync();
            var items = await query
                .OrderByDescending(o => o.CreatedAt).ThenByDescending(o => o.Id)
                .Skip((filter.Page - 1) * filter.PageSize)
                .Take(filter.PageSize)
                .Select(o => new PurchaseOrderListDto(
                    o.Id,
                    o.SupplierId,
                    o.Supplier.Name,
                    o.Status,
                    o.Items.Sum(i => i.Quantity * i.UnitCost),
                    o.Items.Count,
                    o.CreatedAt))
                .ToListAsync();

            var paged = PagedResult<PurchaseOrderListDto>.Create(items, total, filter.Page, filter.PageSize);
            return Results.Ok(OkResponse(paged, meta: new
            {
                pagination = new
                {
                    paged.TotalCount,
                    paged.Page,
                    paged.PageSize,
                    paged.TotalPages,
                    paged.HasPreviousPage,
                    paged.HasNextPage
                }
            }));
        })
        .WithName("GetPurchaseOrders")
        .WithOpenApi();

        // GET /api/purchase-orders/{id}
        orders.MapGet("/{id:int}", async (int id, InventoryDbContext db) =>
            Results.Ok(OkResponse(await LoadOrderDtoAsync(db, id))))
        .WithName("GetPurchaseOrderById")
        .WithOpenApi();

        // POST /api/purchase-orders (nace en Borrador)
        orders.MapPost("/", async (
            SavePurchaseOrderDto dto, IValidator<SavePurchaseOrderDto> validator,
            InventoryDbContext db, ICurrentUserService currentUser) =>
        {
            var validation = await validator.ValidateAsync(dto);
            if (!validation.IsValid) return ValidationProblem(validation);

            var order = new PurchaseOrder
            {
                SupplierId = dto.SupplierId,
                Notes = dto.Notes,
                CreatedBy = currentUser.UserId,
                Items = ToItems(dto)
            };
            db.PurchaseOrders.Add(order);
            await db.SaveChangesAsync();

            return Results.Created($"/api/purchase-orders/{order.Id}",
                OkResponse(await LoadOrderDtoAsync(db, order.Id), "Orden creada"));
        })
        .RequireAuthorization(WritePolicy)
        .WithName("CreatePurchaseOrder")
        .WithOpenApi();

        // PUT /api/purchase-orders/{id} (solo en Borrador)
        orders.MapPut("/{id:int}", async (
            int id, SavePurchaseOrderDto dto, IValidator<SavePurchaseOrderDto> validator, InventoryDbContext db) =>
        {
            var validation = await validator.ValidateAsync(dto);
            if (!validation.IsValid) return ValidationProblem(validation);

            await using var transaction = await db.Database.BeginTransactionAsync();
            var order = await LockOrderAsync(db, id);
            if (order.Status != PurchaseOrderStatus.Borrador)
                throw new BusinessRuleException("ORDEN_NO_BORRADOR", "Solo se pueden editar órdenes en borrador");

            order.SupplierId = dto.SupplierId;
            order.Notes = dto.Notes;
            order.UpdatedAt = DateTime.UtcNow;
            db.PurchaseOrderItems.RemoveRange(order.Items);
            order.Items = ToItems(dto);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            return Results.Ok(OkResponse(await LoadOrderDtoAsync(db, id), "Orden actualizada"));
        })
        .RequireAuthorization(WritePolicy)
        .WithName("UpdatePurchaseOrder")
        .WithOpenApi();

        // POST /send: Borrador -> Enviada
        orders.MapPost("/{id:int}/send", async (int id, InventoryDbContext db) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var order = await LockOrderAsync(db, id);
            if (order.Status != PurchaseOrderStatus.Borrador)
                throw new BusinessRuleException("ORDEN_NO_BORRADOR", "Solo se pueden enviar órdenes en borrador");

            order.Status = PurchaseOrderStatus.Enviada;
            order.SentAt = order.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            return Results.Ok(OkResponse(await LoadOrderDtoAsync(db, id), "Orden enviada"));
        })
        .RequireAuthorization(WritePolicy)
        .WithName("SendPurchaseOrder")
        .WithOpenApi();

        // POST /cancel: Borrador o Enviada sin nada recibido
        orders.MapPost("/{id:int}/cancel", async (int id, InventoryDbContext db) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var order = await LockOrderAsync(db, id);
            if (order.Status is not (PurchaseOrderStatus.Borrador or PurchaseOrderStatus.Enviada)
                || order.Items.Any(i => i.ReceivedQuantity > 0))
                throw new BusinessRuleException("ORDEN_NO_CANCELABLE", "Solo se pueden cancelar órdenes en borrador o enviadas sin recepciones");

            order.Status = PurchaseOrderStatus.Cancelada;
            order.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            return Results.Ok(OkResponse(await LoadOrderDtoAsync(db, id), "Orden cancelada"));
        })
        .RequireAuthorization(WritePolicy)
        .WithName("CancelPurchaseOrder")
        .WithOpenApi();

        // POST /receive: recepción total o parcial, todo o nada
        orders.MapPost("/{id:int}/receive", async (
            int id, ReceivePurchaseOrderDto dto, IValidator<ReceivePurchaseOrderDto> validator,
            InventoryDbContext db, IStockService stock) =>
        {
            var validation = await validator.ValidateAsync(dto);
            if (!validation.IsValid) return ValidationProblem(validation);

            // Si algo lanza antes del commit, al liberar la transacción se deshace todo
            await using var transaction = await db.Database.BeginTransactionAsync();
            var order = await LockOrderAsync(db, id);
            if (order.Status is not (PurchaseOrderStatus.Enviada or PurchaseOrderStatus.RecibidaParcial))
                throw new BusinessRuleException("ORDEN_NO_RECIBIBLE", "Solo se pueden recibir órdenes enviadas o recibidas en parte");

            // Siempre en orden de ProductId: dos recepciones con productos comunes no se interbloquean
            foreach (var received in dto.Items.OrderBy(i => i.ProductId))
            {
                var item = order.Items.FirstOrDefault(i => i.ProductId == received.ProductId)
                    ?? throw new BusinessRuleException("PRODUCTO_NO_EN_ORDEN", $"El producto {received.ProductId} no está en la orden");

                var pending = item.Quantity - item.ReceivedQuantity;
                if (received.Quantity > pending)
                    throw new BusinessRuleException("EXCEDE_PENDIENTE",
                        $"Producto {received.ProductId}: pendiente {pending}, recibido {received.Quantity}");

                item.ReceivedQuantity += received.Quantity;
                await stock.ApplyAsync(item.ProductId, MovementType.Entrada, received.Quantity, item.UnitCost,
                    "Recepción de orden de compra", $"OC-{order.Id}");
            }

            order.Status = order.Items.All(i => i.ReceivedQuantity == i.Quantity)
                ? PurchaseOrderStatus.Recibida
                : PurchaseOrderStatus.RecibidaParcial;
            order.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            return Results.Ok(OkResponse(await LoadOrderDtoAsync(db, id), "Recepción registrada"));
        })
        .RequireAuthorization(WritePolicy)
        .WithName("ReceivePurchaseOrder")
        .WithOpenApi();
    }

    /// <summary>
    /// Bloquea la orden y luego la lee: así el estado y lo recibido son los vigentes.
    /// Requiere una transacción abierta.
    /// </summary>
    private static async Task<PurchaseOrder> LockOrderAsync(InventoryDbContext db, int id)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM purchase_orders WHERE \"Id\" = {id} FOR UPDATE");

        return await db.PurchaseOrders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == id)
            ?? throw new NotFoundException("PurchaseOrder", id);
    }

    private static List<PurchaseOrderItem> ToItems(SavePurchaseOrderDto dto)
        => dto.Items
            .OrderBy(i => i.ProductId)
            .Select(i => new PurchaseOrderItem { ProductId = i.ProductId, Quantity = i.Quantity, UnitCost = i.UnitCost })
            .ToList();

    private static async Task<PurchaseOrderDto> LoadOrderDtoAsync(InventoryDbContext db, int id)
        => await db.PurchaseOrders
            .Where(o => o.Id == id)
            .Select(o => new PurchaseOrderDto(
                o.Id,
                o.SupplierId,
                o.Supplier.Name,
                o.Status,
                o.Notes,
                o.CreatedBy,
                o.CreatedAt,
                o.SentAt,
                o.UpdatedAt,
                o.Items.Sum(i => i.Quantity * i.UnitCost),
                o.Items.OrderBy(i => i.ProductId).Select(i => new PurchaseOrderItemDto(
                    i.ProductId,
                    i.Product.Name,
                    i.Product.SKU,
                    i.Quantity,
                    i.ReceivedQuantity,
                    i.UnitCost,
                    i.Quantity * i.UnitCost)).ToList()))
            .FirstOrDefaultAsync()
            ?? throw new NotFoundException("PurchaseOrder", id);
}
