using FluentValidation;
using Mapster;
using Microsoft.EntityFrameworkCore;
using InventoryManagement.Api.Common;
using InventoryManagement.Api.Common.Exceptions;
using InventoryManagement.Api.DTOs;
using InventoryManagement.Api.Models;
using InventoryManagement.Api.Services;
using InventoryManagement.Api.Validators;
using static InventoryManagement.Api.Endpoints.EndpointHelpers;

namespace InventoryManagement.Api.Endpoints;

/// <summary>
/// Endpoints de movimientos de stock y kardex (/api/products/{id}/movements y /kardex).
/// </summary>
public static class KardexEndpoints
{
    public static void MapKardexEndpoints(this IEndpointRouteBuilder app)
    {
        var products = app.MapGroup("/api/products").WithTags("Products").RequireRateLimiting("api");

        // POST /api/products/{id}/movements - Registrar movimiento de stock
        products.MapPost("/{id:int}/movements", async (
            int id,
            CreateStockMovementDto dto,
            IValidator<CreateStockMovementDto> validator,
            InventoryDbContext db,
            ICurrentUserService currentUser,
            IStockService stock) =>
        {
            // Autorización según tipo de movimiento
            if (dto.Type == MovementType.Entrada)
            {
                if (!currentUser.IsInRole(UserRole.Comprador, UserRole.Inventario, UserRole.Admin))
                    return Results.Forbid();
            }
            else if (dto.Type == MovementType.Salida)
            {
                if (!currentUser.IsInRole(UserRole.Inventario, UserRole.Admin))
                    return Results.Forbid();
            }
            else if (dto.Type == MovementType.Ajuste)
            {
                if (!currentUser.IsInRole(UserRole.Inventario, UserRole.Admin))
                    return Results.Forbid();
            }

            // Pasar productId al validador ANTES de validar (para validaciones de negocio con BD)
            if (validator is CreateStockMovementValidator csv) csv.SetProductId(id);

            var validation = await validator.ValidateAsync(dto);
            if (!validation.IsValid) return ValidationProblem(validation);

            // El stock se lee y escribe con la fila bloqueada (ver StockService).
            // Si algo falla antes del commit, al liberar la transacción se deshace todo.
            await using var transaction = await db.Database.BeginTransactionAsync();
            var movement = await stock.ApplyAsync(id, dto.Type, dto.Quantity, dto.UnitCost, dto.Reason, dto.Reference);
            await transaction.CommitAsync();

            var result = movement.Adapt<StockMovementDto>();
            return Results.Created($"/api/products/{id}/movements/{movement.Id}", OkResponse(result, "Movimiento registrado"));
        })
        .RequireAuthorization("RequireCompradorOrInventarioOrAdmin") // Además, cada tipo de movimiento restringe el rol arriba
        .WithName("CreateStockMovement")
        .WithOpenApi();

        // GET /api/products/{id}/kardex - Historial paginado de movimientos
        products.MapGet("/{id:int}/kardex", async (
            int id,
            InventoryDbContext db,
            IValidator<StockMovementFilterDto> filterValidator,
            [AsParameters] StockMovementFilterDto filter) =>
        {
            var validation = await filterValidator.ValidateAsync(filter);
            if (!validation.IsValid) return ValidationProblem(validation);

            var product = await db.Products.FindAsync(id);
            if (product is null) throw new NotFoundException("Product", id);

            var query = db.StockMovements
                .Where(m => m.ProductId == id)
                .OrderByDescending(m => m.CreatedAt)
                .AsQueryable();

            if (filter.Type.HasValue)
                query = query.Where(m => m.Type == filter.Type.Value);

            if (filter.DateFrom.HasValue)
                query = query.Where(m => m.CreatedAt >= filter.DateFrom.Value);

            if (filter.DateTo.HasValue)
                query = query.Where(m => m.CreatedAt <= filter.DateTo.Value);

            if (!string.IsNullOrWhiteSpace(filter.Reference))
                query = query.Where(m => m.Reference != null && m.Reference.Contains(filter.Reference!));

            var total = await query.CountAsync();
            var items = await query
                .Skip((filter.Page - 1) * filter.PageSize)
                .Take(filter.PageSize)
                .ProjectToType<StockMovementListDto>()
                .ToListAsync();

            var paged = PagedResult<StockMovementListDto>.Create(items, total, filter.Page, filter.PageSize);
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
        .RequireAuthorization("RequireInventarioOrContadorOrAdmin") // Kardex de stock: Inventario, Contador, Admin (el costo unitario es valor de ingreso)
        .WithName("GetProductKardex")
        .WithOpenApi();

        // GET /api/products/{id}/kardex/summary - Resumen valorado del kardex
        products.MapGet("/{id:int}/kardex/summary", async (int id, InventoryDbContext db) =>
        {
            var product = await db.Products.FindAsync(id);
            if (product is null) throw new NotFoundException("Product", id);

            var movements = await db.StockMovements
                .Where(m => m.ProductId == id)
                .OrderBy(m => m.CreatedAt)
                .ToListAsync();

            int totalEntradas = movements.Where(m => m.Type == MovementType.Entrada).Sum(m => m.Quantity);
            int totalSalidas = movements.Where(m => m.Type == MovementType.Salida).Sum(m => m.Quantity);
            int totalAjustes = movements.Where(m => m.Type == MovementType.Ajuste).Sum(m => m.Quantity);

            decimal totalEntradasValue = movements
                .Where(m => m.Type == MovementType.Entrada)
                .Sum(m => m.Quantity * (m.UnitCost ?? 0));

            decimal totalSalidasValue = movements
                .Where(m => m.Type == MovementType.Salida)
                .Sum(m => m.Quantity * (m.UnitCost ?? 0));

            // Costo promedio ponderado de las entradas
            decimal averageCost = totalEntradas > 0
                ? Math.Round(totalEntradasValue / totalEntradas, 2)
                : product.Cost;

            var summary = new KardexSummaryDto(
                ProductId: product.Id,
                ProductName: product.Name,
                ProductSKU: product.SKU ?? string.Empty,
                CurrentStock: product.StockQuantity,
                AverageCost: averageCost,
                StockValue: Math.Round(product.StockQuantity * averageCost, 2),
                TotalEntradas: totalEntradas,
                TotalSalidas: totalSalidas,
                TotalAjustes: totalAjustes,
                TotalEntradasValue: Math.Round(totalEntradasValue, 2),
                TotalSalidasValue: Math.Round(totalSalidasValue, 2)
            );

            return Results.Ok(OkResponse(summary));
        })
        .RequireAuthorization("RequireContadorOrAdmin") // Resumen valorado: Contador, Admin
        .WithName("GetProductKardexFiltered")
        .WithOpenApi();
    }
}
