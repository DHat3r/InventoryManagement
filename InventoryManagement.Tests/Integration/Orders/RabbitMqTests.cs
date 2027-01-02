using System.Text;
using FluentAssertions;
using InventoryManagement.Api.DTOs;
using InventoryManagement.Api.Messaging;
using InventoryManagement.Api.Models;
using InventoryManagement.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using Testcontainers.RabbitMq;

namespace InventoryManagement.Tests.Integration.Orders;

/// <summary>La API con Messaging activo contra un RabbitMQ real.</summary>
public class RabbitMqFactory : TestWebApplicationFactory, IAsyncLifetime
{
    private readonly RabbitMqContainer _rabbit = new RabbitMqBuilder()
        .WithImage("rabbitmq:4-alpine")
        .WithUsername("test_user")
        .WithPassword("test_password")
        .WithCleanUp(true)
        .Build();

    public Uri BrokerUri => new(_rabbit.GetConnectionString());

    public new async Task InitializeAsync()
    {
        await base.InitializeAsync();
        await _rabbit.StartAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Messaging:Enabled", "true");
        builder.UseSetting("Messaging:Host", BrokerUri.Host);
        builder.UseSetting("Messaging:Port", BrokerUri.Port.ToString());
        builder.UseSetting("Messaging:UserName", "test_user");
        builder.UseSetting("Messaging:Password", "test_password");
        builder.UseSetting("Messaging:RetryDelayMs", "50");
        base.ConfigureWebHost(builder);
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync(); // primero la API, para que no intente reconectar
        await _rabbit.DisposeAsync();
    }
}

public class RabbitMqTests : OrderTestBase, IClassFixture<RabbitMqFactory>
{
    private const string FailedQueue = "inventory.orders.failed";
    private readonly RabbitMqFactory _factory;

    public RabbitMqTests(RabbitMqFactory factory) : base(factory) => _factory = factory;

    [Fact]
    public async Task ConfirmedOrder_GoesThroughTheBroker()
    {
        var product = await CreateProductAsync(5);
        var order = await CreateOrderAsync(new OrderItemInputDto(product.Id, 2));

        var result = await ConfirmAndWaitAsync(order.Id);

        result.Status.Should().Be(OrderStatus.Confirmado);
        (await GetProductAsync(product.Id)).StockQuantity.Should().Be(3);
    }

    [Fact]
    public async Task MalformedMessage_EndsInFailedQueue()
    {
        await PublishAsync(Guid.NewGuid().ToString(), "esto no es json");

        (await ReadFailedAsync()).Should().Be("esto no es json");
    }

    // Un error que no es del mensaje (aquí, falta una tabla) se reintenta hasta el límite de la cola
    [Fact]
    public async Task MessageThatKeepsFailing_EndsInFailedQueueAfterRetries()
    {
        await RenameAsync("processed_messages", "processed_messages_off");
        try
        {
            var payload = OrderConfirmed.ToOutbox(1).Payload;
            await PublishAsync(Guid.NewGuid().ToString(), payload);

            (await ReadFailedAsync()).Should().Be(payload);
        }
        finally
        {
            await RenameAsync("processed_messages_off", "processed_messages");
        }
    }

    private Task<int> RenameAsync(string from, string to)
#pragma warning disable EF1002 // nombres fijos del propio test
        => WithDbAsync(db => db.Database.ExecuteSqlRawAsync($"ALTER TABLE {from} RENAME TO {to}"));
#pragma warning restore EF1002

    private async Task<IConnection> ConnectAsync()
    {
        _ = Factory.Services; // asegura que la API (y su consumidor) ya arrancó
        return await new ConnectionFactory { Uri = _factory.BrokerUri }.CreateConnectionAsync();
    }

    private async Task PublishAsync(string messageId, string body)
    {
        await using var connection = await ConnectAsync();
        // El consumidor declara las colas al conectarse: se espera a que exista
        await Wait.UntilAsync(() => QueueExistsAsync(connection, "inventory.orders"), exists => exists);
        await using var channel = await connection.CreateChannelAsync();
        await channel.BasicPublishAsync("", "inventory.orders", mandatory: true,
            basicProperties: new BasicProperties { MessageId = messageId, Persistent = true },
            body: Encoding.UTF8.GetBytes(body));
    }

    private static async Task<bool> QueueExistsAsync(IConnection connection, string queue)
    {
        // Preguntar por una cola inexistente cierra el canal: uno nuevo cada vez
        await using var channel = await connection.CreateChannelAsync();
        try
        {
            await channel.QueueDeclarePassiveAsync(queue);
            return true;
        }
        catch (RabbitMQ.Client.Exceptions.OperationInterruptedException)
        {
            return false;
        }
    }

    private async Task<string> ReadFailedAsync()
    {
        await using var connection = await ConnectAsync();
        await using var channel = await connection.CreateChannelAsync();
        var result = await Wait.UntilAsync(
            () => channel.BasicGetAsync(FailedQueue, autoAck: true),
            message => message is not null);
        return Encoding.UTF8.GetString(result!.Body.Span);
    }
}
