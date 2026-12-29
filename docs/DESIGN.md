# Networked Stockpiles: design plan

A RimWorld 1.7 mod inspired by Applied Energistics 2. A colony starts with compact, searchable, networked storage. Further research links workbenches to it, then automates crafting, then adds delivery drones.

Items marked **(proposed)** are suggestions that have not been explicitly agreed. All numbers are starting points for playtesting.

## 1. Design principles

- Storage comes first. Automation is earned late in the game.
- Pawns stay useful: they carry, install, repair and craft high-quality items.
- The network is powerful but vulnerable to power loss, heat, fire and raids.
- Use familiar RimWorld ideas: bills, storage filters, priorities, research and power.
- The mod works without any DLC.

## 2. Player progression

| Stage | What the player gains | How items move |
|---|---|---|
| 1. Networked storage | Controller, cables, racks, cells, terminals | Pawns walk to terminals |
| 2. Linked workbenches | Benches draw from and return to the network | Pawns craft, but don't haul for the bench |
| 3. Wireless | Relays connect devices without cable | As above |
| 4. Automated machines | Machines run bills without a pawn | Directly through the network |
| 5. Crafting planner | Multi-step orders, including sub-components | Directly through the network |
| 6. Delivery | Drones, plus mechs with Biotech | Drones carry items to and from the network |
| 7. Quantum link | Networks joined across maps | Directly between maps |

## 3. Network

- Every network needs exactly one controller. A second one on the same network causes a conflict warning, and the newer one stays inactive **(proposed)**.
- Data cable is separate from power conduit and can run under walls. Wireless relays come later.
- Growth is limited by power, storage capacity and heat. There are no channels.
- Without power, all contents are locked but safe.

### Heat and fire

Controllers, racks and automated machines produce heat. Hot devices take damage and can catch fire. An alert appears well before damage begins **(proposed)**. Stored items are lost only if the rack is destroyed.

## 4. Storage

- Racks hold storage cells. Pawns install, remove and swap cells.
- Capacity is measured in stacks, using each item's own stack limit.
- Cells keep their contents when removed. They can be carried, moved to another rack or stolen.
- Filters and priorities can be set per rack or cell.
- Corpses and unique items can be stored. Living pawns and animals cannot.
- When a rack is destroyed, some of its items drop damaged and the rest are lost. Proposed survival rate: 50%.
- Stored items count at full value towards colony wealth.

| Cell **(proposed)** | Stacks | Notes |
|---|---|---|
| Basic | 10 | First research |
| Advanced | 30 | Needs plasteel |
| Spacer | 80 | Needs advanced components |
| Stasis | 10 | Stops rot, with high power draw |

**Rot:** perishables rot in normal cells at the normal room-temperature rate, wherever the rack is **(proposed)**. Stasis cells stop rot while powered. This keeps a freezer from replacing stasis cells.

## 5. Terminals and interface

Each transfer takes a short work time, so busy colonies need several terminals. Bulk deposits must be supported for Pick Up And Haul.

The main interface provides:

- a searchable, sortable item browser with categories and amounts
- orders to eject items at a chosen terminal, and minimum reserves
- filters and priorities
- stock history, low-stock alerts, and capacity, power and heat status

If the network has a powered terminal, its contents can be traded with visitors and orbital traders.

## 6. Crafting

**Linked workbenches:** ingredients come from the network and products return to it. A pawn still does the work, with normal skill and quality. Unlinked benches can still use items that pawns fetch from terminals.

**Automated machines:**

- auto-kitchen
- auto-smelter and stonecutter
- auto-fabricator
- auto-tailor and drug lab

They use normal bills with "keep X in stock" targets that count the whole network. They have high power draw, produce heat, and need components and pawn repairs.

**Quality** is capped by a module installed in the machine. Proposed: basic up to normal, advanced up to good. Masterwork and legendary items always need a pawn.

**Crafting planner:** a late crafting processor accepts an order for a final item, plans the sub-components and assigns work across machines. It must report missing ingredients and detect recipe loops.

## 7. Delivery and multiple maps

- Drones are based at a dock, need charging, and only move items to and from the network.
- With Biotech, a hauler mech does the same job under a mechanitor. This needs Biotech installed to test.
- The quantum link is an expensive endgame pair of buildings that joins networks on different maps.

## 8. Threats

| Threat | Effect |
|---|---|
| Solar flare | Network shuts down and contents are locked |
| EMP | Devices that are hit are disabled for a time |
| Raiders | Some target racks or steal filled cells |
| Network incidents | Data corruption, runaway machine, hacking attempt |
| Mechanoid interest | Heavy automation raises the chance of mechanoid attention |

