using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using BepInEx;
using ServerSync;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace HarnessPrefabs;

internal static class PrefabRuleStore
{
    public const string OverrideFileName = "prefabs.yml";
    public const string ReferenceFileName = "prefabs.reference.yml";
    public const string FullScaffoldFileName = "prefabs.full.yml";

    private const string DomainName = "prefabs";
    private static readonly ISerializer SparseSerializer = new SerializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .WithTypeConverter(new PrefabRequirementYamlConverter())
        .WithTypeConverter(new StringListYamlConverter())
        .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull)
        .DisableAliases()
        .Build();

    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .WithTypeConverter(new PrefabRequirementYamlConverter())
        .WithTypeConverter(new StringListYamlConverter())
        .IgnoreUnmatchedProperties()
        .Build();

    private static CustomSyncedValue<string> _syncedRules = null!;
    private static Dictionary<string, PrefabRule> _activeRules = new(StringComparer.Ordinal);
    private static List<PrefabDiscovery> _lastDiscoveries = new();
    private static string? _lastSyncedRulesPayload;
    private static Dictionary<string, (PrefabRuleEntry Entry, string Yaml)> _referenceRows = new(StringComparer.Ordinal);

    internal static void ClearReferenceRows() => _referenceRows.Clear();

    public static string RulesDirectory => Path.Combine(Paths.ConfigPath, HarnessPrefabsPlugin.ModName);
    public static string RulesPath => Path.Combine(RulesDirectory, OverrideFileName);
    public static string ReferencePath => Path.Combine(RulesDirectory, ReferenceFileName);
    public static string FullScaffoldPath => Path.Combine(RulesDirectory, FullScaffoldFileName);
    public static IReadOnlyList<PrefabDiscovery> LastDiscoveries => _lastDiscoveries;
    public static bool HasCachedDiscoveries => _lastDiscoveries.Count > 0;
    public static int ActiveRuleCount => _activeRules.Count;

    public static void Initialize(CustomSyncedValue<string> syncedRules)
    {
        _syncedRules = syncedRules;
    }

    public static bool IsOverrideFileEvent(FileSystemEventArgs e)
    {
        string fileName = Path.GetFileName(e.FullPath);
        return IsOverrideFileName(fileName);
    }

    public static bool PublishRulesFromDisk()
    {
        if (!HarnessPrefabsPlugin.IsSourceOfTruth)
        {
            return false;
        }

        if (!TryBuildActiveRulesFromDisk(_lastDiscoveries, out Dictionary<string, PrefabRule> rules))
        {
            return false;
        }

        CommitSourceRules(rules, _lastDiscoveries);
        return true;
    }

    public static bool LoadSyncedRulesForCurrentAuthority()
    {
        if (HarnessPrefabsPlugin.IsSourceOfTruth)
        {
            return false;
        }

        string syncedYaml = _syncedRules.Value ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(syncedYaml) &&
            string.Equals(_lastSyncedRulesPayload, syncedYaml, StringComparison.Ordinal))
        {
            return false;
        }

        if (!TryBuildSyncedRules(_lastDiscoveries, syncedYaml, out Dictionary<string, PrefabRule> rules))
        {
            return false;
        }

        _activeRules = rules;
        _lastSyncedRulesPayload = syncedYaml;
        return true;
    }

    public static void LoadRulesForCurrentAuthority(IEnumerable<PrefabDiscovery> discoveries)
    {
        _lastDiscoveries = discoveries
            .OrderBy(discovery => discovery.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (HarnessPrefabsPlugin.IsSourceOfTruth)
        {
            if (TryBuildActiveRulesFromDisk(_lastDiscoveries, out Dictionary<string, PrefabRule> rules))
            {
                CommitSourceRules(rules, _lastDiscoveries);
            }
            else if (_activeRules.Count == 0)
            {
                Dictionary<string, PrefabRule> defaults = BuildActiveRules(_lastDiscoveries, includeDiskOverrides: false);
                CommitSourceRules(defaults, _lastDiscoveries);
            }

            return;
        }

        string syncedYaml = _syncedRules.Value;
        if (!string.IsNullOrWhiteSpace(syncedYaml))
        {
            if (TryBuildSyncedRules(_lastDiscoveries, syncedYaml, out Dictionary<string, PrefabRule> syncedRules))
            {
                _activeRules = syncedRules;
                _lastSyncedRulesPayload = syncedYaml;
            }
            else if (_activeRules.Count == 0)
            {
                _activeRules = BuildActiveRules(_lastDiscoveries, includeDiskOverrides: false);
            }

            return;
        }

        _activeRules = BuildActiveRules(_lastDiscoveries, includeDiskOverrides: false);
    }

    public static bool TryGetRule(string prefabName, out PrefabRule rule)
    {
        // Native seasonal entries must never enter the placement/materialization paths.
        return _activeRules.TryGetValue(prefabName, out rule) && rule.Season == null;
    }

    internal static bool IsAlwaysInSeason(string name) =>
        _activeRules.TryGetValue(name, out var rule) && rule.Season == SeasonMode.Always;

    public static bool TryWriteFullScaffoldConfigurationFile(out string path, out string error)
    {
        path = FullScaffoldPath;
        error = "";
        if (_activeRules.Count == 0)
        {
            error = $"{HarnessPrefabsPlugin.ModName}: no active prefab rules are available yet.";
            return false;
        }

        try
        {
            WriteIfChanged(path, GeneratedHeader("full scaffold") + SerializeFull(_activeRules));
            HarnessPrefabsPlugin.Log.LogInfo($"Wrote prefab full scaffold to {path}.");
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static Dictionary<string, PrefabRule> BuildActiveRules(IEnumerable<PrefabDiscovery> discoveries, bool includeDiskOverrides = true)
    {
        if (includeDiskOverrides)
        {
            EnsureOverrideFile();
        }

        Dictionary<string, PrefabRuleEntry> overrides = includeDiskOverrides
            ? LoadOverridesFromDisk()
            : new Dictionary<string, PrefabRuleEntry>(StringComparer.Ordinal);
        Dictionary<string, PrefabRule> rules = new(StringComparer.Ordinal);

        foreach (PrefabDiscovery discovery in discoveries)
        {
            PrefabRule rule = CreateDefaultRule(discovery);
            if (overrides.TryGetValue(discovery.Name, out PrefabRuleEntry entry) && !ApplyOverride(rule, entry))
            {
                HarnessPrefabsPlugin.Log.LogWarning(discovery.IsSeasonal
                    ? $"Keeping vanilla season for '{entry.Prefab}'. Seasonal entries only accept prefab and season (vanilla or always)."
                    : $"Disabled '{entry.Prefab}' because its access, adminGroup, usage or legacy category is invalid.");
            }

            rules[discovery.Name] = rule;
        }

        return NormalizeRules(rules);
    }

    private static bool TryBuildActiveRulesFromDisk(IEnumerable<PrefabDiscovery> discoveries, out Dictionary<string, PrefabRule> rules)
    {
        try
        {
            rules = BuildActiveRules(discoveries);
            return true;
        }
        catch (Exception ex)
        {
            rules = null!;
            HarnessPrefabsPlugin.Log.LogError($"Failed to load prefab overrides. Keeping the last known good policy. Error: {ex.Message}");
            return false;
        }
    }

    private static bool TryBuildSyncedRules(IEnumerable<PrefabDiscovery> discoveries, string yaml, out Dictionary<string, PrefabRule> rules)
    {
        try
        {
            rules = !string.IsNullOrWhiteSpace(yaml)
                ? BuildRulesFromSyncedPayload(discoveries, yaml)
                : BuildActiveRules(discoveries, includeDiskOverrides: false);
            return true;
        }
        catch (Exception ex)
        {
            rules = null!;
            HarnessPrefabsPlugin.Log.LogError($"Failed to load synced prefab policy. Keeping the last known good policy. Error: {ex.Message}");
            return false;
        }
    }

    private static Dictionary<string, PrefabRule> BuildRulesFromSyncedPayload(IEnumerable<PrefabDiscovery> discoveries, string yaml)
    {
        Dictionary<string, PrefabRule> rules = BuildActiveRules(discoveries, includeDiskOverrides: false);
        foreach (PrefabRuleEntry entry in DeserializeEntries(yaml, "synced prefab payload"))
        {
            string prefabName = NormalizePrefabName(entry.Prefab);
            if (prefabName.Length == 0 || !rules.TryGetValue(prefabName, out PrefabRule rule))
            {
                continue;
            }

            entry.Prefab = prefabName;
            NormalizeEntry(entry);
            ApplyOverride(rule, entry);
        }

        return NormalizeRules(rules);
    }

    private static PrefabRule CreateDefaultRule(PrefabDiscovery discovery)
    {
        if (discovery.IsSeasonal) return new PrefabRule { Season = SeasonMode.Vanilla };

        PrefabRule rule = MvbpPrefabDefaults.TryCreateRule(discovery, out PrefabRule seededRule)
            ? seededRule
            : new PrefabRule
            {
                Access = discovery.Access,
                AdminGroup = discovery.Category,
                ClipEverything = discovery.ClipEverything,
                ClipGround = discovery.ClipGround,
                AllowedInDungeons = discovery.AllowedInDungeons,
                CanBeRemoved = true,
                Components = new ComponentList(discovery.Components)
            };

        rule.AdditionalUsage = discovery.ComponentUsage | MvbpPrefabDefaults.ExtraUsage(discovery.Name);
        return NormalizeRule(rule);
    }

    private static readonly Dictionary<string, Piece.UsageTagFlags> UsageNames =
        Enum.GetValues(typeof(Piece.UsageTagFlags)).Cast<Piece.UsageTagFlags>()
            .ToDictionary(tag => tag.ToString(), StringComparer.OrdinalIgnoreCase);

    private static List<string> FormatUsage(Piece.UsageTagFlags tags) =>
        UsageNames.Where(pair => (tags & pair.Value) != 0).Select(pair => pair.Key).ToList();

    private static bool TryApplyClassification(PrefabRule rule, PrefabRuleEntry entry)
    {
        // Only legacy category entries imply access. A tag list never publishes an admin prefab.
        if (entry.Category != null)
        {
            if (!BuildCategories.IsKnown(entry.Category)) return false;
            if (BuildCategories.IsAdminCategory(entry.Category))
            {
                rule.AdminGroup = entry.Category;
                rule.Audience = PrefabAccess.Admin;
            }
            else
            {
                rule.Category = entry.Category;
                rule.Audience = PrefabAccess.Public;
            }
        }

        if (entry.Access != null)
        {
            if (string.Equals(entry.Access, "public", StringComparison.OrdinalIgnoreCase)) rule.Audience = PrefabAccess.Public;
            else if (string.Equals(entry.Access, "admin", StringComparison.OrdinalIgnoreCase)) rule.Audience = PrefabAccess.Admin;
            else return false;
        }
        if (entry.AdminGroup != null)
        {
            string group = BuildCategories.NormalizeCategory("Harness " + entry.AdminGroup);
            if (!BuildCategories.IsAdminCategory(group)) return false;
            rule.AdminGroup = group;
        }
        if (entry.Usage != null)
        {
            Piece.UsageTagFlags flags = 0;
            foreach (string name in entry.Usage)
            {
                if (string.IsNullOrWhiteSpace(name) || !UsageNames.TryGetValue(name.Trim(), out var tag)) return false;
                flags |= tag;
            }
            if (flags == 0) return false;
            rule.UsageOverride = flags;
        }
        rule.Enabled = entry.Enabled ?? rule.Enabled;
        return true;
    }

    private static bool ApplyOverride(PrefabRule rule, PrefabRuleEntry entry)
    {
        if (rule.Season != null)
        {
            // A mixed rule such as access: admin + season: always must not publish the piece.
            rule.Season = SeasonMode.Vanilla;
            if (HasBuildFields(entry) || entry.Components != null) return false;
            if (entry.Season == null || string.Equals(entry.Season, "vanilla", StringComparison.OrdinalIgnoreCase)) return true;
            if (!string.Equals(entry.Season, "always", StringComparison.OrdinalIgnoreCase)) return false;
            rule.Season = SeasonMode.Always;
            return true;
        }

        if (!TryApplyClassification(rule, entry))
        {
            rule.Enabled = false;
            return false;
        }

        if (entry.DisplayName != null)
        {
            rule.DisplayName = entry.DisplayName;
        }

        if (entry.Description != null)
        {
            rule.Description = entry.Description;
        }

        if (entry.CraftingStation != null)
        {
            rule.CraftingStation = entry.CraftingStation;
        }

        if (entry.Requirements != null)
        {
            rule.Requirements = PrefabRequirementParser.Clone(entry.Requirements);
        }

        if (entry.Flags != null)
        {
            ApplyFlags(rule, entry.Flags);
        }
        return true;
    }

    private static Dictionary<string, PrefabRuleEntry> LoadOverridesFromDisk()
    {
        Dictionary<string, PrefabRuleEntry> merged = new(StringComparer.Ordinal);
        foreach (string file in EnumerateOverrideFiles())
        {
            foreach (PrefabRuleEntry entry in DeserializeEntries(File.ReadAllText(file), file))
            {
                string prefabName = NormalizePrefabName(entry.Prefab);
                if (prefabName.Length == 0)
                {
                    continue;
                }

                entry.Prefab = prefabName;
                NormalizeEntry(entry);
                if (!merged.TryGetValue(prefabName, out PrefabRuleEntry existing))
                {
                    merged[prefabName] = entry;
                    continue;
                }

                OverlayEntry(existing, entry);
            }
        }

        return merged;
    }

    private static void OverlayEntry(PrefabRuleEntry target, PrefabRuleEntry source)
    {
        target.Season = source.Season ?? target.Season;
        target.Enabled = source.Enabled ?? target.Enabled;
        // A later legacy category includes its own audience and admin group.
        if (source.Category != null)
        {
            target.Access = null;
            target.AdminGroup = null;
        }
        target.Access = source.Access ?? target.Access;
        target.AdminGroup = source.AdminGroup ?? target.AdminGroup;
        target.Usage = source.Usage ?? target.Usage;
        target.Category = source.Category ?? target.Category;
        target.DisplayName = source.DisplayName ?? target.DisplayName;
        target.Description = source.Description ?? target.Description;
        target.CraftingStation = source.CraftingStation ?? target.CraftingStation;
        target.Requirements = source.Requirements ?? target.Requirements;
        target.Flags = source.Flags ?? target.Flags;
        target.Components = source.Components ?? target.Components;
    }

    private static IEnumerable<string> EnumerateOverrideFiles()
    {
        if (!Directory.Exists(RulesDirectory))
        {
            return Array.Empty<string>();
        }

        return Directory.GetFiles(RulesDirectory, "*.yml")
            .Concat(Directory.GetFiles(RulesDirectory, "*.yaml"))
            .Where(path => IsOverrideFileName(Path.GetFileName(path)))
            .OrderBy(path => IsBaseOverrideFile(path) ? 0 : 1)
            .ThenBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool IsOverrideFileName(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        string extension = Path.GetExtension(fileName);
        if (!extension.Equals(".yml", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".yaml", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (fileName.Equals(ReferenceFileName, StringComparison.OrdinalIgnoreCase) ||
            fileName.Equals(FullScaffoldFileName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string baseName = Path.GetFileNameWithoutExtension(fileName);
        return baseName.Equals(DomainName, StringComparison.OrdinalIgnoreCase) ||
               baseName.StartsWith(DomainName + "_", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsBaseOverrideFile(string path)
    {
        return Path.GetFileName(path).Equals(OverrideFileName, StringComparison.OrdinalIgnoreCase);
    }

    private static void EnsureOverrideFile()
    {
        Directory.CreateDirectory(RulesDirectory);
        if (File.Exists(RulesPath))
        {
            return;
        }

        WriteIfChanged(RulesPath, DefaultOverrideTemplate());
    }

    private static string DefaultOverrideTemplate()
    {
        return string.Join(Environment.NewLine, new[]
        {
            "# HarnessPrefabs prefab overrides.",
            "# Top-level list schema. Copy entries from prefabs.reference.yml.",
            "# Later entries and later prefabs_*.yml files override earlier values for the same prefab.",
            "# Native seasonal pieces accept only prefab and season. Omit or use vanilla to keep the game calendar.",
            "# - prefab: piece_maypole",
            "#   season: always",
            "#",
            "# Full override example:",
            "# - prefab: barrell # Internal prefab name.",
            "#   enabled: true # true exposes it; false hides/overrides it off.",
            "#   access: public # public or admin. Omit to keep the default.",
            "#   usage: [Furniture, Decor] # Public Hammer filters. Omit for automatic tags.",
            "#   adminGroup: Props # For admin access only: Nature, Structures or Props.",
            "#   displayName: Barrel # Optional in-game piece name. Empty uses prefab name.",
            "#   description: \"\" # Optional in-game tooltip/body text.",
            "#   craftingStation: Workbench # None, Workbench, Forge, Stonecutter, BlackForge, etc.",
            "#   requirements: # Optional build costs. Omit or [] for free placement.",
            "#     - FineWood: 2 # ItemPrefabName: amount.",
            "#     - Iron: 1",
            "#   flags: true, true, false, true # clipEverything, clipGround, allowedInDungeons, canBeRemoved.",
            "#   components: [Piece, WearNTear] # Reference/sort hint from full scaffold; usually leave copied.",
            "#",
            "# Run `harnessprefabs:full` in-game to generate prefabs.full.yml with displayName,",
            "# description, flags, and components for deeper review.",
            ""
        });
    }

    private static string GeneratedHeader(string label)
    {
        StringBuilder builder = new();
        builder.AppendLine($"# Generated by {HarnessPrefabsPlugin.ModName}: {DomainName} {label}.");
        builder.AppendLine($"# Do not edit this generated file directly. Copy entries into {OverrideFileName} or {DomainName}_*.yml.");
        builder.AppendLine("# access: public or admin. adminGroup: Nature, Structures or Props. enabled: false hides either.");
        builder.AppendLine("# Optional usage tags for public pieces: " + string.Join(", ", UsageNames.Keys) + ".");
        builder.AppendLine("# Native seasonal pieces only accept prefab and season: vanilla (default) or always (year-round).");
        builder.AppendLine(label.Equals("full scaffold", StringComparison.OrdinalIgnoreCase)
            ? "# Schema: top-level list. flags = clipEverything, clipGround, allowedInDungeons, canBeRemoved."
            : "# Schema: top-level list. Reference omits full-only fields: displayName, description, flags, components.");
        return builder.ToString();
    }

    private static void CommitSourceRules(Dictionary<string, PrefabRule> rules, IReadOnlyCollection<PrefabDiscovery> discoveries)
    {
        string yaml = SerializePolicy(rules, discoveries);
        if (!string.Equals(_syncedRules.Value, yaml, StringComparison.Ordinal))
        {
            _syncedRules.Value = yaml;
        }

        _activeRules = rules;
        try
        {
            WriteReferenceArtifact(discoveries, rules);
        }
        catch (Exception ex)
        {
            HarnessPrefabsPlugin.Log.LogWarning($"Failed to update prefab reference artifact: {ex.Message}");
        }
    }

    private static void WriteReferenceArtifact(IReadOnlyCollection<PrefabDiscovery> discoveries, IReadOnlyDictionary<string, PrefabRule> rules)
    {
        if (!HarnessPrefabsPlugin.IsSourceOfTruth || discoveries.Count == 0 || rules.Count == 0)
        {
            return;
        }

        string content = BuildReferenceContent(discoveries, rules);
        WriteIfChanged(ReferencePath, content);
    }

    private static string BuildReferenceContent(IEnumerable<PrefabDiscovery> discoveries, IReadOnlyDictionary<string, PrefabRule> rules)
    {
        StringBuilder builder = new();
        builder.Append(GeneratedHeader("reference"));
        List<PrefabDiscovery> includedDiscoveries = discoveries
            .Where(discovery => rules.ContainsKey(discovery.Name))
            .ToList();
        IReadOnlyDictionary<string, string> owners = PrefabOwnerCatalog.GetOwnerNames(
            includedDiscoveries.Select(discovery => discovery.Name));

        // Only reuse the YAML for an identical projected row. Owners, ordering and
        // the file comparison must still reflect late registrations and edits.
        Dictionary<string, (PrefabRuleEntry Entry, string Yaml)> nextRows = new(includedDiscoveries.Count, StringComparer.Ordinal);
        foreach (IGrouping<string, PrefabDiscovery> section in includedDiscoveries
                     .GroupBy(
                         discovery => owners.TryGetValue(discovery.Name, out string ownerName)
                             ? ownerName
                             : PrefabOwnerCatalog.UnknownOwnerName,
                         StringComparer.OrdinalIgnoreCase)
                     .OrderBy(group => GetOwnerSortBucket(group.Key))
                     .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase))
        {
            builder.Append("# ===== ");
            builder.Append(string.IsNullOrWhiteSpace(section.Key) ? PrefabOwnerCatalog.UnknownOwnerName : section.Key.Trim());
            builder.AppendLine(" =====");

            foreach (PrefabDiscovery discovery in section.OrderBy(discovery => discovery.Name, StringComparer.OrdinalIgnoreCase))
            {
                PrefabRuleEntry entry = ToReferenceEntry(discovery.Name, rules[discovery.Name]);
                string yaml = _referenceRows.TryGetValue(discovery.Name, out var previous) &&
                              SameReferenceValues(previous.Entry, entry)
                    ? previous.Yaml
                    : SparseSerializer.Serialize(new[] { entry }).TrimEnd('\r', '\n');
                nextRows[discovery.Name] = (entry, yaml);
                builder.AppendLine(yaml);
            }
        }

        _referenceRows = nextRows;
        return builder.ToString();
    }

    private static int GetOwnerSortBucket(string ownerName)
    {
        if (string.Equals(ownerName, PrefabOwnerCatalog.VanillaOwnerName, StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        return string.Equals(ownerName, PrefabOwnerCatalog.UnknownOwnerName, StringComparison.OrdinalIgnoreCase) ? 2 : 1;
    }

    // Prefab is already matched by the ordinal dictionary key. The requirements
    // are cloned by ToReferenceEntry so in-place edits cannot mutate the snapshot.
    private static bool SameReferenceValues(PrefabRuleEntry a, PrefabRuleEntry b)
    {
        if (a.Season != b.Season || a.Enabled != b.Enabled || a.Access != b.Access || a.AdminGroup != b.AdminGroup ||
            a.CraftingStation != b.CraftingStation)
        {
            return false;
        }
        if (a.Usage != b.Usage && (a.Usage == null || b.Usage == null || !a.Usage.SequenceEqual(b.Usage)))
        {
            return false;
        }

        if (a.Requirements == null || b.Requirements == null)
        {
            return a.Requirements == b.Requirements;
        }

        if (a.Requirements.Count != b.Requirements.Count)
        {
            return false;
        }

        for (int i = 0; i < a.Requirements.Count; i++)
        {
            PrefabRequirement left = a.Requirements[i];
            PrefabRequirement right = b.Requirements[i];
            if (left.Item != right.Item || left.Amount != right.Amount)
            {
                return false;
            }
        }

        return true;
    }

    private static PrefabRuleEntry ToReferenceEntry(string prefabName, PrefabRule rule)
    {
        PrefabRuleEntry entry = ToBuildEntry(prefabName, rule);

        if (IsNone(entry.CraftingStation))
        {
            entry.CraftingStation = null;
        }

        if (entry.Requirements is { Count: 0 })
        {
            entry.Requirements = null;
        }

        return entry;
    }

    private static PrefabRuleEntry ToSyncedOverrideEntry(string prefabName, PrefabRule rule, PrefabRule defaultRule)
    {
        PrefabRuleEntry entry = new()
        {
            Prefab = prefabName
        };

        if (rule.Season != null)
        {
            if (rule.Season != defaultRule.Season) entry.Season = "always";
            return entry;
        }

        if (rule.Enabled != defaultRule.Enabled)
        {
            entry.Enabled = rule.Enabled;
        }

        if (rule.MenuCategory != defaultRule.MenuCategory || rule.Audience != defaultRule.Audience)
        {
            // Keep native selection and visibility consistent with category-only peers.
            entry.Category = rule.MenuCategory;
            entry.Access = rule.Audience == PrefabAccess.Public ? "public" : "admin";
            if (rule.Audience == PrefabAccess.Admin) entry.AdminGroup = ShortGroup(rule);
        }
        if (rule.UsageOverride.HasValue) entry.Usage = FormatUsage(rule.UsageOverride.Value);

        if (!string.Equals(rule.DisplayName, defaultRule.DisplayName, StringComparison.Ordinal))
        {
            entry.DisplayName = rule.DisplayName;
        }

        if (!string.Equals(rule.Description, defaultRule.Description, StringComparison.Ordinal))
        {
            entry.Description = rule.Description;
        }

        if (!string.Equals(rule.CraftingStation, defaultRule.CraftingStation, StringComparison.Ordinal))
        {
            entry.CraftingStation = rule.CraftingStation;
        }

        if (!RequirementsEqual(rule.Requirements, defaultRule.Requirements))
        {
            entry.Requirements = PrefabRequirementParser.Clone(rule.Requirements);
        }

        if (!FlagsEqual(rule, defaultRule))
        {
            entry.Flags = FormatFlags(rule);
        }

        return entry;
    }

    private static string ShortGroup(PrefabRule rule) => rule.AdminGroup.Substring("Harness ".Length);

    private static PrefabRuleEntry ToBuildEntry(string prefabName, PrefabRule rule)
    {
        if (rule.Season != null)
            return new PrefabRuleEntry { Prefab = prefabName, Season = rule.Season == SeasonMode.Always ? "always" : "vanilla" };

        return new PrefabRuleEntry
        {
            Prefab = prefabName,
            Enabled = rule.Enabled,
            Access = rule.Audience == PrefabAccess.Public ? "public" : "admin",
            AdminGroup = rule.Audience == PrefabAccess.Admin ? ShortGroup(rule) : null,
            Usage = rule.Audience == PrefabAccess.Public ? FormatUsage(rule.Usage) : null,
            CraftingStation = rule.CraftingStation,
            Requirements = PrefabRequirementParser.Clone(rule.Requirements)
        };
    }

    private static PrefabRuleEntry ToFullEntry(string prefabName, PrefabRule rule)
    {
        PrefabRuleEntry entry = ToBuildEntry(prefabName, rule);
        if (entry.Season != null) return entry;
        entry.DisplayName = rule.DisplayName;
        entry.Description = rule.Description;
        entry.Flags = FormatFlags(rule);
        entry.Components = new ComponentList(rule.Components);
        return entry;
    }

    private static List<PrefabRuleEntry> ToFullEntries(IReadOnlyDictionary<string, PrefabRule> rules)
    {
        return rules
            .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => ToFullEntry(pair.Key, pair.Value))
            .ToList();
    }

    private static List<PrefabRuleEntry> ToSyncedPolicyEntries(IReadOnlyDictionary<string, PrefabRule> rules, IReadOnlyCollection<PrefabDiscovery> discoveries)
    {
        Dictionary<string, PrefabRule> defaults = discoveries
            .Where(discovery => !string.IsNullOrWhiteSpace(discovery.Name))
            .GroupBy(discovery => NormalizePrefabName(discovery.Name), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => CreateDefaultRule(group.First()), StringComparer.Ordinal);

        if (rules.Count != defaults.Count || rules.Keys.Any(prefabName => !defaults.ContainsKey(prefabName)))
        {
            throw new InvalidDataException("Active prefab rules must have exactly one matching discovery default before synchronization.");
        }

        return rules
            .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => ToSyncedOverrideEntry(pair.Key, pair.Value, defaults[pair.Key]))
            .Where(entry => entry.Season != null || HasBuildFields(entry))
            .ToList();
    }

    private static bool HasBuildFields(PrefabRuleEntry entry)
    {
        return entry.Enabled.HasValue ||
               entry.Access != null ||
               entry.AdminGroup != null ||
               entry.Usage != null ||
               entry.Category != null ||
               entry.DisplayName != null ||
               entry.Description != null ||
               entry.CraftingStation != null ||
               entry.Requirements != null ||
               entry.Flags != null;
    }

    private static bool FlagsEqual(PrefabRule left, PrefabRule right)
    {
        return left.ClipEverything == right.ClipEverything &&
               left.ClipGround == right.ClipGround &&
               left.AllowedInDungeons == right.AllowedInDungeons &&
               left.CanBeRemoved == right.CanBeRemoved;
    }

    private static bool RequirementsEqual(IReadOnlyList<PrefabRequirement>? left, IReadOnlyList<PrefabRequirement>? right)
    {
        left ??= Array.Empty<PrefabRequirement>();
        right ??= Array.Empty<PrefabRequirement>();
        if (left.Count != right.Count)
        {
            return false;
        }

        for (int i = 0; i < left.Count; i++)
        {
            if (!string.Equals(left[i].Item, right[i].Item, StringComparison.Ordinal) ||
                left[i].Amount != right[i].Amount)
            {
                return false;
            }
        }

        return true;
    }

    private static Dictionary<string, PrefabRule> NormalizeRules(IEnumerable<KeyValuePair<string, PrefabRule>>? rules)
    {
        return (rules ?? Enumerable.Empty<KeyValuePair<string, PrefabRule>>())
            .Where(pair => !string.IsNullOrWhiteSpace(pair.Key) && pair.Value != null)
            .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(pair => NormalizePrefabName(pair.Key), pair => NormalizeRule(pair.Value), StringComparer.Ordinal);
    }

    private static PrefabRule NormalizeRule(PrefabRule rule)
    {
        rule.Category = NormalizeCategory(rule.Category);

        rule.DisplayName ??= "";
        rule.Description ??= "";
        rule.CraftingStation = string.IsNullOrWhiteSpace(rule.CraftingStation) ? "None" : rule.CraftingStation.Trim();
        rule.Requirements = PrefabRequirementParser.Clone(rule.Requirements);
        rule.Components = NormalizeComponents(rule.Components);
        return rule;
    }

    private static ComponentList NormalizeComponents(IEnumerable<string>? components)
    {
        return new ComponentList((components ?? Enumerable.Empty<string>())
            .Where(component => !string.IsNullOrWhiteSpace(component))
            .Select(component => component.Trim())
            .Where(IsComponentName)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(component => component, StringComparer.OrdinalIgnoreCase));
    }

    private static void NormalizeEntry(PrefabRuleEntry entry)
    {
        entry.Prefab = NormalizePrefabName(entry.Prefab ?? "");
        entry.Season = entry.Season?.Trim();
        entry.Access = entry.Access?.Trim();
        entry.AdminGroup = entry.AdminGroup?.Trim();
        entry.Category = entry.Category == null ? null : NormalizeCategory(entry.Category);
        entry.DisplayName = entry.DisplayName?.Trim();
        entry.Description = entry.Description?.Trim();
        entry.CraftingStation = entry.CraftingStation == null
            ? null
            : string.IsNullOrWhiteSpace(entry.CraftingStation)
                ? "None"
                : entry.CraftingStation!.Trim();
        entry.Requirements = entry.Requirements == null ? null : PrefabRequirementParser.Clone(entry.Requirements);
        entry.Flags = string.IsNullOrWhiteSpace(entry.Flags) ? null : entry.Flags!.Trim();
        entry.Components = entry.Components == null ? null : NormalizeComponents(entry.Components);
    }

    private static bool IsComponentName(string value)
    {
        return value.Length > 0 &&
               !value.StartsWith("MVBP", StringComparison.Ordinal) &&
               value.IndexOf(':') < 0;
    }

    private static string NormalizeCategory(string category)
    {
        if (string.IsNullOrWhiteSpace(category))
        {
            return BuildCategories.HarnessProps;
        }

        return BuildCategories.NormalizeCategory(category);
    }

    private static void ApplyFlags(PrefabRule rule, string? flags)
    {
        if (string.IsNullOrWhiteSpace(flags))
        {
            return;
        }

        string[] parts = flags!.Split(',')
            .Select(part => part.Trim())
            .ToArray();
        if (parts.Length != 4 || parts.Any(part => !bool.TryParse(part, out _)))
        {
            throw new InvalidDataException(
                "Prefab flags must contain exactly four true/false values: clipEverything, clipGround, allowedInDungeons, canBeRemoved.");
        }

        rule.ClipEverything = bool.Parse(parts[0]);
        rule.ClipGround = bool.Parse(parts[1]);
        rule.AllowedInDungeons = bool.Parse(parts[2]);
        rule.CanBeRemoved = bool.Parse(parts[3]);
    }

    private static string FormatFlags(PrefabRule rule)
    {
        return string.Join(", ", new[]
        {
            FormatBool(rule.ClipEverything),
            FormatBool(rule.ClipGround),
            FormatBool(rule.AllowedInDungeons),
            FormatBool(rule.CanBeRemoved)
        });
    }

    private static string FormatBool(bool value)
    {
        return value ? "true" : "false";
    }

    private static List<PrefabRuleEntry> DeserializeEntries(string yaml, string source)
    {
        if (string.IsNullOrWhiteSpace(yaml))
        {
            return new List<PrefabRuleEntry>();
        }

        try
        {
            return Deserializer.Deserialize<List<PrefabRuleEntry>>(yaml) ?? new List<PrefabRuleEntry>();
        }
        catch (YamlException ex)
        {
            throw new InvalidDataException($"Invalid HarnessPrefabs prefab YAML in {source}: {ex.Message}", ex);
        }
    }

    private static string SerializeFull(IReadOnlyDictionary<string, PrefabRule> rules)
    {
        return SparseSerializer.Serialize(ToFullEntries(rules));
    }

    private static string SerializePolicy(IReadOnlyDictionary<string, PrefabRule> rules, IReadOnlyCollection<PrefabDiscovery> discoveries)
    {
        return SparseSerializer.Serialize(ToSyncedPolicyEntries(rules, discoveries));
    }

    private static string NormalizePrefabName(string name)
    {
        return HarnessPrefabsRuntime.NormalizePrefabName(name);
    }

    private static bool IsNone(string? value)
    {
        string trimmed = value?.Trim() ?? "";
        return trimmed.Length == 0 ||
               trimmed.Equals("none", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("null", StringComparison.OrdinalIgnoreCase);
    }

    private static void WriteIfChanged(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path) && string.Equals(File.ReadAllText(path), content, StringComparison.Ordinal))
        {
            return;
        }

        File.WriteAllText(path, content);
    }

    private sealed class PrefabRequirementYamlConverter : IYamlTypeConverter
    {
        public bool Accepts(Type type)
        {
            return type == typeof(PrefabRequirement);
        }

        public object ReadYaml(IParser parser, Type type, ObjectDeserializer rootDeserializer)
        {
            if (!parser.TryConsume<MappingStart>(out _))
            {
                Scalar scalar = parser.Consume<Scalar>();
                throw new YamlException(scalar.Start, scalar.End, "Prefab requirements must use shorthand, for example '- FineWood: 2'.");
            }

            List<KeyValuePair<string, string>> pairs = new();
            while (!parser.Accept<MappingEnd>(out _))
            {
                Scalar key = parser.Consume<Scalar>();
                if (parser.Accept<MappingStart>(out _) || parser.Accept<SequenceStart>(out _))
                {
                    throw new YamlException(key.Start, key.End, $"Unsupported nested requirement shorthand for '{key.Value}'.");
                }

                Scalar value = parser.Consume<Scalar>();
                pairs.Add(new KeyValuePair<string, string>(key.Value, value.Value));
            }

            parser.Consume<MappingEnd>();
            if (pairs.Count != 1)
            {
                throw new YamlException("Prefab requirements must use shorthand, for example '- FineWood: 2'.");
            }

            return ParseRequirement(pairs[0].Key, pairs[0].Value);
        }

        public void WriteYaml(IEmitter emitter, object? value, Type type, ObjectSerializer serializer)
        {
            PrefabRequirement requirement = (PrefabRequirement)value!;
            string item = requirement?.Item?.Trim() ?? "";
            if (item.Length == 0 || requirement!.Amount < 1)
            {
                throw new YamlException("Prefab requirements must have a non-empty item and a positive integer amount.");
            }

            emitter.Emit(new MappingStart());
            emitter.Emit(new Scalar(item));
            emitter.Emit(new Scalar(requirement.Amount.ToString(CultureInfo.InvariantCulture)));
            emitter.Emit(new MappingEnd());
        }

        private static PrefabRequirement ParseRequirement(string item, string value)
        {
            string itemName = item.Trim();
            if (itemName.Length == 0)
            {
                throw new YamlException("Prefab requirement item names cannot be empty.");
            }

            if (!int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int amount) || amount < 1)
            {
                throw new YamlException($"Prefab requirement '{itemName}' must have a positive integer amount.");
            }

            return new PrefabRequirement
            {
                Item = itemName,
                Amount = amount
            };
        }
    }

    private sealed class StringListYamlConverter : IYamlTypeConverter
    {
        public bool Accepts(Type type)
        {
            return type == typeof(ComponentList) || type == typeof(List<string>);
        }

        public object ReadYaml(IParser parser, Type type, ObjectDeserializer rootDeserializer)
        {
            bool usage = type == typeof(List<string>);
            if (!parser.TryConsume<SequenceStart>(out _))
            {
                if (usage)
                {
                    // A malformed tag list must only disable the affected prefab.
                    parser.SkipThisAndNestedEvents();
                    return new List<string>();
                }
                Scalar scalar = parser.Consume<Scalar>();
                throw new YamlException(
                    scalar.Start,
                    scalar.End,
                    "Prefab components must use a YAML sequence, for example 'components: [Piece, WearNTear]'.");
            }

            List<string> values = usage ? new List<string>() : new ComponentList();
            while (!parser.Accept<SequenceEnd>(out _))
            {
                if (usage && !parser.Accept<Scalar>(out _))
                {
                    parser.SkipThisAndNestedEvents();
                    values.Add("");
                    continue;
                }
                Scalar scalar = parser.Consume<Scalar>();
                if (usage || !string.IsNullOrWhiteSpace(scalar.Value))
                {
                    values.Add(scalar.Value.Trim());
                }
            }

            parser.Consume<SequenceEnd>();
            return values;
        }

        public void WriteYaml(IEmitter emitter, object? value, Type type, ObjectSerializer serializer)
        {
            emitter.Emit(new SequenceStart(AnchorName.Empty, TagName.Empty, isImplicit: true, SequenceStyle.Flow));
            foreach (string name in (List<string>)value!)
            {
                emitter.Emit(new Scalar(name));
            }

            emitter.Emit(new SequenceEnd());
        }
    }
}
