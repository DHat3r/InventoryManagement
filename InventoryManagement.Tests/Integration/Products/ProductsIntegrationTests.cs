using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using InventoryManagement.Api.DTOs;
using InventoryManagement.Api.Common;
using InventoryManagement.Api.Models;
using InventoryManagement.Tests.Infrastructure;
using Xunit;

namespace InventoryManagement.Tests.Integration.Products;

public class ProductsIntegrationTests : IntegrationTestBase
{
    public ProductsIntegrationTests(TestWebApplicationFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task GetProducts_ReturnsOk()
    {
        // Act
        var response = await Client.GetAsync("/api/products");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GetProducts_WithDateFilters_ReturnsOk()
    {
        // Act
        var response = await Client.GetAsync("/api/products?CreatedAtFrom=2026-10-19");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GetProducts_WithMultiSort_ReturnsOk()
    {
        // Act
        var response = await Client.GetAsync("/api/products?SortBy=price:desc,name:asc");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task CreateProduct_ValidDto_ReturnsCreated()
    {
        // Arrange
        var dto = new CreateProductDto(
            Name: "Test Product",
            Price: 100.00m,
            Cost: 50.00m,
            CategoryId: 1,
            SKU: "TEST-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(),
            Description: "Test product",
            StockQuantity: 10,
            MinStockLevel: 5,
            UnitOfMeasure: "UN"
        );

        // Act
        var response = await Client.PostAsJsonAsync("/api/products", dto);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task GetProducts_WithDateRange_ReturnsOk()
    {
        // Act
        var response = await Client.GetAsync("/api/products?CreatedAtFrom=2026-10-19&CreatedAtTo=2026-10-20");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GetProducts_WithMultiSort_ReturnsSortedResults()
    {
        // Act
        var response = await Client.GetAsync("/api/products?SortBy=price:desc,name:asc");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var result = await response.Content.ReadFromJsonAsync<ApiResponse<PagedResult<ProductListDto>>>(JsonOptions);
        result!.Data!.Data.Should().NotBeEmpty();

        // Verify sorting: price descending, then name ascending
        var products = result!.Data!.Data;
        for (int i = 1; i < products.Count; i++)
        {
            var current = products[i];
            var previous = products[i - 1];

            if (previous.Price != current.Price)
            {
                previous.Price.Should().BeGreaterThanOrEqualTo(current.Price!.Value); // como admin, el precio siempre viene
            }
            else
            {
                string.Compare(previous.Name, current.Name, StringComparison.Ordinal).Should().BeLessThanOrEqualTo(0);
            }
        }
    }

    [Fact]
    public async Task GetProducts_SortedByShortage_PutsWhatToRestockFirst()
    {
        async Task Create(string name, int stock, int min) =>
            (await Client.PostAsJsonAsync("/api/products", new CreateProductDto(
                Name: name, Price: 10m, Cost: 4m, CategoryId: 1, StockQuantity: stock, MinStockLevel: min), JsonOptions))
            .EnsureSuccessStatusCode();

        await Create("Faltante B sobrado", 100, 5);
        await Create("Faltante A suficiente", 9, 8);
        await Create("Faltante C en el mínimo", 5, 5);
        await Create("Faltante D poco", 4, 6);
        await Create("Faltante E mucho", 6, 20);

        var result = await Client.GetFromJsonAsync<ApiResponse<PagedResult<ProductListDto>>>(
            "/api/products?search=Faltante&sortBy=shortage:desc,name", JsonOptions);

        result!.Data!.Data.Select(p => p.Name).Should().Equal(
            "Faltante E mucho", "Faltante D poco", "Faltante C en el mínimo",
            "Faltante A suficiente", "Faltante B sobrado");
        result.Data.Data[0].MinStockLevel.Should().Be(20);
    }

    [Theory]
    [InlineData("taladro buscable")]
    [InlineData("BUSC-77")]
    [InlineData("busc-77")]
    public async Task GetProducts_Search_IgnoresCase(string search)
    {
        // Puede existir de un caso anterior: la base se comparte entre los casos
        await Client.PostAsJsonAsync("/api/products", new CreateProductDto(
            Name: "Taladro Buscable", Price: 10m, Cost: 4m, CategoryId: 1, SKU: "BUSC-77"), JsonOptions);

        var result = await Client.GetFromJsonAsync<ApiResponse<PagedResult<ProductListDto>>>(
            $"/api/products?search={Uri.EscapeDataString(search)}", JsonOptions);

        result!.Data!.Data.Should().ContainSingle(p => p.Name == "Taladro Buscable");
    }
}
