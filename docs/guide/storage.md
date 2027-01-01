# Storage

[Back to the guide](README.md)

- [Connecting the parts](#connecting-the-parts)
- [Racks and cells](#racks-and-cells)
- [Terminals](#terminals)
- [The network window](#the-network-window)
- [Reserves and warnings](#reserves-and-warnings)
- [Filters and priorities](#filters-and-priorities)
- [Food and rot](#food-and-rot)
- [Trade and caravans](#trade-and-caravans)
- [Wireless relays](#wireless-relays)

## Connecting the parts

Parts join when they touch along an edge, or when data cable connects them. Corners don't count. Cable can run under walls and furniture.

Each network uses **one controller**. If you connect a second one, it stays idle as a spare and takes over if the first stops working. It keeps a copy of your reserves and warnings. The game shows an alert about two controllers, which is harmless if you meant it. A spare still uses power.

## Racks and cells

A rack has four slots for storage cells. Mix them as you like.

| Cell | Stacks | Power | Best for |
|---|---:|---:|---|
| Basic | 10 | 50 W | Getting started |
| Advanced | 30 | 100 W | Most storage |
| Stasis | 10 | 250 W | Food that must not rot |
| Spacer | 80 | 200 W | Very large stores, at the lowest power per stack |

A rack with four spacer cells holds 320 stacks on a single tile.

- **Install cell** and **Remove cell** are on the rack. A colonist who does hauling does the work.
- **A cell keeps its items when you take it out.** You can move it to another rack with everything in it. The items can't be used until the cell is installed again.
- A full cell weighs 2 kg plus everything in it. It can't be sold, and it can't be stored inside another cell.
- Taking a rack down is safe: the cells drop with their contents. If a rack is **destroyed**, you lose about half of every stack.

Almost any item can be stored, including corpses, art, weapons and unique items. Stored items count towards colony wealth, as they would on a shelf.

## Terminals

Colonists walk to the nearest terminal they can reach, and use it for nearly everything:

- hauling, crafting, building, refuelling and repairs
- eating, packing meals, feeding patients and prisoners, medicine
- drugs, beer, books and other recreation
- choosing clothes, loading caravans and transport pods, supplying mortars

Slaves can use terminals too. Prisoners can use one inside their cell, so only put a terminal there if they may help themselves to stored meals. Animals can't use terminals, so keep hay and kibble outside.

The racks themselves can be completely walled in.

Some items are used by right-clicking them on the map, such as techprints. **Bring out** those first with the network window.

## The network window

Select a controller, terminal, machine or crafting processor and click **Open network**.

![The network window, with a list of items on the left and the selected item on the right](../images/network-window.png)

- **Find items** with the search box or by category. Click a column title to sort.
- **Bring out** puts items on the floor beside a terminal, one stack a second. Your colonists leave them alone for a day, so they aren't put straight back.
- **Choose item...** picks one particular thing, such as your best rifle.
- **Bring out at terminal** chooses which terminal is used. An arrow on the map points to it.
- **Stock history** shows up to 30 days, recorded four times a day.
- The bar at the bottom shows how full the network is, its power use and its hottest part.

## Reserves and warnings

Select an item in the network window to set these. 0 turns them off.

**Reserve** is how many to leave in the network. Crafting, building, refuelling, machines, drones and jobs from other mods stop there, and a quantum link doesn't send them away. Eating, medical care and your own direct orders ignore the reserve, so it never stops anyone from being treated.

**Warn below** shows an alert when there are fewer than this. Set it *higher* than the reserve, because work stops exactly at the reserve.

> **Example:** with a reserve of 20 components and a warning at 40, you hear about it while there is still time to buy more, and 20 are always left for repairs.

## Filters and priorities

Both racks and terminals have the normal **Storage** tab.

- **A rack's filter** decides what is kept in that rack.
- **A terminal's filter** decides what colonists bring to that terminal.
- **Priority** works as it does for stockpiles. New items go to the rack with the highest priority that has room. Racks and terminals start at *Important*, so they empty your normal stockpiles.

To keep something in an ordinary stockpile, raise that stockpile above the racks, or turn the item off in the terminals' and racks' filters.

## Food and rot

A rack is **not a freezer**. Food in normal cells rots according to the temperature around the rack, so a rack in a freezer room works like a shelf there.

**Stasis cells** stop rot completely while the rack has power. Each holds 10 stacks, and the rack moves food into them first. When the power fails, food starts to rot again.

## Trade and caravans

- **Visiting traders** can buy from the network, and stored silver pays them. You need a working terminal that the traders can reach.
- **Trade ships** work too. You need one powered orbital trade beacon anywhere on the map, and it covers the whole network.
- **Caravans and transport pods** are loaded from the terminals.

## Wireless relays

Two relays join networks without cable if both have power, stand within about 25 tiles of each other and use the same **channel**. More relays can form a chain. Walls don't matter.

There are six channels. Use different ones to keep two networks apart.

If a relay loses power, the two sides become separate networks. A side without a controller is locked until the relay is back.
