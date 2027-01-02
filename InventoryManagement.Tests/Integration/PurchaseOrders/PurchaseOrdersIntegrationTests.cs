using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using InventoryManagement.Api.Common;
using InventoryManagement.Api.DTOs;
using InventoryManagement.Api.Models;
using InventoryManagement.Tests.Infrastructure;
using Xunit;

namespace InventoryManagement.Tests.Integration.PurchaseOrders;

public class PurchaseOrdersIntegrationTests : IntegrationTestBase
{
    public PurchaseOrdersIntegrationTests(TestWebApplicationFactory factory) : base(factory)
    {
    }

    // Un proveedor por clase: los tests de una clase comparten base de datos
    private async Task<int> GetSupplierIdAsync()
    {
        await Client.PostAsJsonAsync("/api/suppliers", new CreateSupplierDto("Proveedor OC", "76.123.456-0"));
        var list = await Client.GetFromJsonAsync<ApiResponse<PagedResult<SupplierDto>>>(
            "/api/suppliers?search=761234560", JsonOptions);
        return list!.Data!.Data.Single().Id;
    }

    private static async Task<PurchaseOrderDto> ReadOrderAsync(HttpResponseMessage response)
        => (await response.Content.ReadFromJsonAsync<ApiResponse<PurchaseOrderDto>>(JsonOptions))!.Data!;

    private async Task<PurchaseOrderDto> CreateOrderAsync(params PurchaseOrderItemInputDto[] items)
    {
        var response = await Client.PostAsJsonAsync("/api/purchase-orders",
            new SavePurchaseOrderDto(await GetSupplierIdAsync(), items.ToList()));
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return await ReadOrderAsync(response);
    }

    private async Task<PurchaseOrderDto> GetOrderAsync(int id)
        => await ReadOrderAsync(await Client.GetAsync($"/api/purchase-orders/{id}"));

    private Task<HttpResponseMessage> SendAsync(int id)
        => Client.PostAsync($"/api/purchase-orders/{id}/send", null);

    private Task<HttpResponseMessage> CancelAsync(int id)
        => Client.PostAsync($"/api/purchase-orders/{id}/cancel", null);

    private Task<HttpResponseMessage> ReceiveAsync(int id, params ReceiveItemDto[] items)
        => Client.PostAsJsonAsync($"/api/purchase-orders/{id}/receive", new ReceivePurchaseOrderDto(items.ToList()));

    private async Task<int> GetStockAsync(int productId)
    {
        var result = await Client.GetFromJsonAsync<ApiResponse<KardexSummaryDto>>(
            $"/api/products/{productId}/kardex/summary", JsonOptions);
        return result!.Data!.CurrentStock;
    }

    private async Task<List<StockMovementListDto>> GetMovementsAsync(int productId, int orderId)
    {
        var result = await Client.GetFromJsonAsync<ApiResponse<PagedResult<StockMovementListDto>>>(
            $"/api/products/{productId}/kardex?pageSize=100", JsonOptions);
        return result!.Data!.Data.Where(m => m.Reference == $"OC-{orderId}").ToList();
    }

    [Fact]
    public async Task FullFlow_DraftSentPartialReceived_UpdatesStockAndKardex()
    {
        var stock1 = await GetStockAsync(1);
        var stock2 = await GetStockAsync(2);
        var order = await CreateOrderAsync(new(1, 5, 900.50m), new(2, 10, 20m));
        order.Status.Should().Be(PurchaseOrderStatus.Borrador);
        order.Total.Should().Be(4702.50m);

        (await ReceiveAsync(order.Id, new ReceiveItemDto(1, 1))).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var sent = await ReadOrderAsync(await SendAsync(order.Id));
        sent.Status.Should().Be(PurchaseOrderStatus.Enviada);
        sent.SentAt.Should().NotBeNull();

        var partial = await ReadOrderAsync(await ReceiveAsync(order.Id, new ReceiveItemDto(1, 2)));
        partial.Status.Should().Be(PurchaseOrderStatus.RecibidaParcial);
        (await GetStockAsync(1)).Should().Be(stock1 + 2);

        var done = await ReadOrderAsync(await ReceiveAsync(order.Id, new(2, 10), new(1, 3)));
        done.Status.Should().Be(PurchaseOrderStatus.Recibida);
        done.Items.Should().OnlyContain(i => i.ReceivedQuantity == i.Quantity);
        (await GetStockAsync(1)).Should().Be(stock1 + 5);
        (await GetStockAsync(2)).Should().Be(stock2 + 10);

        var movements = await GetMovementsAsync(1, order.Id);
        movements.Should().HaveCount(2);
        movements.Should().OnlyContain(m => m.Type == MovementType.Entrada && m.UnitCost == 900.50m);
        movements.Sum(m => m.Quantity).Should().Be(5);
    }

