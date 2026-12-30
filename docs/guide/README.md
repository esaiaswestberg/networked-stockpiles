# Player guide

Networked Stockpiles replaces rows of shelves with a few compact racks. Your colonists store and collect everything at a terminal, and later the network can craft, deliver and even reach other maps.

**New to the mod?** Start with [Getting started](getting-started.md). It takes you from research to a working network.

| Page | What it covers |
|---|---|
| [Getting started](getting-started.md) | Your first network, step by step |
| [Storage](storage.md) | Racks, cells, terminals, the network window, reserves, food, trade and wireless |
| [Crafting and automation](automation.md) | Linked workbenches, machines, crafting orders, drones and quantum links |
| [Dangers and settings](dangers.md) | Power loss, heat, raiders, faults, mechanoids, and how to turn each one off |
| [Reference tables](reference.md) | Every cost, power use, capacity and research project |
| [Problems and questions](faq.md) | What to check when something doesn't work, other mods, and saves |

## How it works

```mermaid
flowchart LR
    P[Colonists] <-->|store and collect| T[Terminal]
    T <--> N((Data network))
    C[Controller] -->|runs| N
    N <--> R[Rack with storage cells]
    N <--> B[Bench link and workbench]
    N <--> M[Automated machines]
    N <--> D[Drone dock]
    N <--> Q[Quantum link to another map]
```

Four things make a network:

1. **A controller** runs it. Without one, everything is locked but safe.
2. **A rack** holds up to four **storage cells**. The cells decide how much fits.
3. **A terminal** is where colonists put items in and take them out.
4. **A connection.** Parts that stand side by side are joined. Use **data cable** for everything else.

Every part also needs **power**, from normal power conduit. Data cable carries no power.

## Words used in this guide

- **Stack:** one pile of an item, up to its normal limit. 75 steel is one stack, and so is one rifle.
- **Network:** all the parts joined by cable, by standing side by side, or by wireless relays.
- **Reserve:** an amount that work leaves in the network.
