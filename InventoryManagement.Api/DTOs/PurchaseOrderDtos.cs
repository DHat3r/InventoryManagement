using InventoryManagement.Api.Models;

namespace InventoryManagement.Api.DTOs;

/// <summary>Línea al crear o reemplazar una orden</summary>
public record PurchaseOrderItemInputDto(int ProductId, int Quantity, decimal UnitCost);

/// <summary>DTO para crear o reemplazar una orden de compra</summary>
public record SavePurchaseOrderDto(int SupplierId, List<PurchaseOrderItemInputDto> Items, string? Notes = null);

/// <summary>Cantidad recibida de un producto</summary>
public record ReceiveItemDto(int ProductId, int Quantity);

/// <summary>DTO para registrar una recepción</summary>
public record ReceivePurchaseOrderDto(List<ReceiveItemDto> Items);

/// <summary>Filtros del listado de órdenes</summary>
public record PurchaseOrderFilterDto(int Page = 1, int PageSize = 50, PurchaseOrderStatus? Status = null, int? SupplierId = null);

/// <summary>Fila del listado de órdenes</summary>
public record PurchaseOrderListDto(
    int Id,
    int SupplierId,
    string SupplierName,
    PurchaseOrderStatus Status,
    decimal Total,
    int ItemsCount,
    DateTime CreatedAt
);

/// <summary>Línea en el detalle de una orden</summary>
public record PurchaseOrderItemDto(
    int ProductId,
    string ProductName,
    string? ProductSKU,
    int Quantity,
    int ReceivedQuantity,
    decimal UnitCost,
    decimal Subtotal
);

/// <summary>Detalle de una orden</summary>
public record PurchaseOrderDto(
    int Id,
    int SupplierId,
    string SupplierName,
    PurchaseOrderStatus Status,
    string? Notes,
    int? CreatedBy,
    DateTime CreatedAt,
    DateTime? SentAt,
    DateTime? UpdatedAt,
    decimal Total,
    List<PurchaseOrderItemDto> Items
);
