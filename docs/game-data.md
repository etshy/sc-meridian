# Where the map data comes from

"Create map" reads five files from `Data.p4k`, opened read-only. If an entry is missing, encrypted or of an unexpected size, everything stops and the previous map is kept.

| Data | Origin |
|---|---|
| Sea, terrain, soil colour | Read from the game, about 1.5 km per pixel |
| Temperature and rain | Read from the game, without time of day or weather |
| Places, zones and sectors | Read from `nyx1.xml`, inside `nyx1.socpak` |
| Biomes, vegetation, snow | **Derived** from the climate |
| Quantum targets | **Derived** from the buildings |

## Biomes

The game has no biome map: it places plants according to the climate. Meridian applies these rules in order (`GameSurface.Classify`). The thresholds are tuned on the sectors whose biome was announced by CIG.

| Biome | Rule | Places in the announced sector that match |
|---|---|---|
| Snow | 12 °C or less | arctic 100%, alpine 57% |
| Desert | less than 650 mm of rain per year | 98% |
| Swamp | the game's "marsh" terrain, below 100 m | 36% |
| Forest | up to 23.5 °C and 1600 mm | 73% |
| High mountains | above 3000 m | 71% |
| Grassland | everything else | 91% |

A sector contains several biomes, so 100% is not expected. Swamp remains the least reliable.

## Places

In `nyx1.xml`, each object is placed relative to the one that contains it: sector, zone, place, building. Meridian composes these positions (`GamePlaces.Parse`). Probes, meteorites, empty zones and objects in orbit are left out.

## Quantum targets

No explicit marker was found in these files. Meridian picks the places that contain a `guildhall` building. This gives 25 sites, with the same split per sector as the list of markers published by CIG in November 2026. The rule has not yet been checked in game, site by site.
