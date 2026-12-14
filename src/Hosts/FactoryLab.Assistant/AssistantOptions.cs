namespace FactoryLab.Assistant;

public sealed class AssistantOptions
{
    public const string Section = "Assistant";

    /// <summary>Base URL of the FactoryLab API that the tools read from.</summary>
    public string ApiBaseUrl { get; set; } = "http://localhost:5080";

    /// <summary>Only the most recent messages are sent to the model.</summary>
    public int MaxHistoryMessages { get; set; } = 20;

    public int MaxMessageLength { get; set; } = 4000;

    /// <summary>Upper bound of model ↔ tool round trips for one question.</summary>
    public int MaxToolIterations { get; set; } = 6;

    /// <summary>
    /// HMAC key (at least 32 bytes) that signs assistant replies. Empty: a random key per process,
    /// so conversations end when the host restarts. Set it when several instances serve the same users.
    /// </summary>
    public string? SigningKey { get; set; }
}

public sealed class OllamaOptions
{
    public const string Section = "Ollama";

    public string Endpoint { get; set; } = "http://localhost:11434";
    public string Model { get; set; } = "qwen3.6:35b-a3b";

    /// <summary>Reasoning ("thinking") for models that support it: slower, better on multi-step questions.</summary>
    public bool Think { get; set; }

    public int TimeoutSeconds { get; set; } = 300;
}
