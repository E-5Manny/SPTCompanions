using SPTarkov.Server.Core.Models.Spt.Mod;

namespace SPTCompanions.Server;

public record ModMetadata : IModMetadata
{
    public const string Guid = "com.e4manny.rheacompanion";
    public const string DisplayName = "Rhea Companion";

    public string ModGuid { get; init; } = Guid;
    public string Name { get; init; } = DisplayName;
    public string Author { get; init; } = "e4manny";
    public List<string>? Contributors { get; init; }
    public SemanticVersioning.Version Version { get; init; } = new("1.0.0");

    // Matches the NuGet package version we compile against; ~ allows any 4.1.x at or above it.
    public SemanticVersioning.Range SptVersion { get; init; } = new("~4.1.6");

    public List<string>? Incompatibilities { get; init; }

    // WTT-ServerCommonLib puts her quest zones and quest items into the maps (see Server/db).
    // Players also need WTT-ClientCommonLib, which is what makes a zone exist in a raid.
    public Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; } = new()
    {
        ["com.wtt.commonlib"] = new SemanticVersioning.Range("^3.0.6"),
    };

    public string? Url { get; init; }
    public string License { get; init; } = "MIT";
    public bool HasPrepatcher { get; init; } = false;
}
