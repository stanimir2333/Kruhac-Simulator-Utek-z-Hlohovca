using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// 8-stanícové rádio z public/audio/manifest.json. Q/E prepína stanicu,
/// X mutuje. Streamy sa načítavajú priamo z MP3/WAV dát (bez importu).
/// Port src/audio/radio.js.
/// </summary>
public partial class RadioSystem : Node
{
    private sealed class Station
    {
        public string Name = "";
        public string Path = "";
    }

    private readonly List<Station> _stations = new();
    private AudioStreamPlayer _player;
    private int _idx;
    public bool MusicOn = true;
    public bool MasterMuted;

    public int StationCount => _stations.Count;
    public int Index => _idx;

    public string DisplayName
    {
        get
        {
            string n = _stations.Count > 0 ? _stations[_idx].Name : "RÁDIO HLOHOVEC (offline)";
            if (!MusicOn || MasterMuted) n += " · VYP.";
            return _stations.Count > 0 ? $"{n}  [{_idx + 1}/{_stations.Count}]" : n;
        }
    }

    public void Init(Node parent)
    {
        _player = new AudioStreamPlayer { VolumeDb = -10f, Bus = "Master" };
        parent.AddChild(_player);
        _player.Finished += Next;
        LoadManifest();
    }

    private void LoadManifest()
    {
        const string path = "res://Audio/manifest.json";
        if (!FileAccess.FileExists(path)) return;
        var json = new Json();
        if (json.Parse(FileAccess.GetFileAsString(path)) != Error.Ok) return;
        foreach (var item in json.Data.AsGodotArray())
        {
            var d = item.AsGodotDictionary();
            string file = d.ContainsKey("file") ? d["file"].AsString() : "";
            if (file.StartsWith("audio/")) file = file[6..];
            _stations.Add(new Station
            {
                Name = d.ContainsKey("name") ? d["name"].AsString() : "RÁDIO",
                Path = "res://Audio/" + file,
            });
        }
        GD.Print($"[rádio] {_stations.Count} staníc z manifestu");
        // ôsma stanica: Caramelldansen (bonusová stopa, manifest ju neobsahuje)
        const string caramel = "res://Audio/caramelldansen.mp3";
        if (FileAccess.FileExists(caramel))
            _stations.Add(new Station { Name = "RÁDIO CARAMELLDANSEN", Path = caramel });
    }

    public void Play()
    {
        if (_stations.Count == 0 || _player == null) return;
        var st = _stations[_idx];
        AudioStream stream = LoadStream(st.Path);
        if (stream == null) return;
        _player.Stream = stream;
        if (MusicOn && !MasterMuted) _player.Play();
    }

    private static AudioStream LoadStream(string path)
    {
        if (path.EndsWith(".wav"))
        {
            var wav = ResourceLoader.Load<AudioStreamWav>(path);
            if (wav != null) return wav;
            if (!FileAccess.FileExists(path)) return null;
            return AudioStreamWav.LoadFromFile(path, new Godot.Collections.Dictionary());
        }
        var mp3 = ResourceLoader.Load<AudioStreamMP3>(path);
        if (mp3 != null) return mp3;
        if (!FileAccess.FileExists(path)) return null;
        return new AudioStreamMP3 { Data = FileAccess.GetFileAsBytes(path) };
    }

    public void Next()
    {
        if (_stations.Count == 0) return;
        _idx = (_idx + 1) % _stations.Count;
        Play();
    }

    public void Prev()
    {
        if (_stations.Count == 0) return;
        _idx = (_idx - 1 + _stations.Count) % _stations.Count;
        Play();
    }

    public void ToggleMusic()
    {
        MusicOn = !MusicOn;
        if (_player == null) return;
        if (!MusicOn) _player.Stop();
        else if (_player.Stream != null) _player.Play();
    }
}
