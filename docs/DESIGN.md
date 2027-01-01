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

- Every network needs exactly one controller. A second one on the same network causes a warning, and the newer one stays inactive. It takes over if the older one stops working.
- Data cable is separate from power conduit and can run under walls. Parts that stand side by side are joined without cable. Each part needs its own power.
- Wireless relays join networks without cable. Every powered relay within 24.9 cells on the same channel is connected, and relays can form a chain. Six channels keep networks apart. Without power or during an EMP the link is gone, and a side without a controller is locked.
- Growth is limited by power, storage capacity and heat. There are no channels.
- Without power, all contents are locked but safe.

### Heat and fire

Controllers, racks and automated machines produce heat. Heat follows power use, so racks with more cells give off more. An alert appears when a device's surroundings reach 45 °C, damage starts at 60 °C, and fires can start at 80 °C **(proposed)**. Stored items are lost only if the rack is destroyed.

## 4. Storage

- Racks hold up to four storage cells. The player chooses cells to install and remove on the rack, and haulers do the work.
- Capacity is measured in stacks, using each item's own stack limit.
- Cells keep their contents when removed. They can be carried, moved to another rack or stolen. A filled cell weighs as much as its contents, can't be sold, and can't be stored inside another cell.
- Filters and priorities can be set per rack or cell.
- Corpses and unique items can be stored. Living pawns and animals cannot.
- When a rack is destroyed, part of every stack drops damaged and the rest is lost. Proposed survival rate: 50%. Each cell has the same chance to survive, empty.
- Stored items count at full value towards colony wealth.

| Cell | Stacks | Power | Notes |
|---|---|---|---|
| Basic | 10 | 50 W | First research |
| Advanced | 30 | 100 W | Needs plasteel |
| Stasis | 10 | 250 W | Stops rot while the rack has power. Food moves into it first. Needs uranium |
| Spacer | 80 | 200 W | Needs advanced components and a fabrication bench |

**Rot:** perishables rot in normal cells at the normal room-temperature rate, wherever the rack is **(proposed)**. Stasis cells stop rot while powered. This keeps a freezer from replacing stasis cells.

## 5. Terminals and interface

Each transfer takes a short work time, so busy colonies need several terminals. Bulk deposits must be supported for Pick Up And Haul.

The main interface provides:

- a searchable, sortable item browser with categories and amounts
- orders to eject items at a chosen terminal, and minimum reserves
- filters and priorities
- stock history, low-stock alerts, and capacity, power and heat status

The reserve applies to crafting, building and refuelling. Eating, medical care and direct orders ignore it. The low-stock warning is a separate number, because work stops exactly at the reserve. Limits belong to the network's controller, and a spare controller keeps a copy. Items the player brings out are left alone by the network for a day.

If the network has a powered terminal, its contents can be traded with visitors and orbital traders.

## 6. Crafting

**Linked workbenches:** a bench link right beside a bench connects it to the network. Ingredients come from the network and products return to it. A stockpile that the player prefers over the racks still gets the products. A pawn still does the work, with normal skill and quality. Unlinked benches can still use items that pawns fetch from terminals.

**Automated machines:**

| Machine | Recipes from | Power |
|---|---|---|
| Auto-refinery | electric smelter, stonecutter's table | 1200 W |
| Auto-kitchen | electric stove | 700 W |
| Auto-fabricator | electric smithy, machining table, fabrication bench | 1500 W |
| Auto-tailor | electric tailoring bench | 700 W |
| Auto-lab | drug lab | 700 W |

- They read their recipes from those benches, so recipes that other mods add work too. Butchering, shredding mechanoids and recipes for mechanitors still need a pawn.
- They use normal bills, and "do until you have X" counts the whole network. Reserves are respected, and food that spoils first is used first.
- They work at the speed of an average colonist, day and night, and use a tenth of their power when they have nothing to do. Food from a machine never causes food poisoning.
- If the racks are full, the machine keeps its product and waits. A cancelled bill gives the ingredients back.
- Every 15 days of work, on average, a machine breaks down and needs a component and a pawn.

**Quality** is capped by a module that a hauler installs in the machine. Without one, a machine works like a pawn with skill 6 and makes things up to normal quality. With one it has skill 14 and makes things up to good. Masterwork and legendary items always need a pawn.

**Crafting planner:** the player orders a final item at a crafting processor (400 W). It works out every part that is needed, and gives the steps to the machines on its network.

- The order window shows the steps and what is missing before anything is ordered. An order can wait for missing items, and an alert says so.
- The plan is made anew from the current stock each time a machine asks for work. Nothing breaks if a colonist takes a part in the meantime.
- Orders come before a machine's own bills. They respect reserves, and two orders don't count on the same items.
- Recipes that go in circles are found and reported. A plan covers at most 500 rounds of a recipe at once, and larger orders are planned in parts.
- Colonists' workbenches take no part in orders.

