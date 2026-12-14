using System.Text.RegularExpressions;
using FactoryLab.E2ETests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FactoryLab.E2ETests;

public sealed class DeviceTests(BrowserFixture fixture) : PageTest(fixture)
{
    // Seed data of every fresh stack (see docs/database.md): factory F1, line L1, stations S1-S3, SENSOR template v1.
    private const string SeedStation = "F1/L1/S2";
    private const string SeedSensorTemplate = "SENSOR v1（最新）";

    [E2EFact]
    public async Task Device_can_be_created_found_edited_and_deleted()
    {
        var code = StackApi.NewCode("SENSOR");
        try
        {
            await RunAsync(async page =>
            {
                await OpenAsync(page, "devices", "設備");

                // Create. Left disabled so a simulation started by another test never picks it up.
                await page.GetByRole(AriaRole.Button, new() { Name = "新增設備" }).ClickAsync();
                var form = page.Locator(".card.highlight");
                await Expect(form.Locator("h3")).ToHaveTextAsync("新增設備");
                await form.GetByLabel("代碼", new() { Exact = true }).FillAsync(code);
                await form.GetByLabel("名稱", new() { Exact = true }).FillAsync("E2E 溫度感測器");
                await SelectIn(form, "類型").SelectOptionAsync("Sensor");
                await SelectIn(form, "工作站").SelectOptionAsync(new SelectOptionValue { Label = SeedStation });
                // The template list is filtered by the type chosen above.
                await SelectIn(form, "模板版本").SelectOptionAsync(new SelectOptionValue { Label = SeedSensorTemplate });
                await form.GetByLabel("啟用此設備").SetCheckedAsync(false);
                await form.GetByRole(AriaRole.Button, new() { Name = "新增設備" }).ClickAsync();

                await Expect(page.GetByRole(AriaRole.Status)).ToContainTextAsync($"已新增設備 {code}");
                await Expect(form).ToHaveCountAsync(0);
                var row = page.Locator("tbody tr").Filter(new() { HasText = code });
                await Expect(row.Locator("td").Nth(1)).ToHaveTextAsync("E2E 溫度感測器");
                await Expect(row.Locator("td").Nth(3)).ToHaveTextAsync(SeedStation);
                await Expect(row.Locator(".badge")).ToHaveTextAsync("停用");

                // Search narrows the table to the new device.
                await page.GetByLabel("搜尋設備").FillAsync(code);
                await Expect(page.Locator("tbody tr")).ToHaveCountAsync(1);
                await Expect(page.Locator(".card-header .muted")).ToContainTextAsync("1 /");

                // Edit.
                await row.GetByRole(AriaRole.Button, new() { Name = "編輯" }).ClickAsync();
                await Expect(form.Locator("h3")).ToHaveTextAsync($"編輯設備 {code}");
                await Expect(form.GetByLabel("代碼", new() { Exact = true })).ToHaveValueAsync(code);
                await form.GetByLabel("名稱", new() { Exact = true }).FillAsync("E2E 溫度感測器（已改名）");
                await form.GetByRole(AriaRole.Button, new() { Name = "儲存變更" }).ClickAsync();
                await Expect(page.GetByRole(AriaRole.Status)).ToContainTextAsync($"已更新設備 {code}");
                await Expect(row.Locator("td").Nth(1)).ToHaveTextAsync("E2E 溫度感測器（已改名）");

                // Delete.
                await ConfirmAsync(row, "刪除");
                await Expect(row).ToHaveCountAsync(0);
                await page.GetByLabel("搜尋設備").FillAsync("");
                await Expect(page.Locator("tbody tr").Filter(new() { HasText = code })).ToHaveCountAsync(0);
                await Expect(ErrorBanner(page)).ToHaveCountAsync(0);
            });
        }
        finally
        {
            await Api.DeleteDeviceByCodeAsync(code);
        }
    }

    /// <summary>
    /// The form wraps each control in its label, so a select's accessible name also holds its options and hint:
    /// find it by the label's leading text instead.
    /// </summary>
    private static ILocator SelectIn(ILocator form, string label) =>
        form.Locator("label").Filter(new() { HasTextRegex = new Regex($"^\\s*{Regex.Escape(label)}") }).Locator("select");
}