Each threat has its own toggle in mod settings.

## 9. Research

The mod has its own tab. All projects sit after Microelectronics. **(Proposed list)**

1. Networked storage
2. Advanced cells
3. Stasis cells
4. Linked workbenches
5. Wireless relays
6. Spacer cells
7. Automated refining (smelter and stonecutter)
8. Automated kitchen
9. Automated fabrication and tailoring
10. Crafting planner
11. Delivery drones
12. Quantum link

**ResearchPal:** the source of the installed fork, "ResearchPal 1.6 - Temp", never reads research tabs. It builds one tree from tech levels and prerequisites, and raises a project's tech level if a prerequisite's is higher. Every project therefore needs a correct `techLevel` and explicit `prerequisites`. The fork declares support for 1.6 only, so it still needs testing on 1.7.

## 10. Mod settings

Capacity, power use, heat and fire, survival rate on destruction, and a toggle for each threat.

## 11. Technical approach

### Platform

- RimWorld 1.7 only. The local install is 1.7.5041.
- 1.7 replaced Unity with the Waylith engine. New C# mods target `net10.0` and reference `Assembly-CSharp.dll`, `UnityStubs.dll` and `Waylith.dll`. All three are in the game's `Contents/MacOS` folder on this Mac.
- The installed .NET SDK is 11.0.101. Building for `net10.0` with it has not been tried yet.
- Harmony 3 is required. Version 3.0.5 is installed. Call `PatchAll` with an explicit assembly, because the version without arguments is deprecated.

### Storage model

Keep every stored item as a real `Thing` inside a container owned by its cell, but not spawned on the map. "Digitised" is then how it looks to the player. This preserves quality, hit points, rot, art, materials and data added by other mods, which plain "item type and count" records would lose.

Each network keeps an index by item type, so searches and counts don't scan every cell.

### Main risk: making the game see stored items

Much of RimWorld searches for items that are physically on the map. These systems must each be checked against the 1.7 code, then patched only where needed:

- bill ingredient search and "do until you have X" counts
- resource readout
- colony wealth, avoiding double counting
- trading
- eating, medicine, drug and outfit searches
- construction and refuelling deliveries
- hauling, reservations and forbidden items
- caravan and transport pod loading

One shared "network item provider" should serve all of them, so rules for power, reserves and access are written once.

### Mod compatibility

| Mod | What to test |
|---|---|
| ResearchPal | Tree layout and prerequisites |
| Pick Up And Haul | Bulk deposits at terminals |
| Common Sense | Ingredient gathering at linked benches |
| Smart Medicine, Food Alert | Medicine and food inside the network are found |
| Stack XXL | Capacity with larger stack limits |
| MendAndRecycle | Mending bills find stored items |

### Artwork

All final textures are generated from code as clean vector-style art in RimWorld's look, and exported to PNG. The generator scripts live in the repository.

## 12. Milestones

**0. Technical spike.** Build an empty mod that loads in 1.7. Add one container building, and prove that a pawn can deposit an item, that a bill can use it, and that it survives save and load. Revisit the storage model if this fails.

**1. First playable version.** Research projects 1 to 4, controller, cable, racks, all four listed features of the interface, terminals, linked workbenches, trading, wealth, power loss, heat and fire, solar flares, EMP, settings and compatibility tests. Spacer cells wait for milestone 2.

**2. Wireless and threats.** Relays, spacer cells, raider behaviour and network incidents.

**3. Automation.** The four machine types, quality modules, maintenance and mechanoid interest.

**4. Crafting planner.**

**5. Delivery.** Drones, then Biotech mechs.

**6. Quantum link.**

Each milestone should be playable, and saves from the previous one should still load.

## 13. Release

Steam Workshop, with public source under a permissive licence. MIT is proposed.

## 14. Still to decide

- Whether normal cells should ignore room temperature for rot, as proposed in section 4.
- Package ID and author name. The package ID should not change after release.
- Licence.
- How this mod should differ from existing storage mods. A web search found one called Matter Network that also has a controller, disk drives and interfaces, but its details have not been checked.

## Sources

- [RimWorld 1.7 mod updates](https://rimworldwiki.com/wiki/Modding_Tutorials/RimWorld_1.7_Mod_Updates)
- [RimWorld version 1.7](https://rimworldwiki.com/wiki/Version_1.7)
