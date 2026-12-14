namespace FactoryLab.Contracts.Api;

// HTTP DTOs of the standalone Assistant host (FactoryLab.Assistant), shared with the Blazor Web client.
// The conversation is kept by the caller and sent whole on every request; the Assistant host is stateless.
// Each reply comes with a signature that the caller must send back with that assistant message,
// so the host can tell its own replies from forged ones.

public static class AssistantRoles
{
    public const string User = "user";
    public const string Assistant = "assistant";
}

/// <param name="Signature">For an assistant message: the <see cref="AssistantChatResponse.Signature"/> it came with.</param>
public sealed record AssistantChatMessage(string Role, string Content, string? Signature = null);

public sealed record AssistantChatRequest
{
    public List<AssistantChatMessage> Messages { get; set; } = [];
}

/// <param name="Reply">Markdown answer.</param>
/// <param name="ToolCalls">Tools the model called to answer, in order (for transparency in the UI).</param>
/// <param name="Signature">Send it back as <see cref="AssistantChatMessage.Signature"/> of this reply.</param>
public sealed record AssistantChatResponse(string Reply, IReadOnlyList<string> ToolCalls, string Model, double ElapsedSeconds, string Signature);
