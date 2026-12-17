#nullable disable

using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace HarnessPrefabs;

// These pieces already belong to the Hammer. Leave their registration, resources,
// placement, icon, usage tags and the season's item recipes entirely to Valheim.
internal static class SeasonalPieces
{
    private static readonly AccessTools.FieldRef<Player, List<SeasonalItemGroup>> Groups =
        AccessTools.FieldRefAccess<Player, List<SeasonalItemGroup>>("m_seasonalItemGroups");
    private static readonly Action<Player> UpdateKnownRecipes =
        AccessTools.MethodDelegate<Action<Player>>(AccessTools.Method(typeof(Player), "UpdateKnownRecipesList"));

    // Only remember false -> true transitions made by this mod.
    private static HashSet<Piece> _enabled = new();

    internal static List<GameObject> Find(PieceTable hammer)
    {
        List<GameObject> result = new();
        // Dedicated servers have no local player. CurrentSeason only covers one group.
        GameObject prefab = Game.instance && Game.instance.m_playerPrefab
            ? Game.instance.m_playerPrefab
            : ZNetScene.instance.GetPrefab("Player");
        if (!prefab || !prefab.TryGetComponent(out Player player) || Groups(player) == null) return result;

        foreach (SeasonalItemGroup group in Groups(player))
        {
            if (!group || group.Pieces == null) continue;
            foreach (GameObject item in group.Pieces)
            {
                if (item && hammer.m_pieces.Contains(item) && item.GetComponent<Piece>() && !result.Contains(item))
                    result.Add(item);
            }
        }
        return result;
    }

    internal static bool Apply(PieceTable hammer, IReadOnlyCollection<PrefabDiscovery> discoveries)
    {
        HashSet<Piece> next = new();
        bool changed = false;
        foreach (PrefabDiscovery discovery in discoveries)
        {
            if (!discovery.IsSeasonal || !PrefabRuleStore.IsAlwaysInSeason(discovery.Name)) continue;
            GameObject prefab = discovery.Prefab;
            if (!prefab || !hammer.m_pieces.Contains(prefab) || !prefab.TryGetComponent(out Piece piece)) continue;
            if (piece.m_enabled && !_enabled.Contains(piece)) continue;
            if (!piece.m_enabled)
            {
                piece.m_enabled = true;
                changed = true;
            }
            next.Add(piece);
        }

        foreach (Piece piece in _enabled)
        {
            if (!piece || next.Contains(piece)) continue;
            piece.m_enabled = false;
            changed = true;
        }
        _enabled = next;
        return changed;
    }

    internal static void Restore()
    {
        foreach (Piece piece in _enabled)
            if (piece) piece.m_enabled = false;
        _enabled.Clear();
    }

    internal static void RefreshUnlocks()
    {
        // SetLocalPlayer runs before the profile is loaded. Recheck after initial spawn
        // and live changes without granting recipes or erasing prior discoveries.
        if (_enabled.Count != 0 && Player.m_localPlayer && Hud.instance && MessageHud.instance)
            UpdateKnownRecipes(Player.m_localPlayer);
    }
}