## 7. Delivery and multiple maps

- A drone dock (400 W) is home to two drones. They bring loose items to the network, and materials from it to construction sites. Either can be switched off.
- A drone carries up to 25 kg, flies over furniture and water, uses doors, and can't get through walls. It only sets off if its charge is enough to get back.
- Drones respect reserves, forbidden items, items that colonists have claimed, and stockpiles with a higher priority. They leave what the player brought out.
- An EMP stops a drone for a time. A destroyed drone drops its cargo, and the dock builds a new one from 40 steel and 2 components in the network. If the dock is lost, so are its drones.
- With Biotech, a hauler mech does the same job under a mechanitor. This needs Biotech installed to test.
- Quantum links (1500 W each) work in pairs on different maps. The player chooses the partner.
- The game keeps jobs and reservations per map, so the two networks stay separate. Merged racks would let colonists claim items they can't reach. Instead, the link moves items, one stack a second.
- Each side has two numbers per item: how many to keep here, and how many to bring once. A link never takes what the other side keeps for itself or holds in reserve.

## 8. Threats

| Threat | Effect |
|---|---|
| Solar flare | Network shuts down and contents are locked |
| EMP | Devices that are hit are disabled for a time |
| Raiders | Raiders who turn to stealing take the most valuable cell from a rack, with everything in it. If they are stopped, they drop it. Walls keep them out |
| Network faults | Only in networks with at least 20 stacks. **Data corruption** locks one rack, **a hacker** locks the controller unless there is a spare, and **a runaway terminal** keeps dropping items on the floor. A colonist who does construction work fixes the device, or it passes after two days |
| Mechanoid interest | Once three machines have worked in the last five days, mechanoid raids can come because of them. More machines make that likelier. The game's own limits still apply, such as no mechanoids before day 45 |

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
- The installed .NET SDK is 11.0.101. It builds for `net10.0` without problems.
- Harmony 3 is required. Version 3.0.5 is installed. Call `PatchAll` with an explicit assembly, because the version without arguments is deprecated.

### Storage model

Keep every stored item as a real `Thing` inside a container owned by its cell, but not spawned on the map. "Digitised" is then how it looks to the player. This preserves quality, hit points, rot, art, materials and data added by other mods, which plain "item type and count" records would lose.

Each network keeps an index by item type, so searches and counts don't scan every cell.

### Making the game see stored items

The spike confirmed the storage model. RimWorld already supports containers that act as "haul sources", such as bookcases and outfit stands. A rack that implements `IHaulSource`, `IHaulDestination` and `IHaulEnroute` gets much of the behaviour without patches.

