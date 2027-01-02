using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using InventoryManagement.Api.Common;
using InventoryManagement.Api.DTOs;
using InventoryManagement.Api.Models;
using InventoryManagement.Tests.Infrastructure;
using Xunit;

namespace InventoryManagement.Tests.Integration.StockMovements;

public class StockConcurrencyTests : IntegrationTestBase
{
    public StockConcurrencyTests(TestWebApplicationFactory factory) : base(factory)
    {
    }

    private async Task<int> GetStockAsync(int productId)
    {
        var result = await Client.GetFromJsonAsync<ApiResponse<KardexSummaryDto>>(
            $"/api/products/{productId}/kardex/summary", JsonOptions);
        return result!.Data!.CurrentStock;
    }

    [Fact]
    public async Task ConcurrentSalidas_NeverOversell()
    {
        // Arrange: dejar el producto 3 con exactamente 10 unidades
        var excess = await GetStockAsync(3) - 10;
        (await Client.PostAsJsonAsync("/api/products/3/movements",
            new CreateStockMovementDto(MovementType.Salida, excess))).StatusCode.Should().Be(HttpStatusCode.Created);

        // Act
        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ =>
            Client.PostAsJsonAsync("/api/products/3/movements", new CreateStockMovementDto(MovementType.Salida, 1))));

        // Assert: el rechazo es 400 si lo ve el validador y 409 si lo ve el servicio ya con el bloqueo
        responses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(10);
        responses.Count(r => r.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict).Should().Be(10);
        (await GetStockAsync(3)).Should().Be(0);
    }
}
