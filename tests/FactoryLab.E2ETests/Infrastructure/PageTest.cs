using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FactoryLab.E2ETests.Infrastructure;

/// <summary>
/// Base for browser tests: a fresh browser context per test, and on failure a Playwright trace and a screenshot
/// in <see cref="E2ESettings.ArtifactsDirectory"/> (open the trace with `playwright.ps1 show-trace`).
/// After every test it checks that Blazor did not show its unhandled-error bar and the page threw no JavaScript error.
/// </summary>
[Collection(BrowserCollection.Name)]
public abstract class PageTest(BrowserFixture fixture)
{
    static PageTest() => SetDefaultExpectTimeout(15_000);

    protected StackApi Api => fixture.Api;

    protected async Task RunAsync(Func<IPage, Task> test, [CallerMemberName] string testName = "")
    {
        var name = $"{GetType().Name}.{testName}";
        var viewport = new ViewportSize { Width = 1366, Height = 900 };
        var context = await fixture.Browser.NewContextAsync(new()
        {
            BaseURL = E2ESettings.WebUrl!.ToString(),
            Locale = "zh-TW",
            ViewportSize = viewport,
            // Opt-in recording for demos and documentation (FACTORYLAB_E2E_VIDEO); off in CI.
            RecordVideoDir = E2ESettings.VideoDirectory,
            RecordVideoSize = E2ESettings.VideoDirectory is null ? null : new() { Width = viewport.Width, Height = viewport.Height },
        });
        await context.Tracing.StartAsync(new() { Screenshots = true, Snapshots = true, Sources = false });
        var page = await context.NewPageAsync();
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);

        try
        {
            await test(page);
            await Expect(page.Locator("#blazor-error-ui")).ToBeHiddenAsync();
            Assert.True(pageErrors.Count == 0, "JavaScript errors on the page:\n" + string.Join('\n', pageErrors));
            await context.Tracing.StopAsync();
        }
        catch
        {
            var dir = Path.Combine(E2ESettings.ArtifactsDirectory, name);
            Directory.CreateDirectory(dir);
            await page.ScreenshotAsync(new() { Path = Path.Combine(dir, "failure.png"), FullPage = true });
            await context.Tracing.StopAsync(new() { Path = Path.Combine(dir, "trace.zip") });
            throw;
        }
        finally
        {
            // The video is only complete once the context is closed.
            await context.CloseAsync();
            if (page.Video is { } video)
            {
                await video.SaveAsAsync(Path.Combine(E2ESettings.VideoDirectory!, $"{name}.webm"));
                await video.DeleteAsync();
            }
        }
    }

    /// <summary>
    /// Opens a page and waits for its heading. Prerendering is off, so the heading only appears once the
    /// interactive (SignalR) circuit is up: after this, clicks reach the server.
    /// </summary>
    protected static async Task OpenAsync(IPage page, string path, string heading)
    {
        await page.GotoAsync(path);
        await Expect(Heading(page)).ToHaveTextAsync(heading);
    }

    protected static ILocator Heading(IPage page) => page.Locator("main h1");

    /// <summary>The error banner pages show for a failed API call.</summary>
    protected static ILocator ErrorBanner(IPage page) => page.Locator(".banner.error[role=alert]");

    /// <summary>ConfirmButton is a two-step delete: the first click asks, "確定" confirms.</summary>
    protected static async Task ConfirmAsync(ILocator scope, string buttonTitle)
    {
        await scope.GetByTitle(buttonTitle, new() { Exact = true }).ClickAsync();
        await scope.Locator(".confirm").GetByRole(AriaRole.Button, new() { Name = "確定" }).ClickAsync();
    }

    protected static Regex Exactly(string text) => new($"^\\s*{Regex.Escape(text)}\\s*$");
}
