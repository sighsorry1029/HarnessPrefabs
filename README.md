# HarnessPrefabs

HarnessPrefabs adds existing objects from Valheim and your installed mods to the Hammer build menu, including Dvergr barrels and black marble chests. Admins choose which pieces everyone can build and which stay in a separate debug tab.

![A player swapping equipment with an armor stand](https://i.ibb.co/21PTPBgw/equipmentswap.gif)

*Hold Alt and press Use (E by default) at a player-built armor stand to swap armor and weapons.*

![A Dvergr barrel used for fermentation](https://i.ibb.co/XxXky8Kb/Screenshot-2026-06-24-230139.png)

*Build a Dvergr barrel from the Crafting category to use it as a fermenter.*

## Getting started

Install HarnessPrefabs and BepInExPack Valheim with your mod manager. For multiplayer, install the same mod version on the host or dedicated server and on every player's client. The server shares its prefab rules and translations with clients.

Equip the Hammer and open the build menu. Public pieces appear in the usual categories. As an admin, enable `debugmode` to see the **HarnessPrefabs** tab beside **Favorites**. It groups pieces under **Harness Nature**, **Harness Structures**, and **Harness Props**. Turn off `Show Harness Tabs` to hide the tab on your client.

## Choose what players can build

After loading a world, open `BepInEx/config/HarnessPrefabs/` on the host or server. Find a piece in `prefabs.reference.yml` and copy its entry into `prefabs.yml`. This example lists the decorative barrel under both Furniture and Decor for everyone.

```yaml
- prefab: barrell
  enabled: true
  access: public
  usage: [Furniture, Decor]

- prefab: Beech1
  access: admin
  adminGroup: Nature
```

- Set `access: admin` to reserve a piece for admins in debug mode. Choose `Nature`, `Structures`, or `Props` with `adminGroup`. Set `enabled: false` to hide a piece from everyone.
- Omit `usage` for automatic filters. A list replaces the tags HarnessPrefabs adds and preserves tags from the game and other mods. Changing tags alone keeps the current access level.
- Existing `category` entries still work. Run `harnessprefabs:full` in the console to generate `prefabs.full.yml` with current settings.

### Seasonal pieces

To make a seasonal piece available year-round, copy its entry from `prefabs.reference.yml` to `prefabs.yml` or `prefabs_seasonal.yml` on the host or server.

```yaml
- prefab: piece_maypole
  season: always
```

Use `season: vanilla` or remove the override to restore the game calendar. Seasonal entries accept only `prefab` and `season`. Players still need to discover the materials and crafting station. The `Seasonal` usage tag only controls the Hammer filter.

## Equipment and crafting

These features are enabled by default. Their settings are in `BepInEx/config/sighsorry.valheim.harnessprefabs.cfg`.

- Equipment swapping works on player-built standard, male, and female armor stands. Drawn and sheathed weapons keep their state.
- Player-built Dvergr barrels ferment in 70% of the usual time. Set `Fermenter Patch Duration Percent` to `0` to disable fermentation.
- Supported beds that players build can serve as spawn points. Before removing the mod, claim a vanilla bed and empty any fermenting barrels.

## Compatibility

DataForge keeps custom Hammer layouts. To move a piece already listed there, edit the active `hammerLayout.on.yml` or `hammerLayout.off.yml`.

HarnessPrefabs runs without Jötunn. MoreVanillaBuildPrefabs, the source of many of the default build rules, is incompatible with HarnessPrefabs. If another mod handles armor stand interactions, turn off `Enable Armor Stand Equipment Swap` in HarnessPrefabs.

[MoreVanillaBuildPrefabs by Searica](https://github.com/searica/MoreVanillaBuildPrefabs) · [HarnessPrefabs on GitHub](https://github.com/sighsorry1029/HarnessPrefabs)
