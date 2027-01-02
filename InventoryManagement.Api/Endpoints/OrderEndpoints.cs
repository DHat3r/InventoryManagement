using FluentValidation;
using Microsoft.EntityFrameworkCore;
using InventoryManagement.Api.Common;
using InventoryManagement.Api.Common.Exceptions;
using InventoryManagement.Api.DTOs;
using InventoryManagement.Api.Messaging;
using InventoryManagement.Api.Models;
using InventoryManagement.Api.Services;
using static InventoryManagement.Api.Endpoints.EndpointHelpers;

namespace InventoryManagement.Api.Endpoints;

/// <summary>
/// Endpoints de pedidos de venta (/api/orders).
/// Todo cambio sobre un pedido existente bloquea su fila antes de mirar el estado.
/// El stock no se descuenta al confirmar: se publica un evento y lo hace OrderConfirmedHandler.
/// </summary>
public static class OrderEndpoints
{
    private const string ReadPolicy = "RequireInventarioOrContadorOrAdmin";
    private const string WritePolicy = "RequireInventarioOrAdmin";
    private static readonly TimeSpan StuckAfter = TimeSpan.FromMinutes(2);

    public static void MapOrderEndpoints(this IEndpointRouteBuilder app)
    {
        var orders = app.MapGroup("/api/orders").WithTags("Orders").RequireAuthorization(ReadPolicy).RequireRateLimiting("api");

        // GET /api/orders (paginado, más nuevos primero)
        orders.MapGet("/", async (
            InventoryDbContext db,
            IValidator<OrderFilterDto> filterValidator,
            ICurrentUserService currentUser,
            [AsParameters] OrderFilterDto filter) =>
        {
            var validation = await filterValidator.ValidateAsync(filter);
            if (!validation.IsValid) return ValidationProblem(validation);

            var query = db.Orders.AsQueryable();

            if (filter.Status.HasValue)
                query = query.Where(o => o.Status == filter.Status.Value);

            if (!string.IsNullOrWhiteSpace(filter.Search))
            {
                var search = filter.Search.Trim().ToLower();
                query = query.Where(o => o.CustomerName.ToLower().Contains(search));
            }

            var total = await query.CountAsync();
            var items = await query
                .OrderByDescending(o => o.CreatedAt).ThenByDescending(o => o.Id)
                .Skip((filter.Page - 1) * filter.PageSize)
                .Take(filter.PageSize)
                .Select(o => new OrderListDto(
                    o.Id,
                    o.CustomerName,
                    o.Status,
                    o.Items.Sum(i => i.Quantity * i.UnitPrice),
                    o.Items.Count,
                    o.CreatedAt))
                .ToListAsync();

            if (!ProductEndpoints.CanSeeSalePrice(currentUser))
                items = items.Select(o => o with { Total = null }).ToList();

            var paged = PagedResult<OrderListDto>.Create(items, total, filter.Page, filter.PageSize);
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
        .WithName("GetOrders")
        .WithOpenApi();

        // GET /api/orders/{id}
        orders.MapGet("/{id:int}", async (int id, InventoryDbContext db, ICurrentUserService currentUser) =>
            Results.Ok(OkResponse(await LoadOrderDtoAsync(db, id, currentUser))))
        .WithName("GetOrderById")
        .WithOpenApi();

        // POST /api/orders (nace en Borrador)
        orders.MapPost("/", async (
            SaveOrderDto dto, IValidator<SaveOrderDto> validator,
            InventoryDbContext db, ICurrentUserService currentUser) =>
        {
            var validation = await validator.ValidateAsync(dto);
            if (!validation.IsValid) return ValidationProblem(validation);

            var order = new Order { CreatedBy = currentUser.UserId };
            await ApplyDtoAsync(db, order, dto);
            db.Orders.Add(order);
            await db.SaveChangesAsync();

            return Results.Created($"/api/orders/{order.Id}",
                OkResponse(await LoadOrderDtoAsync(db, order.Id, currentUser), "Pedido creado"));
        })
        .RequireAuthorization(WritePolicy)
        .WithName("CreateOrder")
        .WithOpenApi();

        // PUT /api/orders/{id} (solo en Borrador)
        orders.MapPut("/{id:int}", async (
            int id, SaveOrderDto dto, IValidator<SaveOrderDto> validator,
            InventoryDbContext db, ICurrentUserService currentUser) =>
        {
            var validation = await validator.ValidateAsync(dto);
            if (!validation.IsValid) return ValidationProblem(validation);

            await using var transaction = await db.Database.BeginTransactionAsync();
            var order = await LockOrderAsync(db, id);
            if (order.Status != OrderStatus.Borrador)
                throw new BusinessRuleException("PEDIDO_NO_BORRADOR", "Solo se pueden editar pedidos en borrador");

            db.OrderItems.RemoveRange(order.Items);
            await ApplyDtoAsync(db, order, dto);
            order.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            return Results.Ok(OkResponse(await LoadOrderDtoAsync(db, id, currentUser), "Pedido actualizado"));
        })
        .RequireAuthorization(WritePolicy)
        .WithName("UpdateOrder")
        .WithOpenApi();

        // POST /confirm: Borrador o SinStock -> EnProceso (el resultado llega después, por eso 202).
        // También reintenta un pedido trabado en EnProceso: su mensaje pudo quedar en la cola de fallidos.
        // Un evento repetido no descuenta dos veces, porque el manejador exige EnProceso.
        orders.MapPost("/{id:int}/confirm", async (int id, InventoryDbContext db, ICurrentUserService currentUser) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var order = await LockOrderAsync(db, id);
            var isStuck = order.Status == OrderStatus.EnProceso && order.UpdatedAt < DateTime.UtcNow - StuckAfter;
            if (order.Status is not (OrderStatus.Borrador or OrderStatus.SinStock) && !isStuck)
                throw new BusinessRuleException("PEDIDO_NO_CONFIRMABLE", order.Status == OrderStatus.EnProceso
                    ? $"El pedido se está procesando; si en {StuckAfter.TotalMinutes:0} minutos no cambia, se puede reintentar"
                    : "Solo se pueden confirmar pedidos en borrador o sin stock");

            order.Status = OrderStatus.EnProceso;
            order.StatusReason = null;
            order.ConfirmedBy = currentUser.UserId;
            order.UpdatedAt = DateTime.UtcNow;
            // Estado y evento en la misma transacción (outbox)
            db.OutboxMessages.Add(OrderConfirmed.ToOutbox(order.Id));
            await db.SaveChangesAsync();

            // Se lee antes del commit: después, el evento ya puede haber cambiado el estado
            var result = await LoadOrderDtoAsync(db, id, currentUser);
            await transaction.CommitAsync();

            return Results.Accepted($"/api/orders/{id}", OkResponse(result, "Pedido en proceso"));
        })
        .RequireAuthorization(WritePolicy)
        .WithName("ConfirmOrder")
        .WithOpenApi();

        // POST /dispatch: Confirmado -> Despachado
        orders.MapPost("/{id:int}/dispatch", async (int id, InventoryDbContext db, ICurrentUserService currentUser) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var order = await LockOrderAsync(db, id);
            if (order.Status != OrderStatus.Confirmado)
                throw new BusinessRuleException("PEDIDO_NO_CONFIRMADO", "Solo se pueden despachar pedidos confirmados");

            order.Status = OrderStatus.Despachado;
            order.DispatchedAt = order.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            return Results.Ok(OkResponse(await LoadOrderDtoAsync(db, id, currentUser), "Pedido despachado"));
        })
        .RequireAuthorization(WritePolicy)
        .WithName("DispatchOrder")
        .WithOpenApi();

        // POST /cancel: Borrador, SinStock o Confirmado (este último devuelve el stock)
        orders.MapPost("/{id:int}/cancel", async (
            int id, InventoryDbContext db, IStockService stock, ICurrentUserService currentUser) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var order = await LockOrderAsync(db, id);
            if (order.Status is not (OrderStatus.Borrador or OrderStatus.SinStock or OrderStatus.Confirmado))
                throw new BusinessRuleException("PEDIDO_NO_CANCELABLE", "Solo se pueden cancelar pedidos en borrador, sin stock o confirmados");

            if (order.Status == OrderStatus.Confirmado)
            {
                // Mismo orden de bloqueo que al descontar, para no interbloquearse
                foreach (var item in order.Items.OrderBy(i => i.ProductId))
                    await stock.ApplyAsync(item.ProductId, MovementType.Entrada, item.Quantity, null,
                        "Cancelación de pedido de venta", $"PED-{order.Id}");
            }

            order.Status = OrderStatus.Cancelado;
            order.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            return Results.Ok(OkResponse(await LoadOrderDtoAsync(db, id, currentUser), "Pedido cancelado"));
        })
        .RequireAuthorization(WritePolicy)
        .WithName("CancelOrder")
        .WithOpenApi();
    }

    /// <summary>
    /// Bloquea el pedido y luego lo lee: así el estado es el vigente. Requiere una transacción abierta.
    /// </summary>
    internal static async Task<Order> LockOrderAsync(InventoryDbContext db, int id, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM orders WHERE \"Id\" = {id} FOR UPDATE", ct);

        return await db.Orders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == id, ct)
            ?? throw new NotFoundException("Order", id);
    }

    // Copia los datos del DTO; el precio de cada línea se toma del producto en este momento
    private static async Task ApplyDtoAsync(InventoryDbContext db, Order order, SaveOrderDto dto)
    {
        var ids = dto.Items.Select(i => i.ProductId).ToList();
        var prices = await db.Products
            .Where(p => ids.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Price);

        order.CustomerName = dto.CustomerName.Trim();
        order.CustomerEmail = string.IsNullOrWhiteSpace(dto.CustomerEmail) ? null : dto.CustomerEmail.Trim();
        order.Notes = dto.Notes;
        order.Items = dto.Items
            .OrderBy(i => i.ProductId)
            .Select(i => new OrderItem { ProductId = i.ProductId, Quantity = i.Quantity, UnitPrice = prices[i.ProductId]!.Value })
            .ToList();
    }

    private static async Task<OrderDto> LoadOrderDtoAsync(InventoryDbContext db, int id, ICurrentUserService currentUser)
    {
        var dto = await db.Orders
            .Where(o => o.Id == id)
            .Select(o => new OrderDto(
                o.Id,
                o.CustomerName,
                o.CustomerEmail,
                o.Status,
                o.StatusReason,
                o.Notes,
                o.CreatedBy,
                o.CreatedAt,
                o.ConfirmedAt,
                o.DispatchedAt,
                o.UpdatedAt,
                o.Items.Sum(i => i.Quantity * i.UnitPrice),
                o.Items.OrderBy(i => i.ProductId).Select(i => new OrderItemDto(
                    i.ProductId,
                    i.Product.Name,
                    i.Product.SKU,
                    i.Quantity,
                    i.UnitPrice,
                    i.Quantity * i.UnitPrice)).ToList()))
            .FirstOrDefaultAsync()
            ?? throw new NotFoundException("Order", id);

        // Misma regla que en productos: Inventario no ve precios de venta
        return ProductEndpoints.CanSeeSalePrice(currentUser)
            ? dto
            : dto with { Total = null, Items = dto.Items.Select(i => i with { UnitPrice = null, Subtotal = null }).ToList() };
    }
}
