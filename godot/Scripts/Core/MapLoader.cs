using System;
using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Načíta mapData.json a osmExtra.json priamo z pôvodných webových dát.
/// Rovnaký tvar vstupov ako src/world/mapData.js.
/// </summary>
public static class MapLoader
{
    public const string MapPath = "res://Data/mapData.json";
    public const string ExtraPath = "res://Data/osmExtra.json";

    public static WorldData Load()
    {
        var map = ParseMap(ReadJson(MapPath));
        var world = new WorldData { Map = map };

        if (FileAccess.FileExists(ExtraPath))
        {
            var extra = ReadJson(ExtraPath);
            var d = extra.AsGodotDictionary();
            if (d.ContainsKey("blds"))
            {
                var list = ParseBuildings(d["blds"]);
                if (list.Count > 0)
                {
                    map.Buildings.Clear();
                    map.Buildings.AddRange(list);
                }
            }
            if (d.ContainsKey("elev"))
            {
                var elev = ParseElev(d["elev"]);
                if (elev.Count > 0) { map.Elev.Clear(); map.Elev.AddRange(elev); }
            }
            if (d.ContainsKey("trees")) ParseTrees(d["trees"], world.Trees);
        }

        // mapData blds + osmExtra blds -> spoločný zoznam pre kolízie
        map.AllBuildings.Clear();
        map.AllBuildings.AddRange(map.Buildings);
        return world;
    }

    private static Variant ReadJson(string path)
    {
        string text = FileAccess.GetFileAsString(path);
        if (string.IsNullOrEmpty(text))
            throw new InvalidOperationException($"[map] chýba alebo je prázdny {path}");
        var json = new Json();
        Error err = json.Parse(text);
        if (err != Error.Ok)
            throw new InvalidOperationException($"[map] JSON parse error v {path}: {json.GetErrorLine()}: {json.GetErrorMessage()}");
        return json.Data;
    }

    private static OsmMap ParseMap(Variant root)
    {
        var d = root.AsGodotDictionary();
        var m = new OsmMap();

        if (d.ContainsKey("bbox")) m.Bbox = Floats(d["bbox"]);
        if (d.ContainsKey("length")) m.RouteLength = d["length"].AsSingle();
        if (d.ContainsKey("route"))
        {
            var f = Floats(d["route"]);
            for (int i = 0; i + 1 < f.Length; i += 2) m.Route.Add(new Vector2(f[i], f[i + 1]));
        }
        if (d.ContainsKey("elev")) m.Elev.AddRange(ParseElev(d["elev"]));
        if (d.ContainsKey("streets"))
        {
            foreach (var item in d["streets"].AsGodotArray())
            {
                var a = item.AsGodotArray();
                m.Streets.Add(new StreetName { S0 = a[0].AsSingle(), S1 = a[1].AsSingle(), Name = a[2].AsString() });
            }
        }
        if (d.ContainsKey("roundabouts"))
        {
            foreach (var item in d["roundabouts"].AsGodotArray())
            {
                var a = item.AsGodotArray();
                m.Roundabouts.Add(new Roundabout
                {
                    Center = new Vector2(a[0].AsSingle(), a[1].AsSingle()),
                    Radius = a[2].AsSingle(),
                    S = a.Count > 3 ? a[3].AsSingle() : 0,
                    Name = a.Count > 4 ? a[4].AsString() : "",
                });
            }
        }
        if (d.ContainsKey("rounds"))
        {
            foreach (var item in d["rounds"].AsGodotArray())
            {
                var a = item.AsGodotArray();
                m.Rounds.Add(new Roundabout
                {
                    Center = new Vector2(a[0].AsSingle(), a[1].AsSingle()),
                    Radius = a[2].AsSingle(),
                    Name = a.Count > 3 ? a[3].AsString() : "",
                });
            }
        }
        if (d.ContainsKey("bridge"))
        {
            var a = d["bridge"].AsGodotArray();
            m.Bridge = new Vector3(a[0].AsSingle(), a[1].AsSingle(), a[2].AsSingle());
        }
        if (d.ContainsKey("pois"))
        {
            foreach (var item in d["pois"].AsGodotArray())
            {
                var a = item.AsGodotArray();
                m.Pois.Add(new MapLabel { Pos = new Vector2(a[0].AsSingle(), a[1].AsSingle()), Name = a[2].AsString() });
            }
        }
        if (d.ContainsKey("roads")) ParseRoadLines(d["roads"], m.Roads);
        if (d.ContainsKey("dirt")) ParseRoadLines(d["dirt"], m.Dirt);
        if (d.ContainsKey("water")) ParseWater(d["water"], m.Water);
        if (d.ContainsKey("blds")) m.Buildings.AddRange(ParseBuildings(d["blds"]));
        if (d.ContainsKey("tlabels"))
        {
            foreach (var item in d["tlabels"].AsGodotArray())
            {
                var a = item.AsGodotArray();
                m.TLabels.Add(new MapLabel { Pos = new Vector2(a[0].AsSingle(), a[1].AsSingle()), Name = a[2].AsString() });
            }
        }
        if (d.ContainsKey("rails")) ParsePolylineLists(d["rails"], m.Rails);
        if (d.ContainsKey("rbridges")) ParsePolylineLists(d["rbridges"], m.RBridges);
        if (d.ContainsKey("greens")) ParseGreens(d["greens"], m.Greens);
        return m;
    }

