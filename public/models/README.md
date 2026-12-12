# public/models — reálne 3D modely (GLB)

Toto je jediný zdroj modelov pre hru. Načítava ich `src/world/assetLoader.js`
(`preloadModels()` v `main.js`, hneď po `buildShared()`), ktorý ich normalizuje:
stred v XZ na 0, päta na `y = 0`, výška (alebo dĺžka u auta) presne podľa
hitboxu, ktorý daný systém už používa.

| slot | súbor | cieľ | kto ho kreslí |
|---|---|---|---|
| `car` | `car.glb` | dĺžka 4,30 m | `cars.js:buildPlayerMesh` (auto-detekcia kolies) |
| `tree` | `tree.glb` | výška 6,5 m | `nature.js` — `InstancedMesh` per chunk (kmeň + koruna) |
| `streetlamp` | `streetlamp.glb` | výška 6,10 m | `props.js` — 1 `InstancedMesh` na diel |
| `bench` | `bench.glb` | výška 0,86 m | `props.js` |
| `bin` | `bin.glb` | výška 0,86 m | `props.js` |

Chýbajúci súbor **nikdy** nespadne na primitív: `assetLoader.placeholder()`
vykreslí drôtený bounding box v cieľových rozmeroch (výnimka je auto — kým
`car.glb` neexistuje, používa sa pôvodný loftovaný trup z `carbody.js`).
Cesty sa skúšajú v 6 kandidátoch (`models/…`, `./models/…`, `/models/…`,
`public/models/…`, `./public/models/…`, `/public/models/…`) — rovnaké pravidlo
ako pri dátach a textúrach, inak by model na Pages projektovej stránke 404.

## Pôvod a optimalizácia

Modely prišli z `~/Downloads` ako 16–44 MB súbory s 2K/4K textúrami.
V repozitári sú zmenšené na 512px textúry a zredukovanú geometriu
(`@gltf-transform/cli`), aby sa dali verzovať a rýchlo načítať:

```bash
G="npx --yes @gltf-transform/cli"
$G resize  Street_Lamp.glb streetlamp.glb --width 512 --height 512 && $G prune streetlamp.glb streetlamp.glb
$G simplify bench.glb bench1.glb --ratio 0.35 --error 0.01
$G resize  bench1.glb bench.glb --width 512 --height 512
$G resize  Trashcan.glb bin.glb --width 512 --height 512
```

`tree.glb` je zdroj `Decorative+Tree.zip → Decortaive Tree.glb` (98 393
trojuholníkov, 31 MB). Po `resize` na 512px ostalo 46 465 trojuholníkov, z toho
13 457 v korune — a to sú **jednotlivé listové trojuholníky** (každý má vlastné
vrcholy), takže `simplify` ich nedokáže zliať: minimum je 2 trojuholníky na
list. Preto sa koruna zredukovala na 40 % listov (5 382) a zvyšné listy sa
zväčšili 1,55× okolo ťažiska, aby koruna ostala plná — výsledok 6 258
trojuholníkov na strom, čo je polovica pôvodnej geometrie a ~6× pôvodnej
procedurálnej koruny. Kmeň (876 trojuholníkov) sa nezmenšoval.

## Čo (zatiaľ) nemá model

`car.glb` v repozitári nie je — jediný dodaný kus, `Mazda_RX7_v2.gltf`, je len
JSON s odkazom na `.bin`, ktorý chýba (`/Volumes/OMEGA/…/Mazda_RX7_v2.bin`).
Keď `car.glb` pribudne (auto s nodmi `Wheel_FL/FR/RL/RR` alebo `wheel*`),
`splitCarWheels()` ich nájde, predné dostanú riadenie a všetky štyri točenie;
fyzikálny OBB vo `vehicle.js` sa nemení.

Ihličnany (`coniferV`), kry (`bushV`) a trstiny ostávajú procedurálne — kužeľ
a krík nie sú „guľa na palici“ a na ich miesto zatiaľ model nie je.
