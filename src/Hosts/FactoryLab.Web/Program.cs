using FactoryLab.Web.Components;
using FactoryLab.Web.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddHttpClient<FactoryLabApiClient>(c =>
{
    c.BaseAddress = new Uri(builder.Configuration["Api:BaseUrl"] ?? "http://localhost:5080");
    c.Timeout = TimeSpan.FromSeconds(30);
});
builder.Services.AddScoped<MonitoringClient>();
// The conversational assistant is a separate host; the Web only needs its URL.
builder.Services.AddHttpClient<AssistantClient>(c =>
{
    c.BaseAddress = new Uri(builder.Configuration["Assistant:BaseUrl"] ?? "http://localhost:5082");
    c.Timeout = TimeSpan.FromMinutes(5);
});

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.MapGet("/health/live", () => Results.Ok("ok"));

app.Run();
