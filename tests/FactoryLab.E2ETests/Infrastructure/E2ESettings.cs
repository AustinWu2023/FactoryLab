namespace FactoryLab.E2ETests.Infrastructure;

/// <summary>Where the stack under test runs. The tests drive a deployed stack (docker compose); they never start one.</summary>
public static class E2ESettings
{
    /// <summary>Base URL of the Blazor Web host, e.g. http://127.0.0.1:5081. Unset: every E2E test is skipped.</summary>
    public static Uri? WebUrl { get; } = ReadUri("FACTORYLAB_E2E_WEB_URL", null);

    /// <summary>Base URL of the API, used only to prepare and clean up test data.</summary>
    public static Uri ApiUrl { get; } = ReadUri("FACTORYLAB_E2E_API_URL", "http://127.0.0.1:5080")!;

    /// <summary>Set to 1 to watch the browser while the tests run.</summary>
    public static bool Headed { get; } = Environment.GetEnvironmentVariable("FACTORYLAB_E2E_HEADED") == "1";

    /// <summary>Traces and screenshots of failed tests go here (uploaded as a CI artifact).</summary>
    public static string ArtifactsDirectory { get; } =
        Environment.GetEnvironmentVariable("FACTORYLAB_E2E_ARTIFACTS") is { Length: > 0 } dir
            ? dir
            : Path.Combine(AppContext.BaseDirectory, "e2e-artifacts");

    private static Uri? ReadUri(string name, string? fallback)
    {
        var value = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(value)) value = fallback;
        return value is null ? null : new Uri(value.EndsWith('/') ? value : value + "/");
    }
}
