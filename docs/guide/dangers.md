# Dangers and settings

[Back to the guide](README.md)

Storing everything in one place is powerful, but it has weak points. You can [turn each danger off](#mod-settings).

| Danger | What happens | How to prepare |
|---|---|---|
| No power | Everything is locked but safe | Batteries, and some food and medicine outside |
| Solar flare | Same as no power, until it ends | Same |
| Heat | Damage, then fire | Cooling or open space |
| EMP | Parts that are hit stop for a time | Keep EMP grenades and mortar shells away |
| Raiders | Steal a full cell | Wall the racks in |
| Faults | One part misbehaves | A colonist who does construction |
| Mechanoids | Extra raids if you use many machines | Defences, or fewer than three machines |

## No power

If the controller, the rack or every terminal is off, colonists can't get at the items. Nothing is lost, but food in stasis cells starts to rot again.

Put the network on batteries, and keep a small stockpile of meals and medicine outside.

## Heat and fire

All network parts give off heat. The more power a part uses, the hotter it runs, so a sealed room with full racks or machines needs cooling.

| Temperature | Effect |
|---|---|
| 45 °C | An alert appears |
| 60 °C | Parts take damage |
| 80 °C | Parts can catch fire |

If a rack is destroyed, about half of every stack is lost, the rest is damaged, and each cell has an even chance to survive, empty.

## Raiders

Raiders who turn to stealing look for the most valuable cell in your racks and carry it off with everything inside. A message tells you when it happens. Stop the thief, and the cell drops with its contents.

Raiders have to walk up to a rack to rob it. Since your colonists only need the terminal, you can wall the racks in completely.

## Network faults

Once a network holds 20 stacks, something can go wrong now and then. A letter tells you which part it is.

| Fault | Effect |
|---|---|
| Data corruption | One rack is locked. Its items are safe |
| Network hacked | The controller is locked. A spare controller takes over |
| Runaway terminal | The terminal keeps dropping items on the floor. Switching it off stops it |

A colonist who does construction work fixes the part, and must be able to walk up to it. Otherwise it recovers by itself after two days.

> If your racks are walled in, a corrupted rack can't be reached. Wait two days, or open a wall.

## Mechanoids

Once at least three automated machines have worked within the last five days, mechanoid raids can come because of them. More machines make that likelier. The game's usual rules for mechanoid raids still apply.

## Mod settings

Open **Options → Mod settings → Networked Stockpiles**. Changes apply at once, also to what you have already built.

![The mod settings](../images/settings.png)

| Setting | Range | Normal |
|---|---|---|
| Cell capacity | 50% to 400% | 100% |
| Power use | 0% to 300% | 100% |
| Heat | 0% to 300% | 100% |
| Items saved from a destroyed rack | 0% to 100% | 50% |

Below these are switches for heat damage, fire, EMP, solar flares, cell theft, network faults and mechanoid interest.

**Other mods can use stored items** is also on normally. Turn it off if jobs from another mod misbehave with the network.

Lowering the capacity never deletes anything. Cells that are too full just take no more items.

**For a relaxed game,** set heat to 0% and turn all the switches off. The network then only needs power.