    [Fact]
    public async Task Receive_ExceedingPendingOrUnknownProduct_ChangesNothing()
    {
        var order = await CreateOrderAsync(new(3, 5, 40m), new(4, 5, 10m));
        await SendAsync(order.Id);
        var stock3 = await GetStockAsync(3);

        // El producto 3 es válido y se procesa antes: igual debe deshacerse
        var excess = await ReceiveAsync(order.Id, new(3, 5), new(4, 6));
        var unknown = await ReceiveAsync(order.Id, new(3, 5), new(6, 1));

        excess.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await excess.Content.ReadAsStringAsync()).Should().Contain("EXCEDE_PENDIENTE");
        unknown.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var stored = await GetOrderAsync(order.Id);
        stored.Status.Should().Be(PurchaseOrderStatus.Enviada);
        stored.Items.Should().OnlyContain(i => i.ReceivedQuantity == 0);
        (await GetStockAsync(3)).Should().Be(stock3);
        (await GetMovementsAsync(3, order.Id)).Should().BeEmpty();
    }

    [Fact]
    public async Task Cancel_OnlyWithoutReceptions()
    {
        var draft = await CreateOrderAsync(new PurchaseOrderItemInputDto(5, 2, 60m));
        (await ReadOrderAsync(await CancelAsync(draft.Id))).Status.Should().Be(PurchaseOrderStatus.Cancelada);
        (await SendAsync(draft.Id)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var partial = await CreateOrderAsync(new PurchaseOrderItemInputDto(5, 2, 60m));
        await SendAsync(partial.Id);
        await ReceiveAsync(partial.Id, new ReceiveItemDto(5, 1));

        (await CancelAsync(partial.Id)).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Update_ReplacesItemsOnlyWhileDraft()
    {
        var order = await CreateOrderAsync(new(1, 1, 10m), new(2, 1, 10m));
        var dto = new SavePurchaseOrderDto(order.SupplierId, new() { new(1, 7, 11m), new(3, 2, 5m) }, "Cambio");

        var updated = await ReadOrderAsync(await Client.PutAsJsonAsync($"/api/purchase-orders/{order.Id}", dto));

        updated.Notes.Should().Be("Cambio");
        updated.Items.Select(i => i.ProductId).Should().Equal(1, 3);
        updated.Total.Should().Be(87m);

        await SendAsync(order.Id);
        (await Client.PutAsJsonAsync($"/api/purchase-orders/{order.Id}", dto)).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Create_InvalidItemsOrSupplier_ReturnsBadRequest()
    {
        var supplierId = await GetSupplierIdAsync();
        var invalid = new[]
        {
            new SavePurchaseOrderDto(supplierId, new()),
            new SavePurchaseOrderDto(supplierId, new() { new(1, 1, 1m), new(1, 2, 1m) }),
            new SavePurchaseOrderDto(supplierId, new() { new(9999, 1, 1m) }),
            new SavePurchaseOrderDto(supplierId, new() { new(1, 0, 1m) }),
            new SavePurchaseOrderDto(supplierId, new() { new(1, 1, -1m) }),
            new SavePurchaseOrderDto(9999, new() { new(1, 1, 1m) })
        };

        foreach (var dto in invalid)
            (await Client.PostAsJsonAsync("/api/purchase-orders", dto)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task List_FiltersByStatusAndSupplier_NewestFirst()
    {
        var first = await CreateOrderAsync(new PurchaseOrderItemInputDto(6, 3, 2m));
        var second = await CreateOrderAsync(new PurchaseOrderItemInputDto(6, 4, 2m));

        var result = await Client.GetFromJsonAsync<ApiResponse<PagedResult<PurchaseOrderListDto>>>(
            $"/api/purchase-orders?status=Borrador&supplierId={first.SupplierId}&pageSize=100", JsonOptions);

        var rows = result!.Data!.Data;
        rows.Should().OnlyContain(o => o.Status == PurchaseOrderStatus.Borrador);
        rows.Select(o => o.Id).Should().ContainInOrder(second.Id, first.Id);
        rows.Single(o => o.Id == first.Id).Should().Match<PurchaseOrderListDto>(
            o => o.Total == 6m && o.ItemsCount == 1 && o.SupplierName == "Proveedor OC");
    }

    [Fact]
    public async Task Contador_ReadsButCannotWrite()
    {
        var order = await CreateOrderAsync(new PurchaseOrderItemInputDto(6, 1, 2m));
        using var contador = await CreateClientForRoleAsync(UserRole.Contador, "contador.oc", "33.333.333-3");
        var dto = new SavePurchaseOrderDto(order.SupplierId, new() { new(6, 1, 2m) });

        (await contador.GetAsync("/api/purchase-orders")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await contador.GetAsync($"/api/purchase-orders/{order.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await contador.PostAsJsonAsync("/api/purchase-orders", dto)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await contador.PutAsJsonAsync($"/api/purchase-orders/{order.Id}", dto)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        foreach (var action in new[] { "send", "cancel" })
            (await contador.PostAsync($"/api/purchase-orders/{order.Id}/{action}", null))
                .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await contador.PostAsJsonAsync($"/api/purchase-orders/{order.Id}/receive",
            new ReceivePurchaseOrderDto(new() { new(6, 1) }))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Receive_ConcurrentFullReceptions_OnlyOneWins()
    {
        var order = await CreateOrderAsync(new(4, 8, 12m), new(6, 3, 18m));
        await SendAsync(order.Id);
        var stock4 = await GetStockAsync(4);
        var stock6 = await GetStockAsync(6);

        var responses = await Task.WhenAll(Enumerable.Range(0, 10)
            .Select(_ => ReceiveAsync(order.Id, new(6, 3), new(4, 8))));

        responses.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).Should().Be(9);
        (await GetStockAsync(4)).Should().Be(stock4 + 8);
        (await GetStockAsync(6)).Should().Be(stock6 + 3);
        (await GetMovementsAsync(4, order.Id)).Should().ContainSingle();
    }
}
