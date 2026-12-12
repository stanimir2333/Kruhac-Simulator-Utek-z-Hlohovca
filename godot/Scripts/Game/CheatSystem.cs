using System;
using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// GTA-style písané cheat kódy. Buffer skladá písmená; presná zhoda kód spustí.
/// Single-key skratky sa potláčajú, kým buffer smeruje ku kódu (1,1 s okno).
/// Port src/game/cheats.js.
/// </summary>
public partial class CheatSystem : Node
{
    public sealed class Api
    {
        public PlayerVehicle Car;
        public Passenger Peter;
        public HeightField Hf;
        public RoutePath Route;
        public Action<string> Toast = _ => { };
        public Func<bool> Playing = () => true;
        public Action OnWarp = () => { };
        public Action<bool> SetDay = _ => { };
        public Func<bool> IsDay = () => true;
        public Action ToggleTimeFreeze = () => { };
        public Action ToggleSnow = () => { };
        public Action ToggleStorm = () => { };
    }

    private static readonly (string Code, string Name)[] Defs =
    {
        ("NOCLIP", "GHOST CAM"),
        ("WARPZAMOK", "HLOHOVEC CASTLE"),
        ("WARPURBANEK", "URBÁNEK VIEWPOINT"),
        ("WARPBRIDGE", "VÁH BRIDGE"),
        ("WARPSTATION", "RAILWAY STATION"),
        ("WARPPETER", "PETER · MISIE"),
        ("FIXCAR", "REPAIR + RIGHT"),
        ("HESOYAM", "REPAIR + RIGHT"),
        ("TURBO", "TURBO BOOST"),
        ("BURKA", "BÚRKA"),
        ("DENNY", "DEŇ"),
        ("NOCNY", "NOC"),
        ("STOPCAS", "ZASTAV ČAS"),
        ("ZIMA", "SNEH / ZIMA"),
    };

    private string _buf = "";
    private ulong _lockUntil;
    private static readonly int MaxLen = LongestCode();

    public bool Locked => Time.GetTicksMsec() < _lockUntil;
    public string Buffer => _buf;
    /// <summary>Posledný stisk dokončil cheat (vtedy sa nemá spustiť single-key skratka).</summary>
    public bool LastMatched { get; private set; }

    private static int LongestCode()
    {
        int m = 0;
        foreach (var d in Defs) m = Math.Max(m, d.Code.Length);
        return m;
    }

    /// <summary>Spracuje písmenový stisk. true = stisk patrí písaniu cheatu.</summary>
    public bool Key(char c, Api api)
    {
        LastMatched = false;
        _buf += char.ToLowerInvariant(c);
        if (_buf.Length > MaxLen) _buf = _buf[^MaxLen..];
        string upper = _buf.ToUpperInvariant();

        foreach (var d in Defs)
        {
            if (d.Code == upper)
            {
                _buf = "";
                _lockUntil = 0;
                LastMatched = true;
                Run(d.Code, d.Name, api);
                return true;
            }
        }
        bool prefix = false;
        foreach (var d in Defs)
            if (d.Code.Length >= upper.Length && d.Code.StartsWith(upper)) { prefix = true; break; }
        if (!prefix) { _buf = ""; return false; }
        if (_buf.Length >= 2) _lockUntil = Time.GetTicksMsec() + 1100;
        return true;
    }

    public void Cancel() { _buf = ""; _lockUntil = 0; }

    private void Run(string code, string name, Api api)
    {
        api.Toast?.Invoke("CHEAT: " + name);
        if (!(api.Playing?.Invoke() ?? true) || api.Car == null) return;
        switch (code)
        {
            case "NOCLIP":
                api.Car.Noclip = !api.Car.Noclip;
                api.Toast?.Invoke(api.Car.Noclip
                    ? "GHOST CAM: W/S + A/D, SPACE hore, SHIFT dole, E sprint"
                    : "GHOST CAM: VYPNUTÝ");
                break;
            case "WARPZAMOK": WarpTo(api, GameConfig.LandmarkCastle); break;
            case "WARPURBANEK": WarpTo(api, GameConfig.LandmarkUrban); break;
            case "WARPBRIDGE":
            {
                float s = Mathf.Max(4, api.Route.BridgeS0 - 22);
                Vector2 q = api.Route.Pose(s, 0, out float h);
                float y = api.Hf.WheelGroundY(q.X, q.Y, s, 0);
                api.Car.ResetTo(q.X, q.Y, y, h);
                api.OnWarp?.Invoke();
                break;
            }
            case "WARPSTATION": WarpTo(api, GameConfig.LandmarkStation); break;
            case "WARPPETER":
                if (api.Peter != null) WarpTo(api, api.Peter.Pos);
                break;
            case "FIXCAR":
            case "HESOYAM":
            {
                float s = api.Route.NearestS(new Vector2(api.Car.X, api.Car.Z));
                Vector2 q = api.Route.Pose(s, 0, out float h);
                api.Car.ResetTo(q.X, q.Y, api.Hf.WheelGroundY(q.X, q.Y, s, 0), h);
                api.Car.Repair();
                api.OnWarp?.Invoke();
                api.Toast?.Invoke("OPRAVENÉ · motor beží · kolesá na teréne");
                break;
            }
            case "TURBO":
                api.Car.ToggleTurbo();
                api.Toast?.Invoke(api.Car.TurboOn ? "TURBO ZAPNUTÉ" : "TURBO VYPNUTÉ");
                break;
            case "BURKA": api.ToggleStorm?.Invoke(); break;
            case "DENNY": api.SetDay?.Invoke(true); break;
            case "NOCNY": api.SetDay?.Invoke(false); break;
            case "STOPCAS": api.ToggleTimeFreeze?.Invoke(); break;
            case "ZIMA": api.ToggleSnow?.Invoke(); break;
        }
    }

    private static void WarpTo(Api api, Vector2 p)
    {
        float s = api.Route.NearestS(p);
        Vector2 q = api.Route.Pose(s, 0, out float h);
        float y = api.Hf.WheelGroundY(q.X, q.Y, s, 0);
        api.Car.ResetTo(q.X, q.Y, y, h);
        api.OnWarp?.Invoke();
    }
}
