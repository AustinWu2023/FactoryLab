using FactoryLab.Assistant;
using FactoryLab.Assistant.Tools;
using FactoryLab.Contracts;
using FactoryLab.Contracts.Api;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OllamaSharp;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<AssistantOptions>(builder.Configuration.GetSection(AssistantOptions.Section));
builder.Services.Configure<OllamaOptions>(builder.Configuration.GetSection(OllamaOptions.Section));
builder.Services.ConfigureHttpJsonOptions(o =>
{
    foreach (var converter in FactoryLabJson.Options.Converters) o.SerializerOptions.Converters.Add(converter);
});
builder.Services.AddProblemDetails();
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddHttpClient<FactoryLabReadClient>((sp, c) =>
{
    c.BaseAddress = new Uri(sp.GetRequiredService<IOptions<AssistantOptions>>().Value.ApiBaseUrl);
    c.Timeout = TimeSpan.FromSeconds(30);
});
builder.Services.AddScoped<DeviceTools>();
builder.Services.AddScoped<AssistantChatService>();
builder.Services.AddSingleton<ConversationSigner>();

builder.Services.AddHttpClient("ollama", (sp, c) =>
{
    var o = sp.GetRequiredService<IOptions<OllamaOptions>>().Value;
    c.BaseAddress = new Uri(o.Endpoint);
    c.Timeout = TimeSpan.FromSeconds(o.TimeoutSeconds);
});
builder.Services
    .AddChatClient(sp =>
    {
        var o = sp.GetRequiredService<IOptions<OllamaOptions>>().Value;
        return new OllamaApiClient(sp.GetRequiredService<IHttpClientFactory>().CreateClient("ollama"), o.Model);
    })
    .UseFunctionInvocation(configure: f =>
    {
        f.MaximumIterationsPerRequest = builder.Configuration.GetSection(AssistantOptions.Section).Get<AssistantOptions>()?.MaxToolIterations
            ?? new AssistantOptions().MaxToolIterations;
        // Tool failures (e.g. the API is down) are passed to the model so it can tell the user what went wrong.
        f.IncludeDetailedErrors = true;
    })
    .UseLogging();

var app = builder.Build();

// Fail at startup, not on the first question, when the configured signing key is too short.
app.Services.GetRequiredService<ConversationSigner>();

app.UseExceptionHandler();

app.MapPost("/api/v1/assistant/chat", async (
    AssistantChatRequest request, AssistantChatService service, ConversationSigner signer, IOptions<AssistantOptions> options,
    ILogger<AssistantChatService> logger, CancellationToken ct) =>
{
    if (AssistantChatService.Validate(request, options.Value) is { } error)
        return Results.Problem(error, statusCode: StatusCodes.Status400BadRequest, title: "請求格式錯誤");
    if (!signer.Verify(request.Messages))
        return Results.Problem("對話中有助理回覆不是由本服務產生，或已被修改。若 Assistant 剛重新啟動，請清除對話後再問一次。",
            statusCode: StatusCodes.Status400BadRequest, title: "對話紀錄驗證失敗");

    try
    {
        return Results.Ok(await service.AskAsync(request, ct));
    }
    catch (HttpRequestException ex)
    {
        logger.LogWarning(ex, "LLM request failed");
        return Results.Problem($"無法取得模型回應：{ex.Message}。請確認 Ollama 已啟動且模型已下載。",
            statusCode: StatusCodes.Status502BadGateway, title: "LLM 服務無法使用");
    }
    catch (TaskCanceledException) when (!ct.IsCancellationRequested)
    {
        return Results.Problem("模型回應逾時。", statusCode: StatusCodes.Status504GatewayTimeout, title: "LLM 服務逾時");
    }
});

app.MapGet("/api/v1/assistant/info", (IOptions<OllamaOptions> o) => Results.Ok(new { provider = "ollama", model = o.Value.Model, think = o.Value.Think }));
app.MapGet("/health/live", () => Results.Ok("ok"));

app.Run();
