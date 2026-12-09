namespace Overflow.ChatService.Models;

public enum ModelVisibility { All, AdminsOnly }

/// <summary>One row of the model catalog. The catalog lives in a database shared by staging and production.</summary>
public class CatalogModel
{
    /// <summary>Ollama tag, e.g. <c>qwen3:8b</c>. Immutable once created.</summary>
    public required string Id { get; set; }
    public required string DisplayName { get; set; }
    public string Provider { get; set; } = "ollama";
    public int ContextWindow { get; set; }
    public bool SupportsTools { get; set; }
    public bool Enabled { get; set; } = true;
    public ModelVisibility Visibility { get; set; } = ModelVisibility.All;
    public bool IsDefault { get; set; }
    public int SortOrder { get; set; }
    public string? UpdatedBy { get; set; }
    public DateTime UpdatedAt { get; set; }
    /// <summary>Incremented on every change; used for optimistic concurrency.</summary>
    public int Revision { get; set; } = 1;
}

/// <summary><c>Interrupted</c> is derived (a stale <c>Running</c> row) and never stored.</summary>
public enum ModelPullStatus { Running, Completed, Failed, Interrupted }

/// <summary>Progress of an Ollama model pull, persisted so every pod and both environments can show it.</summary>
public class ModelPull
{
    public required string Name { get; set; }
    public ModelPullStatus Status { get; set; }
    public long Completed { get; set; }
    public long Total { get; set; }
    public string? Error { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
