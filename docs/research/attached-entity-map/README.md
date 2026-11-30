# The map of an attached entity (issue #86, pull request #88)

The shuttle's cabin walls are the shuttle's art, the entity `shuttle-art`, which is attached to the hull. Before #86, the art took the environment map of the frame that holds the hull (earth-surface), because only the owner of a frame took the map of the frame that it owns. That map leaves out the cabin and its lamps. Since #86, an entity attached to a frame's owner takes the owned frame's map, as the owner does, so from inside, the art takes the cabin's map. `ARCHITECTURE.md` ("Maps per frame on the camera's chain") states the rule.

## Pictures

Every take was rendered on the Mac (Apple M1 Max) at 1280 x 720, headless, with the fixed lunar shuttle (`model.glb` sha256 5fa69fb0be669664d2f0986700c027d176c7bde524ae643df9d3c2a7122331d5) and the exposure held. Left: main 4ed3fea43, in an export with its own git. Right: the branch at daab01ff1 (main 4ed3fea43 merged), in an export of its own. Each still is the first capture after a step of 0, so its first draw refreshes every face of every map and the pair compares settled light.

| File | What it shows |
|---|---|
| `cockpit-main-left-branch-right.jpg` | The 1:41 cockpit shot of the film (`scripts/cockpit-still.json`: the film's script to the cockpit camera, with its film step replaced by stills), exposure 6.0043726 stops. The dark wall right of the strut gets warm light from the cabin's lamps. |
| `corridor-main-left-branch-right.jpg` | The corridor walk's frame 126, held (`scripts/walk-hold-126.json`, capture `hold-000000`), exposure 2.4775 stops. The floor and the walls get more of the cabin's light, and the glow around the bright opening grows. |
| `chase-main-left-branch-right.jpg` | The chase camera in the film's section climb-high, frame 200 of 777 (`scripts/chase-still.json`), exposure -6.872757 stops, main 366e3e4c6's settled exposure there. The hull looks the same. The earth below the shuttle loses some sheen. |

## Mean change per region, branch less main, 8-bit (R, G, B)

| Still | Whole frame | Largest change of a region |
|---|---|---|
| Cockpit at 1:41 | (+4.1, +3.8, +3.5) | Top right, the dark wall right of the strut: (+14.6, +13.6, +12.4) on (39.2, 33.1, 22.0). Right third (+6.4, +5.7, +5.0). Bottom row +0.2 to +1.5. |
| Corridor, frame 126 | (+3.7, +3.7, +3.7) | The console beside the display: (+34.1, +34.5, +35.2). Bottom middle +10.0. Floor +4.8, right wall +5.0, left wall +0.7. |
| Chase | (-2.0, -1.9, -1.8) | Bottom middle, the earth below the shuttle: (-15.4, -14.7, -13.5) on (37.2, 42.1, 52.0). The sky is unchanged. |

The chase shot's change is a reading, not checked with a dump of the maps: the earth reads a map of a frame outside the shuttle. Before #86 that map held the bright art near the chase camera's eye; since #86 it leaves the art out, as it leaves out the hull.

## #74's measure

The corridor walk's frame 126 less the first held capture at the same place, 8-bit red, over #74's regions:

| Build | Dark canopy | Overhead panel | Left wall | Cabin floor | Console | Right wall | Whole frame |
|---|---|---|---|---|---|---|---|
| main 4ed3fea43 | +16.98 | +6.05 | +37.43 | +3.82 | +9.82 | +4.73 | +16.70 |
| branch daab01ff1 | +18.13 | +13.04 | +26.58 | +6.86 | +10.62 | +8.92 | +15.03 |

On the branch the walls read the near map, the map of the camera's own frame. What remains is that map's own lag, which #74 removes.
