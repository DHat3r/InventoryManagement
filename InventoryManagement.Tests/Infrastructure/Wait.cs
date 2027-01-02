namespace InventoryManagement.Tests.Infrastructure;

/// <summary>Espera por condición, con límite: para lo que ocurre en segundo plano.</summary>
public static class Wait
{
    public static async Task<T> UntilAsync<T>(Func<Task<T>> read, Func<T, bool> done, int timeoutSeconds = 30)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        while (true)
        {
            var value = await read();
            if (done(value)) return value;
            if (timeout.IsCancellationRequested)
                throw new TimeoutException($"La condición no se cumplió en {timeoutSeconds} s. Último valor: {value}");
            await Task.Delay(50);
        }
    }
}
