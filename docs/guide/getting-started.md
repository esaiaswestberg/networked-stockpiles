# Getting started

[Back to the guide](README.md)

This page takes you from nothing to a working network.

## What you need

- **Research:** *Networked storage*, in the **Networked storage** research tab. It needs *Microelectronics* and a hi-tech research bench. To make storage cells you also need a machining table, which needs *Machining*.
- **People:** a builder with Construction 6 for the controller, and a crafter with Crafting 4 for the first cells.
- **Power:** 400 W for the smallest network.

| Part | Steel | Components | Gold | Power |
|---|---:|---:|---:|---:|
| Network controller | 150 | 8 | 10 | 250 W |
| Storage rack | 100 | 4 | | 50 W |
| Network terminal | 100 | 4 | | 50 W |
| Basic storage cell | 30 | 2 | | 50 W |
| **Total** | **380** | **18** | **10** | **400 W** |

Data cable costs 1 steel per tile.

## Build it

1. **Place the parts.** Open the **Storage network** build menu. Place a controller, a rack and a terminal. If they touch along an edge, they are already joined. If not, connect them with data cable, which can run under walls.
2. **Give every part power.** Run power conduit to each one.
3. **Make a storage cell** at a machining table, with the bill *Make basic storage cell*.
4. **Install the cell.** Select the rack, click **Install cell** and pick the cell. A colonist who does hauling carries it over.
5. **Watch it fill.** Haulers now bring items to the terminal, and they appear in the resource list as usual.

> **Tip:** put the terminal where your colonists walk, and the racks somewhere safe. Nobody has to reach the racks except to install cells and make repairs.

## Check that it works

Select the terminal. It should say **Connected racks: 1** or more. Click **Open network** to see everything stored.

If not, look at the message on the part you selected:

| Message | What to do |
|---|---|
| Locked: no working network controller | Connect a controller, or give it power |
| Locked: no working terminal or bench link | Connect a terminal, or give it power |
| Connected racks: 0 | Check the data cable, and the rack's power |

There is more help in [Problems and questions](faq.md).

## What next?

1. **Add cells before racks.** A rack has room for four, and a second cell is much cheaper than a second rack.
2. **Add a second terminal** once colonists start to queue, or near a distant part of the base.
3. **Set a reserve** for things you must not run out of, such as components. See [Reserves and warnings](storage.md#reserves-and-warnings).
4. **Research linked workbenches.** Crafters then stop walking for ingredients. It also opens the way to wireless and automation.
5. **Keep some food outside the network** until your power is reliable. A blackout locks everything inside.
