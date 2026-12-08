using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using FactoryLab.Assistant.Tools;
using FactoryLab.Contracts;
using FactoryLab.Contracts.Api;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OllamaSharp.Models.Chat;
using AiChatMessage = Microsoft.Extensions.AI.ChatMessage;
using AiChatRole = Microsoft.Extensions.AI.ChatRole;

namespace FactoryLab.Assistant;

/// <summary>Answers one question: sends the conversation plus the read-only tools to the model and lets it call them.</summary>
public sealed class AssistantChatService(
    IChatClient chat,
    DeviceTools tools,
    IOptions<AssistantOptions> assistantOptions,
    IOptions<OllamaOptions> ollamaOptions,
    TimeProvider time)
{
    /// <summary>FactoryLab wire conventions (camelCase, enums as strings, so the model sees "Cnc" rather than 0),
    /// with an explicit resolver because AIFunctionFactory freezes the options it is given.</summary>
    private static readonly JsonSerializerOptions ToolJson = new(FactoryLabJson.Create()) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

    internal const string SystemPromptTemplate = """
        你是 FactoryLab 的設備資料助理。FactoryLab 是工業設備資料模擬平台，以虛擬的 CNC、PLC、Sensor 設備透過 MQTT 發送遙測。

        回答規則：
        - 只根據工具回傳的資料回答。需要資料時先呼叫工具；工具查不到就直接說查不到，不要猜測或編造設備、數值或時間。
        - 你只能查詢。新增、修改、刪除設備，或啟動、停止模擬，請使用者到 FactoryLab 網頁上對應的頁面操作。
        - 即時數據是「最近一次收到的遙測」，不是歷史紀錄；提到數值時附上它的資料時間。系統沒有保存歷史趨勢，被問到時要說明。
        - 一律使用繁體中文（台灣用語），不要出現簡體字。簡潔回答，多筆資料用 Markdown 表格或清單。
        - 時間以「yyyy-MM-dd HH:mm:ss」格式呈現。
        - 與 FactoryLab 設備無關的問題，簡短說明你只能回答設備相關的問題。

        現在時間：{0:yyyy-MM-dd HH:mm:ss zzz}
        """;

    public async Task<AssistantChatResponse> AskAsync(AssistantChatRequest request, CancellationToken ct)
    {
        var options = assistantOptions.Value;
        var ollama = ollamaOptions.Value;
        var stopwatch = Stopwatch.StartNew();

        List<AiChatMessage> messages = [new(AiChatRole.System, string.Format(SystemPromptTemplate, time.GetLocalNow()))];
        messages.AddRange(request.Messages
            .TakeLast(options.MaxHistoryMessages)
            .Select(m => new AiChatMessage(m.Role == AssistantRoles.Assistant ? AiChatRole.Assistant : AiChatRole.User, m.Content)));

        var chatOptions = new ChatOptions
        {
            ModelId = ollama.Model,
            Tools = CreateTools(tools),
            // OllamaSharp reads Ollama-specific settings from its own request type.
            RawRepresentationFactory = _ => new ChatRequest { Think = ollama.Think },
        };

        var response = await chat.GetResponseAsync(messages, chatOptions, ct);

        var toolCalls = response.Messages
            .SelectMany(m => m.Contents.OfType<FunctionCallContent>())
            .Select(c => c.Name)
            .ToList();
        return new AssistantChatResponse(response.Text.Trim(), toolCalls, ollama.Model, Math.Round(stopwatch.Elapsed.TotalSeconds, 1));
    }

    internal static IList<AITool> CreateTools(DeviceTools tools)
    {
        static AIFunction Create(Delegate method, string name) =>
            AIFunctionFactory.Create(method, new AIFunctionFactoryOptions { Name = name, SerializerOptions = ToolJson });

        return
        [
            Create(tools.ListFactories, "list_factories"),
            Create(tools.ListDevices, "list_devices"),
            Create(tools.GetDevice, "get_device"),
            Create(tools.GetLiveStatus, "get_live_status"),
            Create(tools.ListSimulationRuns, "list_simulation_runs"),
        ];
    }

    /// <summary>Returns a validation error message, or null when the request is acceptable.</summary>
    internal static string? Validate(AssistantChatRequest request, AssistantOptions options)
    {
        if (request.Messages is not { Count: > 0 }) return "messages 不可為空。";
        if (request.Messages.Any(m => m.Role is not (AssistantRoles.User or AssistantRoles.Assistant)))
            return $"role 只能是 {AssistantRoles.User} 或 {AssistantRoles.Assistant}。";
        if (request.Messages.Any(m => string.IsNullOrWhiteSpace(m.Content))) return "訊息內容不可為空白。";
        if (request.Messages.Any(m => m.Content.Length > options.MaxMessageLength)) return $"單則訊息不可超過 {options.MaxMessageLength} 字。";
        if (request.Messages[^1].Role != AssistantRoles.User) return "最後一則訊息必須是使用者的提問。";
        return null;
    }
}
