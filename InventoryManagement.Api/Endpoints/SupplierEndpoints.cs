using FluentValidation;
using Mapster;
using Microsoft.EntityFrameworkCore;
using InventoryManagement.Api.Common;
using InventoryManagement.Api.Common.Exceptions;
using InventoryManagement.Api.DTOs;
using InventoryManagement.Api.Models;
using InventoryManagement.Api.Validators;
using static InventoryManagement.Api.Endpoints.EndpointHelpers;

namespace InventoryManagement.Api.Endpoints;

/// <summary>
/// Endpoints de proveedores (/api/suppliers).
/// </summary>
public static class SupplierEndpoints
{
    public static void MapSupplierEndpoints(this IEndpointRouteBuilder app)
    {
        var suppliers = app.MapGroup("/api/suppliers").WithTags("Suppliers").RequireAuthorization().RequireRateLimiting("api");

        // GET /api/suppliers (paginado)
        suppliers.MapGet("/", async (
            InventoryDbContext db,
            IValidator<SupplierFilterDto> filterValidator,
            [AsParameters] SupplierFilterDto filter) =>
        {
            var validation = await filterValidator.ValidateAsync(filter);
            if (!validation.IsValid) return ValidationProblem(validation);

            var query = db.Suppliers.AsQueryable();

            if (filter.IsActive.HasValue)
                query = query.Where(s => s.IsActive == filter.IsActive.Value);

            if (!string.IsNullOrWhiteSpace(filter.Search))
            {
                var search = filter.Search.Trim().ToLower();
                var rut = ChileanRut.Normalize(search);
                query = query.Where(s => s.Name.ToLower().Contains(search) || (rut != "" && s.Rut.Contains(rut)));
            }

            var total = await query.CountAsync();
            var items = await query
                .OrderBy(s => s.Name).ThenBy(s => s.Id)
                .Skip((filter.Page - 1) * filter.PageSize)
                .Take(filter.PageSize)
                .ProjectToType<SupplierDto>()
                .ToListAsync();

            var paged = PagedResult<SupplierDto>.Create(items, total, filter.Page, filter.PageSize);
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
        .WithName("GetSuppliers")
        .WithOpenApi();

        // GET /api/suppliers/{id}
        suppliers.MapGet("/{id:int}", async (int id, InventoryDbContext db) =>
        {
            var supplier = await db.Suppliers.FindAsync(id) ?? throw new NotFoundException("Supplier", id);
            return Results.Ok(OkResponse(supplier.Adapt<SupplierDto>()));
        })
        .WithName("GetSupplierById")
        .WithOpenApi();

        // POST /api/suppliers
        suppliers.MapPost("/", async (CreateSupplierDto dto, IValidator<CreateSupplierDto> validator, InventoryDbContext db) =>
        {
            var validation = await validator.ValidateAsync(dto);
            if (!validation.IsValid) return ValidationProblem(validation);

            var supplier = new Supplier
            {
                Name = dto.Name,
                Rut = ChileanRut.Normalize(dto.Rut),
                Email = dto.Email,
                Phone = dto.Phone,
                Address = dto.Address
            };
            db.Suppliers.Add(supplier);
            await db.SaveChangesAsync();

            return Results.Created($"/api/suppliers/{supplier.Id}", OkResponse(supplier.Adapt<SupplierDto>(), "Proveedor creado"));
        })
        .RequireAuthorization("RequireCompradorOrInventarioOrAdmin")
        .WithName("CreateSupplier")
        .WithOpenApi();

        // PUT /api/suppliers/{id}
        suppliers.MapPut("/{id:int}", async (int id, UpdateSupplierDto dto, IValidator<UpdateSupplierDto> validator, InventoryDbContext db) =>
        {
            // Sin el id, el validador compara el RUT del proveedor consigo mismo.
            if (validator is UpdateSupplierValidator usv) usv.SetSupplierId(id);
            var validation = await validator.ValidateAsync(dto);
            if (!validation.IsValid) return ValidationProblem(validation);

            var supplier = await db.Suppliers.FindAsync(id) ?? throw new NotFoundException("Supplier", id);
            supplier.Name = dto.Name;
            supplier.Rut = ChileanRut.Normalize(dto.Rut);
            supplier.Email = dto.Email;
            supplier.Phone = dto.Phone;
            supplier.Address = dto.Address;
            supplier.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();

            return Results.Ok(OkResponse(supplier.Adapt<SupplierDto>(), "Proveedor actualizado"));
        })
        .RequireAuthorization("RequireCompradorOrInventarioOrAdmin")
        .WithName("UpdateSupplier")
        .WithOpenApi();

        // POST /api/suppliers/{id}/reactivate: deshace la baja
        suppliers.MapPost("/{id:int}/reactivate", async (int id, InventoryDbContext db) =>
        {
            var supplier = await db.Suppliers.FindAsync(id) ?? throw new NotFoundException("Supplier", id);
            supplier.IsActive = true;
            supplier.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();

            return Results.Ok(OkResponse(supplier.Adapt<SupplierDto>(), "Proveedor reactivado"));
        })
        .RequireAuthorization("RequireAdmin")
        .WithName("ReactivateSupplier")
        .WithOpenApi();

        // DELETE (soft delete) /api/suppliers/{id}
        suppliers.MapDelete("/{id:int}", async (int id, InventoryDbContext db) =>
        {
            var supplier = await db.Suppliers.FindAsync(id) ?? throw new NotFoundException("Supplier", id);
            supplier.IsActive = false;
            supplier.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();

            return Results.NoContent();
        })
        .RequireAuthorization("RequireAdmin")
        .WithName("DeleteSupplier")
        .WithOpenApi();
    }
}
