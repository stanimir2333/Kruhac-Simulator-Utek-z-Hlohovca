# Kruháč Simulator: Útek z Hlohovca — Godot 4 port

Natívny **Godot 4 (.NET / C#)** port webovej Three.js hry z tohto repozitára.
Jeden svetový diel = jeden meter, súradnice sú presne tie isté ako vo web verzii.

## Požiadavky

- **Godot 4.7+ .NET** (overené na Godot 4.7.1 mono) — balík `godot` z Fedory
  C# nepodporuje, potrebuješ oficiálny .NET build z godotengine.org.
- **.NET SDK 8+** (overené na SDK 10, `TargetFramework=net8.0`).

## Spustenie

```bash
# z koreňa repozitára
cd godot
dotnet build
godot --path .          # alebo otvor project.godot v Godot .NET editore
```

## Čo je v projekte

```
godot/
  project.godot                 Forward+, 1600x900, C#
  KruhacSimulator.csproj/.sln
  Scenes/Main.tscn              jediná scéna: Node3D + Main.cs
  Data/mapData.json             pôvodné herné vrstvy (trasa, misie, kruháče, most…)
  Data/osmExtra.json            6 181 budov, stromy, ele body
  Data/terrain/                 SRTM DEM (R/G 16-bit) + PBR textúry terénu
  Audio/                        8 rádiových stôp + hromy + manifest
  Scripts/
    Main.cs                     boot, herný loop, vstup, deň/noc, búrka
    Core/                       konfigurácia, projekcia, načítanie JSON
    World/                      výšky, terén, cesty, voda, budovy, vegetácia, nebo
    Physics/PlayerVehicle.cs    arkádová fyzika, 4-bodové odpruženie, drift
    AI/TrafficSystem.cs         44 áut, MultiMesh, brzdenie, kruháče
    Game/                       misie, Peter, cheaty
    Audio/                      rádio + procedurálne SFX
    UI/                         HUD, minimapa, veľká mapa, menu
  Shaders/                      terén, voda (vlnky, Fresnel, depth fade)
```

## Dátový tok (rovnaký ako web)

1. `mapData.json` + `osmExtra.json` → `MapLoader` (typy, nie surové Varianty).
2. `hlohovec_dem.png` → `HeightField`: R = high byte, G = low byte,
   `výška = (130.0 − 130.2) + q · 0.1` (hracia Y je metre nad `ELE_DATUM` 130.2).
3. Bbox mapy ± 400 m = hranice sveta; DEM 513×513 sedí 1:1 na mriežku terénu.
4. OSM body `ele=` sa riešia najmenšími štvorcami (Wendland C2 bumpy) a korekcia
   je ohraničená na ±2,5 m nad DEM.
5. Koryto Váhu sa vyrezáva do terénu, hladina je vždy 1,5 m nad dnom koryta.

**Projekcia z README:**

```
x = (lon - 17.8136414) * 73876.98
z = -(lat - 48.4212428) * 110539.70
```

`GameConfig.LonToX/LatToZ` (a inverzné funkcie) držia tieto konštanty na jednom mieste.

## Multiplayer (P2P, 4-znakový kód)

V menu vyber meno a klikni **HOSTOVAŤ HRU** (vytvorí 4-znakový kód
miestnosti) alebo zadaj kód kamaráta a klikni **PRIPOJIŤ SA**. Max 4 hráči,
spojenie je priame cez WebRTC (signalizácia PeerJS cloud), autá ostatných
hráčov vidno s menovkou. Potrebuje internet. Na Androide je v APK povolenie
INTERNET; k Windows .exe patrí priložená `libwebrtc_native...dll` v tom istom
priečinku.

## Ovládanie

| Kláves | Akcia |
| --- | --- |
| `W` / `↑` | plyn |
| `S` / `↓` | brzda / cúvanie |
| `A` `D` / `←` `→` | riadenie |
| `Space` | ručná brzda |
| `H` | klaksón (uvoľní stres) |
| `T` | turbo |
| `F` | Peter / zadanie misie |
| `Enter` | vystúpiť z auta / nasadnúť (pešo) |
| `1`–`5` | zbraň (pešo) · `R` prebiť · klik strieľať |
| `G` | garáž (výber auta) |
| `Q` / `E` | rádio stanica − / + |
| `X` | mute |
| `B` | búrka (dážď + blesky) |
| `R` | reštart na štart kolóny (v aute) |
| `M` | veľká mapa (pauza) |
| `F3` | bloom VYP/SLABÝ/JASNÝ |
| `Esc` | pauza (pokračovať, reštart, nastavenia, ukončiť) |

## Ukladanie progresu

Splnené misie kampane, najlepší drift rekord a meno hráča sa ukladajú
automaticky do `user://kruhac_progress.cfg`. Nastavenia sú zvlášť
v `user://kruhac_settings.cfg`.

## Gamepad

Hra podporuje gamepad (Xbox rozloženie): ľavá páčka riadi, RT plyn, LT brzda,
A ručná/skok, B klaksón, X turbo/šprint, Y interakcia, LB/RB rádio,
Back mapa, Start pauza. Klávesy sú registrované ako InputMap akcie
(`Scripts/Core/GameInput.cs`).

### Cheaty (píšu sa za jazdy)

`NOCLIP` · `WARPZAMOK` · `WARPURBANEK` · `WARPBRIDGE` · `WARPSTATION` ·
`WARPPETER` · `FIXCAR` · `HESOYAM` · `TURBO` · `BURKA` · `DENNY` · `NOCNY` ·
`STOPCAS` · `ZIMA`

## Rýchlosť vykresľovania

- Terén: jeden ArrayMesh (513×513) + `HeightMapShape3D` kolízia.
- Budovy: zbatchované po zónach → ~6 stien + ~6 striech draw callov,
  `ConcavePolygonShape3D` pre fyziku. Všetkých 6 181 budov je vykreslených.
  42 budov priamo na trase 513 má vypnutú kolíziu, aby neblokovali misie.
- Stromy: 2× `MultiMeshInstance3D` (kmeň + koruna) pre ~7 800 stromov.
- Doprava: jedno `MultiMeshInstance3D` pre 44 áut.
- Voda: pásy hladiny + `ShaderMaterial` (animované vlnky, Fresnel, depth fade).

## Voices / herné systémy

- Misia 1: 2 500 drift bodov v zóne Urbánek (240 s).
- Misia 2: prejsť most ponad Váh s minimom 180 km/h (45 s).
- Peter komentuje, máva a zadáva misie striedavo.
- Drift combo ×1–×5, bankované body, strata pri náraze.
- Prehrievanie motora, spotreba paliva, stres, turbo, 6-stupňová prevodovka.

## Rozdiely oproti webovej verzii

- Webové moduly sú prepísané do C# s rovnakými konštantami a dátami; nie je to
  mechanický 1:1 preklad každého riadku (web má ~25 000 riadkov JS).
- Vozidlo hráča používa fyzikálny model z `src/physics/vehicle.js` (bicyklový
  model, saturácia pneumatík `tanh`, prenos záťaže, podkroky) s rovnakými
  konštantami `HANDLING`; karoséria je OBJ model Octavie z webových assetov.
  Doprava má 4 typy siluiet (sedan/hatch/dodávka/SUV) ako `carmodels.js`.
- Vozidlo je **vlastný raycast/heightfield model** (nie `VehicleBody3D`), aby
  sedel s pôvodnými konštantami (`HANDLING`, `ENGINES`) a necítilo sa ako iná hra.
- Areálové kolízie budov sú OBB grid + `ConcavePolygonShape3D`; dráha
  `HeightMapShape3D`.
- Neportované web-only systémy: labyrint (`tatra-labyrinth`), slow-mo
  vizualizácia motora [V], drobné dekorácie props/shrubs/decals, dotykové
  ovládanie a preloader. Deň/noc cheat mení slnko, hmlu a dúhové svetlá mosta.
- Peší režim, zbrane (5 typov), chodci, garáž, nastavenia [Esc], sneh [ZIMA],
  dážď [B] a padajúce listy sú portované v zjednodušenej, ale funkčnej podstate.
- Radenie a scenéria sa líšia v detaile (textúry sú procedurálne doplnené).

## Debug / verifikácia

```bash
godot --headless --path . --quit              # načíta svet, vypíše štatistiky
godot --headless --path . -- --autoplay       # spustí hru bez menu
godot --headless --path . -- --selftest       # misie + cheaty + rádio + HUD
godot --path . -- --shot                     # uloží snímku do /tmp/opencode
```

## Zdroje a atribúcia

- Mapové dáta © OpenStreetMap contributors, ODbL.
- Výšky: SRTM (NASA, public domain) cez Mapzen terrarium.
- Textúry: ambientCG / Poly Haven (CC0), spracované pôvodným projektom.
- Pôvodná hra: Kruháč Simulator: Útek z Hlohovca (Three.js).
