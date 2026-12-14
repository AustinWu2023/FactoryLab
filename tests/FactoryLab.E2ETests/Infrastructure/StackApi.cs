using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace FactoryLab.E2ETests.Infrastructure;

/// <summary>
/// Thin API client for arranging and cleaning up test data. What a test verifies goes through the browser;
/// this only puts the stack into a known state around it.
/// </summary>
public sealed class StackApi(Uri baseUrl) : IDisposable
{
    /// <summary>Codes of everything the tests create start with this, so leftovers of a crashed run can be found.</summary>
    public const string CodePrefix = "E2E";

    private readonly HttpClient _http = new() { BaseAddress = baseUrl, Timeout = TimeSpan.FromSeconds(30) };

    public static string NewCode(string kind) => $"{CodePrefix}-{kind}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";

    public async Task<JsonArray> ListAsync(string path)
    {
        var page = await _http.GetFromJsonAsync<JsonObject>(path) ?? throw new InvalidOperationException($"Empty response from {path}");
        return page["items"]!.AsArray();
    }

    public async Task<JsonObject> GetAsync(string path) =>
        await _http.GetFromJsonAsync<JsonObject>(path) ?? throw new InvalidOperationException($"Empty response from {path}");

    public async Task<string?> FindIdByCodeAsync(string listPath, string code) =>
        (await ListAsync(listPath)).FirstOrDefault(i => (string?)i!["code"] == code)?["id"]?.GetValue<string>();

    public async Task DeleteFactoryByCodeAsync(string code)
    {
        if (await FindIdByCodeAsync("api/v1/factories?pageSize=200", code) is { } id)
            await DeleteFactoryTreeAsync(id);
    }

    public async Task DeleteDeviceByCodeAsync(string code)
    {
        if (await FindIdByCodeAsync("api/v1/devices?pageSize=200", code) is { } id)
            (await _http.DeleteAsync($"api/v1/devices/{id}")).EnsureSuccessStatusCode();
    }

    /// <summary>Deletes stations and lines first, so cleanup works whatever the API's cascade rules are.</summary>
    private async Task DeleteFactoryTreeAsync(string factoryId)
    {
        var factory = await GetAsync($"api/v1/factories/{factoryId}");
        foreach (var line in factory["lines"]!.AsArray())
        {
            foreach (var station in line!["stations"]!.AsArray())
                await _http.DeleteAsync($"api/v1/stations/{station!["id"]}");
            await _http.DeleteAsync($"api/v1/lines/{line["id"]}");
        }
        (await _http.DeleteAsync($"api/v1/factories/{factoryId}")).EnsureSuccessStatusCode();
    }

    /// <summary>The simulation allows one active run: wait for a run left by an earlier step (e.g. the smoke test).</summary>
    public async Task WaitUntilNoActiveRunAsync(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            var runs = await ListAsync("api/v1/simulation-runs?pageSize=5");
            if (!runs.Any(r => (string?)r!["status"] is "Pending" or "Running" or "Stopping")) return;
            if (DateTime.UtcNow > deadline) throw new TimeoutException("A simulation run is still active; the run test needs an idle stack.");
            await Task.Delay(TimeSpan.FromSeconds(2));
        }
    }

    public void Dispose() => _http.Dispose();
}
