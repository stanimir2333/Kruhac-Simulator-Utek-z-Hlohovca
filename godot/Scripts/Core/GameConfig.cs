using Godot;

namespace Kruhac;

/// <summary>
/// Konfigurácia sveta a vozidiel. Hodnoty sú portované z webovej verzie
/// (src/core/config.js, src/world/shared.js, src/physics/vehicle.js).
/// Jeden svetový diel = jeden meter.
/// </summary>
public static class GameConfig
{
    public const string Version = "B31-progress · Godot port";

    // ---------- PROJEKCIA OSM -> SVIET ----------
    // README.md: x = (lon - 17.8136414) * 73876.98
    //            z = -(lat - 48.4212428) * 110539.70
    public const double Lon0 = 17.8136414;
    public const double Lat0 = 48.4212428;
    public const double MetersPerLon = 73876.98;
    public const double MetersPerLat = 110539.70;

    public static float LonToX(double lon) => (float)((lon - Lon0) * MetersPerLon);
    public static float LatToZ(double lat) => (float)(-(lat - Lat0) * MetersPerLat);
    public static double XToLon(float x) => Lon0 + x / MetersPerLon;
    public static double ZToLat(float z) => Lat0 - z / MetersPerLat;

    // ---------- TERÉN ----------
    public const int TerrainSegments = 512;      // mriežka 513x513, bunka ~10 m
    public const int DemSize = 513;
    public const float BoundsPadding = 400f;     // computeBounds(): bbox ± 400 m
    public const float TerrainDetailFreq = 1f / 166f;
    public const float EleDatum = 130.2f;
    public const float EleRadius = 900f;
    public const float EleMaxFix = 2.5f;
    public const float EleOutlier = 120f;
    public const float EleFloor = 118f;
    public const float EleCeil = 460f;

    // ---------- VÁH ----------
    public const float RiverBank = 75f;
    public const float RiverDepth = 3.6f;
    public const float RiverWaterLift = 1.5f;
    public const float RiverValley = 12f;
    public const float RiverValleyStream = 30f;
    public const float WaterGridReach = 45f + RiverBank;

    // ---------- TRASA ----------
    public const int RouteSamples = 1600;
    public const float LaneOffset = 1.75f;
    public const float RampLength = 55f;
    public const float CastleX = -1810f;
    public const float CastleZ = -140f;
    public const float RoadMaxGrade = 0.12f;
    public const float ProfileSmooth = 20f;
    public const float CorridorFlat = 13f;
    public const float CorridorFade = 46f;
    public const float CorridorMaxFix = 4f;
    public const float DeckRise = 4.2f;
    public const float RiverClear = 4.5f;
    public const float RiverRefY = -8f;

    // ---------- FYZIKA HRÁČA ----------
    public const float Gravity = 9.81f;
    public const float KmhPerMps = 3.6f;
    public const float MinReverseSpeed = -12f;
    public const float DriftMinSpeed = 8f;
    public const float DriftMinSteer = 0.4f;
    public const float DriftMinSlip = 0.12f;

    public sealed class EngineSpec
    {
        public string Id, Name;
        public float Idle, Range;
        public int FirePerRev;
        public float Vmax, TurboVmax;
        public float[] GearVmax;   // index 1..6
        public float[] GearAcc;
        public float TachoMax, TachoTop, TachoRed;
        public float SpeedoMax, SpeedoTop, SpeedoStep;
    }

    public static readonly EngineSpec Tdi = new()
    {
        Id = "tdi", Name = "1.9 TDI", Idle = 900, Range = 7100, FirePerRev = 2,
        Vmax = 69.444f, TurboVmax = 83.333f,
        GearVmax = new[] { 0f, 15, 25, 38, 52, 63, 95 },
        GearAcc = new[] { 0f, 17, 13, 10, 8, 7, 7 },
        TachoMax = 7000, TachoTop = 70, TachoRed = 60,
        SpeedoMax = 260, SpeedoTop = 260, SpeedoStep = 20,
    };

    public static readonly EngineSpec Wankel = new()
    {
        Id = "wankel", Name = "4-ROTOR WANKEL", Idle = 1100, Range = 13900, FirePerRev = 4,
        Vmax = 90.278f, TurboVmax = 100f,
        GearVmax = new[] { 0f, 17, 29, 44, 60, 76, 110 },
        GearAcc = new[] { 0f, 26, 21, 17, 14, 12, 10.5f },
        TachoMax = 15000, TachoTop = 150, TachoRed = 120,
        SpeedoMax = 340, SpeedoTop = 340, SpeedoStep = 40,
    };

    // ---------- LANDMARKY / WARP BODY ----------
    public static readonly Vector2 LandmarkCastle = new(-1810f, -140f);
    public static readonly Vector2 LandmarkUrban = new(-1676.9f, -99.2f); // Urbánek
    public static readonly Vector2 LandmarkStation = new(-1279.5f, -1862.1f);

    public static readonly string[] RadioFallbackNames =
    {
        "RÁDIO HLOHOVEC", "RÁDIO FEVER", "RÁDIO POPU", "RÁDIO 'YOU WERE NEVER MEANT TO HEAR THIS'",
        "RÁDIO HAVA NAGILA", "RÁDIO UBUNTU", "RÁDIO RATNOVCE",
    };

    // ---------- HUSTOTA OBYVATEĽOV (nastavenia) ----------
    public static float TrafficDensity = 1f; // multiplikátor počtu áut v premávke
    public static float PedDensity = 1f;     // multiplikátor počtu chodcov

    // ---------- GRAFIKA (nastavenia) ----------
    public static float GraphicsQuality = 0.85f; // 0..1, ovplyvňuje odrazy a osvetlenie

    // ---------- DOĽAH / HMLA (nastavenia) ----------
    // Default ~500 m: kamera aj visibility range končia v hmle, nič za ňou sa
    // nevykresľuje. Na starších telefónoch stačí stiahnuť na 200–300 m.
    public const float DefaultRenderDistance = 500f;
    public const float MinRenderDistance = 150f;
    public const float MaxRenderDistance = 2500f;
    public static float RenderDistance = DefaultRenderDistance;

    /// <summary>Beží hra na telefóne/tablete? Nastavuje Main pred SettingsPanel.Init.</summary>
    public static bool Mobile;
    public static float DefaultGraphicsQuality => Mobile ? 0.30f : 0.80f;
}
