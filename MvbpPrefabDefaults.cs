using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace HarnessPrefabs;

internal readonly struct MvbpPrefabDefault
{
    public readonly bool Enabled;
    public readonly bool AllowedInDungeons;
    public readonly string Category;
    public readonly string CraftingStation;
    public readonly string Requirements;
    public readonly bool ClipEverything;
    public readonly bool ClipGround;
    public readonly bool PlacementPatch;
    public readonly string? DisplayName;
    public readonly string? Description;
    public readonly string PieceGroup;

    public MvbpPrefabDefault(
        bool enabled,
        bool allowedInDungeons,
        string category,
        string craftingStation,
        string requirements,
        bool clipEverything,
        bool clipGround,
        bool placementPatch,
        string? displayName,
        string? description,
        string pieceGroup)
    {
        Enabled = enabled;
        AllowedInDungeons = allowedInDungeons;
        Category = string.IsNullOrWhiteSpace(category) ? "CreatorShop" : category;
        CraftingStation = string.IsNullOrWhiteSpace(craftingStation) ? "None" : craftingStation;
        Requirements = requirements ?? "";
        ClipEverything = clipEverything;
        ClipGround = clipGround;
        PlacementPatch = placementPatch;
        DisplayName = displayName;
        Description = description;
        PieceGroup = string.IsNullOrWhiteSpace(pieceGroup) ? "None" : pieceGroup;
    }
}

internal static partial class MvbpPrefabDefaults
{
    private static readonly TextInfo EnglishTextInfo = new CultureInfo("en-US", useUserOverride: false).TextInfo;
    private static readonly Regex DigitsToEndRegex = new("(.+?)((?<!x)\\d+(?![xm\\u00B0]))(.*)");
    private static readonly Regex SplitCapitalsRegex = new("([a-z])([A-Z])");
    private static readonly Regex CreepToEndRegex = new("(.+?)(creep)(.*)");
    private static readonly Regex WhiteSpaceRegex = new(" +");
    private static readonly Regex UnitSpaceRegex = new("(\\d+)(m)");
    private static readonly Regex IsLastCharDigitRegex = new("((?<!x)\\d+$)");

    public static IEnumerable<string> Names => Defaults.Keys;

    public static bool HasDefault(string prefabName)
    {
        return Defaults.ContainsKey(prefabName);
    }

    public static bool IsRuntimeEffect(string prefabName)
    {
        string normalizedName = HarnessPrefabsRuntime.NormalizePrefabName(prefabName);
        return normalizedName.Length > 0 &&
               Defaults.TryGetValue(normalizedName, out MvbpPrefabDefault seed) &&
               (seed.Category == "Effect" || seed.PieceGroup == "Effect");
    }

    public static bool NeedsPlacementPatch(string prefabName)
    {
        string normalizedName = HarnessPrefabsRuntime.NormalizePrefabName(prefabName);
        return normalizedName.Length > 0 &&
               Defaults.TryGetValue(normalizedName, out MvbpPrefabDefault seed) &&
               seed.PlacementPatch;
    }

    public static string GetPieceGroup(string prefabName)
    {
        string normalizedName = HarnessPrefabsRuntime.NormalizePrefabName(prefabName);
        return normalizedName.Length > 0 &&
               Defaults.TryGetValue(normalizedName, out MvbpPrefabDefault seed)
            ? seed.PieceGroup
            : "";
    }

    public static bool TryCreateRule(PrefabDiscovery discovery, out PrefabRule rule)
    {
        rule = null!;
        if (!Defaults.TryGetValue(discovery.Name, out MvbpPrefabDefault seed))
        {
            return false;
        }

        PrefabAccess access = ResolveAccess(discovery, seed);
        rule = new PrefabRule
        {
            Access = access,
            Category = MapPublicCategory(seed.Category),
            AdminGroup = MapAdminCategory(discovery.Name, seed),
            DisplayName = access == PrefabAccess.Public ? ResolvePublicDisplayName(discovery, seed) : "",
            Description = access == PrefabAccess.Public ? ResolvePublicDescription(discovery, seed) : "",
            CraftingStation = seed.CraftingStation,
            Requirements = PrefabRequirementParser.ParseMany(seed.Requirements),
            ClipEverything = seed.ClipEverything,
            ClipGround = seed.ClipGround,
            AllowedInDungeons = seed.AllowedInDungeons,
            CanBeRemoved = ResolveCanBeRemoved(seed),
            Components = NormalizeComponents(discovery.Components)
        };
        // Reviewed Ashlands labels are useful in the admin list too. Keep access,
        // costs and unnamed admin defaults unchanged; YAML overrides still win.
        if (access == PrefabAccess.Admin &&
            (discovery.Name.StartsWith("Ashlands_", StringComparison.Ordinal) || discovery.Name == "Ashland_Stair"))
        {
            rule.DisplayName = seed.DisplayName ?? "";
            rule.Description = seed.Description ?? "";
        }
        return true;
    }

