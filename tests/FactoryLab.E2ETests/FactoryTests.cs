using FactoryLab.E2ETests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FactoryLab.E2ETests;

public sealed class FactoryTests(BrowserFixture fixture) : PageTest(fixture)
{
    [E2EFact]
    public async Task Factory_line_and_station_can_be_built_and_deleted()
    {
        var code = StackApi.NewCode("F");
        try
        {
            await RunAsync(async page =>
            {
                await OpenAsync(page, "factories", "工廠與產線");

                await page.GetByLabel("工廠代碼").FillAsync(code);
                await page.GetByLabel("工廠名稱").FillAsync("E2E 測試工廠");
                await page.GetByRole(AriaRole.Button, new() { Name = "新增工廠" }).ClickAsync();

                var factory = page.Locator(".card").Filter(new() { Has = page.Locator("h3", new() { HasText = code }) });
                await Expect(factory.Locator("h3")).ToContainTextAsync("0 條產線");

                await factory.GetByLabel("產線代碼").FillAsync("L1");
                await factory.GetByLabel("產線名稱").FillAsync("組裝線");
                await factory.GetByRole(AriaRole.Button, new() { Name = "新增產線" }).ClickAsync();
                await Expect(factory.Locator("h3")).ToContainTextAsync("1 條產線");

                var line = factory.Locator(".tree-line").Filter(new() { HasText = "組裝線" });
                await Expect(line).ToContainTextAsync("尚無工作站");
                await line.GetByLabel("工作站代碼").FillAsync("S1");
                await line.GetByLabel("工作站名稱").FillAsync("鎖螺絲站");
                await line.GetByRole(AriaRole.Button, new() { Name = "工作站" }).ClickAsync();
                await Expect(line.Locator(".station-chip")).ToHaveTextAsync(Exactly("S1 鎖螺絲站"));

                // Delete bottom-up through the two-step confirm buttons.
                await ConfirmAsync(line.Locator(".station-chip"), "刪除工作站");
                await Expect(line).ToContainTextAsync("尚無工作站");
                await ConfirmAsync(line, "刪除產線");
                await Expect(factory.Locator("h3")).ToContainTextAsync("0 條產線");
                await ConfirmAsync(factory.Locator(".card-header"), "刪除工廠");
                await Expect(factory).ToHaveCountAsync(0);
                await Expect(ErrorBanner(page)).ToHaveCountAsync(0);
            });
        }
        finally
        {
            await Api.DeleteFactoryByCodeAsync(code);
        }
    }

    [E2EFact]
    public Task Invalid_factory_code_shows_the_validation_error() => RunAsync(async page =>
    {
        await OpenAsync(page, "factories", "工廠與產線");

        await page.GetByLabel("工廠代碼").FillAsync("bad code/1");
        await page.GetByLabel("工廠名稱").FillAsync("不合法的代碼");
        await page.GetByRole(AriaRole.Button, new() { Name = "新增工廠" }).ClickAsync();

        await Expect(ErrorBanner(page)).ToContainTextAsync("只允許英數字");
        // The form keeps what was typed so it can be corrected, and nothing was created.
        await Expect(page.GetByLabel("工廠代碼")).ToHaveValueAsync("bad code/1");
        await Expect(page.Locator("h3", new() { HasText = "bad code/1" })).ToHaveCountAsync(0);

        await ErrorBanner(page).GetByRole(AriaRole.Button, new() { Name = "關閉" }).ClickAsync();
        await Expect(ErrorBanner(page)).ToHaveCountAsync(0);
    });
}
