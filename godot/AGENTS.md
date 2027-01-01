For any game-development task, load the `router` skill first and follow the skill it points to.
# AGENTS.md — Godot 4 (.NET) port

Natívny port webovej Three.js hry z koreňa repa. **Toto je samostatný Godot
projekt**: `godot/` sa otvára v Godot .NET editore, webový build (`npm run …`)
sa tu nepoužíva. Jeden svetový diel = 1 meter, X/Z = OSM projekcia, Y nahor.

## Príkazy

```bash
cd godot
dotnet build                 # MUSÍ prejsť bez warningov/errorov
godot --path .               # mono/.NET Godot, inak "No loader for Main.cs"
godot --headless --path . --quit                 # boot sveta + štatistiky
godot --headless --path . -- --autoplay           # hra bez menu
godot --headless --path . -- --autoplay --drive   # debug jazda (plyn + steer 0.25)
godot --headless --path . -- --selftest           # misie, cheaty, rádio, HUD
godot --path . -- --shot                          # snímka do /tmp/opencode
godot --headless --path . --import                # po pridaní/zmene assetov
```

- Fedora balík `godot` **nepodporuje C#** (nie je to .NET build) — používaj
  oficiálny Godot 4.7 .NET build. Bez neho sa `Main.cs` vôbec nenačíta.
- Po každej zmene C# je potrebný `dotnet build`; Godot inak beží starú DLL.
- Export: `export_presets.cfg` má Linux + Windows, `build/` je gitignored.
  .NET export vyžaduje export templates a dotnet SDK.
- **Po každej úprave skompiluj do `/godot/build`** (AppImage + .exe), aby boli
  výstupy aktuálne:
  ```bash
  cd godot
  dotnet build
  GODOT=/tmp/Godot_v4.7.1-stable_mono_linux_x86_64/Godot_v4.7.1-stable_mono_linux.x86_64
  $GODOT --headless --path . --export-release "Linux" build/linux/Kruhac.x86_64
  $GODOT --headless --path . --export-release "Windows Desktop" build/windows/Kruhac.exe
  # AppImage z linux binárky (vyžaduje appimagetool):
  rm -rf /tmp/AppDir && mkdir -p /tmp/AppDir/usr/bin
  cp build/linux/Kruhac.x86_64 /tmp/AppDir/usr/bin/Kruhac.x86_64
  chmod +x /tmp/AppDir/usr/bin/Kruhac.x86_64
  ln -sf usr/bin/Kruhac.x86_64 /tmp/AppDir/AppRun
  printf '[Desktop Entry]\nName=Kruhac Simulator\nExec=Kruhac.x86_64\nIcon=Kruhac\nType=Application\nCategories=Game;\n' > /tmp/AppDir/Kruhac.desktop
  cp icon.svg /tmp/AppDir/Kruhac.svg
  ARCH=x86_64 appimagetool /tmp/AppDir build/Kruhac-x86_64.AppImage
  ```

## Štruktúra

```
godot/
  project.godot            Forward+, 1600×900, C#, fyzika 60 Hz
  KruhacSimulator.csproj   Godot.NET.Sdk/4.7.1, net8.0
  Scenes/Main.tscn         jediná scéna: Node3D + Main.cs
  Data/                    mapData.json, osmExtra.json, terrain/ (DEM + PBR)
  Audio/                   8 rádiových stôp + hromy + manifest
  Models/                  skoda_*.obj (hráč) + .import súbory
  Scripts/
    Main.cs                boot, loop, vstup, deň/noc, búrka, kamera
    Core/                  GameConfig (konštanty), MapLoader, MapTypes
    World/                 HeightField, Terrain/Road/Water/Building/Vegetation,
                           RoutePath, CarModels, SkyEnvironment, Labels…
    Physics/PlayerVehicle  jazdná fyzika hráča
    AI/                    TrafficSystem, PedestrianSystem
    Game/                  OnFoot, WeaponSystem, MissionSystem, CheatSystem, Passenger, RemoteCar
    Net/                   MultiplayerManager (P2P WebRTC, 4-znakové kódy miestností)
    Audio/                 RadioSystem, SfxSystem
    UI/                    Hud, Minimap, Garage, SettingsPanel
  addons/webrtc_native/     oficiálny WebRTC GDExtension (libwebrtc_native.*)
  Shaders/                 terrain.gdshader, water.gdshader
```

