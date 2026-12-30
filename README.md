# Networked Stockpiles

A RimWorld 1.7 mod that replaces sprawling stockpiles with compact, searchable, networked storage. It is inspired by the ME system in Applied Energistics 2, redesigned around how RimWorld is played.

> **Status:** the first playable version works in automated tests, with and without other mods. Nobody has played a full colony with it yet, so expect rough edges and unbalanced costs.

## Features

- **Networked storage:** a controller, data cables, and racks filled with storage cells. Pawns deposit and collect items at access terminals.
- **Linked workbenches:** benches draw ingredients from the network and return finished products to it.
- **Network window:** search and sort everything stored, bring items out, keep a reserve, get a warning when something runs low, and see how stock has changed.
- **Stasis cells:** food inside doesn't rot while the rack has power.
- **Trading:** caravans, visitors and trade ships can buy from the network and be paid from it.
- **Wireless relays:** join networks without cable.
- **Automated machines:** a refinery, kitchen, fabricator, tailor and drug lab that run normal bills without a pawn. Quality modules let them do better work.
- **Crafting planner:** order a final item, and the machines make every part it needs.
- **Delivery drones:** bring loose items to the network, and materials to construction sites.
- **Quantum link:** bring items from the network on another map.
- **Weaknesses:** it needs power and produces heat. Overheated devices can catch fire, and EMP and solar flares shut it down. Raiders steal full storage cells, and now and then something breaks and needs fixing. A colony full of machines draws mechanoids. All of this can be adjusted in the mod settings.

## Planned

- **Hauler mechs:** do the drones' work, if you have Biotech.


See the [design plan](docs/DESIGN.md) for details and milestones.

## Requirements

- RimWorld 1.7
- [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077) 3 or later

No DLC is required.

## Building

You need the .NET SDK, version 10 or later.

```bash
./package.sh
```

This puts a clean copy of the mod in `dist/NetworkedStockpiles`. On macOS, `dev/run-spike.sh` also tests it automatically in a separate, headless copy of RimWorld.

Every picture is drawn by `python3 dev/art/draw.py`.

## Licence

[MIT](LICENSE)

---

This is an unofficial mod, not affiliated with Ludeon Studios or the Applied Energistics 2 team.
