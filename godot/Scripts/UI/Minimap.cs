using System;
using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>Kruhová minimapa: trasa, cesty, voda, kruháče, doprava, Peter, hráč.</summary>
public partial class Minimap : Control
{
    private HeightField _hf;
    private OsmMap _map;
    private RoutePath _route;
    private PlayerVehicle _player;
    private TrafficSystem _traffic;
    private MissionSystem _missions;
    private MissionManager _campaign;
    private Passenger _peter;
    private float _accum;
    public bool BigMode;

    // mešty a obálky sa stavajú raz v Configure — _Draw (20 Hz) už nealokuje
    private readonly List<Rect2> _roadBox = new();
    private Vector2[][] _roadBuf = System.Array.Empty<Vector2[]>();
    private Vector2[][] _waterBuf = System.Array.Empty<Vector2[]>();
    private Rect2[] _routeBox = System.Array.Empty<Rect2>();
    private Vector2[][] _routeChunkBuf = System.Array.Empty<Vector2[]>();
    private Vector2[] _routeFullBuf = System.Array.Empty<Vector2>();
    private readonly Vector2[] _triBuf = new Vector2[3];
    private const int RouteChunk = 64;

    // GTA IV radar: grafitový podklad, svetlé cesty, jantárová trasa
    private static readonly Color BgCol = new(0.035f, 0.040f, 0.045f, 0.86f);
    private static readonly Color FrameCol = new(0.70f, 0.70f, 0.66f, 0.85f);
    private static readonly Color RoadCol = new(0.52f, 0.53f, 0.52f, 0.9f);
    private static readonly Color WaterCol = new(0.18f, 0.38f, 0.62f, 0.95f);
    private static readonly Color RouteCol = new(0.98f, 0.72f, 0.20f, 0.95f);
    private static readonly Color RoundCol = new(0.9f, 0.8f, 0.3f, 0.8f);
    private static readonly Color ZoneCol = new(1f, 0.3f, 0.3f, 0.8f);
    private static readonly Color TargetCol = new(1f, 0.72f, 0.15f, 0.95f);
    private static readonly Color TargetFill = new(1f, 0.72f, 0.15f, 0.9f);
    private static readonly Color PoliceCol = new(0.25f, 0.45f, 1f, 0.95f);
    private static readonly Color PoliceRing = new(1f, 0.25f, 0.25f, 0.9f);
    private static readonly Color TrafficCol = new(0.9f, 0.9f, 0.95f, 0.9f);
    private static readonly Color PeterCol = new(1f, 0.55f, 0.1f);
    private static readonly Color PlayerCol = new(0.96f, 0.96f, 0.92f);
    private static readonly Color CompassBg = new(0.05f, 0.07f, 0.1f);

    public void Configure(HeightField hf, OsmMap map, RoutePath route, PlayerVehicle player,
                          TrafficSystem traffic, MissionSystem missions, Passenger peter)
    {
        _hf = hf; _map = map; _route = route; _player = player; _traffic = traffic;
        _missions = missions; _peter = peter;
        ClipContents = true;
        MouseFilter = MouseFilterEnum.Ignore;
        BuildBuffers();
    }

    private static Rect2 BoxOf(IReadOnlyList<Vector2> pts, int i0, int i1)
    {
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        for (int i = i0; i <= i1; i++)
        {
            var p = pts[i];
            if (p.X < minX) minX = p.X;
            if (p.X > maxX) maxX = p.X;
            if (p.Y < minY) minY = p.Y;
            if (p.Y > maxY) maxY = p.Y;
        }
        return new Rect2(minX, minY, maxX - minX, maxY - minY);
    }

    private void BuildBuffers()
    {
        _roadBox.Clear();
        if (_map != null)
        {
            _roadBuf = new Vector2[_map.Roads.Count][];
            for (int i = 0; i < _map.Roads.Count; i++)
            {
                var r = _map.Roads[i];
                if (r.Points.Count < 2) { _roadBox.Add(new Rect2()); continue; }
                _roadBox.Add(BoxOf(r.Points, 0, r.Points.Count - 1));
                _roadBuf[i] = new Vector2[r.Points.Count];
            }
            _waterBuf = new Vector2[_map.Water.Count][];
            for (int i = 0; i < _map.Water.Count; i++)
            {
                int n = _map.Water[i].Points.Count;
                if (n >= 2) _waterBuf[i] = new Vector2[n];
            }
        }
        if (_route != null)
        {
            int n = GameConfig.RouteSamples + 1;
            _routeFullBuf = new Vector2[n];
            int chunks = (n + RouteChunk - 1) / RouteChunk;
            _routeBox = new Rect2[chunks];
            _routeChunkBuf = new Vector2[chunks][];
            for (int c = 0; c < chunks; c++)
            {
                int i0 = c * RouteChunk;
                int i1 = Math.Min(n - 1, i0 + RouteChunk);
                _routeBox[c] = BoxOf(_route.Points, i0, i1);
                _routeChunkBuf[c] = new Vector2[i1 - i0 + 1];
            }
        }
        else
        {
            _routeBox = System.Array.Empty<Rect2>();
            _routeChunkBuf = System.Array.Empty<Vector2[]>();
            _routeFullBuf = System.Array.Empty<Vector2>();
        }
    }

    /// <summary>Napojí kampaň (10 misií): cieľ + policajné autá v _Draw.</summary>
    public void ConfigureCampaign(MissionManager campaign)
    {
        _campaign = campaign;
    }

    public override void _Process(double delta)
    {
        _accum += (float)delta;
        if (_accum < 0.05f) return;
        _accum = 0;
        QueueRedraw();
    }

