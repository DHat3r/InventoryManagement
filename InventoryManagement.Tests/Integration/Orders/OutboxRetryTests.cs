using FluentAssertions;
using InventoryManagement.Api.DTOs;
using InventoryManagement.Api.Messaging;
using InventoryManagement.Api.Models;
using InventoryManagement.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace InventoryManagement.Tests.Integration.Orders;

/// <summary>Publicador que falla la primera vez y después entrega normalmente.</summary>
public class FlakyPublisherFactory : TestWebApplicationFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IEventPublisher>();
            services.AddSingleton<IEventPublisher>(provider => new FlakyPublisher(
                new InProcessEventPublisher(provider.GetRequiredService<IServiceScopeFactory>())));
        });
    }

    private sealed class FlakyPublisher : IEventPublisher
    {
        private readonly IEventPublisher _inner;
        private int _calls;

        public FlakyPublisher(IEventPublisher inner) => _inner = inner;

        public Task PublishAsync(OutboxMessage message, CancellationToken ct)
            => Interlocked.Increment(ref _calls) == 1
                ? throw new IOException("Broker caído")
                : _inner.PublishAsync(message, ct);
    }
}

public class OutboxRetryTests : OrderTestBase, IClassFixture<FlakyPublisherFactory>
{
    public OutboxRetryTests(FlakyPublisherFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task WhenPublishingFails_ItIsRetried()
    {
        var product = await CreateProductAsync(5);
        var order = await CreateOrderAsync(new OrderItemInputDto(product.Id, 1));

        var result = await ConfirmAndWaitAsync(order.Id);

        result.Status.Should().Be(OrderStatus.Confirmado);
        var message = await Wait.UntilAsync(
            () => WithDbAsync(db => db.OutboxMessages.AsNoTracking().SingleAsync()),
            m => m.PublishedAt != null);
        message.Attempts.Should().Be(1);
    }
}
