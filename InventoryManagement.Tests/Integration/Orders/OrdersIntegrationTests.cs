using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using InventoryManagement.Api.Common;
using InventoryManagement.Api.DTOs;
using InventoryManagement.Api.Messaging;
using InventoryManagement.Api.Models;
using InventoryManagement.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace InventoryManagement.Tests.Integration.Orders;

/// <summary>Pedidos de venta con el publicador en proceso (sin RabbitMQ).</summary>
public class OrdersIntegrationTests : OrderTestBase
{
    public OrdersIntegrationTests(TestWebApplicationFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task FullFlow_ConfirmDispatch_DiscountsStockWithAudit()
    {
        var a = await CreateProductAsync(10);
        var b = await CreateProductAsync(5, price: 2.5m);
        var order = await CreateOrderAsync(new(a.Id, 3), new(b.Id, 2));
        order.Status.Should().Be(OrderStatus.Borrador);
        order.Total.Should().Be(35m);
        (await ActionAsync(order.Id, "dispatch")).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var confirmed = await ConfirmAndWaitAsync(order.Id);

        confirmed.Status.Should().Be(OrderStatus.Confirmado);
        confirmed.ConfirmedAt.Should().NotBeNull();
        (await GetProductAsync(a.Id)).StockQuantity.Should().Be(7);
        (await GetProductAsync(b.Id)).StockQuantity.Should().Be(3);
        var movement = (await GetMovementsAsync(a.Id)).Should().ContainSingle().Subject;
        movement.Type.Should().Be(MovementType.Salida);
        movement.Reference.Should().Be($"PED-{order.Id}");
        // El descuento corre sin petición HTTP: igual queda a nombre de quien confirmó
        (await WithDbAsync(db => db.StockMovements.Where(m => m.ProductId == a.Id).Select(m => m.UserId).SingleAsync()))
            .Should().Be(confirmed.CreatedBy);

        var dispatched = await ReadOrderAsync(await ActionAsync(order.Id, "dispatch"));
        dispatched.Status.Should().Be(OrderStatus.Despachado);
        dispatched.DispatchedAt.Should().NotBeNull();
        (await ActionAsync(order.Id, "cancel")).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task UnitPrice_IsFrozenAndOnlyDraftsCanBeEdited()
    {
        var product = await CreateProductAsync(10, price: 10m);
        var order = await CreateOrderAsync(new OrderItemInputDto(product.Id, 2));

        await Client.PutAsJsonAsync($"/api/products/{product.Id}", new UpdateProductDto(
            product.Name, 99m, product.Cost, product.Category.Id, StockQuantity: 10), JsonOptions);

        (await GetOrderAsync(order.Id)).Total.Should().Be(20m);

        var dto = new SaveOrderDto("Otro cliente", new() { new(product.Id, 1) }, "a@b.cl", "Nota");
        var updated = await ReadOrderAsync(await Client.PutAsJsonAsync($"/api/orders/{order.Id}", dto));
        updated.CustomerName.Should().Be("Otro cliente");
        updated.Total.Should().Be(99m); // al guardar se vuelve a copiar el precio

        await ConfirmAndWaitAsync(order.Id);
        var late = await Client.PutAsJsonAsync($"/api/orders/{order.Id}", dto);
        late.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await late.Content.ReadAsStringAsync()).Should().Contain("PEDIDO_NO_BORRADOR");
    }

    [Fact]
    public async Task WithoutStock_DiscountsNothing_AndCanBeReconfirmed()
    {
        var enough = await CreateProductAsync(10);
        var scarce = await CreateProductAsync(1);
        var order = await CreateOrderAsync(new(enough.Id, 2), new(scarce.Id, 3));

        var result = await ConfirmAndWaitAsync(order.Id);

        result.Status.Should().Be(OrderStatus.SinStock);
        result.StatusReason.Should().Contain(scarce.Name).And.NotContain(enough.Name);
        (await GetProductAsync(enough.Id)).StockQuantity.Should().Be(10);
        (await GetMovementsAsync(enough.Id)).Should().BeEmpty();

        await Client.PatchAsJsonAsync($"/api/products/{scarce.Id}/stock", new UpdateStockDto(5));
        var again = await ConfirmAndWaitAsync(order.Id);

        again.Status.Should().Be(OrderStatus.Confirmado);
        again.StatusReason.Should().BeNull();
        (await GetProductAsync(enough.Id)).StockQuantity.Should().Be(8);
        (await GetProductAsync(scarce.Id)).StockQuantity.Should().Be(2);
    }

    [Fact]
    public async Task ProductWithdrawnAfterDraft_LeavesOrderWithoutDiscount()
    {
        var product = await CreateProductAsync(10);
        var order = await CreateOrderAsync(new OrderItemInputDto(product.Id, 1));
        await Client.PostAsJsonAsync($"/api/products/{product.Id}/withdraw", new ReasonDto("Falla"));

        var result = await ConfirmAndWaitAsync(order.Id);

        result.Status.Should().Be(OrderStatus.SinStock);
        result.StatusReason.Should().Contain("ya no está a la venta");
        (await GetProductAsync(product.Id)).StockQuantity.Should().Be(10);
    }

    [Fact]
    public async Task Cancel_Confirmed_ReturnsStock()
    {
        var product = await CreateProductAsync(10);
        var order = await CreateOrderAsync(new OrderItemInputDto(product.Id, 4));
        await ConfirmAndWaitAsync(order.Id);

        var cancelled = await ReadOrderAsync(await ActionAsync(order.Id, "cancel"));

        cancelled.Status.Should().Be(OrderStatus.Cancelado);
        (await GetProductAsync(product.Id)).StockQuantity.Should().Be(10);
        (await GetMovementsAsync(product.Id)).Should()
            .Contain(m => m.Type == MovementType.Entrada && m.Quantity == 4 && m.Reference == $"PED-{order.Id}");
        (await ActionAsync(order.Id, "cancel")).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task InProcess_CannotBeCancelledNorConfirmedAgain()
    {
        var product = await CreateProductAsync(10);
        var order = await CreateOrderAsync(new OrderItemInputDto(product.Id, 1));
        await SetStatusAsync(order.Id, OrderStatus.EnProceso);

        (await ActionAsync(order.Id, "cancel")).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ActionAsync(order.Id, "confirm")).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Permissions_InventarioHidesPrices_ContadorReadsOnly_CompradorNoAccess()
    {
        var product = await CreateProductAsync(10);
        var order = await CreateOrderAsync(new OrderItemInputDto(product.Id, 2));
        var dto = new SaveOrderDto("Cliente", new() { new(product.Id, 1) });
        using var inventario = await CreateClientForRoleAsync(UserRole.Inventario, "inv.ped", "11.111.111-1");
        using var contador = await CreateClientForRoleAsync(UserRole.Contador, "contador.ped", "22.222.222-2");
        using var comprador = await CreateClientForRoleAsync(UserRole.Comprador, "comprador.ped", "33.333.333-3");

        var seen = await ReadOrderAsync(await inventario.GetAsync($"/api/orders/{order.Id}"));
        seen.Total.Should().BeNull();
        seen.Items.Should().OnlyContain(i => i.UnitPrice == null && i.Subtotal == null);
        var list = await inventario.GetFromJsonAsync<ApiResponse<PagedResult<OrderListDto>>>("/api/orders?pageSize=100", JsonOptions);
        list!.Data!.Data.Should().NotBeEmpty().And.OnlyContain(o => o.Total == null);
        var created = await inventario.PostAsJsonAsync("/api/orders", dto);
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        (await ReadOrderAsync(created)).Total.Should().BeNull();

        (await ReadOrderAsync(await contador.GetAsync($"/api/orders/{order.Id}"))).Total.Should().Be(20m);
        (await contador.PostAsJsonAsync("/api/orders", dto)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await contador.PutAsJsonAsync($"/api/orders/{order.Id}", dto)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        foreach (var action in new[] { "confirm", "dispatch", "cancel" })
            (await contador.PostAsync($"/api/orders/{order.Id}/{action}", null))
                .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await comprador.GetAsync("/api/orders")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await comprador.GetAsync($"/api/orders/{order.Id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task InvalidOrders_ReturnBadRequest()
    {
        var product = await CreateProductAsync(10);
        var invalid = new[]
        {
            new SaveOrderDto("", new() { new(product.Id, 1) }),
            new SaveOrderDto("C", new()),
            new SaveOrderDto("C", new() { new(product.Id, 1), new(product.Id, 2) }),
            new SaveOrderDto("C", new() { new(product.Id, 0) }),
            new SaveOrderDto("C", new() { new(99999, 1) }),
            new SaveOrderDto("C", new() { new(product.Id, 1) }, "no-es-correo")
        };

        foreach (var dto in invalid)
            (await Client.PostAsJsonAsync("/api/orders", dto)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task List_FiltersByStatusAndCustomer()
    {
        var product = await CreateProductAsync(10);
        var response = await Client.PostAsJsonAsync("/api/orders",
            new SaveOrderDto("Ferretería Buscada", new() { new(product.Id, 3) }));
        var order = await ReadOrderAsync(response);

        var result = await Client.GetFromJsonAsync<ApiResponse<PagedResult<OrderListDto>>>(
            "/api/orders?status=Borrador&search=buscada", JsonOptions);

        var row = result!.Data!.Data.Should().ContainSingle().Subject;
        (row.Id, row.ItemsCount, row.Total).Should().Be((order.Id, 1, (decimal?)30m));
    }

    [Fact]
    public async Task StuckInProcess_CanBeRetried_AndLateMessageDoesNotDiscountTwice()
    {
        var product = await CreateProductAsync(10);
        var order = await CreateOrderAsync(new OrderItemInputDto(product.Id, 3));
        await SetStatusAsync(order.Id, OrderStatus.EnProceso);
        await WithDbAsync(db => db.Orders.Where(o => o.Id == order.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.UpdatedAt, DateTime.UtcNow.AddMinutes(-3))));

        (await ConfirmAndWaitAsync(order.Id)).Status.Should().Be(OrderStatus.Confirmado);
        // El mensaje original aparece tarde (por ejemplo, reenviado desde la cola de fallidos)
        await HandleAsync(OrderConfirmed.ToOutbox(order.Id));

        (await GetProductAsync(product.Id)).StockQuantity.Should().Be(7);
    }

    [Fact]
    public async Task SameMessageTwice_DiscountsOnce()
    {
        var product = await CreateProductAsync(10);
        var order = await CreateOrderAsync(new OrderItemInputDto(product.Id, 3));
        await SetStatusAsync(order.Id, OrderStatus.EnProceso);
        var message = OrderConfirmed.ToOutbox(order.Id);

        // A la vez y además una tercera vez después
        await Task.WhenAll(HandleAsync(message), HandleAsync(message));
        await HandleAsync(message);

        (await GetProductAsync(product.Id)).StockQuantity.Should().Be(7);
        (await GetMovementsAsync(product.Id)).Should().ContainSingle();
    }

    [Fact]
    public async Task TwoOrdersForTheLastStock_OnlyOneIsConfirmed()
    {
        var product = await CreateProductAsync(5);
        var first = await CreateOrderAsync(new OrderItemInputDto(product.Id, 5));
        var second = await CreateOrderAsync(new OrderItemInputDto(product.Id, 5));
        await SetStatusAsync(first.Id, OrderStatus.EnProceso);
        await SetStatusAsync(second.Id, OrderStatus.EnProceso);

        // Dos manejadores en paralelo, cada uno con su conexión
        await Task.WhenAll(
            HandleAsync(OrderConfirmed.ToOutbox(first.Id)),
            HandleAsync(OrderConfirmed.ToOutbox(second.Id)));

        var statuses = new[] { (await GetOrderAsync(first.Id)).Status, (await GetOrderAsync(second.Id)).Status };
        statuses.OrderBy(s => s).Should().Equal(OrderStatus.Confirmado, OrderStatus.SinStock);
        (await GetProductAsync(product.Id)).StockQuantity.Should().Be(0);
        (await GetMovementsAsync(product.Id)).Should().ContainSingle();
    }

    [Fact]
    public async Task Confirm_IfTheEventCannotBeSaved_OrderDoesNotChange()
    {
        var product = await CreateProductAsync(10);
        var order = await CreateOrderAsync(new OrderItemInputDto(product.Id, 1));
        await WithDbAsync(db => db.Database.ExecuteSqlRawAsync(
            "CREATE FUNCTION fail_outbox() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN RAISE EXCEPTION ''fallo forzado''; END';" +
            "CREATE TRIGGER fail_outbox BEFORE INSERT ON outbox_messages FOR EACH ROW EXECUTE FUNCTION fail_outbox();"));
        try
        {
            (await ActionAsync(order.Id, "confirm")).StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        }
        finally
        {
            await WithDbAsync(db => db.Database.ExecuteSqlRawAsync(
                "DROP TRIGGER fail_outbox ON outbox_messages; DROP FUNCTION fail_outbox();"));
        }

        (await GetOrderAsync(order.Id)).Status.Should().Be(OrderStatus.Borrador);
    }

    [Fact]
    public async Task ProductEdits_LeaveKardexAdjustments()
    {
        var product = await CreateProductAsync(10);
        var dto = new UpdateProductDto(product.Name, null, product.Cost, product.Category.Id, StockQuantity: 14);

        var up = await Client.PutAsJsonAsync($"/api/products/{product.Id}", dto, JsonOptions);
        var same = await Client.PutAsJsonAsync($"/api/products/{product.Id}", dto, JsonOptions);
        var down = await Client.PatchAsJsonAsync($"/api/products/{product.Id}/stock", new UpdateStockDto(3));

        new[] { up, same, down }.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.OK);
        (await GetProductAsync(product.Id)).StockQuantity.Should().Be(3);
        var movements = await WithDbAsync(db => db.StockMovements
            .Where(m => m.ProductId == product.Id).OrderBy(m => m.Id).ToListAsync());
        movements.Should().OnlyContain(m => m.Type == MovementType.Ajuste);
        movements.Select(m => (m.PreviousStock, m.NewStock, m.Quantity)).Should().Equal((10, 14, 4), (14, 3, 11));
        movements[0].Reason.Should().Be("Edición de producto");
    }

    [Fact]
    public async Task ReactivateSupplier_OnlyAdmin()
    {
        var created = await Client.PostAsJsonAsync("/api/suppliers", new CreateSupplierDto("Proveedor baja", "76.123.456-0"));
        var supplier = (await created.Content.ReadFromJsonAsync<ApiResponse<SupplierDto>>(JsonOptions))!.Data!;
        await Client.DeleteAsync($"/api/suppliers/{supplier.Id}");
        using var inventario = await CreateClientForRoleAsync(UserRole.Inventario, "inv.prov", "44.444.444-4");

        (await inventario.PostAsync($"/api/suppliers/{supplier.Id}/reactivate", null))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var response = await Client.PostAsync($"/api/suppliers/{supplier.Id}/reactivate", null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<ApiResponse<SupplierDto>>(JsonOptions))!.Data!.IsActive.Should().BeTrue();
    }

    private async Task HandleAsync(OutboxMessage message)
    {
        using var scope = Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<OrderConfirmedHandler>().HandleAsync(message.Id, message.Payload);
    }
}