| System | Result |
|---|---|
| Hauling items in | Works without patches |
| Bills taking ingredients | Works without patches at a rack. Terminals needed the patches described below |
| Colony wealth | Works without patches, and counts items once |
| Trading with visitors | Works, both selling stored goods and paying with stored silver. Needed two patches: one for racks that are walled in, and one because the game only sells from its own containers |
| Locking without power or a working terminal | Works through the enabled flags on the interfaces |
| Rot in storage | Works without patches, and follows room temperature |
| Save and load | Works, including quality, hit points and rot |
| Resource counts and "do until you have X" | Needed a patch, plus a recount after each delivery |
| Finished products going to storage | Needed a patch, or products are dropped on the floor and not counted |
| Orbital trading | Works for selling, buying and paying fees. One powered trade beacon anywhere on the map is enough for the whole network. Needed two patches |
| Dyeing hair and clothes, painting walls and floors | Works through terminals. Needed patches |
| Extra ingredients for biosculpter cycles | Works without its own patch, because it uses the same search as bills |
| Techprints, and other items used by right-clicking them | Bring them out with the network window first |
| Eating, and feeding patients | Works through terminals. Needed a patch to the food search |
| Packing meals to carry | Works through terminals, with the same choices as from a stockpile. Needed patches to the search and the pickup |
| Medicine for tending | Works through terminals. Needed a patch, and a separate one for Smart Medicine |
| Drugs: scheduled, carried, and for addiction | Works through terminals. Needed a patch to each search. Genetic dependency shares the patch but needs the Biotech DLC to test |
| Drug binges | Works through terminals. Without a patch, a colony with all its drugs in racks would never have binges |
| Treats, recreational drugs, drinks with friends, books | Works through terminals. Needed patches |
| Meals and treats at a party | Works through terminals. Needed patches. Only counts if the terminal the guest would use is at the party. Works at concerts too. Other gatherings share the meal search but were not tried |
| Feeding prisoners | Works. Wardens bring stored meals to the cell and feed prisoners in bed. Doctors use stored medicine on them if their care setting allows it. Prisoners use a terminal in their cell, and can't reach one outside it. Needed one patch, so that wardens stop bringing meals to a cell with a working terminal |
| Feeding babies | Only partly tested, because babies need the Biotech DLC. The search for a baby's food finds stored meals, and the job uses pickup steps that work elsewhere |
| Children learning from books | Not tested. Also needs Biotech |
| Several pawns wanting the same meals | A pawn fetching a meal claims the whole stack, as in a stockpile. With a mod that makes huge stacks, others must wait their turn. The caravan window also leaves out a stack while someone is claiming it. A network could avoid this by lending out part of a stack |
| Construction, refuelling, component repairs, brewing | Works through terminals. Needed patches, because these searches never look inside containers |
| Loading caravans and transport pods | Works through terminals. Needed a patch, because the search can't get past the walls around a rack |
| Filters and priorities | Works on racks and terminals. Items move out when a filter or priority changes. Needed a patch to the storage search. New items go to the rack with the highest priority |
| Corpses, art and artifacts | Stored like other items, and art keeps its quality |
| Mortars, reloading, biosculpter pods | Shells, barrels, reload fuel and food are fetched through terminals. Needed patches. A reload can combine stacks from several racks and the floor |
| Gifts, carried medicine, sky lanterns | Works through terminals. Needed a patch to the search |
| Half-made items | Go into racks, and their crafter continues them from there, also after saving and loading. Needed a patch for when the bill was removed and added again |
| Choosing clothes | Works through terminals. The game found stored clothes but could not put them on |
| Map portals | The search finds stored items. Carrying them in is not tested, because no portal exists without Anomaly or Odyssey |
| Slaves | Store items and eat stored meals |
| Losing a rack | Deconstructing it drops the cells with their contents. Destroying it loses about half of every stack, and the rest falls out damaged |
| Controller, cells and cable | Work, also after saving and loading. A rack keeps all items in one container, as the game expects, and each cell remembers which stacks are its own. Taking a cell out stops jobs that were about to fetch its items |
| Linked workbenches | Work without any terminal: cooking, butchering and tailoring. Products are left at the bench if the racks are full. Needed one patch for products |
| Bringing items out, reserves, warnings, history | Work, also after saving and loading. Reserves needed patches to the bill search and to picking items up |
| Heat, fire and EMP | Work. EMP uses the game's own stun part |
| Solar flare | Contents are locked, and usable again afterwards |
| Relays, stolen cells and faults | Work. Channels and faults are saved. Thieves were tried alone, not as part of a large raid |
| Research and building | Hidden until Microelectronics is researched, then built from stored materials |

One consequence for section 4: rot already follows room temperature, so ignoring it for normal cells would take extra code.

### Terminals

Items stay in the racks, and pawns use them from a terminal. The spike proves this with two racks that are completely walled in.

- **Depositing:** the terminal is a normal storage destination that holds nothing itself. It passes each item on to a rack with room, so nothing is counted twice.
- **Collecting:** when a pawn goes to fetch an item stored in a rack, it is sent to the nearest terminal it can use.

The game assumes a pawn must stand next to an item, so these rules had to be moved from the rack to the terminal. Each needed a small patch:

- whether an item can be reached, including by visiting traders
- where the pawn walks to
- a bill's ingredient search radius
- a pawn's allowed area

Food and medicine are found by separate searches that only look at items lying on the map. They now also look in the racks, and compare items by the distance to the terminal. Colonists, slaves and prisoners can use terminals. Animals and mechs cannot, and visitors who are not guests or prisoners of the colony cannot either.

If no terminal can be used, pawns leave the bill alone. If one of several terminals is off, they use another.

An item in a rack never moves to a terminal of the same network, unless another rack there has a higher priority. Without this rule, pawns kept carrying items from the racks back to the same racks.

Known shortcuts in the spike:

- Collecting takes 60 ticks, the same as depositing. A few jobs that walk to their item in an unusual way still collect at once.
- Every job in the table above is proven unless it says otherwise. Psychic ritual offerings (Anomaly), and gene, mech and growth vat supplies (Biotech) have patches, but are untested without those DLC. Blood transfusions and the search for hemogen packs run the game's own code with a stand-in item and operation, because the real ones come with Biotech.
- Jobs from other mods: when the game starts, every method in another mod that calls `GenClosest.ClosestThingReachable` is pointed at our version, which adds the racks (`ModSearches.cs`). It only adds them to searches for one `ThingDef`, because a search for anything that can be hauled would empty the racks. The game's own jobs are listed one by one instead. Mods that use `ListerThings` or `ClosestThing_Global_Reachable` are not covered.
- Some menus and windows first check whether the colony has an item at all, and only look on the map: the build menu, quest monuments, sky lanterns and blood transfusions. `StoredCountPatches.cs` adds what is in racks.

