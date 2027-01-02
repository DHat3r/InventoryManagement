using FluentValidation;
using InventoryManagement.Api.DTOs;
using InventoryManagement.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace InventoryManagement.Api.Validators;

/// <summary>
/// Validador para crear o reemplazar un pedido de venta
/// </summary>
public class SaveOrderValidator : AbstractValidator<SaveOrderDto>
{
    public SaveOrderValidator(InventoryDbContext db)
    {
        RuleFor(x => x.CustomerName)
            .NotEmpty().WithMessage("El nombre del cliente es obligatorio")
            .MaximumLength(200).WithMessage("El nombre del cliente no puede exceder 200 caracteres");

        RuleFor(x => x.CustomerEmail)
            .EmailAddress().WithMessage("El correo no es válido")
            .MaximumLength(254).WithMessage("El correo no puede exceder 254 caracteres")
            .When(x => !string.IsNullOrWhiteSpace(x.CustomerEmail));

        RuleFor(x => x.Notes)
            .MaximumLength(500).WithMessage("Las notas no pueden exceder 500 caracteres");

        RuleFor(x => x.Items)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("El pedido debe tener al menos una línea")
            .Must(items => items.Count <= 100).WithMessage("El pedido no puede tener más de 100 líneas")
            .Must(items => items.All(i => i is not null)).WithMessage("Hay líneas vacías")
            .Must(items => items.Select(i => i.ProductId).Distinct().Count() == items.Count)
            .WithMessage("Hay productos repetidos")
            .CustomAsync(async (items, context, ct) =>
            {
                var ids = items.Select(i => i.ProductId).ToList();
                var products = await db.Products
                    .Where(p => ids.Contains(p.Id))
                    .Select(p => new
                    {
                        p.Id,
                        Sellable = p.ApprovalStatus == ProductApprovalStatus.Aprobado
                            && p.Lifecycle == ProductLifecycle.Activo
                            && p.Price != null
                            && !p.ChangeRequests.Any(r => r.Type == ChangeRequestType.Retiro
                                && r.Status == ChangeRequestStatus.Pendiente)
                    })
                    .ToDictionaryAsync(p => p.Id, p => p.Sellable, ct);

                foreach (var id in ids)
                {
                    if (!products.TryGetValue(id, out var sellable))
                        context.AddFailure($"El producto {id} no existe");
                    else if (!sellable)
                        context.AddFailure($"El producto {id} no está a la venta");
                }
            });

        RuleForEach(x => x.Items).ChildRules(item =>
        {
            item.RuleFor(i => i.Quantity)
                .GreaterThan(0).WithMessage("La cantidad debe ser mayor a 0")
                .LessThanOrEqualTo(999999).WithMessage("La cantidad no puede exceder 999,999");
        });
    }
}

/// <summary>
/// Validador para filtros de pedidos
/// </summary>
public class OrderFilterValidator : AbstractValidator<OrderFilterDto>
{
    public OrderFilterValidator()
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
