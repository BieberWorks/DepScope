using DepScope.Web.Services;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<DepScope.Web.App>("#app");

builder.Services.AddMudServices();
builder.Services.AddScoped<ThemeService>();
builder.Services.AddScoped<SnapshotService>();

var host = builder.Build();

// Restore the last imported snapshot from localStorage BEFORE the first render, so any
// deep-linked page (/graph, /findings, /project/*) already sees the snapshot and no page
// has to race the async restore. JS interop is available pre-RunAsync in Blazor WASM.
await host.Services.GetRequiredService<SnapshotService>().TryRestoreFromStorageAsync();

await host.RunAsync();
