using Microsoft.JSInterop;

namespace DepScope.Web.Services;

public sealed class ThemeService(IJSRuntime js)
{
    private const string StorageKey = "depscope.darkmode";

    public bool IsDarkMode { get; private set; } = true;
    public event Action? Changed;

    public async Task InitializeAsync()
    {
        var stored = await js.InvokeAsync<string?>("localStorage.getItem", StorageKey);
        IsDarkMode = stored is null || stored == "true";
        Changed?.Invoke();
    }

    public async Task ToggleAsync()
    {
        IsDarkMode = !IsDarkMode;
        await js.InvokeVoidAsync("localStorage.setItem", StorageKey, IsDarkMode ? "true" : "false");
        Changed?.Invoke();
    }
}
