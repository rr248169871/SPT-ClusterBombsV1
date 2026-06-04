using SemanticVersioning;
using SPTarkov.Server.Core.Models.Spt.Mod;
using System.Collections.Generic;

namespace ClusterBombsV1.Server;

/// <summary>
/// Metadata for Cluster Bombs V1.
/// Required by SPT 4.0 ModValidator — extends AbstractModMetadata record.
/// </summary>
public record ClusterBombsMetadata : AbstractModMetadata
{
    public override string ModGuid { get; init; } = "com.rainsun.clusterbombs";
    public override string Name { get; init; } = "Cluster Bombs V1";
    public override string Author { get; init; } = "兔子奶糖";
    public override List<string> Contributors { get; init; } = null;
    public override Version Version { get; init; } = new Version("1.0.0");
    public override Range SptVersion { get; init; } = new Range("~4.0.0");
    public override List<string> Incompatibilities { get; init; } = null;
    public override Dictionary<string, Range> ModDependencies { get; init; } = null;
    public override string Url { get; init; } = null;
    public override bool? IsBundleMod { get; init; } = false;
    public override string License { get; init; } = "MIT";
}
