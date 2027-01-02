using InventoryManagement.Api.Models;

namespace InventoryManagement.Api.DTOs;

/// <summary>Línea al crear o reemplazar un pedido (el precio lo pone el servidor)</summary>
public record OrderItemInputDto(int ProductId, int Quantity);

/// <summary>DTO para crear o reemplazar un pedido</summary>
public record SaveOrderDto(
    string CustomerName,
    List<OrderItemInputDto> Items,
    string? CustomerEmail = null,
    string? Notes = null
);

/// <summary>Filtros del listado de pedidos</summary>
public record OrderFilterDto(int Page = 1, int PageSize = 50, OrderStatus? Status = null, string? Search = null);

/// <summary>Fila del listado de pedidos</summary>
public record OrderListDto(
    int Id,
    string CustomerName,
    OrderStatus Status,
    decimal? Total, // null para quien no ve el precio de venta (Inventario)
    int ItemsCount,
    DateTime CreatedAt
);

/// <summary>Línea en el detalle de un pedido</summary>
public record OrderItemDto(
    int ProductId,
    string ProductName,
    string? ProductSKU,
    int Quantity,
    decimal? UnitPrice,
    decimal? Subtotal
);

/// <summary>Detalle de un pedido</summary>
public record OrderDto(
    int Id,
    string CustomerName,
    string? CustomerEmail,
    OrderStatus Status,
    string? StatusReason,
    string? Notes,
    int? CreatedBy,
    DateTime CreatedAt,
    DateTime? ConfirmedAt,
    DateTime? DispatchedAt,
    DateTime? UpdatedAt,
    decimal? Total,
    List<OrderItemDto> Items
);
