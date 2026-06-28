using System.Text.Json;
using System.Text.Json.Serialization;
using DepScope.Scanner.Model;

namespace DepScope.Scanner;

/// <summary>
/// Serializes <see cref="DepSnapshot"/> to indented camelCase JSON.
/// </summary>
internal static class SnapshotSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Serializes the snapshot to an indented JSON string.</summary>
    public static string Serialize(DepSnapshot snapshot)
        => JsonSerializer.Serialize(snapshot, Options);

    /// <summary>Writes the snapshot to the given file path.</summary>
    public static void WriteToFile(DepSnapshot snapshot, string outputPath)
    {
        var json = Serialize(snapshot);
        File.WriteAllText(outputPath, json);
    }
}
