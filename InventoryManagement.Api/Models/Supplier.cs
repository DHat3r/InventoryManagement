namespace InventoryManagement.Api.Models;

/// <summary>Proveedor de mercadería. Se desactiva (soft delete), no se borra.</summary>
public class Supplier
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    /// <summary>Guardado sin puntos ni guion y en mayúsculas.</summary>
    public string Rut { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? Address { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
}
