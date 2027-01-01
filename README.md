# Networked Stockpiles

![Racks, a controller, a terminal and storage cells joined by data cable](About/Preview.png)

A RimWorld 1.7 mod that replaces rows of shelves with a compact storage network your whole colony can use. It is inspired by the ME system in Applied Energistics 2, and redesigned around how RimWorld is played.

**[Get it on the Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3867816321)**

**[Read the player guide](docs/guide/README.md)**, or go straight to [Getting started](docs/guide/getting-started.md).

## Features

- **[Networked storage](docs/guide/storage.md):** racks filled with storage cells, up to 320 stacks on one tile. Colonists store and collect items at terminals, so the racks can be walled in.
- **[Network window](docs/guide/storage.md#the-network-window):** search everything stored, bring items out, set reserves and warnings, and see how stock has changed.
- **[Stasis cells](docs/guide/storage.md#food-and-rot):** food inside doesn't rot while the rack has power.
- **[Trading](docs/guide/storage.md#trade-and-caravans):** caravans, visitors and trade ships can buy from the network and be paid from it.
- **[Wireless relays](docs/guide/storage.md#wireless-relays):** join networks without cable.
- **[Linked workbenches](docs/guide/automation.md#linked-workbenches):** ingredients arrive at the bench, and products go straight back.
- **[Automated machines](docs/guide/automation.md#automated-machines):** a refinery, kitchen, fabricator, tailor and drug lab that run normal bills without a colonist.
- **[Crafting orders](docs/guide/automation.md#crafting-orders):** order a finished item, and the machines make every part it needs.
- **[Delivery drones](docs/guide/automation.md#delivery-drones):** collect loose items and supply construction sites.
- **[Quantum links](docs/guide/automation.md#quantum-links):** bring items from the network on another map.

The network also has [weak points](docs/guide/dangers.md): it needs power, gives off heat, and attracts thieves and mechanoids. Every danger can be turned off in the mod settings.

![The network window](docs/images/network-window.png)

## Requirements

- RimWorld 1.7
- [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077) 3 or later

No DLC is required. The mod has been tested with Royalty and Ideology, but not with Biotech, Anomaly or Odyssey.

## Documentation

| For players | |
|---|---|
| [Player guide](docs/guide/README.md) | Overview and how it works |
| [Getting started](docs/guide/getting-started.md) | Your first network, step by step |
| [Storage](docs/guide/storage.md) | Racks, cells, terminals, reserves, food, trade, wireless |
| [Crafting and automation](docs/guide/automation.md) | Workbenches, machines, orders, drones, quantum links |
| [Dangers and settings](docs/guide/dangers.md) | What can go wrong, and how to turn it off |
| [Reference tables](docs/guide/reference.md) | Costs, power, capacity and research |
| [Problems and questions](docs/guide/faq.md) | Help, other mods and saves |

| For developers | |
|---|---|
| [Changelog](CHANGELOG.md) | What changed in each version |
| [Design plan](docs/DESIGN.md) | How it works inside, and why |
| [Releasing](docs/RELEASING.md) | How to upload to the Steam Workshop |

## Planned

- **Hauler mechs** that do the drones' work, if you have Biotech.

## Building

You need the .NET SDK, version 10 or later.

```bash
./package.sh
```

This puts a clean copy of the mod in `dist/NetworkedStockpiles`. Copy or link that folder into RimWorld's `Mods` folder.

On macOS, `dev/run-spike.sh` plays automated tests in separate, headless copies of RimWorld. `python3 dev/art/draw.py` draws every texture.

## Problems and ideas

Please [open an issue](https://github.com/esaiaswestberg/networked-stockpiles/issues). Check [Problems and questions](docs/guide/faq.md) first.

## Licence

[MIT](LICENSE)

---

This is an unofficial mod, not affiliated with Ludeon Studios or the Applied Energistics 2 team.
