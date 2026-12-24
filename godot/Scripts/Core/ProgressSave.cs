using System;
using Godot;

namespace Kruhac;

/// <summary>
/// Ukladá postup hry medzi spusteniami: splnené misie kampane, najlepší drift
/// a meno hráča. Súbor user://kruhac_progress.cfg (nastavenia sú zvlášť).
/// </summary>
public static class ProgressSave
{
    private const string Path = "user://kruhac_progress.cfg";
    public const int MissionCount = 10;

    public static readonly bool[] MissionDone = new bool[MissionCount];
    public static float BestDrift;
    public static string PlayerName = "";
    private static bool _loaded;

    /// <summary>Načíta uložený postup (raz za beh).</summary>
    public static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        var cfg = new ConfigFile();
        if (cfg.Load(Path) != Error.Ok) return;
        for (int i = 0; i < MissionCount; i++)
            MissionDone[i] = cfg.GetValue("campaign", $"m{i}", false).AsBool();
        BestDrift = Mathf.Max(0f, cfg.GetValue("game", "best_drift", 0f).AsSingle());
        PlayerName = cfg.GetValue("game", "player_name", "").AsString();
        if (PlayerName.Length > 14) PlayerName = PlayerName[..14];
    }

    public static void Save()
    {
        var cfg = new ConfigFile();
        for (int i = 0; i < MissionCount; i++)
            cfg.SetValue("campaign", $"m{i}", MissionDone[i]);
        cfg.SetValue("game", "best_drift", BestDrift);
        cfg.SetValue("game", "player_name", PlayerName ?? "");
        cfg.Save(Path);
    }

    public static void SetMissionDone(int index)
    {
        if (index < 0 || index >= MissionCount) return;
        if (MissionDone[index]) return;
        MissionDone[index] = true;
        Save();
    }

    public static bool AllMissionsDone()
    {
        for (int i = 0; i < MissionCount; i++)
            if (!MissionDone[i]) return false;
        return true;
    }

    public static void SetBestDrift(float value)
    {
        if (value <= BestDrift) return;
        BestDrift = value;
        Save();
    }

    public static void SetPlayerName(string name)
    {
        name = (name ?? "").Trim();
        if (name.Length > 14) name = name[..14];
        if (name == PlayerName) return;
        PlayerName = name;
        Save();
    }
}
