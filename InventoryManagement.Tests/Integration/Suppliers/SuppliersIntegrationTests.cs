using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using InventoryManagement.Api.Common;
using InventoryManagement.Api.DTOs;
using InventoryManagement.Api.Models;
using InventoryManagement.Tests.Infrastructure;
using Xunit;

namespace InventoryManagement.Tests.Integration.Suppliers;

public class SuppliersIntegrationTests : IntegrationTestBase
{
    public SuppliersIntegrationTests(TestWebApplicationFactory factory) : base(factory)
    {
    }

    private async Task<SupplierDto> CreateSupplierAsync(string name, string rut)
    {
        var response = await Client.PostAsJsonAsync("/api/suppliers", new CreateSupplierDto(name, rut));
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var result = await response.Content.ReadFromJsonAsync<ApiResponse<SupplierDto>>(JsonOptions);
        return result!.Data!;
    }

    [Fact]
    public async Task Supplier_Crud_NormalizesRutAndSoftDeletes()
    {
        var supplier = await CreateSupplierAsync("Distribuidora Uno", "76.123.456-0");
        supplier.Rut.Should().Be("761234560");

        var list = await Client.GetFromJsonAsync<ApiResponse<PagedResult<SupplierDto>>>(
            "/api/suppliers?search=76.123.456-0", JsonOptions);
        list!.Data!.Data.Should().ContainSingle(s => s.Id == supplier.Id);

        var update = await Client.PutAsJsonAsync($"/api/suppliers/{supplier.Id}",
            new UpdateSupplierDto("Distribuidora Uno SpA", "76.123.456-0", "ventas@uno.cl"));
        update.StatusCode.Should().Be(HttpStatusCode.OK);

        (await Client.DeleteAsync($"/api/suppliers/{supplier.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var stored = await Client.GetFromJsonAsync<ApiResponse<SupplierDto>>($"/api/suppliers/{supplier.Id}", JsonOptions);
        stored!.Data!.Name.Should().Be("Distribuidora Uno SpA");
        stored.Data.IsActive.Should().BeFalse();
    }

    [Theory]
    [InlineData("11.111.111-2")]
    [InlineData("abc")]
    [InlineData("")]
    public async Task CreateSupplier_InvalidRut_ReturnsBadRequest(string rut)
    {
        var response = await Client.PostAsJsonAsync("/api/suppliers", new CreateSupplierDto("Proveedor", rut));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task CreateSupplier_DuplicatedRutWithOtherFormat_ReturnsBadRequest()
    {
        await CreateSupplierAsync("Original", "12.345.678-5");

        var response = await Client.PostAsJsonAsync("/api/suppliers", new CreateSupplierDto("Copia", "123456785"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Contador_ReadsButCannotWrite()
    {
        var supplier = await CreateSupplierAsync("Solo lectura", "22.222.222-2");
        using var contador = await CreateClientForRoleAsync(UserRole.Contador, "contador.prov", "33.333.333-3");

        (await contador.GetAsync("/api/suppliers")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await contador.GetAsync($"/api/suppliers/{supplier.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await contador.PostAsJsonAsync("/api/suppliers", new CreateSupplierDto("X", "44.444.444-4")))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await contador.PutAsJsonAsync($"/api/suppliers/{supplier.Id}", new UpdateSupplierDto("X", "22.222.222-2")))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await contador.DeleteAsync($"/api/suppliers/{supplier.Id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Comprador_CreatesButCannotDelete()
    {
        using var comprador = await CreateClientForRoleAsync(UserRole.Comprador, "comprador.prov", "");

        var created = await comprador.PostAsJsonAsync("/api/suppliers", new CreateSupplierDto("De comprador", "55.555.555-5"));
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var supplier = (await created.Content.ReadFromJsonAsync<ApiResponse<SupplierDto>>(JsonOptions))!.Data!;

        (await comprador.DeleteAsync($"/api/suppliers/{supplier.Id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
