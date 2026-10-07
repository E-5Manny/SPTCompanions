using SPTarkov.Server.Core.Models.Spt.Mod;

namespace SPTCompanions.Server;

public record ModMetadata : IModMetadata
{
    public const string Guid = "com.daddyfrostt.companions";
    public const string DisplayName = "Companions";

    public string ModGuid { get; init; } = Guid;
    public string Name { get; init; } = DisplayName;
    public string Author { get; init; } = "daddyfrostt";
    public List<string>? Contributors { get; init; }
    public SemanticVersioning.Version Version { get; init; } = new("0.1.0");

    // Matches the NuGet package version we compile against; ~ allows any 4.1.x at or above it.
    public SemanticVersioning.Range SptVersion { get; init; } = new("~4.1.6");

    public List<string>? Incompatibilities { get; init; }
    public Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; }
    public string? Url { get; init; }
    public string License { get; init; } = "MIT";
    public bool HasPrepatcher { get; init; } = false;
}
