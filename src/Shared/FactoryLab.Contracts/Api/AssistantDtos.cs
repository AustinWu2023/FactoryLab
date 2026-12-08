namespace FactoryLab.Contracts.Api;

// HTTP DTOs of the standalone Assistant host (FactoryLab.Assistant), shared with the Blazor Web client.
// The conversation is kept by the caller and sent whole on every request; the Assistant host is stateless.

public static class AssistantRoles
{
    public const string User = "user";
    public const string Assistant = "assistant";
}

public sealed record AssistantChatMessage(string Role, string Content);

public sealed record AssistantChatRequest
{
    public List<AssistantChatMessage> Messages { get; set; } = [];
}

/// <param name="Reply">Markdown answer.</param>
/// <param name="ToolCalls">Tools the model called to answer, in order (for transparency in the UI).</param>
public sealed record AssistantChatResponse(string Reply, IReadOnlyList<string> ToolCalls, string Model, double ElapsedSeconds);
