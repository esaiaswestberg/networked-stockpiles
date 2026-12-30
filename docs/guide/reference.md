# Reference tables

[Back to the guide](README.md)

All numbers are for normal mod settings.

## Buildings

| Building | Size | Steel | Plasteel | Gold | Components | Advanced components | Power | Construction skill |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| Data cable | 1×1 | 1 | | | | | | |
| Storage rack | 1×1 | 100 | | | 4 | | 50 W + cells | |
| Network terminal | 1×1 | 100 | | | 4 | | 50 W | |
| Network controller | 2×2 | 150 | | 10 | 8 | | 250 W | 6 |
| Bench link | 1×1 | 50 | | | 3 | | 50 W | |
| Wireless relay | 1×1 | 75 | 10 | | 5 | | 150 W | |
| Auto-refinery | 2×2 | 250 | 25 | | 8 | | 1200 W | 8 |
| Auto-kitchen | 2×2 | 200 | 25 | | 8 | | 700 W | 8 |
| Auto-tailor | 2×2 | 200 | 25 | | 8 | | 700 W | 8 |
| Auto-lab | 2×2 | 200 | 25 | | 8 | | 700 W | 8 |
| Auto-fabricator | 2×2 | 250 | 75 | | 10 | 2 | 1500 W | 8 |
| Crafting processor | 1×1 | 100 | 50 | 20 | | 3 | 400 W | 8 |
| Drone dock | 2×2 | 150 | 50 | | 10 | 1 | 400 W | 8 |
| Quantum link | 2×2 | 200 | 150 | 50 | | 8 | 1500 W | 8 |

Machines use a tenth of their power when they have nothing to do.

## Items

| Item | Made at | Crafting | Steel | Plasteel | Gold | Uranium | Components | Advanced components |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| Basic storage cell | Machining table | 4 | 30 | | | | 2 | |
| Advanced storage cell | Machining table | 6 | | 30 | | | 5 | |
| Stasis storage cell | Machining table | 6 | | 20 | | 5 | 5 | |
| Spacer storage cell | Fabrication bench | 8 | | 60 | | | 4 | 2 |
| Quality module | Fabrication bench | 8 | | 20 | 10 | | | 1 |

## Cells

| Cell | Stacks | Power | Power per stack |
|---|---:|---:|---:|
| Basic | 10 | 50 W | 5 W |
| Advanced | 30 | 100 W | 3.3 W |
| Stasis | 10 | 250 W | 25 W |
| Spacer | 80 | 200 W | 2.5 W |

## Research

```mermaid
flowchart TD
    S[Networked storage] --> A[Advanced storage cells]
    S --> St[Stasis cells]
    S --> L[Linked workbenches]
    A --> Sp[Spacer storage cells]
    L --> W[Wireless relays]
    L --> R[Automated refining]
    R --> K[Automated kitchen]
    R --> F[Automated fabrication]
    F --> P[Crafting planner]
    W --> D[Delivery drones]
    W --> Q[Quantum links]
    Sp --> Q
```

| Project | Cost | Also needs | Unlocks |
|---|---:|---|---|
| Networked storage | 1500 | Microelectronics | Controller, rack, terminal, cable, basic cell |
| Advanced storage cells | 2500 | | Advanced cell |
| Stasis cells | 3000 | | Stasis cell |
| Linked workbenches | 3000 | | Bench link |
| Wireless relays | 3500 | | Wireless relay |
| Spacer storage cells | 5000 | Advanced fabrication | Spacer cell |
| Automated refining | 4000 | Smithing | Auto-refinery |
| Automated kitchen | 4000 | | Auto-kitchen |
| Automated fabrication | 6000 | Fabrication | Auto-fabricator, auto-tailor, auto-lab, quality module |
| Crafting planner | 7000 | Advanced fabrication | Crafting processor |
| Delivery drones | 5000 | Fabrication | Drone dock |
| Quantum links | 10000 | Advanced fabrication | Quantum link |

Everything needs a hi-tech research bench. The last eight in the table, except wireless relays, also need a multi-analyzer.

## Other numbers

| | |
|---|---|
| Cells per rack | 4 |
| Wireless range | 24.9 tiles |
| Wireless channels | 6 |
| Drones per dock | 2 |
| Drone load | 25 kg |
| Replacement drone | 40 steel, 2 components, 6 hours |
| Bringing out items | 1 stack a second |
| Quantum link | 1 stack a second |
| Items brought out are left alone for | 1 day |
| Stock history | 30 days |
