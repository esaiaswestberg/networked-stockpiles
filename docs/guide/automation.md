# Crafting and automation

[Back to the guide](README.md)

- [Linked workbenches](#linked-workbenches)
- [Automated machines](#automated-machines)
- [Quality modules](#quality-modules)
- [Crafting orders](#crafting-orders)
- [Delivery drones](#delivery-drones)
- [Quantum links](#quantum-links)

## Linked workbenches

Place a **bench link** so that it touches the side of a workbench, and connect it to the network. The crafter then gets ingredients at the bench, and finished products go straight into the racks. One link can serve several benches that touch it.

- The colonist still does the work, with normal skill and quality. This is the only way to get excellent, masterwork and legendary items.
- Select the link to see which benches it is connected to.
- Products go to the racks when the bill says *Take to best stockpile*. With *Drop on floor* they stay at the bench.
- If the racks are full, products are left at the bench.

Benches without a link still work. Colonists then fetch ingredients from a terminal.

## Automated machines

Machines run normal bills day and night without a colonist. They take ingredients from the network and put products back into it, so they need no terminal of their own.

| Machine | Does the work of | Power |
|---|---|---:|
| Auto-refinery | Electric smelter, stonecutter's table | 1200 W |
| Auto-kitchen | Electric stove | 700 W |
| Auto-fabricator | Electric smithy, machining table, fabrication bench | 1500 W |
| Auto-tailor | Electric tailoring bench | 700 W |
| Auto-lab | Drug lab | 700 W |

![The bills of an auto-kitchen](../images/machine-bills.png)

- Open the **Bills** tab and add bills as you would at a workbench. *Do until you have X* counts what is in the network.
- Recipes that other mods add to those benches work too.
- A machine works at the speed of an average colonist. With nothing to do, it uses a tenth of its power.
- Food that spoils soonest is used first, and meals from a machine never cause food poisoning.
- Butchering, taking mechanoids apart and mechanitor recipes still need a colonist.
- After about 15 days of work, a machine breaks down. A colonist repairs it with a component.

> **Careful:** once three machines have worked within the last five days, they can attract [mechanoid raids](dangers.md#mechanoids).

## Quality modules

| | Works like skill | Best quality |
|---|---:|---|
| Without a module | 6 | Normal |
| With a module | 14 | Good |

Some recipes need more than skill 6. Making components is one of them. The machine then says **Needs a quality module**.

Make a module at a fabrication bench, then turn on **Use quality module** on the machine. A colonist who does hauling installs it. Turn it off to get the module back.

## Crafting orders

A **crafting processor** takes an order for a finished item and has your machines make every part on the way.

![The order window, with a list of items, the steps, and current orders](../images/order-window.png)

1. Connect a processor to a network with at least one machine.
2. Click **Order crafting**, choose an item and an amount, and a material if it has one.
3. Check the steps. Anything missing is shown in red.
4. Click **Order**. You can order before everything is there, and the machines wait for the rest.

Good to know:

- You only see items that your machines can make. If something is missing from the list, you may need another machine or a quality module.
- Orders come before a machine's own bills.
- Orders respect your reserves.
- An alert appears when an order is stuck because something is missing.
- Cancel an order with the bin beside it. Ingredients in use go back to the network.
- Colonists at workbenches don't take part in orders.

## Delivery drones

A **drone dock** is home to two drones. They have two jobs, and you can switch each off on the dock:

- **Collect items:** bring loose items to the network.
- **Deliver materials:** take materials from the network to construction sites. Your builders still do the building.

A drone carries up to 25 kg. It flies over furniture and water and opens doors, but can't pass through walls. It returns to the dock to charge.

Drones ignore forbidden items, items a colonist is already fetching, and anything that belongs in a stockpile with a higher priority than the racks.

If a drone is destroyed, it drops its cargo. The dock builds a new one in six hours from 40 steel and 2 components in the network. If the dock is destroyed or taken down, any drones in the air are lost.

## Quantum links

A pair of **quantum links** moves items between networks on two different maps.

1. Build a complete network on each map, with its own controller, racks and power. Add a quantum link to each.
2. Select one link, click **Connect link** and choose the other.
3. On the map that should *receive* items, click **Items from the other side**.
4. Set the amounts:
   - **Keep here:** the link brings more whenever this side has fewer.
   - **Bring once:** a single delivery.

The link moves one stack a second. The two networks stay separate, so colonists only see what is on their own map. The other side never gives up what it keeps for itself or holds in reserve.

Each link has one partner and uses 1500 W.
