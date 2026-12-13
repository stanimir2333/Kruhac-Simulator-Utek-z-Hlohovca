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

    public void Configure(HeightField hf, OsmMap map, RoutePath route, PlayerVehicle player,
                          TrafficSystem traffic, MissionSystem missions, Passenger peter)
    {
        _hf = hf; _map = map; _route = route; _player = player; _traffic = traffic;
        _missions = missions; _peter = peter;
        ClipContents = true;
        MouseFilter = MouseFilterEnum.Ignore;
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

    public override void _Draw()
    {
        Vector2 size = Size;
        var bg = new Color(0.03f, 0.05f, 0.08f, 0.82f);
        DrawRect(new Rect2(Vector2.Zero, size), bg);
        DrawRect(new Rect2(Vector2.Zero, size), new Color(0.45f, 0.62f, 0.38f, 0.9f), false, 2);
        if (_player == null) return;

        Vector2 center = size * 0.5f;
        float scale = BigMode ? size.X / 7200f : size.X / 900f;
        Vector2 pp = new(_player.X, _player.Z);
        Vector2 ToMap(Vector2 w) => center + new Vector2(w.X - pp.X, w.Y - pp.Y) * scale;

        // cesty (len tie, ktoré môžu byť viditeľné)
        var roadColor = new Color(0.30f, 0.32f, 0.34f, 0.9f);
        foreach (var r in _map.Roads)
        {
            if (r.Points.Count < 2) continue;
            var pts = new List<Vector2>();
            foreach (var p in r.Points)
            {
                if (!BigMode && p.DistanceSquaredTo(pp) > 520f * 520f) { if (pts.Count > 1) DrawPolyline(pts.ToArray(), roadColor, 1f); pts.Clear(); continue; }
                pts.Add(ToMap(p));
            }
            if (pts.Count > 1) DrawPolyline(pts.ToArray(), roadColor, 1f);
        }

        // voda
        foreach (var w in _map.Water)
        {
            var pts = new List<Vector2>();
            foreach (var p in w.Points) pts.Add(ToMap(p));
            if (pts.Count > 1) DrawPolyline(pts.ToArray(), new Color(0.18f, 0.38f, 0.62f, 0.95f), 2.2f);
        }

        // trasa 513
        var routePts = new Vector2[GameConfig.RouteSamples + 1];
        for (int i = 0; i <= GameConfig.RouteSamples; i++) routePts[i] = ToMap(_route.Points[i]);
        DrawPolyline(routePts, new Color(1f, 0.62f, 0.12f, 0.95f), BigMode ? 2.5f : 3f);

        // kruháče
        foreach (var rb in _map.Rounds)
            DrawArc(ToMap(rb.Center), rb.Radius * scale, 0, Mathf.Tau, 24, new Color(0.9f, 0.8f, 0.3f, 0.8f), 1.5f);

        // misijná zóna
        if (_missions != null && _missions.Active >= 0 && _missions.Missions[_missions.Active].Kind == 0 && (_campaign == null || _campaign.Active < 0))
        {
            var m = _missions.Missions[_missions.Active];
            DrawArc(ToMap(m.Center), m.Radius * scale, 0, Mathf.Tau, 40, new Color(1f, 0.3f, 0.3f, 0.8f), 2f);
        }

        // kampaňový cieľ + polícia
        if (_campaign != null)
        {
            if (_campaign.HasTarget)
            {
                Vector2 tp = ToMap(_campaign.TargetPos);
                float r = Mathf.Max(4f, _campaign.TargetRadius * scale);
                DrawArc(tp, r, 0, Mathf.Tau, 40, new Color(1f, 0.72f, 0.15f, 0.95f), BigMode ? 3f : 2f);
                DrawCircle(tp, BigMode ? 5f : 4f, new Color(1f, 0.72f, 0.15f, 0.9f));
            }
            foreach (var pc in _campaign.PolicePositions)
            {
                Vector2 pt = ToMap(new Vector2(pc.X, pc.Z));
                if (pt.DistanceTo(center) > size.Length() * 0.6f) continue;
                DrawCircle(pt, BigMode ? 6f : 5f, new Color(0.25f, 0.45f, 1f, 0.95f));
                DrawCircle(pt, BigMode ? 3f : 2.5f, Colors.White);
                DrawCircle(pt, BigMode ? 6f : 5f, new Color(1f, 0.25f, 0.25f, 0.9f), false, 1.5f);
            }
        }

        // doprava
        if (_traffic != null)
        {
            foreach (var c in _traffic.Positions)
                DrawCircle(ToMap(new Vector2(c.X, c.Z)), 2.2f, new Color(0.9f, 0.9f, 0.95f, 0.9f));
        }

        // Peter
        if (_peter != null)
            DrawCircle(ToMap(_peter.Pos), 4f, new Color(1f, 0.55f, 0.1f));

        // hráč: trojuholník v smere jazdy
        float h = _player.Heading;
        Vector2 f = new(Mathf.Sin(h), Mathf.Cos(h));
        Vector2 rt = new(Mathf.Cos(h), -Mathf.Sin(h));
        var tri = new[] { center + f * 10f, center - f * 6f + rt * 5.5f, center - f * 6f - rt * 5.5f };
        DrawColoredPolygon(tri, new Color(1f, 0.85f, 0.2f));

        // sever (S = sever po slovensky)
        DrawCircle(new Vector2(size.X - 16, 16), 8, new Color(0.05f, 0.07f, 0.1f));
        DrawLine(new Vector2(size.X - 16, 21), new Vector2(size.X - 16, 11), Colors.White, 2);
    }
}