### Automated test

`dev/run-spike.sh` plays twenty-four scenarios, up to five at the same time, in separate headless copies of RimWorld with their own data folders: `storage`, `food`, `leisure` (drugs and joy), `feeding` (prisoners), `build` (construction, fuel, repairs, brewing, losing racks, solar flares), `rules` (filters, priorities, unusual items, slaves), `travel` (trade, concerts, pods, caravans), `supply` (mortars, reloading, biosculpter pods, gifts, carried items, clothes, half-made items), `cells` (controller, crafting and moving cells), `network` (cable, separate networks, stasis), `bench` (linked workbenches), `interface` (item browser, orders, reserves, alerts), `threats` (heat, fire, EMP, mod settings), `extras` (trade ships, dye, biosculpter ingredients), `wireless` (relays, spacer cells), `raids` (stolen cells, network faults), `machines` and `modules` (automated machines), `planner` (orders in several steps), `drones` (the drone dock), `quantum` (two maps), `care` (a sky lantern festival, blood transfusions), `othermods` (a stand-in for another mod's job, and a generator upgrade if Powered Further is listed in `EXTRA_MODS`), and a `control` with vanilla shelves to tell our bugs apart from normal game behaviour. `SCENARIOS` picks which to run. `food+mods` also loads the Workshop mods listed by package ID in `EXTRA_MODS`, and `food#2` is a repeat. `look` opens the interface and one of every building in a visible window and saves pictures of them.

`speed` is separate because it takes longer: `SCENARIOS=speed SPIKE_TIMEOUT=500 dev/run-spike.sh`. It gives 12 busy colonists 1,000 stacks, first in a stockpile and then in racks, and lists which of our methods cost the most. Racks took about as long per tick as the stockpile (0.30 ms) when this was written. Two things made that possible: each network works out which devices are on only once per tick, and racks check a few items at a time for better storage instead of everything.

Colonists and their ideology are random, so repeats matter. A cannibal colony, for example, refuses to pack ordinary meals from racks and stockpiles alike. Clearing the map can open an ancient vault whose mechanoids attack the colony, so the test removes such dangers first.

### Mod compatibility

The spike scenario also passes with every mod below active except ResearchPal. Smart Medicine's own medicine search is covered. MendAndRecycle mends clothes stored in racks, and Pick Up And Haul delivers several kinds of items in one trip. Food Alert takes its numbers from the game's own food total, which includes the racks, but the alert itself was not checked.

| Mod | What to test |
|---|---|
| ResearchPal | Tree layout and prerequisites |
| Pick Up And Haul | Bulk deposits at terminals |
| Common Sense | Ingredient gathering at linked benches |
| Smart Medicine, Food Alert | Medicine and food inside the network are found |
| Stack XXL | Capacity with larger stack limits |
| MendAndRecycle | Mending bills find stored items |

### Artwork

All final textures are generated from code as clean vector-style art in RimWorld's look, and exported to PNG. `dev/art/draw.py` draws all of them and needs nothing but Python. The `look` test photographs them in the game.

## 12. Milestones

**0. Technical spike (done).** Racks and terminals. Pawns deposit items, bills use them through a terminal, and they survive save and load.

**1. First playable version (built, not yet played in a real colony).** Research projects 1 to 4, controller, cable, racks, all four listed features of the interface, terminals, linked workbenches, trading, wealth, power loss, heat and fire, solar flares, EMP, settings and compatibility tests. Spacer cells wait for milestone 2.

**2. Wireless and threats (built, not yet played in a real colony).** Relays, spacer cells, raider behaviour and network incidents.

**3. Automation (built, not yet played in a real colony).** The machine types, quality modules, maintenance and mechanoid interest.

**4. Crafting planner (built, not yet played in a real colony).**

**5. Delivery.** Drones (built, not yet played in a real colony), then Biotech mechs.

**6. Quantum link (built, not yet played in a real colony).**

Each milestone should be playable, and saves from the previous one should still load.

## 13. Release

Steam Workshop, with public source under the MIT licence. The steps are in [RELEASING.md](RELEASING.md). The package ID is `EsaiasWestberg.NetworkedStockpiles`, matching the author's other mod, and must not change after the first upload.

## 14. Still to decide

- Whether normal cells should ignore room temperature for rot, as proposed in section 4.
- How this mod should differ from existing storage mods. A web search found one called Matter Network that also has a controller, disk drives and interfaces, but its details have not been checked.

## Sources

- [RimWorld 1.7 mod updates](https://rimworldwiki.com/wiki/Modding_Tutorials/RimWorld_1.7_Mod_Updates)
- [RimWorld version 1.7](https://rimworldwiki.com/wiki/Version_1.7)
