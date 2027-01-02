using FluentValidation;
using InventoryManagement.Api.DTOs;
using InventoryManagement.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace InventoryManagement.Api.Validators;

/// <summary>
/// Validador para crear o reemplazar una orden de compra
/// </summary>
public class SavePurchaseOrderValidator : AbstractValidator<SavePurchaseOrderDto>
{
    public SavePurchaseOrderValidator(InventoryDbContext db)
    {
        RuleFor(x => x.SupplierId)
            .MustAsync((id, ct) => db.Suppliers.AnyAsync(s => s.Id == id && s.IsActive, ct))
            .WithMessage("El proveedor no existe o está inactivo");

        RuleFor(x => x.Notes)
            .MaximumLength(500).WithMessage("Las notas no pueden exceder 500 caracteres");

        RuleFor(x => x.Items)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("La orden debe tener al menos un ítem")
            .Must(items => items.Count <= 100).WithMessage("La orden no puede tener más de 100 ítems")
            .Must(items => items.All(i => i is not null)).WithMessage("Hay ítems vacíos")
            .Must(items => items.Select(i => i.ProductId).Distinct().Count() == items.Count)
            .WithMessage("Hay productos repetidos")
            .CustomAsync(async (items, context, ct) =>
            {
                var ids = items.Select(i => i.ProductId).ToList();
                var products = await db.Products
                    .Where(p => ids.Contains(p.Id))
                    .Select(p => new { p.Id, p.Lifecycle })
                    .ToDictionaryAsync(p => p.Id, p => p.Lifecycle, ct);

                foreach (var id in ids)
                {
                    if (!products.TryGetValue(id, out var lifecycle))
                        context.AddFailure($"El producto {id} no existe");
                    else if (lifecycle == ProductLifecycle.Descontinuado)
                        context.AddFailure($"El producto {id} está descontinuado: ya no se compra");
                }
            });

        RuleForEach(x => x.Items).ChildRules(item =>
        {
            item.RuleFor(i => i.Quantity)
                .GreaterThan(0).WithMessage("La cantidad debe ser mayor a 0");
            item.RuleFor(i => i.UnitCost)
                .GreaterThanOrEqualTo(0).WithMessage("El costo unitario no puede ser negativo")
                .PrecisionScale(18, 2, true).WithMessage("El costo unitario admite hasta 2 decimales");
        });
    }
}

/// <summary>
/// Validador para registrar una recepción (las reglas contra la orden se revisan con la fila bloqueada)
/// </summary>
public class ReceivePurchaseOrderValidator : AbstractValidator<ReceivePurchaseOrderDto>
{
    public ReceivePurchaseOrderValidator()
    {
        RuleFor(x => x.Items)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Debe indicar al menos un ítem recibido")
            .Must(items => items.All(i => i is not null)).WithMessage("Hay ítems vacíos")
            .Must(items => items.Select(i => i.ProductId).Distinct().Count() == items.Count)
            .WithMessage("Hay productos repetidos");

        RuleForEach(x => x.Items).ChildRules(item =>
        {
            item.RuleFor(i => i.Quantity)
                .GreaterThan(0).WithMessage("La cantidad debe ser mayor a 0");
        });
    }
}

/// <summary>
/// Validador para filtros de órdenes de compra
/// </summary>
public class PurchaseOrderFilterValidator : AbstractValidator<PurchaseOrderFilterDto>
{
    public PurchaseOrderFilterValidator()
    {
        RuleFor(x => x.Page)
            .GreaterThan(0).WithMessage("La página debe ser mayor a 0");

        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, 100).WithMessage("El tamaño de página debe estar entre 1 y 100");

        RuleFor(x => x.Status)
            .IsInEnum().When(x => x.Status.HasValue)
            .WithMessage("Estado inválido");
    }
}
