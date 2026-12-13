using System.Text.RegularExpressions;
using FactoryLab.E2ETests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FactoryLab.E2ETests;

/// <summary>
/// The whole path a user watches: start a run in the browser, the Worker publishes over MQTT, the API pushes the
/// readings over SignalR, and the run page updates live until the run completes.
/// </summary>
public sealed class SimulationRunTests(BrowserFixture fixture) : PageTest(fixture)
{
    private const string SeedDevice = "CNC-001";
    private const int DurationSeconds = 6;

    [E2EFact]
    public async Task Run_started_in_the_browser_streams_live_data_until_it_completes()
    {
        await Api.WaitUntilNoActiveRunAsync(TimeSpan.FromMinutes(2));

        await RunAsync(async page =>
        {
            await OpenAsync(page, "runs", "模擬執行");

            await page.Locator(".checks label").Filter(new() { HasText = SeedDevice }).GetByRole(AriaRole.Checkbox).CheckAsync();
            await Expect(page.GetByText("已選 1 /")).ToBeVisibleAsync();
            await page.GetByLabel("時長（秒）").FillAsync(DurationSeconds.ToString());
            await page.GetByRole(AriaRole.Button, new() { Name = "啟動模擬" }).ClickAsync();

            // The run page: live connection, then the device's readings arrive.
            await Expect(page).ToHaveURLAsync(new Regex(@"/runs/[0-9a-f-]{36}$"));
            var runPrefix = Regex.Match(page.Url, "/runs/([0-9a-f]{8})").Groups[1].Value;
            await Expect(Heading(page)).ToHaveTextAsync($"Run {runPrefix}");
            var actions = page.Locator(".page-actions");
            await Expect(actions.GetByTitle("即時資料（SignalR）連線狀態")).ToHaveTextAsync("已連線");

            var card = page.Locator(".device-card").Filter(new() { Has = page.Locator(".device-title", new() { HasText = SeedDevice }) });
            await Expect(card).ToBeVisibleAsync(new() { Timeout = 30_000 });
            await Expect(card.Locator(".device-foot")).ToContainTextAsync("則");
            await Expect(page.Locator(".device-card")).ToHaveCountAsync(1); // only the selected device

            // The run ends on its own after its duration; the page follows without a reload.
            await Expect(actions.Locator(".badge").Last).ToHaveTextAsync("已完成", new() { Timeout = 60_000 });
            var published = page.Locator(".stat").Filter(new() { HasText = "已發送" }).Locator(".stat-value");
            await Expect(published).ToHaveTextAsync(new Regex(@"^\s*[1-9][\d,]*\s*$"));
            await Expect(page.Locator(".stat").Filter(new() { HasText = "發送失敗" }).Locator(".stat-value")).ToHaveTextAsync(Exactly("0"));
            await Expect(page.Locator("details > summary").First).ToContainTextAsync($"{DurationSeconds} s・engine");

            // Back to the list: the run is recorded as completed.
            await page.Locator(".breadcrumb").GetByRole(AriaRole.Link, new() { Name = "模擬執行" }).ClickAsync();
            var row = page.Locator("tbody tr").Filter(new() { HasText = runPrefix });
            await Expect(row.Locator(".badge")).ToHaveTextAsync("已完成");
            await Expect(row.Locator("td").Nth(2)).ToHaveTextAsync("1");
        });
    }
}
