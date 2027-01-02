using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using InventoryManagement.Api.Models;

namespace InventoryManagement.Api.Messaging;

/// <summary>
/// Publica los eventos pendientes del outbox. Entrega "al menos una vez": si cae entre publicar
/// y marcar, el evento se repite y el manejador lo descarta.
/// </summary>
public class OutboxDispatcher : BackgroundService
{
    private const int BatchSize = 20;
    private static readonly TimeSpan PublishTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Retention = TimeSpan.FromDays(7);

    private readonly IServiceScopeFactory _scopes;
    private readonly IEventPublisher _publisher;
    private readonly MessagingOptions _options;
    private readonly ILogger<OutboxDispatcher> _logger;
    private DateTime _nextCleanup = DateTime.UtcNow;

    public OutboxDispatcher(IServiceScopeFactory scopes, IEventPublisher publisher,
        IOptions<MessagingOptions> options, ILogger<OutboxDispatcher> logger)
    {
        _scopes = scopes;
        _publisher = publisher;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield(); // no retrasar el arranque de la API

        while (!stoppingToken.IsCancellationRequested)
        {
            var taken = 0;
            try
            {
                taken = await DispatchBatchAsync(stoppingToken);
                await CleanupAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "Error al despachar el outbox");
            }

            // Con un lote lleno probablemente queda más: seguir sin esperar
            if (taken < BatchSize)
            {
                try { await Task.Delay(_options.PollIntervalMs, stoppingToken); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    private async Task<int> DispatchBatchAsync(CancellationToken ct)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // SKIP LOCKED: con varias instancias de la API, cada una toma mensajes distintos
        var messages = await db.OutboxMessages
            .FromSqlInterpolated($"SELECT * FROM outbox_messages WHERE \"PublishedAt\" IS NULL AND \"NextAttemptAt\" <= {DateTime.UtcNow} ORDER BY \"CreatedAt\" LIMIT {BatchSize} FOR UPDATE SKIP LOCKED")
            .ToListAsync(ct);

        foreach (var message in messages)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(PublishTimeout);
                await _publisher.PublishAsync(message, timeout.Token);
                message.PublishedAt = DateTime.UtcNow;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                message.Attempts++;
                // Espera exponencial: 2, 4, 8... hasta 60 segundos
                var delay = TimeSpan.FromSeconds(Math.Min(60, Math.Pow(2, Math.Min(message.Attempts, 6))));
                message.NextAttemptAt = DateTime.UtcNow + delay;
                _logger.LogWarning(ex, "No se pudo publicar el evento {MessageId} (intento {Attempts})",
                    message.Id, message.Attempts);
            }
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return messages.Count;
    }

    private async Task CleanupAsync(CancellationToken ct)
    {
        if (DateTime.UtcNow < _nextCleanup) return;

        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var limit = DateTime.UtcNow - Retention;
        await db.OutboxMessages.Where(m => m.PublishedAt < limit).ExecuteDeleteAsync(ct);
        _nextCleanup = DateTime.UtcNow.AddHours(1);
    }
}
