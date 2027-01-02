using FluentValidation;
using InventoryManagement.Api.Common;
using InventoryManagement.Api.DTOs;
using InventoryManagement.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace InventoryManagement.Api.Validators;

/// <summary>
/// Validador para crear proveedor
/// </summary>
public class CreateSupplierValidator : AbstractValidator<CreateSupplierDto>
{
    public CreateSupplierValidator(InventoryDbContext db)
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("El nombre es obligatorio")
            .MaximumLength(200).WithMessage("El nombre no puede exceder 200 caracteres");

        RuleFor(x => x.Rut)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("El RUT es obligatorio")
            .Must(rut => ChileanRut.IsValid(rut) && ChileanRut.Normalize(rut).Length <= 12)
            .WithMessage("El RUT no tiene un formato válido (ej: 12.345.678-9)")
            .MustAsync(async (rut, ct) =>
            {
                var normalized = ChileanRut.Normalize(rut);
                return !await db.Suppliers.AnyAsync(s => s.Rut == normalized, ct);
            })
            .WithMessage("El RUT ya está registrado");

        RuleFor(x => x.Email)
            .EmailAddress().WithMessage("El correo no es válido")
            .MaximumLength(254).WithMessage("El correo no puede exceder 254 caracteres")
            .When(x => !string.IsNullOrEmpty(x.Email));

        RuleFor(x => x.Phone)
            .MaximumLength(30).WithMessage("El teléfono no puede exceder 30 caracteres");

        RuleFor(x => x.Address)
            .MaximumLength(300).WithMessage("La dirección no puede exceder 300 caracteres");
    }
}

/// <summary>
/// Validador para actualizar proveedor
/// </summary>
public class UpdateSupplierValidator : AbstractValidator<UpdateSupplierDto>
{
    private int? _supplierId;

    public UpdateSupplierValidator(InventoryDbContext db)
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("El nombre es obligatorio")
            .MaximumLength(200).WithMessage("El nombre no puede exceder 200 caracteres");

        RuleFor(x => x.Rut)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("El RUT es obligatorio")
            .Must(rut => ChileanRut.IsValid(rut) && ChileanRut.Normalize(rut).Length <= 12)
            .WithMessage("El RUT no tiene un formato válido (ej: 12.345.678-9)")
            .MustAsync(async (rut, ct) =>
            {
                var normalized = ChileanRut.Normalize(rut);
                return !await db.Suppliers.AnyAsync(s => s.Rut == normalized && s.Id != _supplierId, ct);
            })
            .WithMessage("El RUT ya está registrado");

        RuleFor(x => x.Email)
            .EmailAddress().WithMessage("El correo no es válido")
            .MaximumLength(254).WithMessage("El correo no puede exceder 254 caracteres")
            .When(x => !string.IsNullOrEmpty(x.Email));

        RuleFor(x => x.Phone)
            .MaximumLength(30).WithMessage("El teléfono no puede exceder 30 caracteres");

        RuleFor(x => x.Address)
            .MaximumLength(300).WithMessage("La dirección no puede exceder 300 caracteres");
    }

    public UpdateSupplierValidator SetSupplierId(int supplierId)
    {
        _supplierId = supplierId;
        return this;
    }
}

/// <summary>
/// Validador para filtros de proveedores
/// </summary>
public class SupplierFilterValidator : AbstractValidator<SupplierFilterDto>
{
    public SupplierFilterValidator()
    {
        RuleFor(x => x.Page)
            .GreaterThan(0).WithMessage("La página debe ser mayor a 0");

        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, 100).WithMessage("El tamaño de página debe estar entre 1 y 100");
    }
}
