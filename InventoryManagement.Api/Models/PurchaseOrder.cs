namespace InventoryManagement.Api.Models;

/// <summary>Estado de una orden de compra.</summary>
public enum PurchaseOrderStatus : byte
{
    Borrador = 1,
    Enviada = 2,
    RecibidaParcial = 3,
    Recibida = 4,
    Cancelada = 5
}

/// <summary>Orden de compra a un proveedor.</summary>
public class PurchaseOrder
{
    public int Id { get; set; }
    public int SupplierId { get; set; }
    public PurchaseOrderStatus Status { get; set; } = PurchaseOrderStatus.Borrador;
    public string? Notes { get; set; }
    public int? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? SentAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    public virtual Supplier Supplier { get; set; } = null!;
    public virtual ICollection<PurchaseOrderItem> Items { get; set; } = new List<PurchaseOrderItem>();
}

/// <summary>Línea de una orden de compra.</summary>
public class PurchaseOrderItem
{
    public int Id { get; set; }
    public int PurchaseOrderId { get; set; }
    public int ProductId { get; set; }
    public int Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public int ReceivedQuantity { get; set; }

    public virtual PurchaseOrder PurchaseOrder { get; set; } = null!;
    public virtual Product Product { get; set; } = null!;
}
