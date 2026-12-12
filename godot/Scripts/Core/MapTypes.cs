using System.Collections.Generic;
using Godot;

namespace Kruhac;

public sealed class RoadLine
{
    public float Width;
    public readonly List<Vector2> Points = new();
    public float Length;
}

public sealed class WaterLine
{
    public float Width;
    public readonly List<Vector2> Points = new();
}

public sealed class Roundabout
{
    public Vector2 Center;
    public float Radius;
    public float S;          // vzdialenosť na trase (po preškálovaní)
    public string Name = "";
}

public sealed class StreetName
{
    public float S0, S1;
    public string Name = "";
}

public sealed class MapLabel
{
    public Vector2 Pos;
    public string Name = "";
}

public sealed class BuildingData
{
    public Vector2 Center;
    public float Height;
    public string Name = "";
    public string Kind = "";
    public Vector2[] Footprint = System.Array.Empty<Vector2>();
    public float Area;

    // odvodené pri batchení
    public Vector2 ObBCenter;
    public float W, D, Angle;
    public int Zone;
}

public sealed class ElevPoint
{
    public Vector2 Pos;
    public float Elevation;
    public string Name = "";
}

public sealed class GreenArea
{
    public Vector2 Center;
    public float W, D;
    public string Name = "";
    public List<Vector2> Footprint = new();
    public float Kind;
}

public sealed class OsmMap
{
    public float[] Bbox = { -300, -300, 300, 300 };  // x0, z0, x1, z1
    public float RouteLength;                          // OSM dĺžka trasy (mapData.length)
    public readonly List<Vector2> Route = new();
    public readonly List<ElevPoint> Elev = new();
    public readonly List<StreetName> Streets = new();
    public readonly List<Roundabout> Roundabouts = new();
    public readonly List<Roundabout> Rounds = new();
    public Vector3 Bridge;                             // s0, s1, dĺžka mosta
    public readonly List<MapLabel> Pois = new();
    public readonly List<RoadLine> Roads = new();
    public readonly List<RoadLine> Dirt = new();
    public readonly List<BuildingData> Buildings = new();
    public readonly List<WaterLine> Water = new();
    public readonly List<MapLabel> TLabels = new();
    public readonly List<List<Vector2>> Rails = new();
    public readonly List<List<Vector2>> RBridges = new();
    public readonly List<GreenArea> Greens = new();
    public readonly List<BuildingData> AllBuildings = new();  // mapData + osmExtra
}

public sealed class TreeLayer
{
    public readonly List<Vector2> A = new();
    public readonly List<Vector2> B = new();
    public readonly List<Vector2> C = new();
    public readonly List<Vector2> Ave = new();
    public readonly List<Vector2> T = new();
    public int Count => A.Count + B.Count + C.Count + Ave.Count + T.Count;
}

public sealed class WorldData
{
    public OsmMap Map;
    public TreeLayer Trees = new();
}
