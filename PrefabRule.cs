using System.Collections.Generic;

namespace HarnessPrefabs;

public sealed class PrefabRuleEntry
{
    public string Prefab { get; set; } = "";
    public string? Season { get; set; }
    public bool? Enabled { get; set; }
    public string? Access { get; set; }
    public string? AdminGroup { get; set; }
    public List<string>? Usage { get; set; }
    // Accepted from old override files and retained as a selection hint on the wire.
    public string? Category { get; set; }
    public string? DisplayName { get; set; }
    public string? Description { get; set; }
    public string? CraftingStation { get; set; }
    public List<PrefabRequirement>? Requirements { get; set; }
    public string? Flags { get; set; }
    public ComponentList? Components { get; set; }
}

internal enum SeasonMode { Vanilla, Always }

public sealed class PrefabRule
{
    // Only native Hammer pieces in a SeasonalItemGroup have a season policy.
    internal SeasonMode? Season { get; set; }
    internal bool Enabled { get; set; }
    internal PrefabAccess Audience { get; set; } = PrefabAccess.Admin;
    public PrefabAccess Access
    {
        get => Enabled ? Audience : PrefabAccess.Hidden;
        set
        {
            Enabled = value != PrefabAccess.Hidden;
            if (Enabled) Audience = value;
        }
    }

    public string Category { get; set; } = BuildCategories.Misc;
    public string AdminGroup { get; set; } = BuildCategories.HarnessProps;
    internal string MenuCategory => Audience == PrefabAccess.Admin ? AdminGroup : Category;
    internal Piece.UsageTagFlags AdditionalUsage { get; set; }
    internal Piece.UsageTagFlags? UsageOverride { get; set; }
    public Piece.UsageTagFlags Usage => UsageOverride ?? (BuildCategories.BaseUsage(Category) | AdditionalUsage);
    public string DisplayName { get; set; } = "";
    public string Description { get; set; } = "";
    public string CraftingStation { get; set; } = "None";
    public List<PrefabRequirement> Requirements { get; set; } = new();
    public bool ClipEverything { get; set; }
    public bool ClipGround { get; set; }
    public bool AllowedInDungeons { get; set; }
    public bool CanBeRemoved { get; set; } = true;
    public ComponentList Components { get; set; } = new();
}

public sealed class PrefabRequirement
{
    public string Item { get; set; } = "";
    public int Amount { get; set; } = 1;
}

public sealed class ComponentList : List<string>
{
    public ComponentList()
    {
    }

    public ComponentList(IEnumerable<string> values) : base(values)
    {
    }
}

internal sealed class PrefabDiscovery
{
    public string Name { get; set; } = "";
    public bool IsSeasonal { get; set; }
    public PrefabAccess Access { get; set; }
    public string Category { get; set; } = BuildCategories.HarnessProps;
    public bool ClipEverything { get; set; }
    public bool ClipGround { get; set; }
    public bool AllowedInDungeons { get; set; }
    public ComponentList Components { get; set; } = new();
    public UnityEngine.GameObject? Prefab { get; set; }
    public Piece.UsageTagFlags ComponentUsage { get; set; }
}
