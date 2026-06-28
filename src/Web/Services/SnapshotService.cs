using DepScope.Scanner.Model;
using Microsoft.JSInterop;
using System.Text.Json;

namespace DepScope.Web.Services;

/// <summary>
/// Holds the currently imported <see cref="DepSnapshot"/>, validates schemaVersion,
/// and persists/restores the last import via localStorage.
/// </summary>
public sealed class SnapshotService(IJSRuntime js)
{
    private const int SupportedSchemaVersion = 1;
    private const string StorageKey = "depscope.snapshot";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public DepSnapshot? Snapshot { get; private set; }
    public string? LoadError { get; private set; }
    public bool HasSnapshot => Snapshot is not null;

    public event Action? OnChange;

    /// <summary>
    /// Attempt to restore the last imported snapshot from localStorage on startup.
    /// Silently ignores missing or invalid stored data.
    /// </summary>
    public async Task TryRestoreFromStorageAsync()
    {
        try
        {
            var raw = await js.InvokeAsync<string?>("localStorage.getItem", StorageKey);
            if (string.IsNullOrEmpty(raw)) return;
            var snapshot = JsonSerializer.Deserialize<DepSnapshot>(raw, JsonOptions);
            if (snapshot is not null && snapshot.SchemaVersion == SupportedSchemaVersion)
            {
                Snapshot = snapshot;
                LoadError = null;
                OnChange?.Invoke();
            }
        }
        catch
        {
            // Silently ignore corrupt stored data
        }
    }

    /// <summary>
    /// Deserializes and validates a JSON string, sets it as the current snapshot,
    /// and persists it to localStorage.
    /// </summary>
    public async Task<bool> ImportJsonAsync(string json)
    {
        try
        {
            var snapshot = JsonSerializer.Deserialize<DepSnapshot>(json, JsonOptions);
            if (snapshot is null)
            {
                LoadError = "Failed to parse JSON — result was null.";
                OnChange?.Invoke();
                return false;
            }

            if (snapshot.SchemaVersion != SupportedSchemaVersion)
            {
                LoadError = $"Incompatible schema version {snapshot.SchemaVersion}. " +
                            $"This viewer requires schemaVersion {SupportedSchemaVersion}. " +
                            "Please regenerate the snapshot with a compatible scanner version.";
                OnChange?.Invoke();
                return false;
            }

            Snapshot = snapshot;
            LoadError = null;

            try
            {
                await js.InvokeVoidAsync("localStorage.setItem", StorageKey, json);
            }
            catch
            {
                // localStorage quota — not fatal, snapshot is in memory
            }

            OnChange?.Invoke();
            return true;
        }
        catch (JsonException ex)
        {
            LoadError = $"JSON parse error: {ex.Message}";
            OnChange?.Invoke();
            return false;
        }
    }

    public void Clear()
    {
        Snapshot = null;
        LoadError = null;
        OnChange?.Invoke();
    }

    // ── Query helpers ──────────────────────────────────────────────────────────

    public DepNode? GetNode(string id) =>
        Snapshot?.Nodes.FirstOrDefault(n => string.Equals(n.Id, id, StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<DepEdge> GetEdgesFrom(string id) =>
        Snapshot?.Edges.Where(e => string.Equals(e.From, id, StringComparison.OrdinalIgnoreCase)).ToList()
        ?? [];

    public IReadOnlyList<DepEdge> GetEdgesTo(string id) =>
        Snapshot?.Edges.Where(e => string.Equals(e.To, id, StringComparison.OrdinalIgnoreCase)).ToList()
        ?? [];

    public IReadOnlyList<Finding> GetFindingsForNode(string id) =>
        Snapshot?.Findings.Where(f => f.Nodes.Contains(id, StringComparer.OrdinalIgnoreCase)).ToList()
        ?? [];

    public IReadOnlyList<DepNode> GetNodesSortedByTier() =>
        Snapshot?.Nodes.OrderBy(n => n.Tier).ThenBy(n => n.Id).ToList() ?? [];
}
