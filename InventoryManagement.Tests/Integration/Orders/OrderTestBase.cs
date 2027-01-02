using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using InventoryManagement.Api.Common;
using InventoryManagement.Api.DTOs;
using InventoryManagement.Api.Models;
using InventoryManagement.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace InventoryManagement.Tests.Integration.Orders;

/// <summary>Ayudas comunes a los tests de pedidos.</summary>
public abstract class OrderTestBase : IntegrationTestBase
{
    protected OrderTestBase(TestWebApplicationFactory factory) : base(factory)
    {
    }

    // Cada test usa productos propios, así el stock no depende de los demás
    protected async Task<ProductDto> CreateProductAsync(int stock, decimal price = 10m)
    {
        var response = await Client.PostAsJsonAsync("/api/products", new CreateProductDto(
            Name: "Producto " + Guid.NewGuid().ToString("N")[..8], Price: price, Cost: 4m, CategoryId: 1,
            StockQuantity: stock), JsonOptions);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<ApiResponse<ProductDto>>(JsonOptions))!.Data!;
    }

    protected async Task<ProductDto> GetProductAsync(int id)
        => (await Client.GetFromJsonAsync<ApiResponse<ProductDto>>($"/api/products/{id}", JsonOptions))!.Data!;

    protected static async Task<OrderDto> ReadOrderAsync(HttpResponseMessage response)
        => (await response.Content.ReadFromJsonAsync<ApiResponse<OrderDto>>(JsonOptions))!.Data!;

    protected async Task<OrderDto> CreateOrderAsync(params OrderItemInputDto[] items)
    {
        var response = await Client.PostAsJsonAsync("/api/orders", new SaveOrderDto("Cliente", items.ToList()));
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return await ReadOrderAsync(response);
    }

    protected async Task<OrderDto> GetOrderAsync(int id)
        => await ReadOrderAsync(await Client.GetAsync($"/api/orders/{id}"));

    protected Task<HttpResponseMessage> ActionAsync(int id, string action)
        => Client.PostAsync($"/api/orders/{id}/{action}", null);

    protected Task<OrderDto> WaitForResultAsync(int id)
        => Wait.UntilAsync(() => GetOrderAsync(id), o => o.Status != OrderStatus.EnProceso);

    protected async Task<OrderDto> ConfirmAndWaitAsync(int id)
    {
        (await ActionAsync(id, "confirm")).StatusCode.Should().Be(HttpStatusCode.Accepted);
        return await WaitForResultAsync(id);
    }

    protected async Task<List<StockMovementListDto>> GetMovementsAsync(int productId)
        => (await Client.GetFromJsonAsync<ApiResponse<PagedResult<StockMovementListDto>>>(
            $"/api/products/{productId}/kardex?pageSize=100", JsonOptions))!.Data!.Data;

    protected async Task<T> WithDbAsync<T>(Func<InventoryDbContext, Task<T>> work)
    {
        using var scope = Factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<InventoryDbContext>());
    }

    protected Task<int> SetStatusAsync(int orderId, OrderStatus status)
        => WithDbAsync(db => db.Orders.Where(o => o.Id == orderId)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, status)));
}
