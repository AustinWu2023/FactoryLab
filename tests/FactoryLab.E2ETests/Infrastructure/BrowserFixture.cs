using Microsoft.Playwright;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace FactoryLab.E2ETests.Infrastructure;

/// <summary>
/// One Chromium for the whole run. Tests share one stack and the simulation allows a single active run,
/// so they run one at a time (parallelization is off for the assembly).
/// </summary>
public sealed class BrowserFixture : IAsyncLifetime
{
    private IPlaywright? _playwright;

    public IBrowser Browser { get; private set; } = default!;
    public StackApi Api { get; } = new(E2ESettings.ApiUrl);

    public async Task InitializeAsync()
    {
        if (E2ESettings.WebUrl is null) return; // every test is skipped
        _playwright = await Playwright.CreateAsync();
        Browser = await _playwright.Chromium.LaunchAsync(new() { Headless = !E2ESettings.Headed, SlowMo = E2ESettings.SlowMo });
    }

    public async Task DisposeAsync()
    {
        if (Browser is not null) await Browser.DisposeAsync();
        _playwright?.Dispose();
        Api.Dispose();
    }
}

[CollectionDefinition(Name)]
public sealed class BrowserCollection : ICollectionFixture<BrowserFixture>
{
    public const string Name = "browser";
}
