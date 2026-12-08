using System.Net.Http.Json;
using FactoryLab.Contracts;
using FactoryLab.Contracts.Api;

namespace FactoryLab.Web.Services;

/// <summary>HTTP client for the standalone Assistant host (FactoryLab.Assistant), separate from the main API.</summary>
public sealed class AssistantClient(HttpClient http)
{
    public Uri BaseAddress => http.BaseAddress!;

    public async Task<AssistantChatResponse> ChatAsync(IReadOnlyList<AssistantChatMessage> messages, CancellationToken ct = default)
    {
        HttpResponseMessage response;
        try
        {
            response = await http.PostAsJsonAsync("/api/v1/assistant/chat", new AssistantChatRequest { Messages = [.. messages] }, FactoryLabJson.Options, ct);
        }
        catch (HttpRequestException)
        {
            throw new ApiException(503, $"無法連線到 Assistant 服務（{BaseAddress}），請確認它已啟動。");
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ApiException(504, "Assistant 回應逾時，請稍後再試或換個簡單一點的問題。");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var problem = await TryReadProblemAsync(response, ct);
                throw new ApiException((int)response.StatusCode, problem ?? $"Assistant 回應 HTTP {(int)response.StatusCode}");
            }
            return (await response.Content.ReadFromJsonAsync<AssistantChatResponse>(FactoryLabJson.Options, ct))!;
        }
    }

    private static async Task<string?> TryReadProblemAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var problem = await response.Content.ReadFromJsonAsync<ProblemText>(FactoryLabJson.Options, ct);
            return problem?.Detail ?? problem?.Title;
        }
        catch (System.Text.Json.JsonException) { return null; }
    }

    private sealed record ProblemText(string? Title, string? Detail);
}
