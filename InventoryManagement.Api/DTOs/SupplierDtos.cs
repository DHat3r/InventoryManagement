namespace InventoryManagement.Api.DTOs;

/// <summary>DTO para crear un proveedor</summary>
public record CreateSupplierDto(string Name, string Rut, string? Email = null, string? Phone = null, string? Address = null);

/// <summary>DTO para actualizar un proveedor (la baja se hace con DELETE, solo Admin)</summary>
public record UpdateSupplierDto(string Name, string Rut, string? Email = null, string? Phone = null, string? Address = null);

/// <summary>DTO de lectura de proveedor</summary>
public record SupplierDto(
    int Id,
    string Name,
    string Rut,
    string? Email,
    string? Phone,
    string? Address,
    bool IsActive,
    DateTime CreatedAt,
    DateTime? UpdatedAt
);

/// <summary>Filtros del listado de proveedores</summary>
public record SupplierFilterDto(int Page = 1, int PageSize = 50, string? Search = null, bool? IsActive = null);