    private static float[] Floats(Variant v)
    {
        var a = v.AsGodotArray();
        var r = new float[a.Count];
        for (int i = 0; i < a.Count; i++) r[i] = a[i].AsSingle();
        return r;
    }

    private static List<ElevPoint> ParseElev(Variant v)
    {
        var outList = new List<ElevPoint>();
        foreach (var item in v.AsGodotArray())
        {
            var a = item.AsGodotArray();
            if (a.Count < 3) continue;
            outList.Add(new ElevPoint
            {
                Pos = new Vector2(a[0].AsSingle(), a[1].AsSingle()),
                Elevation = a[2].AsSingle(),
                Name = a.Count > 3 ? a[3].AsString() : "",
            });
        }
        return outList;
    }

    private static void ParseRoadLines(Variant v, List<RoadLine> target)
    {
        foreach (var item in v.AsGodotArray())
        {
            var a = item.AsGodotArray();
            if (a.Count < 5) continue;
            var line = new RoadLine { Width = a[0].AsSingle() };
            for (int i = 1; i + 1 < a.Count; i += 2) line.Points.Add(new Vector2(a[i].AsSingle(), a[i + 1].AsSingle()));
            target.Add(line);
        }
    }

    private static void ParseWater(Variant v, List<WaterLine> target)
    {
        foreach (var item in v.AsGodotArray())
        {
            var a = item.AsGodotArray();
            if (a.Count < 5) continue;
            var line = new WaterLine { Width = a[0].AsSingle() };
            for (int i = 1; i + 1 < a.Count; i += 2) line.Points.Add(new Vector2(a[i].AsSingle(), a[i + 1].AsSingle()));
            target.Add(line);
        }
    }

    private static void ParsePolylineLists(Variant v, List<List<Vector2>> target)
    {
        foreach (var item in v.AsGodotArray())
        {
            var a = item.AsGodotArray();
            var pts = new List<Vector2>();
            for (int i = 0; i + 1 < a.Count; i += 2) pts.Add(new Vector2(a[i].AsSingle(), a[i + 1].AsSingle()));
            if (pts.Count >= 2) target.Add(pts);
        }
    }

    private static void ParseGreens(Variant v, List<GreenArea> target)
    {
        foreach (var item in v.AsGodotArray())
        {
            var a = item.AsGodotArray();
            if (a.Count < 5) continue;
            var g = new GreenArea
            {
                Center = new Vector2(a[0].AsSingle(), a[1].AsSingle()),
                W = a[2].AsSingle(), D = a[3].AsSingle(),
                Name = a[4].AsString(),
            };
            if (a.Count > 5 && a[5].VariantType == Variant.Type.Array)
            {
                var fp = a[5].AsGodotArray();
                for (int i = 0; i + 1 < fp.Count; i += 2) g.Footprint.Add(new Vector2(fp[i].AsSingle(), fp[i + 1].AsSingle()));
            }
            if (a.Count > 6) g.Kind = a[6].AsSingle();
            target.Add(g);
        }
    }

    private static List<BuildingData> ParseBuildings(Variant v)
    {
        var list = new List<BuildingData>();
        foreach (var item in v.AsGodotArray())
        {
            var a = item.AsGodotArray();
            int npt = (a.Count - 5) / 2;
            if (npt < 3) continue;
            var b = new BuildingData
            {
                Center = new Vector2(a[0].AsSingle(), a[1].AsSingle()),
                Height = a[2].AsSingle(),
                Name = a[3].AsString(),
                Kind = a[4].AsString(),
            };
            b.Footprint = new Vector2[npt];
            for (int k = 0; k < npt; k++) b.Footprint[k] = new Vector2(a[5 + k * 2].AsSingle(), a[5 + k * 2 + 1].AsSingle());
            list.Add(b);
        }
        return list;
    }

    private static void ParseTrees(Variant v, TreeLayer trees)
    {
        var d = v.AsGodotDictionary();
        ReadPoints(d, "A", trees.A);
        ReadPoints(d, "B", trees.B);
        ReadPoints(d, "C", trees.C);
        ReadPoints(d, "AVE", trees.Ave);
        ReadPoints(d, "T", trees.T);
    }

    private static void ReadPoints(Godot.Collections.Dictionary d, string key, List<Vector2> target)
    {
        if (!d.ContainsKey(key)) return;
        foreach (var item in d[key].AsGodotArray())
        {
            var a = item.AsGodotArray();
            if (a.Count >= 2) target.Add(new Vector2(a[0].AsSingle(), a[1].AsSingle()));
        }
    }
}
