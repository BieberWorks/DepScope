using System.Text.Json.Serialization;

namespace DepScope.Web.Components;

/// <summary>Cytoscape node payload sent to JS.</summary>
public sealed record CyDepNode
{
    [JsonPropertyName("id")]      public string Id      { get; init; } = "";
    [JsonPropertyName("label")]   public string Label   { get; init; } = "";
    [JsonPropertyName("origin")]  public string Origin  { get; init; } = "thirdparty";
    [JsonPropertyName("kind")]    public string Kind    { get; init; } = "package";
    [JsonPropertyName("group")]   public string Group   { get; init; } = "";
    [JsonPropertyName("tier")]    public int    Tier    { get; init; }
    [JsonPropertyName("isTest")]  public bool   IsTest  { get; init; }
    [JsonPropertyName("inDegree")]public int    InDegree{ get; init; }
}

/// <summary>Cytoscape edge payload sent to JS.</summary>
public sealed record CyDepEdge
{
    [JsonPropertyName("source")]   public string Source   { get; init; } = "";
    [JsonPropertyName("target")]   public string Target   { get; init; } = "";
    [JsonPropertyName("kind")]     public string Kind     { get; init; } = "package";
    [JsonPropertyName("relation")] public string Relation { get; init; } = "direct";
}