`Main.cs` stavia celý svet za behu z dát — v scéne nie sú ručne poskladané
objekty. Nový systém = `new X(); AddChild(x); x.Init(...)` v `_Ready`, nie
ďalšia scéna.

## Multiplayer (P2P, 4-znakové kódy miestností)

- `Scripts/Net/MultiplayerManager.cs`: hostiteľ má id `kruhac-sim-<KÓD>`, klient
  `kruhac-sim-<KÓD>-cXXXX`. Kód má 4 znaky z `ABCDEFGHJKLMNPQRSTUVWXYZ23456789`
  (bez I, O, 0, 1). Max 4 hráči (host + 3), hviezdna topológia — klienti
  posielajú stav auta (15 Hz) hostiteľovi, ten ho preposiela ostatným.
- Signalizácia (OFFER/ANSWER/CANDIDATE) ide cez verejný PeerJS cloud
  `wss://0.peerjs.com:443/peerjs?key=peerjs&id=…&token=…&version=1.5.5`.
  **Cloud validuje presný tvar payloadu** — OFFER musí mať `sdp` ako objekt
  `{type, sdp}`, `type:"data"`, `connectionId`, `label`, `reliable`,
  `serialization`; ANSWER `connectionId`; CANDIDATE `candidate` objekt
  (`candidate`, `sdpMid`, `sdpMLineIndex`) + `connectionId` + `type:"data"`.
  Iný tvar = server signálne spojenie hneď zatvorí (kód -1).
- Natívne WebRTC je GDExtension `addons/webrtc_native/` (oficiálny
  godotengine/webrtc-native 1.2.2; v repore len linux/windows x86_64 + android
  arm64). Export ho skopíruje vedľa binárky — **.exe musí mať vedľa seba
  `libwebrtc_native.windows.template_release.x86_64.dll`**, inak WebRTC nie je.
  Android preset má `permissions/internet` a `permissions/access_network_state`.
- Menu: meno hráča + "HOSTOVAŤ HRU" / kód + "PRIPOJIŤ SA". Host po pripojení
  na signál začne hru (kód vidno v HUD paneli), klient po `welcome`.
- Headless test dvoch inštancií (funguje aj s exportovanou binárkou):
  ```bash
  godot --headless --path . -- --mp-host --mp-code=TEST --mp-name=Hostik &
  godot --headless --path . -- --mp-join=TEST --mp-name=Kamarát --drive
  # v logu: [net] host pripravený · kód TEST / hello: Kamarát · id 1 / prvé dáta od hráča id …
  ```
- Remote autá: `Scripts/Game/RemoteCar.cs` (loftovaný sedan, menovka Label3D,
  interpolácia). Stav sa neposiela, keď `_started` je false alebo pauza.

## Dáta a ich zdroj pravdy

- `Data/mapData.json`, `Data/osmExtra.json`, `Data/terrain/*` a `Audio/*` sú
  **kópie webovej verzie** (`public/data/…`, `assets/terrain/…`,
  `public/audio/…`). Neupravuj len jednu stranu — keď sa zmení webová dátová
  vrstva, prekopíruj ju do `godot/Data` (hash musí sedieť).
- `HeightField` je zdroj pravdy pre terén: DEM 513×513, OSM `ele=` korekcia,
  koryto Váhu, koridor trasy a mostová rampa. `GetHeight()` vráti finálnu hru.
- `RoutePath` je zdroj pravdy pre trasu 513: `Pose(s, lat)`, `NearestS(p)`,
  `LateralAt(s, p)`. Mostová vozovka je `HeightField.WheelGroundY(x, z, s, lat)`
  — pri snímke bez `s/lat` sa auto prepadne do údolia pod most.
- Poradie bootu: `HeightField` konštruktor musí mať hotové `ComputeBounds()`
  pred vodnými a koridorovými mriežkami (rovnaká pasca ako vo webovom porte).

## Súradnice a konvencie (load-bearing)

- OSM projekcia: `x = (lon − 17.8136414) · 73876.98`,
  `z = −(lat − 48.4212428) · 110539.70` (`GameConfig.LonToX/LatToZ`).
- Heading `h`: vpred = `(sin h, cos h)`. **Kladný heading = doľava** (otáča
  +Z smerom k +X, keď auto stojí na štarte s h≈0).
- Preto je `rgt = (cos h, −sin h)` v tomto svete **ľavá** os. Nepomenúvaj ju
  "right" a neotáčaj znamienkom.
