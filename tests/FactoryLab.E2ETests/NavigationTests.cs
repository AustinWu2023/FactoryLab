using FactoryLab.E2ETests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FactoryLab.E2ETests;

public sealed class NavigationTests(BrowserFixture fixture) : PageTest(fixture)
{
    // Sidebar link text → URL path → page heading and browser tab title.
    private static readonly (string Link, string Path, string Heading)[] Pages =
    [
        ("模擬執行", "/runs", "模擬執行"),
        ("設備問答", "/assistant", "設備問答"),
        ("工廠與產線", "/factories", "工廠與產線"),
        ("設備", "/devices", "設備"),
        ("設備模板", "/templates", "設備模板"),
        ("測試劇本", "/scenarios", "測試劇本"),
        ("總覽", "/", "總覽"),
    ];

    [E2EFact]
    public Task Every_sidebar_link_opens_its_page() => RunAsync(async page =>
    {
        await OpenAsync(page, "", "總覽");
        var sidebar = page.GetByRole(AriaRole.Navigation, new() { Name = "主選單" });

        foreach (var (link, path, heading) in Pages)
        {
            await sidebar.GetByRole(AriaRole.Link, new() { Name = link, Exact = true }).ClickAsync();

            await Expect(page).ToHaveURLAsync(new Uri(E2ESettings.WebUrl!, path.TrimStart('/')).ToString());
            await Expect(Heading(page)).ToHaveTextAsync(heading);
            await Expect(page).ToHaveTitleAsync($"{heading} · FactoryLab");
            await Expect(sidebar.Locator("a.active")).ToHaveTextAsync(Exactly(link));
            await Expect(ErrorBanner(page)).ToHaveCountAsync(0);
        }
    });

    [E2EFact]
    public Task Dashboard_shows_the_worker_online() => RunAsync(async page =>
    {
        await OpenAsync(page, "", "總覽");

        var workerTile = page.Locator(".stat").Filter(new() { HasText = "Worker" });
        await Expect(workerTile).ToContainTextAsync("上線中");
        // The Worker card lists each worker with a connection badge.
        await Expect(page.Locator("table.kv .badge").First).ToHaveTextAsync("已連線");
    });

    [E2EFact]
    public Task Theme_defaults_to_light_and_the_toggle_is_remembered() => RunAsync(async page =>
    {
        await OpenAsync(page, "", "總覽");
        var html = page.Locator("html");
        var sidebar = page.GetByRole(AriaRole.Navigation, new() { Name = "主選單" });
        await Expect(html).ToHaveAttributeAsync("data-theme", "light");

        await sidebar.GetByRole(AriaRole.Button, new() { Name = "深色模式" }).ClickAsync();
        await Expect(html).ToHaveAttributeAsync("data-theme", "dark");

        // The choice survives a full reload.
        await page.ReloadAsync();
        await Expect(Heading(page)).ToHaveTextAsync("總覽");
        await Expect(html).ToHaveAttributeAsync("data-theme", "dark");

        await sidebar.GetByRole(AriaRole.Button, new() { Name = "淺色模式" }).ClickAsync();
        await Expect(html).ToHaveAttributeAsync("data-theme", "light");
    });

    [E2EFact]
    public Task Unknown_url_shows_the_not_found_page() => RunAsync(async page =>
    {
        await page.GotoAsync("no-such-page");

        await Expect(page.GetByText("找不到頁面").First).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "回到總覽" }).ClickAsync();
        await Expect(Heading(page)).ToHaveTextAsync("總覽");
    });
}
