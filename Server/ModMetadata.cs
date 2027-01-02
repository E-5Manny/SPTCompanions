using SPTarkov.Server.Core.Models.Spt.Mod;

namespace SPTCompanions.Server;

public record ModMetadata : IModMetadata
{
    public const string Guid = "com.e4manny.rheacompanion";
    public const string DisplayName = "Rhea Companion";

    public string ModGuid { get; init; } = Guid;
    // The Forge wants letters and numbers only here; DisplayName is what people read
    public string Name { get; init; } = "RheaCompanion";
    public string Author { get; init; } = "e4manny";
    public List<string>? Contributors { get; init; }
    public SemanticVersioning.Version Version { get; init; } = new("1.1.0");

    // Matches the NuGet package version we compile against; ~ allows any 5.0.x at or above it.
    public SemanticVersioning.Range SptVersion { get; init; } = new("~5.0.0");

    public List<string>? Incompatibilities { get; init; }

    // WTT-ServerCommonLib puts her quest zones and quest items into the maps (see Server/db).
    // Players also need WTT-ClientCommonLib, which is what makes a zone exist in a raid.
    public Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; } = new()
    {
        ["com.wtt.commonlib"] = new SemanticVersioning.Range("^4.0.0"),
    };

    public string? Url { get; init; } = "https://github.com/E-5Manny/SPTCompanions";
    public string License { get; init; } = "MIT";
    public bool HasPrepatcher { get; init; } = false;
}