- Vstup riadenia: `A/← = +1`, `D/→ = −1` (web `input.axis()`). `Steer` je
  normované −1..1, nie radiány; vizuál kolies = `Steer * 0.49`.
- Pešo (`OnFoot`): `foot.yaw = car.h`, pohyb `(sin yaw, cos yaw)`, ale kamera
  sa otáča o `yaw + π` (Godot kamera mieri na −Z). Bez `+π` hráč vidí opak
  smeru chôdze.
- Model auta je orientovaný predok **+Z** (rovnako ako vo webovej verzii).

## Fyzika hráča (`Scripts/Physics/PlayerVehicle.cs`)

- Port `src/physics/vehicle.js`: bicyklový model, `tanh` saturácia pneumatík,
  prenos záťaže, podkroky max 20 ms, sklon terénu, yaw tlmenie/strop, ručná.
- Konštanty `HANDLING` sú skopírované 1:1 (`SteerLow/High`, `FrontStiff`,
  `RearStiff`, `FrontMu`, `RearMu`, `BodyMass/Inertia/Front/Rear`, …).
  Neupravuj ich "od oka" bez porovnania s `src/physics/vehicle.js`.
- `Y` je výška karosérie nad zemou: priemer štyroch kolies, nie fixný offset.
  Predtým tam bol +0,45 a auto viselo nad vozovkou.
- Pitch/roll: `_visual.Rotation = (Pitch, 0, Roll)`, pivot 0,45 m (web bodyRig).
  Kladný pitch sklopí predok, kladný roll zdvihne ľavý bok.
- Kolízie: budovy cez `BuildingGrid`, AI autá cez `TrafficPositions`
  (úsečka hráča vs. kruh auta). Poradie: doprava → budovy.
- `_PhysicsProcess` beží len keď `ControlsEnabled`; pešo auto zamrzne.

## Modely a doprava

- Hráč: OBJ `Models/skoda_body/tyre/wheel.obj` importované ako `Mesh`
  (`res://Models/…`). Transform je rovnaký ako vo web `buildSkodaMesh`:
  Z −90°, Y 180°, mierka XZ 0,0368 / Y 0,0308, stred v XZ, spodok 0,45 m.
  Karoséria sa nakláňa okolo 0,45 m; kolesá sú mimo `_visual`, aby sa nekopali
  do vozovky.
- Doprava: `CarModels.cs` portuje `src/ai/carmodels.js` (sedan/hatch/dodávka/
  SUV). Lak má vertex farby, inštančná farba z `MultiMesh.UseColors` ho násobí;
  sklo je druhý surface s vlastným materiálom.
- Každý typ má vlastný `MultiMesh` a každé auto stabilný `Slot`. `InstanceCount`
  sa nemení za behu (žiadny `count` reset ako vo webovom `drawCars`).
- AI auto mesh má kolesá už v geometrii (MultiMesh nevie per-auto rotáciu kolies).

## Štýl a konvencie

- Komentáre, používateľské texty, toasty a commit message **po slovensky**.
- 4 medzery v C#, `PascalCase` triedy/metódy, `_camelCase` privátne polia.
- `namespace Kruhac;`, súbory v `Scripts/<Oblasť>/`.
- Jeden veľký `Main.cs` drží wiring; logika patrí do `World/`, `Game/`, `AI/`,
  `UI/`. Nepridávaj import cyklov medzi moduly.
- Nepoužívaj absolútne cesty mimo `res://`; všetko je v projekte.
- Mŕtvy kód nemaž bez overenia (neodstraňuj systémy len preto, že ich Main
  práve nevolá).

## Verifikácia

Žiadne unit testy. Čo naozaj overí zmenu:

```bash
dotnet build                 # 0 warning / 0 error
godot --headless --path . --quit      # svet sa postaví, vypíše [svet] [DEM] …
godot --headless --path . -- --selftest
godot --path . -- --shot              # vizuálna snímka (potrebuje display)
```

- `--headless` nestačí na vizuál; na snímku je potrebný X/Wayland display.
- Pri zmene fyziky skontroluj `-- --autoplay --drive` výpis `[dbg]`: heading
  musí rásť pri kladnom `steer` (doľava) a rýchlosť nesmie divergovať.
- Pri zmene modelov over AABB (`Mesh.GetAabb()`): šírka ~1,8 m, dĺžka ~4,2 m,
  výška podľa typu 1,5–1,95 m, spodok v 0.
- Po zmenách dát porovnaj md5 s webovou kópiou.
