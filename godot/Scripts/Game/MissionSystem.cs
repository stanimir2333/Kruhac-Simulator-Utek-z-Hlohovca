using Godot;

namespace Kruhac;

/// <summary>
/// Dve misie od Petra: drift na Urbánku a prejazd mosta nad 180 km/h.
/// Port definícií z src/game/missions.js.
/// </summary>
public partial class MissionSystem : Node
{
    public sealed class Mission
    {
        public string Name = "";
        public string Hint = "";
        public int Kind;          // 0 = drift v zóne, 1 = most
        public Vector2 Center;
        public float Radius;
        public float Target;
        public float Limit;
    }

    public readonly Mission[] Missions =
    {
        new()
        {
            Name = "MISIA 1 · URBÁNEK DOWNHILL DRIFT", Kind = 0,
            Center = GameConfig.LandmarkUrban, Radius = 430, Target = 2500, Limit = 240,
            Hint = "2 500 drift bodov · ručná brzda = SPACE",
        },
        new()
        {
            Name = "MISIA 2 · VÁH BRIDGE DASH", Kind = 1,
            Center = Vector2.Zero, Radius = 180, Target = 0, Limit = 45,
            Hint = "prejdi most > 180 km/h · zábradlie sa nedotýkať",
        },
    };

    public int Active { get; private set; } = -1;
    public float TimeLeft { get; private set; }
    public string StatLine { get; private set; } = "";
    public float Progress { get; private set; }
    public bool Finished { get; private set; }

    private float _driftGain;
    private float _lastDrift;
    private bool _bridgeEntered;
    private float _minBridgeKmh = 999f;
    private float _zonePulse;

    public void StartMission(int index, PlayerVehicle p)
    {
        Active = index % Missions.Length;
        TimeLeft = Missions[Active].Limit;
        Finished = false;
        StatLine = "";
        Progress = 0;
        _driftGain = 0;
        _lastDrift = p.DriftTotal;
        _bridgeEntered = false;
        _minBridgeKmh = 999f;
        _zonePulse = 0;
    }

    public void Cancel()
    {
        Active = -1;
        Finished = false;
    }

    public void UpdateMission(float dt, PlayerVehicle p, RoutePath route, Hud hud)
    {
        if (Active < 0) return;
        var m = Missions[Active];
        TimeLeft -= dt;
        _zonePulse += dt;
        Vector2 pp = new(p.X, p.Z);

        if (m.Kind == 0)
        {
            bool inZone = pp.DistanceTo(m.Center) <= m.Radius;
            float cur = p.DriftTotal;
            if (inZone && cur > _lastDrift) _driftGain += cur - _lastDrift;
            _lastDrift = cur;
            Progress = Mathf.Clamp(_driftGain / m.Target, 0, 1);
            StatLine = $"{_driftGain:F0} / {m.Target:F0} b · {(inZone ? "v zóne" : "choď na Urbánek")} · {Mathf.Max(0, TimeLeft):F0} s";
            if (_driftGain >= m.Target)
            {
                hud.Toast("MISIA SPLNENÁ · Urbánek drift!");
                hud.PeterSay("PETER: Paráda! Drift jak hrom. Dám ti ďalšiu, keď povieš [F].", 6);
                Active = -1;
                Finished = true;
                return;
            }
        }
        else
        {
            float s = route.NearestS(pp);
            bool onBridge = s >= route.BridgeS0 && s <= route.BridgeS1;
            if (onBridge) _bridgeEntered = true;
            if (_bridgeEntered && onBridge) _minBridgeKmh = Mathf.Min(_minBridgeKmh, p.Kmh);
            Progress = _bridgeEntered
                ? Mathf.Clamp((s - route.BridgeS0) / Mathf.Max(1, route.BridgeS1 - route.BridgeS0), 0, 1)
                : 0;
            StatLine = _bridgeEntered
                ? $"min {_minBridgeKmh:F0} km/h · cieľ 180 · {Mathf.Max(0, TimeLeft):F0} s"
                : $"čakám na most · {Mathf.Max(0, TimeLeft):F0} s";
            if (_bridgeEntered && s > route.BridgeS1 + 5)
            {
                if (_minBridgeKmh >= 180f)
                {
                    hud.Toast("MISIA SPLNENÁ · Váh bridge dash!");
                    hud.PeterSay("PETER: Most jak guma, ale prešiel si! Klobúk dole.", 6);
                }
                else
                {
                    hud.Toast("MISIA ZLYHALA · pod 180 km/h na moste");
                    hud.PeterSay("PETER: Nevadí, stane sa. Vydýchni a skús znova [F].", 6);
                }
                Active = -1;
                Finished = true;
                return;
            }
        }

        if (TimeLeft <= 0)
        {
            hud.Toast("MISIA ZLYHALA · čas vypršal");
            hud.PeterSay("PETER: Čas! Skús to znova, tentokrát bez zastavenia.", 5);
            Active = -1;
            Finished = true;
        }
    }

    public Vector2 ActiveZoneCenter => Active >= 0 && Missions[Active].Kind == 0 ? Missions[Active].Center : new Vector2(99999, 99999);
    public float ActiveZoneRadius => Active >= 0 ? Missions[Active].Radius : 0;
}
