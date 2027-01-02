namespace InventoryManagement.Api.Models;

/// <summary>Estado de un pedido de venta.</summary>
public enum OrderStatus : byte
{
    Borrador = 1,
    EnProceso = 2,
    Confirmado = 3,
    SinStock = 4,
    Despachado = 5,
    Cancelado = 6
}

/// <summary>Pedido de venta de un cliente.</summary>
public class Order
{
    public int Id { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public string? CustomerEmail { get; set; }
    public OrderStatus Status { get; set; } = OrderStatus.Borrador;
    public string? StatusReason { get; set; }
    public string? Notes { get; set; }
    public int? CreatedBy { get; set; }

    // Quién pidió confirmar: el descuento corre en segundo plano y se audita a su nombre
    public int? ConfirmedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ConfirmedAt { get; set; }
    public DateTime? DispatchedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    public virtual ICollection<OrderItem> Items { get; set; } = new List<OrderItem>();
}

/// <summary>Línea de un pedido. El precio queda copiado: no cambia si después cambia el del producto.</summary>
public class OrderItem
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public int ProductId { get; set; }
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }

    public virtual Order Order { get; set; } = null!;
    public virtual Product Product { get; set; } = null!;
}
