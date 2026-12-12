using Godot;

namespace Kruhac;

/// <summary>
/// Procedurálne SFX (bez externých súborov): motor podľa otáčok, klaksón,
/// šmyk pneumatík, náraz a turbo pískanie. Port myšlienky src/audio/sfx.js.
/// </summary>
public partial class SfxSystem : Node
{
    private AudioStreamPlayer _engine;
    private AudioStreamPlayer _skid;
    private AudioStreamPlayer _horn;
    private AudioStreamPlayer _crash;
    private AudioStreamPlayer _turbo;
    private AudioStreamPlayer _gun;
    private AudioStreamPlayer _reload;
    private bool _muted;

    public void Init(Node parent)
    {
        _engine = Add(parent, MakeWav(EngineLoop(), loop: true), -18f);
        _skid = Add(parent, MakeWav(SkidLoop(), loop: true), -60f);
        _horn = Add(parent, MakeWav(HornWave(), loop: false), -10f);
        _crash = Add(parent, MakeWav(CrashWave(), loop: false), -6f);
        _turbo = Add(parent, MakeWav(TurboWhine(), loop: true), -60f);
        _gun = Add(parent, MakeWav(GunWave(0.6f), loop: false), -8f);
        _reload = Add(parent, MakeWav(ReloadWave(), loop: false), -14f);
        _engine.Play();
        _skid.Play();
        _turbo.Play();
    }

    private static AudioStreamPlayer Add(Node parent, AudioStream stream, float db)
    {
        var p = new AudioStreamPlayer { Stream = stream, VolumeDb = db };
        parent.AddChild(p);
        return p;
    }

    public void UpdateEngine(float rpm, float throttle, bool drifting, bool turbo, bool handbrake)
    {
        if (_engine == null) return;
        _engine.PitchScale = Mathf.Clamp(rpm / 900f, 0.8f, 4.6f);
        _engine.VolumeDb = _muted ? -80 : -20f + throttle * 5f;
        _skid.VolumeDb = _muted ? -80 : (drifting || handbrake ? -11f : -60f);
        _turbo.VolumeDb = _muted ? -80 : (turbo ? -26f + throttle * 6f : -60f);
        _turbo.PitchScale = Mathf.Clamp(rpm / 1400f, 0.7f, 5f);
    }

    public void Horn()
    {
        if (_muted || _horn == null) return;
        _horn.Play();
    }

    public void Crash(float impact)
    {
        if (_muted || _crash == null) return;
        _crash.VolumeDb = Mathf.Clamp(-16f + impact * 12f, -30f, 0f);
        _crash.Play();
    }

    public void Gunshot(float power = 0.7f)
    {
        if (_muted || _gun == null) return;
        _gun.VolumeDb = Mathf.Lerp(-14f, -2f, Mathf.Clamp(power, 0, 1));
        _gun.PitchScale = 0.94f + GD.Randf() * 0.12f;
        _gun.Play();
    }

    public void Reload()
    {
        if (_muted || _reload == null) return;
        _reload.Play();
    }

    public void SetMuted(bool muted)
    {
        _muted = muted;
        if (muted)
        {
            foreach (var p in new[] { _engine, _skid, _horn, _crash, _turbo }) p?.Stop();
        }
        else
        {
            _engine?.Play();
            _skid?.Play();
            _turbo?.Play();
        }
    }

    // ---------- syntéza ----------
    private const int Rate = 22050;

    private static AudioStreamWav MakeWav(float[] samples, bool loop)
    {
        var wav = new AudioStreamWav
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = Rate,
            Stereo = false,
            LoopMode = loop ? AudioStreamWav.LoopModeEnum.Forward : AudioStreamWav.LoopModeEnum.Disabled,
            LoopBegin = 0,
            LoopEnd = samples.Length,
        };
        var bytes = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++)
        {
            short v = (short)(Mathf.Clamp(samples[i], -1f, 1f) * 32767f);
            bytes[i * 2] = (byte)(v & 0xff);
            bytes[i * 2 + 1] = (byte)((v >> 8) & 0xff);
        }
        wav.Data = bytes;
        return wav;
    }

    private static float[] EngineLoop()
    {
        int n = Rate / 2;                 // 0,5 s
        var s = new float[n];
        var rng = new RandomNumberGenerator { Seed = 7 };
        float f0 = 46f;                   // 23 cyklov za 0,5 s = bezšvový loop
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            float v = 0;
            for (int h = 1; h <= 8; h++) v += Mathf.Sin(Mathf.Tau * f0 * h * t) / (h * 1.4f);
            v = v * 0.4f + rng.RandfRange(-0.02f, 0.02f);
            s[i] = v;
        }
        return s;
    }

    private static float[] SkidLoop()
    {
        int n = Rate / 2;
        var s = new float[n];
        var rng = new RandomNumberGenerator { Seed = 13 };
        float prev = 0;
        for (int i = 0; i < n; i++)
        {
            float noise = rng.RandfRange(-1f, 1f);
            prev = prev * 0.72f + noise * 0.28f;      // dolná priepust
            s[i] = prev * 0.5f * (0.7f + 0.3f * Mathf.Sin(Mathf.Tau * 7f * i / Rate));
        }
        return s;
    }

    private static float[] HornWave()
    {
        int n = (int)(Rate * 0.45f);
        var s = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            float env = Mathf.Min(1, t * 40) * Mathf.Min(1, (0.45f - t) * 12);
            s[i] = (Mathf.Sin(Mathf.Tau * 415 * t) * 0.5f + Mathf.Sin(Mathf.Tau * 523 * t) * 0.35f) * env;
        }
        return s;
    }

    private static float[] CrashWave()
    {
        int n = (int)(Rate * 0.35f);
        var s = new float[n];
        var rng = new RandomNumberGenerator { Seed = 21 };
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            float env = Mathf.Exp(-t * 11f);
            s[i] = rng.RandfRange(-1f, 1f) * env * 0.8f;
        }
        return s;
    }

    private static float[] TurboWhine()
    {
        int n = Rate / 2;
        var s = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            s[i] = Mathf.Sin(Mathf.Tau * 220 * t) * 0.18f + Mathf.Sin(Mathf.Tau * 440 * t) * 0.08f;
        }
        return s;
    }

    private static float[] GunWave(float power)
    {
        int n = (int)(Rate * 0.20f);
        var s = new float[n];
        var rng = new RandomNumberGenerator { Seed = 31 };
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            float env = Mathf.Exp(-t * 32f);
            float thump = Mathf.Sin(Mathf.Tau * (120f - t * 220f) * t) * Mathf.Exp(-t * 22f);
            s[i] = (rng.RandfRange(-1f, 1f) * 0.7f + thump * 0.6f) * env * power;
        }
        return s;
    }

    private static float[] ReloadWave()
    {
        int n = (int)(Rate * 0.16f);
        var s = new float[n];
        var rng = new RandomNumberGenerator { Seed = 41 };
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            float click = Mathf.Exp(-Mathf.Abs(t - 0.02f) * 220f) + Mathf.Exp(-Mathf.Abs(t - 0.10f) * 180f);
            s[i] = rng.RandfRange(-1f, 1f) * click * 0.5f;
        }
        return s;
    }
}
