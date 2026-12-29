# Networked Stockpiles

A RimWorld 1.7 mod that replaces sprawling stockpiles with compact, searchable, networked storage. It is inspired by the ME system in Applied Energistics 2, redesigned around how RimWorld is played.

> **Status:** early prototype. A technical test of the storage works, but there is no playable version yet.

## Planned features

- **Networked storage:** a controller, data cables, and drive racks filled with storage cells. Pawns deposit and collect items at access terminals.
- **Linked workbenches:** benches draw ingredients from the network and return finished products to it.
- **Automated machines:** late-game kitchens, smelters, fabricators and more that run bills without a pawn.
- **Crafting planner:** order a final item and the network works out the sub-components.
- **Delivery drones:** carry items to and from the network, with hauler mechs if you have Biotech.
- **Quantum link:** join networks on different maps.

The network has weaknesses too. It needs power, produces heat, can catch fire, and attracts raiders and mechanoids.

The first playable version will cover networked storage and linked workbenches. See the [design plan](docs/DESIGN.md) for details and milestones.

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

## Licence

[MIT](LICENSE)

---

This is an unofficial mod, not affiliated with Ludeon Studios or the Applied Energistics 2 team.