    private static bool ResolveCanBeRemoved(MvbpPrefabDefault seed)
    {
        return !seed.PieceGroup.Equals("Ship", StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolvePublicDisplayName(PrefabDiscovery discovery, MvbpPrefabDefault seed)
    {
        return seed.DisplayName ?? FormatMvbpPieceName(discovery.Name);
    }

    private static string FormatMvbpPieceName(string prefabName)
    {
        string formatted = RemoveSuffix(prefabName, "_frac");
        formatted = RemoveSuffix(formatted, "_destruction");
        formatted = CreepToEndRegex.Replace(formatted, "$1$3 ($2)");
        formatted = DigitsToEndRegex.Replace(formatted, "$1$3 $2");
        formatted = UnitSpaceRegex.Replace(formatted, "$1 $2");
        formatted = SplitCapitalsRegex.Replace(formatted, "$1 $2");
        formatted = formatted.Replace('_', ' ').ToLowerInvariant()
            .Replace("dverger", "dvergr")
            .Replace("dvergrtown", "dvergr")
            .Replace("dvergrprops", "dvergr")
            .Replace("destructable", "destructible")
            .Replace("rockdolmen", "rock dolmen")
            .Replace("blackmarble", "black marble")
            .Replace("sunkencrypt", "sunken crypt")
            .Replace("irongate", "iron gate")
            .Replace("goblin", "fuling")
            .Replace("hugeroot", "ancient root")
            .Replace("stubbe", "stump")
            .Replace("stub", "stump")
            .Replace("swamptree", "Ancient tree")
            .Replace("swamp tree", "Ancient tree")
            .Replace("ygga", "yggdrasil ")
            .Replace("guardstone", "ward")
            .Replace("woodwall", "wood wall")
            .Trim();

        formatted = RemovePrefix(formatted, "piece").TrimStart();
        formatted = RemovePrefix(formatted, "dungeon").TrimStart();
        if (formatted.EndsWith("destructible", StringComparison.Ordinal))
        {
            formatted = RemoveSuffix(formatted, "destructible") + " (destructible)";
        }

        if (formatted.StartsWith("pickable", StringComparison.Ordinal))
        {
            formatted = RemovePrefix(formatted, "pickable").TrimStart() + " (pickable)";
        }

        if (StartsWithAny(formatted, "mountainkit", "mountain kit"))
        {
            formatted = RemovePrefix(formatted, "mountainkit");
            formatted = RemovePrefix(formatted, "mountain kit").TrimStart() + " (cave)";
        }

        if (StartsWithAny(formatted, "sunkencrypt", "sunken crypt"))
        {
            formatted = RemovePrefix(formatted, "sunkencrypt");
            formatted = RemovePrefix(formatted, "sunken crypt").TrimStart() + " (crypt)";
        }

        if (StartsWithAny(formatted, "forestcrypt", "forest crypt"))
        {
            formatted = RemovePrefix(formatted, "forestcrypt");
            formatted = RemovePrefix(formatted, "forest crypt").TrimStart() + " (tomb)";
        }

        if (formatted.EndsWith("26", StringComparison.Ordinal) || formatted.EndsWith("45", StringComparison.Ordinal))
        {
            formatted += "\u00B0";
        }

        formatted = IsLastCharDigitRegex.Replace(formatted, " ($1)");
        formatted = WhiteSpaceRegex.Replace(formatted, " ");
        return EnglishTextInfo.ToTitleCase(formatted);
    }

    private static string RemovePrefix(string value, string prefix)
    {
        return value.StartsWith(prefix, StringComparison.Ordinal) ? value.Substring(prefix.Length) : value;
    }

    private static string RemoveSuffix(string value, string suffix)
    {
        return value.EndsWith(suffix, StringComparison.Ordinal) ? value.Substring(0, value.Length - suffix.Length) : value;
    }

    private static bool StartsWithAny(string value, string first, string second)
    {
        return value.StartsWith(first, StringComparison.Ordinal) || value.StartsWith(second, StringComparison.Ordinal);
    }

    private static string ResolvePublicDescription(PrefabDiscovery discovery, MvbpPrefabDefault seed)
    {
        if (seed.Description != null)
        {
            return seed.Description;
        }

        return FindMvbpPieceDescription(discovery.Prefab);
    }

    private static string FindMvbpPieceDescription(GameObject? prefab, HashSet<string>? visited = null)
    {
        if (!prefab)
        {
            return "";
        }

        visited ??= new HashSet<string>(StringComparer.Ordinal);
        if (!visited.Add(prefab.name))
        {
            return "";
        }

        HoverText hoverText = prefab.GetComponent<HoverText>();
        if (hoverText && !string.IsNullOrEmpty(hoverText.m_text))
        {
            return hoverText.m_text;
        }

        ItemDrop itemDrop = prefab.GetComponent<ItemDrop>();
        if (itemDrop && itemDrop.m_itemData?.m_shared?.m_name is { Length: > 0 } itemName)
        {
            return itemName;
        }

        Character character = prefab.GetComponent<Character>();
        if (character && !string.IsNullOrEmpty(character.m_name))
        {
            return character.m_name;
        }

        RuneStone runeStone = prefab.GetComponent<RuneStone>();
        if (runeStone && !string.IsNullOrEmpty(runeStone.m_name))
        {
            return runeStone.m_name;
        }

        ItemStand itemStand = prefab.GetComponent<ItemStand>();
        if (itemStand && !string.IsNullOrEmpty(itemStand.m_name))
        {
            return itemStand.m_name;
        }

        MineRock mineRock = prefab.GetComponent<MineRock>();
        if (mineRock && !string.IsNullOrEmpty(mineRock.m_name))
        {
            return mineRock.m_name;
        }

        Pickable pickable = prefab.GetComponent<Pickable>();
        if (pickable && pickable.m_itemPrefab)
        {
            return FindMvbpPieceDescription(pickable.m_itemPrefab, visited);
        }

        CreatureSpawner creatureSpawner = prefab.GetComponent<CreatureSpawner>();
        if (creatureSpawner && creatureSpawner.m_creaturePrefab)
        {
            return FindMvbpPieceDescription(creatureSpawner.m_creaturePrefab, visited);
        }

        SpawnArea spawnArea = prefab.GetComponent<SpawnArea>();
        if (spawnArea && spawnArea.m_prefabs.Count > 0 && spawnArea.m_prefabs[0].m_prefab)
        {
            return FindMvbpPieceDescription(spawnArea.m_prefabs[0].m_prefab, visited);
        }

        return "";
    }

    private static PrefabAccess ResolveAccess(PrefabDiscovery discovery, MvbpPrefabDefault seed)
    {
        if (discovery.Access == PrefabAccess.Hidden)
        {
            return PrefabAccess.Hidden;
        }

        if (IsAdminOnlyCategory(seed.Category))
        {
            return PrefabAccess.Admin;
        }

        return seed.Enabled ? PrefabAccess.Public : PrefabAccess.Admin;
    }

    // Curated by prefab identity. A hanging banner can have "door" in its name,
    // and the second stone floor is registered as a fracture.
    internal static Piece.UsageTagFlags ExtraUsage(string name)
    {
        string group = GetPieceGroup(name);
        return group switch
        {
            "Fire" or "Brazier" or "Torch" => Piece.UsageTagFlags.Lighting,
            "Banner" or "Rug" or "Statue" => Piece.UsageTagFlags.Decor,
            _ => name switch
            {
                "BogWitch_Fire_Pit" or "MountainKit_brazier_purple" => Piece.UsageTagFlags.Lighting,
                "blackmarble_floor_large" or "blackmarble_tile_floor_1x1" or "blackmarble_tile_floor_2x2"
                    or "dvergrprops_wood_floor" or "stone_floor" or "stoneblock_fracture" => Piece.UsageTagFlags.Floor,
                "blackmarble_tile_wall_1x1" or "blackmarble_tile_wall_2x2" or "blackmarble_tile_wall_2x4"
                    or "dvergrprops_wood_wall" or "piece_dvergr_wood_wall"
                    or "goblin_woodwall_1m" or "goblin_woodwall_2m" => Piece.UsageTagFlags.Wall,
                "goblin_roof_45d" or "goblin_roof_45d_corner" or "goblin_roof_cap"
                    or "turf_roof" or "turf_roof_top" => Piece.UsageTagFlags.Roof,
                "blackmarble_stair_corner" or "blackmarble_stair_corner_left" or "dvergrprops_wood_stair"
                    or "dvergrtown_stair_corner_wood_left" or "goblin_stairs" or "goblin_stepladder" => Piece.UsageTagFlags.Stairs,
                "blackmarble_base_2" or "blackmarble_column_3" or "blackmarble_out_2" or "blackmarble_post01"
                    or "blackmarble_slope_1x2" or "blackmarble_slope_inverted_1x2"
                    or "dvergrprops_wood_beam" or "dvergrprops_wood_pole" or "piece_dvergr_pole"
                    or "dvergrtown_arch" or "goblin_pole" or "goblin_pole_small" or "wood_ledge" => Piece.UsageTagFlags.Architecture,
                "blackmarble_head_big01" or "blackmarble_head_big02" or "blackmarble_head01"
                    or "blackmarble_head02" or "sign_notext" or "dvergrprops_hooknchain" => Piece.UsageTagFlags.Decor,
                "goblin_fence" or "dverger_guardstone" => Piece.UsageTagFlags.Defense,
                _ => 0
            }
        };
    }

    private static string MapPublicCategory(string category)
    {
        return category switch
        {
            "BuildingWorkbench" => BuildCategories.Building,
            "BuildingStonecutter" => BuildCategories.Stonecutter,
            "Furniture" => BuildCategories.Furniture,
            "Misc" => BuildCategories.Misc,
            "Crafting" => BuildCategories.Crafting,
            _ => BuildCategories.Misc
        };
    }

    private static string MapAdminCategory(string prefabName, MvbpPrefabDefault seed)
    {
        if (seed.Category == "Effect" || seed.PieceGroup == "Effect")
        {
            return BuildCategories.HarnessProps;
        }

        if (seed.Category == "Nature" || IsNatureGroup(seed.PieceGroup))
        {
            return BuildCategories.HarnessNature;
        }

        if (IsInteractiveGroup(seed.PieceGroup))
        {
            return BuildCategories.HarnessStructures;
        }

        if (IsStructureGroup(seed.PieceGroup) ||
            seed.Category is "BuildingWorkbench" or "BuildingStonecutter" ||
            IsStructureName(prefabName) ||
            IsStructureStation(seed.CraftingStation))
        {
            return BuildCategories.HarnessStructures;
        }

        return BuildCategories.HarnessProps;
    }

    private static bool IsAdminOnlyCategory(string category)
    {
        return category == "CreatorShop" || category == "Effect" || category == "Nature";
    }

    private static bool IsNatureGroup(string group)
    {
        return group is "Flora" or "Plant" or "Rock" or "Ore" or "Ice" or "VanillaCrop";
    }

    private static bool IsInteractiveGroup(string group)
    {
        return group is "ArmorStand" or "Bed" or "Brazier" or "Chest" or "Fire" or "Portal" or "Ship" or "Torch";
    }

    private static bool IsStructureGroup(string group)
    {
        return group is "BlackMarble" or "Dvergr" or "Goblin" or "Ice" or "Iron" or "Stone" or "Wood";
    }

    private static bool IsStructureStation(string station)
    {
        return station is "BlackForge" or "Stonecutter";
    }

    private static bool IsStructureName(string prefabName)
    {
        string lower = prefabName.ToLowerInvariant();
        string[] tokens =
        {
            "arch", "beam", "bridge", "column", "corner", "door", "floor", "fortress",
            "foundation", "gate", "pillar", "pole", "railing", "ramp", "roof", "ruin",
            "stair", "steepstair", "wall"
        };
        return tokens.Any(lower.Contains);
    }

    private static ComponentList NormalizeComponents(IEnumerable<string> components)
    {
        return new ComponentList(components
            .Where(component => !string.IsNullOrWhiteSpace(component))
            .Select(component => component.Trim())
            .Where(component => !component.StartsWith("MVBP", StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(component => component, StringComparer.OrdinalIgnoreCase));
    }

}
