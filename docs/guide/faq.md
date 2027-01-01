# Problems and questions

[Back to the guide](README.md)

Select the part that isn't working first. The text at the bottom left often names the problem.

## Something doesn't work

### Colonists don't bring items to the network

1. Does the rack have a cell with free space? The rack shows **Stacks stored**.
2. Do the controller, rack and terminal all have power?
3. Does the terminal say **Connected racks** with a number above 0?
4. Is the item allowed in the **Storage** tab of both the terminal and a rack?
5. Is it in a stockpile with the same or a higher priority? Then it stays there.
6. Is it forbidden, or was it brought out within the last day?
7. Can a hauler reach the terminal, and is it inside their allowed area?

### Nobody installs a storage cell

Someone must have **Hauling** turned on, and must be able to walk up to the rack. The cell must not be forbidden. If the racks are walled in, open a wall first.

### Everything is locked

The network has no working controller, or no working terminal or bench link. Check the power first, then the cable. A solar flare also locks it.

### A bill says ingredients are missing, but the network has them

A [reserve](storage.md#reserves-and-warnings) may be holding them back. Also check the bill's ingredient filter, and that the crafter can reach a terminal or the bench has a link.

### Another mod says materials are missing, but the network has them

1. Is **Other mods can use stored items** turned on in the [mod settings](dangers.md#mod-settings)?
2. Is a [reserve](storage.md#reserves-and-warnings) holding them back?
3. Can the colonist reach a terminal?

If all of that is fine, the other mod looks for items in a way that this mod can't add to. Bring the materials out to a stockpile, and please report which mod it is.

### A machine does nothing

Select it and read the message:

| Message | What to do |
|---|---|
| No work to do | Add a bill, or the target amount is already reached |
| Not enough ingredients in the network | Add ingredients, or lower a reserve |
| Needs a quality module | [Install one](automation.md#quality-modules) |
| Too difficult for a machine | Make it at a workbench |
| Waiting for room in the network | Add storage cells |
| Not working | Check its power, and whether it has broken down |

### Items I bring out are taken back

They are left alone for one day. After that, forbid them or keep them in a stockpile with a higher priority than the racks.

### Food rots in the rack

Only stasis cells stop rot, and only with power. See [Food and rot](storage.md#food-and-rot).

### Colonists queue at the terminal

Build another one. They don't have to be close to the racks.

## Questions

### Do I need any DLC?

No. The mod needs only RimWorld 1.7 and [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077). It has been tested with Royalty and Ideology. It has not been tested with Biotech, Anomaly or Odyssey, so please report problems with those.

### Can I add it to an existing save?

Yes. Research it as usual.

### Can I remove it from a save?

This has not been tested, so make a backup first. Then bring everything out, take down all the mod's buildings, get rid of its cells and modules, and save before you turn the mod off. Anything still stored in the network is lost with it. Expect some errors the first time the save loads without the mod.

### Which mods does it work with?

These were tested together with it: Pick Up And Haul, Common Sense, Smart Medicine, Food Alert, a stack size mod and MendAndRecycle. Recipes that other mods add to the normal workbenches also work in the machines.

Jobs from other mods can usually take materials from the network too, such as the generator upgrades in Powered Further. It works when the mod looks for one specific kind of item. A mod that searches in its own way may only see what lies on the map.

Other mods that change storage or hauling may conflict. If you find one, please report it.

### Does it slow the game down?

In tests with 1,000 stacks and 12 busy colonists, it took between 0.9 and 1.3 times as long per tick as an ordinary stockpile with the same items.

### Can I use several separate networks?

Yes. Don't connect them, give each its own controller, and use different channels if you have relays.

### How do I spawn the mod's items in development mode?

They are listed by internal name. Search for `NS_`, for example `NS_CellBasic`.

## Report a problem

Open an issue on [GitHub](https://github.com/esaiaswestberg/networked-stockpiles/issues). Please include what you did, what happened, your mod list, and any red text from the log.
