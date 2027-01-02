namespace InventoryManagement.Api.Messaging;

/// <summary>Configuración de la sección Messaging (variables Messaging__*).</summary>
public class MessagingOptions
{
    /// <summary>false: los eventos se procesan dentro de la API, sin RabbitMQ.</summary>
    public bool Enabled { get; set; }

    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 5672;
    public string UserName { get; set; } = "";
    public string Password { get; set; } = "";

    /// <summary>Cada cuánto revisa el outbox cuando no hay nada pendiente.</summary>
    public int PollIntervalMs { get; set; } = 1000;

    /// <summary>Pausa antes de devolver a la cola un mensaje que falló, para no quemar los reintentos de golpe.</summary>
    public int RetryDelayMs { get; set; } = 2000;
}