    private static bool NearBox(Rect2 box, Vector2 p, float margin)
    {
        float dx = p.X < box.Position.X ? box.Position.X - p.X : (p.X > box.End.X ? p.X - box.End.X : 0f);
        float dy = p.Y < box.Position.Y ? box.Position.Y - p.Y : (p.Y > box.End.Y ? p.Y - box.End.Y : 0f);
        return dx * dx + dy * dy <= margin * margin;
    }

    public override void _Draw()
    {
        Vector2 size = Size;
        DrawRect(new Rect2(Vector2.Zero, size), BgCol);
        DrawRect(new Rect2(Vector2.Zero, size), FrameCol, false, 2);
        if (_player == null) return;

        Vector2 center = size * 0.5f;
        float scale = BigMode ? size.X / 7200f : size.X / 900f;
        Vector2 pp = new(_player.X, _player.Z);
        Vector2 Offset(Vector2 w) => center + (w - pp) * scale;
        // malá mapa ukazuje štvorec ±450 m okolo hráča (ClipContents oreže zvyšok),
        // takže cesty/úseky ďalej ako 520 m netreba transformovať ani kresliť
        const float ClipR = 520f;

        // cesty
        if (_map != null)
        {
            for (int ri = 0; ri < _map.Roads.Count; ri++)
            {
                var buf = _roadBuf[ri];
                if (buf == null) continue;
                if (!BigMode && !NearBox(_roadBox[ri], pp, ClipR)) continue;
                var pts = _map.Roads[ri].Points;
                for (int k = 0; k < pts.Count; k++)
                    buf[k] = center + (pts[k] - pp) * scale;
                DrawPolyline(buf, RoadCol, 1f);
            }

            // voda
            for (int wi = 0; wi < _map.Water.Count; wi++)
            {
                var buf = _waterBuf[wi];
                if (buf == null) continue;
                var pts = _map.Water[wi].Points;
                for (int k = 0; k < pts.Count; k++)
                    buf[k] = center + (pts[k] - pp) * scale;
                DrawPolyline(buf, WaterCol, 2.2f);
            }
        }

        // trasa 513 (v malom režime po úsekoch — kreslia sa len blízke úseky)
        if (_route != null)
        {
            if (BigMode)
            {
                int n = _routeFullBuf.Length;
                for (int i = 0; i < n; i++) _routeFullBuf[i] = Offset(_route.Points[i]);
                DrawPolyline(_routeFullBuf, RouteCol, 2.5f);
            }
            else
            {
                int n = GameConfig.RouteSamples + 1;
                for (int c = 0; c < _routeBox.Length; c++)
                {
                    if (!NearBox(_routeBox[c], pp, ClipR)) continue;
                    int i0 = c * RouteChunk, i1 = Math.Min(n - 1, i0 + RouteChunk);
                    var buf = _routeChunkBuf[c];
                    for (int i = i0; i <= i1; i++) buf[i - i0] = Offset(_route.Points[i]);
                    DrawPolyline(buf, RouteCol, 3f);
                }
            }
        }

        // kruháče
        foreach (var rb in _map.Rounds)
            DrawArc(Offset(rb.Center), rb.Radius * scale, 0, Mathf.Tau, 24, RoundCol, 1.5f);

        // misijná zóna
        if (_missions != null && _missions.Active >= 0 && _missions.Missions[_missions.Active].Kind == 0 && (_campaign == null || _campaign.Active < 0))
        {
            var m = _missions.Missions[_missions.Active];
            DrawArc(Offset(m.Center), m.Radius * scale, 0, Mathf.Tau, 40, ZoneCol, 2f);
        }

        // kampaňový cieľ + polícia
        if (_campaign != null)
        {
            if (_campaign.HasTarget)
            {
                Vector2 tp = Offset(_campaign.TargetPos);
                float r = Mathf.Max(4f, _campaign.TargetRadius * scale);
                DrawArc(tp, r, 0, Mathf.Tau, 40, TargetCol, BigMode ? 3f : 2f);
                DrawCircle(tp, BigMode ? 5f : 4f, TargetFill);
            }
            foreach (var pc in _campaign.PolicePositions)
            {
                Vector2 pt = Offset(new Vector2(pc.X, pc.Z));
                if (pt.DistanceTo(center) > size.Length() * 0.6f) continue;
                DrawCircle(pt, BigMode ? 6f : 5f, PoliceCol);
                DrawCircle(pt, BigMode ? 3f : 2.5f, Colors.White);
                DrawCircle(pt, BigMode ? 6f : 5f, PoliceRing, false, 1.5f);
            }
        }

        // doprava
        if (_traffic != null)
        {
            foreach (var c in _traffic.Positions)
                DrawCircle(center + (new Vector2(c.X, c.Z) - pp) * scale, 2.2f, TrafficCol);
        }

        // Peter
        if (_peter != null)
            DrawCircle(Offset(_peter.Pos), 4f, PeterCol);

        // hráč: trojuholník v smere jazdy
        float h = _player.Heading;
        Vector2 f = new(Mathf.Sin(h), Mathf.Cos(h));
        Vector2 rt = new(Mathf.Cos(h), -Mathf.Sin(h));
        _triBuf[0] = center + f * 10f;
        _triBuf[1] = center - f * 6f + rt * 5.5f;
        _triBuf[2] = center - f * 6f - rt * 5.5f;
        DrawColoredPolygon(_triBuf, PlayerCol);

        // sever (S = sever po slovensky)
        DrawCircle(new Vector2(size.X - 16, 16), 8, CompassBg);
        DrawLine(new Vector2(size.X - 16, 21), new Vector2(size.X - 16, 11), Colors.White, 2);
    }
}
