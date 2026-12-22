using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using Godot;

namespace Kruhac;

/// <summary>
/// Peer-to-peer multiplayer cez WebRTC s 4-znakovými kódmi miestností.
/// Signalizácia (výmena SDP a ICE kandidátov) ide cez verejný PeerJS cloud
/// (wss://0.peerjs.com/peerjs); samotné dáta áut tečú priamo medzi hráčmi.
/// Hostiteľ má id "kruhac-sim-&lt;KÓD&gt;", hráči "kruhac-sim-&lt;KÓD&gt;-cXXXX".
/// Topológia je hviezda: klienti posielajú stav hostiteľovi, ten ho preposiela
/// ostatným. Max 4 hráči v miestnosti (host + 3).
/// Spúšťa sa z menu (meno + HOSTOVAŤ / PRIPOJIŤ SA), alebo cez CLI:
/// --mp-host --mp-code=ABCD --mp-join=ABCD --mp-name=Meno (na headless test).
/// </summary>
public partial class MultiplayerManager : Node
{
    public const int MaxPlayers = 4;
    private const string SignalUrl = "wss://0.peerjs.com:443/peerjs";
    private const string SignalKey = "peerjs";
    private const string SignalVersion = "1.5.5";
    private const string RoomPrefix = "kruhac-sim-";
    // bez I, O, 0, 1 — ľahko sa číta a prepisuje z obrazovky
    private const string CodeChars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private const float StateInterval = 1f / 15f;
    private const float HeartbeatInterval = 5f;
    private const float JoinTimeout = 18f;
    private const float HelloTimeout = 20f;

    private static readonly Color[] CarColors =
    {
        new(1f, 0.36f, 0.02f), new(0.16f, 0.62f, 0.95f),
        new(0.35f, 0.85f, 0.35f), new(0.85f, 0.32f, 0.92f),
    };

    public bool InRoom => _role != Role.None;
    public bool IsHost => _role == Role.Host;
    public int LocalId { get; private set; } = -1;
    public string RoomCode => _code;
    public int PlayerCount => _names.Count;
    public string LocalName { get; private set; } = "Hráč";

    /// <summary>Hra môže začať: hostiteľ po otvorení signálu, klient po welcome.</summary>
    public Action SessionReady;

    private enum Role { None, Host, Client }

    private sealed class PeerSession
    {
        public string PeerId;
        public int PlayerId = -1;
        public string Name;
        public WebRtcPeerConnection Pc;
        public WebRtcDataChannel Channel;
        public bool RemoteSet;
        public bool HelloSent;
        public bool Hello;
        public bool Welcome;
        public string ConnId;
        public float Age;
        public readonly List<(string Mid, int Idx, string Cand)> Pending = new();
    }

    private Role _role = Role.None;
    private string _code = "";
    private string _signalingId = "";
    private string _token = "";
    private string _forcedCode;
    private WebSocketPeer _ws;
    private bool _connecting, _signalingOpen;
    private int _codeRetries;
    private float _heartbeatT, _stateT, _joinTimer;

    private readonly Dictionary<string, PeerSession> _peers = new();
    private readonly Dictionary<int, RemoteCar> _remoteCars = new();
    private readonly Dictionary<int, string> _names = new();
    private readonly HashSet<int> _rxSeen = new();
    private readonly RandomNumberGenerator _rng = new();

    private PlayerVehicle _player;
    private Hud _hud;
    private Node3D _world;
    private Func<bool> _gameRunning = () => true;

    public void Init(PlayerVehicle player, Hud hud, Node3D world, Func<bool> gameRunning)
    {
        _player = player;
        _hud = hud;
        _world = world;
        if (gameRunning != null) _gameRunning = gameRunning;
        _rng.Randomize();
        GD.Print("[net] multiplayer pripravený · WebRTC + PeerJS cloud · 4-znakové kódy");
    }

    // ---------- API Z MENU ----------

    public void HostGame(string playerName, string forcedCode = null)
    {
        Leave();
        LocalName = CleanName(playerName);
        _forcedCode = string.IsNullOrEmpty(forcedCode) ? null : NormalizeCode(forcedCode);
        _codeRetries = 0;
        _role = Role.Host;
        LocalId = 0;
        _names.Clear();
        _names[0] = LocalName;
        _code = _forcedCode ?? RandomCode();
        _signalingId = RoomPrefix + _code;
        _token = Guid.NewGuid().ToString("N");
        SetStatus($"Vytváram miestnosť {_code}…");
        _hud?.SetNetInfo(true, $"MIESTNOSŤ {_code} · HRÁČI 1/{MaxPlayers}");
        ConnectSignal();
    }

    public void JoinGame(string playerName, string code)
    {
        string norm = NormalizeCode(code);
        if (norm.Length != 4)
        {
            _hud?.SetMpStatus("Zadaj 4-znakový kód miestnosti (A–Z, 2–9).", true);
            return;
        }
        Leave();
        LocalName = CleanName(playerName);
        _role = Role.Client;
        LocalId = -1;
        _code = norm;
        _names.Clear();
        _signalingId = RoomPrefix + _code + "-c" + RandChars(5);
        _token = Guid.NewGuid().ToString("N");
        _joinTimer = 0;
        SetStatus($"Pripájam sa do miestnosti {_code}…");
        ConnectSignal();
    }

    public void Leave()
    {
        bool was = InRoom;
        if (_ws != null)
        {
            try { _ws.Close(); } catch { /* už zatvorené */ }
        }
        _ws = null;
        _connecting = false;
        _signalingOpen = false;
        foreach (var s in _peers.Values)
        {
            try { s.Channel?.Close(); } catch { /* ignore */ }
            try { s.Pc?.Close(); } catch { /* ignore */ }
        }
        _peers.Clear();
        foreach (var car in _remoteCars.Values)
            if (IsInstanceValid(car)) car.QueueFree();
        _remoteCars.Clear();
        _names.Clear();
        _rxSeen.Clear();
        _role = Role.None;
        LocalId = -1;
        _code = "";
        _signalingId = "";
        _heartbeatT = _stateT = _joinTimer = 0;
        _hud?.SetNetInfo(false, "");
        if (was) GD.Print("[net] odchod z miestnosti");
    }

    public override void _ExitTree()
    {
        Leave();
    }

    // ---------- SIGNALIZÁCIA (PeerJS cloud) ----------

    private void ConnectSignal()
    {
        _ws = new WebSocketPeer { HeartbeatInterval = 7000 };
        _connecting = true;
        _signalingOpen = false;
        _heartbeatT = 0;
        string url = $"{SignalUrl}?key={SignalKey}&id={Uri.EscapeDataString(_signalingId)}&token={_token}&version={SignalVersion}";
        Error err = _ws.ConnectToUrl(url);
        if (err != Error.Ok)
        {
            _ws = null;
            _connecting = false;
            Fail("Nepodarilo sa spojiť so signálnym serverom.");
            return;
        }
        GD.Print($"[net] signál {_signalingId} · pripájam sa");
    }

    private void SendSignal(string type, string dst, Dictionary<string, object> payload)
    {
        if (_ws == null || !_signalingOpen) return;
        if (_ws.GetReadyState() != WebSocketPeer.State.Open)
        {
            GD.PrintErr($"[net] SendSignal {type}: signál nie je OPEN ({_ws.GetReadyState()})");
            return;
        }
        var msg = new Dictionary<string, object> { ["type"] = type };
        if (dst != null) msg["dst"] = dst;
        if (payload != null) msg["payload"] = payload;
        _ws.SendText(JsonSerializer.Serialize(msg));
    }

    private void PollSignal(float dt)
    {
        if (_ws == null) return;
        _ws.Poll();
        var st = _ws.GetReadyState();
        if (st == WebSocketPeer.State.Open)
        {
            if (!_signalingOpen)
            {
                _signalingOpen = true;
                _connecting = false;
                OnSignalOpen();
            }
            if (_ws == null) return;
            while (_ws != null && _ws.GetAvailablePacketCount() > 0)
            {
                byte[] pkt = _ws.GetPacket();
                HandleSignal(Encoding.UTF8.GetString(pkt));
            }
            if (_ws == null) return;
            _heartbeatT += dt;
            if (_heartbeatT >= HeartbeatInterval)
            {
                _heartbeatT = 0;
                SendSignal("HEARTBEAT", null, null);
            }
        }
        else if (st == WebSocketPeer.State.Closed && _connecting)
        {
            _connecting = false;
            _ws = null;
            Fail("Signálny server nie je dostupný. Skontroluj internet.");
            return;
        }
        else if (st == WebSocketPeer.State.Closed && _ws != null && _signalingOpen)
        {
            GD.PrintErr($"[net] signál zatvorený: kód {_ws.GetCloseCode()} · {_ws.GetCloseReason()}");
            _ws = null;
            _signalingOpen = false;
            Fail("Signálne spojenie sa prerušilo.");
            return;
        }
    }

    private void OnSignalOpen()
    {
        GD.Print($"[net] signál pripojený ({_signalingId})");
        if (IsHost)
        {
            SetStatus($"KÓD MIESTNOSTI: {_code} · čakám na hráčov (1/{MaxPlayers})");
            UpdateInfo();
            GD.Print($"[net] host pripravený · kód {_code}");
            SessionReady?.Invoke();
            return;
        }
        if (_role == Role.Client)
        {
            var hostId = RoomPrefix + _code;
            var s = new PeerSession { PeerId = hostId, ConnId = NewConnId() };
            _peers[hostId] = s;
            CreatePc(s);
            s.Channel = s.Pc.CreateDataChannel("kruhac", new Godot.Collections.Dictionary());
            s.Channel.WriteMode = WebRtcDataChannel.WriteModeEnum.Text;
            s.Pc.SessionDescriptionCreated += (type, sdp) =>
            {
                if (type != "offer") return;
                s.Pc.SetLocalDescription(type, sdp);
                SendSignal("OFFER", hostId, SdpPayload("offer", sdp, s.ConnId, true));
                GD.Print($"[net] offer odoslaný hostiteľovi {hostId}");
            };
            s.Pc.IceCandidateCreated += (media, index, name) =>
            {
                if (string.IsNullOrEmpty(name)) return;
                SendSignal("CANDIDATE", hostId, CandPayload(media, index, name, s.ConnId));
            };
            Error err = s.Pc.CreateOffer();
            if (err != Error.Ok)
            {
                GD.PrintErr($"[net] CreateOffer zlyhal: {err}");
                Fail("Nepodarilo sa vytvoriť WebRTC ponuku.");
            }
        }
    }

    private void HandleSignal(string text)
    {
        JsonElement root;
        try
        {
            using var doc = JsonDocument.Parse(text);
            root = doc.RootElement.Clone();
        }
        catch (Exception e)
        {
            GD.PrintErr($"[net] zlá správa zo signálu: {e.Message}");
            return;
        }
        if (root.ValueKind != JsonValueKind.Object) return;
        string type = Str(root, "type") ?? "";
        GD.Print($"[net] <- signál {type} od {(Str(root, "src") ?? "server")}");
        switch (type)
        {
            case "OPEN":
            case "HEARTBEAT":
                return;
            case "ID-TAKEN":
                OnIdTaken();
                return;
            case "ERROR":
                Fail("Signálny server: " + (Str(root, "payload") ?? "chyba"));
                return;
            case "LEAVE":
            case "EXPIRE":
                if (root.TryGetProperty("src", out var leaveSrc) && leaveSrc.ValueKind == JsonValueKind.String)
                {
                    if (_peers.TryGetValue(leaveSrc.GetString(), out var gone))
                        HandlePeerLost(gone);
                }
                return;
        }
        string src = Str(root, "src");
        if (src == null || !root.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.Object)
            return;
        if (IsHost)
        {
            switch (type)
            {
                case "OFFER": OnOffer(src, payload); break;
                case "CANDIDATE":
                    if (_peers.TryGetValue(src, out var ss)) AddCandidate(ss, payload);
                    break;
            }
        }
        else if (_role == Role.Client)
        {
            var s = ClientSession();
            if (s == null) return;
            switch (type)
            {
                case "ANSWER": OnAnswer(s, payload); break;
                case "CANDIDATE": AddCandidate(s, payload); break;
            }
        }
    }

    private void OnIdTaken()
    {
        if (IsHost && _forcedCode == null && _codeRetries < 5)
        {
            _codeRetries++;
            GD.Print($"[net] kód {_code} je obsadený, skúšam iný");
            _ws = null;
            _connecting = false;
            _signalingOpen = false;
            _code = RandomCode();
            _signalingId = RoomPrefix + _code;
            _token = Guid.NewGuid().ToString("N");
            _names.Clear();
            _names[0] = LocalName;
            SetStatus($"Vytváram miestnosť {_code}…");
            _hud?.SetNetInfo(true, $"MIESTNOSŤ {_code} · HRÁČI 1/{MaxPlayers}");
            ConnectSignal();
            return;
        }
        if (_role == Role.Client && _codeRetries < 3)
        {
            // kolízia vlastného id klienta — nové náhodné id
            _codeRetries++;
            _ws = null;
            _connecting = false;
            _signalingOpen = false;
            _signalingId = RoomPrefix + _code + "-c" + RandChars(5);
            _token = Guid.NewGuid().ToString("N");
            ConnectSignal();
            return;
        }
        Fail("Kód miestnosti je obsadený. Skús znova.");
    }

    private void CreatePc(PeerSession s)
    {
        var pc = new WebRtcPeerConnection();
        var config = new Godot.Collections.Dictionary
        {
            {
                "iceServers", new Godot.Collections.Array
                {
                    new Godot.Collections.Dictionary
                    {
                        {
                            "urls", new Godot.Collections.Array
                            {
                                "stun:stun.l.google.com:19302",
                                "stun:stun1.l.google.com:19302",
                            }
                        },
                    },
                }
            },
        };
        Error err = pc.Initialize(config);
        if (err != Error.Ok) GD.PrintErr($"[net] WebRTC initialize: {err}");
        s.Pc = pc;
    }

    private PeerSession ClientSession()
    {
        foreach (var s in _peers.Values) return s;
        return null;
    }

    // ---------- HOST: príjem ponuky od klienta ----------

    private void OnOffer(string src, JsonElement payload)
    {
        string sdp = SdpOf(payload);
        if (sdp == null) return;
        if (_peers.ContainsKey(src)) return;
        // plná miestnosť: ešte prijmi spojenie, "full" správa odíde cez kanál
        if (_peers.Count >= MaxPlayers + 1) return;
        var s = new PeerSession { PeerId = src, ConnId = Str(payload, "connectionId") ?? NewConnId() };
        _peers[src] = s;
        CreatePc(s);
        s.Pc.DataChannelReceived += channel =>
        {
            s.Channel = channel;
            channel.WriteMode = WebRtcDataChannel.WriteModeEnum.Text;
            channel.Poll();
        };
        s.Pc.SessionDescriptionCreated += (type, answerSdp) =>
        {
            if (type != "answer") return;
            s.Pc.SetLocalDescription(type, answerSdp);
            SendSignal("ANSWER", src, SdpPayload("answer", answerSdp, s.ConnId, false));
            GD.Print($"[net] answer pre {src} odoslaný");
        };
        s.Pc.IceCandidateCreated += (media, index, name) =>
        {
            if (string.IsNullOrEmpty(name)) return;
            SendSignal("CANDIDATE", src, CandPayload(media, index, name, s.ConnId));
        };
        s.Pc.SetRemoteDescription("offer", sdp);
        s.RemoteSet = true;
        ApplyPending(s);
        GD.Print($"[net] offer prijatý od {src}");
    }

    private void OnAnswer(PeerSession s, JsonElement payload)
    {
        string sdp = SdpOf(payload);
        if (sdp == null) return;
        string cid = Str(payload, "connectionId");
        if (cid != null) s.ConnId = cid;
        s.Pc.SetRemoteDescription("answer", sdp);
        s.RemoteSet = true;
        ApplyPending(s);
        GD.Print("[net] answer prijatý od hostiteľa");
    }

    private void AddCandidate(PeerSession s, JsonElement payload)
    {
        if (s.Pc == null) return;
        if (!payload.TryGetProperty("candidate", out var c) || c.ValueKind != JsonValueKind.Object) return;
        string cand = Str(c, "candidate");
        if (string.IsNullOrEmpty(cand)) return;
        string mid = Str(c, "sdpMid") ?? "0";
        int idx = 0;
        if (c.TryGetProperty("sdpMLineIndex", out var idxEl) && idxEl.ValueKind == JsonValueKind.Number)
            idx = (int)idxEl.GetInt64();
        if (!s.RemoteSet)
        {
            s.Pending.Add((mid, idx, cand));
            return;
        }
        s.Pc.AddIceCandidate(mid, idx, cand);
    }

    // ---------- PeerJS kompatibilné signalizačné payloady ----------
    // Cloud (0.peerjs.com) validuje presný tvar payloadu, inak signálne
    // spojenie hneď zatvorí. Preto OFFER/ANSWER/CANDIDATE posielame rovnako
    // ako oficiálny PeerJS klient (sdp ako objekt, connectionId, label…).

    private static string NewConnId()
        => "dc_" + Guid.NewGuid().ToString("N")[..10];

    private static string SdpOf(JsonElement payload)
    {
        if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("sdp", out var sdpEl))
            return null;
        if (sdpEl.ValueKind == JsonValueKind.String) return sdpEl.GetString();
        if (sdpEl.ValueKind == JsonValueKind.Object) return Str(sdpEl, "sdp");
        return null;
    }

    private static Dictionary<string, object> SdpPayload(string sdpType, string sdp, string connId, bool offer)
    {
        var p = new Dictionary<string, object>
        {
            ["sdp"] = new Dictionary<string, object> { ["type"] = sdpType, ["sdp"] = sdp },
            ["type"] = "data",
            ["connectionId"] = connId,
        };
        if (offer)
        {
            p["label"] = connId;
            p["reliable"] = true;
            p["serialization"] = "json";
        }
        return p;
    }

    private static Dictionary<string, object> CandPayload(string media, long index, string cand, string connId)
        => new Dictionary<string, object>
        {
            ["candidate"] = new Dictionary<string, object>
            {
                ["candidate"] = cand,
                ["sdpMid"] = media ?? "0",
                ["sdpMLineIndex"] = index,
            },
            ["type"] = "data",
            ["connectionId"] = connId,
        };

    private void ApplyPending(PeerSession s)
    {
        foreach (var (mid, idx, cand) in s.Pending)
            s.Pc?.AddIceCandidate(mid, idx, cand);
        s.Pending.Clear();
    }

    // ---------- DÁTA HRY (WebRTC data channel) ----------

    private void PollPeers(float dt)
    {
        if (_peers.Count == 0) return;
        var lost = new List<PeerSession>();
        // kópia: OnData ("bye") môže počas cyklu odobrať session z _peers
        var sessions = new List<PeerSession>(_peers.Values);
        foreach (var s in sessions)
        {
            if (!_peers.ContainsKey(s.PeerId)) continue;
            s.Age += dt;
            if (s.Pc == null) continue;
            s.Pc.Poll();
            if (s.Channel != null)
            {
                s.Channel.Poll();
                while (_peers.ContainsKey(s.PeerId) && s.Channel != null && s.Channel.GetAvailablePacketCount() > 0)
                {
                    byte[] pkt = s.Channel.GetPacket();
                    if (pkt == null || pkt.Length == 0) continue;
                    OnData(s, Encoding.UTF8.GetString(pkt));
                }
            }
            if (!_peers.ContainsKey(s.PeerId)) continue;
            var cs = s.Pc.GetConnectionState();
            if (cs == WebRtcPeerConnection.ConnectionState.Failed ||
                cs == WebRtcPeerConnection.ConnectionState.Closed)
            {
                lost.Add(s);
                continue;
            }
            // klient, ktorý sa neprihlásil (hello) do HelloTimeout, je mŕtvy
            if (IsHost && !s.Hello && s.Age > HelloTimeout) lost.Add(s);
        }
        foreach (var s in lost) HandlePeerLost(s);

        // klient: hello odošli, keď je kanál otvorený
        if (_role == Role.Client)
        {
            var s = ClientSession();
            if (s != null && s.Channel != null && !s.HelloSent &&
                s.Channel.GetReadyState() == WebRtcDataChannel.ChannelState.Open)
            {
                s.HelloSent = true;
                SendData(s, new Dictionary<string, object>
                {
                    ["t"] = "hello", ["name"] = LocalName,
                });
                GD.Print($"[net] kanál otvorený · hello ({LocalName})");
            }
        }
    }

    private void OnData(PeerSession s, string text)
    {
        JsonElement root;
        try
        {
            using var doc = JsonDocument.Parse(text);
            root = doc.RootElement.Clone();
        }
        catch
        {
            return;
        }
        if (root.ValueKind != JsonValueKind.Object) return;
        string t = Str(root, "t") ?? "";
        if (IsHost)
        {
            switch (t)
            {
                case "hello":
                    if (s.Hello) return;
                    string nm = CleanName(Str(root, "name"));
                    s.Name = nm;
                    s.Hello = true;
                    s.PlayerId = NextFreeId();
                    if (s.PlayerId < 0)
                    {
                        SendData(s, new Dictionary<string, object>
                        {
                            ["t"] = "full", ["reason"] = "Miestnosť je plná (4/4).",
                        });
                        return;
                    }
                    _names[s.PlayerId] = nm;
                    GD.Print($"[net] hello: {nm} · id {s.PlayerId} · hráči {_names.Count}/{MaxPlayers}");
                    s.Channel.WriteMode = WebRtcDataChannel.WriteModeEnum.Text;
                    SendWelcome(s);
                    BroadcastRoster();
                    SyncRoster();
                    UpdateInfo();
                    _hud?.Toast($"{nm} sa pripojil · kód {_code}", 2.4f);
                    break;
                case "s":
                    if (!s.Hello) return;
                    RelayState(s, root);
                    break;
                case "bye":
                    HandlePeerLost(s);
                    break;
            }
            return;
        }
        // klient
        switch (t)
        {
            case "welcome":
                if (s.Welcome) return;
                s.Welcome = true;
                LocalId = (int)Num(root, "id", 1);
                ReadPlayers(root);
                SyncRoster();
                UpdateInfo();
                GD.Print($"[net] welcome · id {LocalId} · hráči {_names.Count}/{MaxPlayers}");
                SetStatus($"PRIHLÁSENÝ · MIESTNOSŤ {_code}");
                _hud?.Toast($"Pripojený do miestnosti {_code} · hráči {_names.Count}/{MaxPlayers}", 3f);
                SessionReady?.Invoke();
                break;
            case "roster":
                ReadPlayers(root);
                SyncRoster();
                UpdateInfo();
                break;
            case "s":
                if (s.Welcome) ApplyStateMsg(root);
                break;
            case "full":
                Fail(Str(root, "reason") ?? "Miestnosť je plná (4/4).");
                break;
            case "bye":
                Fail("Hostiteľ ukončil hru.");
                break;
        }
    }

    private int NextFreeId()
    {
        for (int id = 1; id < MaxPlayers; id++)
        {
            bool used = false;
            foreach (var p in _peers.Values) if (p.Hello && p.PlayerId == id) { used = true; break; }
            if (!used) return id;
        }
        return -1;
    }

    private void SendWelcome(PeerSession s)
    {
        var players = BuildPlayers();
        SendData(s, new Dictionary<string, object>
        {
            ["t"] = "welcome",
            ["id"] = s.PlayerId,
            ["code"] = _code,
            ["players"] = players,
        });
    }

    private void BroadcastRoster()
    {
        var players = BuildPlayers();
        var msg = new Dictionary<string, object> { ["t"] = "roster", ["players"] = players };
        foreach (var p in _peers.Values)
            if (p.Channel != null && p.Hello) SendData(p, msg);
    }

    private List<Dictionary<string, object>> BuildPlayers()
    {
        var ids = new List<int>(_names.Keys);
        ids.Sort();
        var list = new List<Dictionary<string, object>>();
        foreach (int id in ids)
            list.Add(new Dictionary<string, object> { ["id"] = id, ["name"] = _names[id] });
        return list;
    }

    private void ReadPlayers(JsonElement root)
    {
        if (!root.TryGetProperty("players", out var arr) || arr.ValueKind != JsonValueKind.Array) return;
        var fresh = new Dictionary<int, string>();
        foreach (var p in arr.EnumerateArray())
        {
            if (p.ValueKind != JsonValueKind.Object) continue;
            int id = (int)Num(p, "id", -1);
            string nm = CleanName(Str(p, "name"));
            if (id >= 0) fresh[id] = nm;
        }
        if (fresh.Count > 0)
        {
            _names.Clear();
            foreach (var kv in fresh) _names[kv.Key] = kv.Value;
        }
    }

    private void RelayState(PeerSession from, JsonElement root)
    {
        int id = from.PlayerId;
        ApplyStateMsg(root, id);
        var relay = new Dictionary<string, object>
        {
            ["t"] = "s", ["id"] = id,
            ["x"] = Num(root, "x"), ["y"] = Num(root, "y"), ["z"] = Num(root, "z"),
            ["h"] = Num(root, "h"), ["b"] = (int)Num(root, "b"),
        };
        foreach (var p in _peers.Values)
        {
            if (p == from || !p.Hello || p.Channel == null) continue;
            SendData(p, relay);
        }
    }

    private void ApplyStateMsg(JsonElement root, int forcedId = -1)
    {
        int id = forcedId >= 0 ? forcedId : (int)Num(root, "id", -1);
        if (id < 0 || id == LocalId) return;
        var pos = new Vector3(Num(root, "x"), Num(root, "y"), Num(root, "z"));
        float h = Num(root, "h");
        if (!_remoteCars.TryGetValue(id, out var car))
        {
            // stav prišiel skôr ako roster — vytvor auto s dočasným menom
            _names.TryGetValue(id, out var nm);
            car = SpawnRemote(id, nm ?? $"Hráč {id}");
        }
        if (_rxSeen.Add(id))
            GD.Print($"[net] prvé dáta od hráča id {id}: x={pos.X:F1} y={pos.Y:F1} z={pos.Z:F1} h={h:F2}");
        car.SetState(pos, h);
    }

    private void SendData(PeerSession s, Dictionary<string, object> msg)
    {
        if (s?.Channel == null) return;
        if (s.Channel.GetReadyState() != WebRtcDataChannel.ChannelState.Open) return;
        string json = JsonSerializer.Serialize(msg);
        s.Channel.WriteMode = WebRtcDataChannel.WriteModeEnum.Text;
        s.Channel.PutPacket(Encoding.UTF8.GetBytes(json));
    }

    private void HandlePeerLost(PeerSession s)
    {
        if (s == null || !_peers.Remove(s.PeerId)) return;
        try { s.Channel?.Close(); } catch { /* ignore */ }
        try { s.Pc?.Close(); } catch { /* ignore */ }
        if (IsHost)
        {
            if (s.Hello)
            {
                GD.Print($"[net] hráč odpojený: {s.Name} · id {s.PlayerId}");
                if (s.PlayerId >= 0)
                {
                    string nm = s.Name;
                    _names.Remove(s.PlayerId);
                    if (_remoteCars.TryGetValue(s.PlayerId, out var car))
                    {
                        if (IsInstanceValid(car)) car.QueueFree();
                        _remoteCars.Remove(s.PlayerId);
                    }
                    _hud?.Toast($"{nm} odišiel z miestnosti", 2.2f);
                    BroadcastRoster();
                    UpdateInfo();
                }
            }
            return;
        }
        if (_role == Role.Client) OnHostLost();
    }

    private void OnHostLost()
    {
        if (!InRoom) return;
        if (LocalId < 0) Fail($"Miestnosť {_code} nenájdená alebo hostiteľ neodpovedá.");
        else Fail("Hostiteľ ukončil hru.");
    }

    private void Fail(string msg)
    {
        GD.PrintErr($"[net] chyba: {msg}");
        Leave();
        _hud?.SetMpStatus(msg, true);
    }

    private void SetStatus(string msg)
    {
        _hud?.SetMpStatus(msg);
    }

    // ---------- VIDITEĽNOSŤ HRÁČOV + HUD ----------

    private RemoteCar SpawnRemote(int id, string name)
    {
        if (_world == null) return null;
        var car = new RemoteCar();
        _world.AddChild(car);
        car.Build(id, name, CarColors[Mathf.Abs(id) % CarColors.Length]);
        _remoteCars[id] = car;
        return car;
    }

    private void SyncRoster()
    {
        var remove = new List<int>();
        foreach (var kv in _remoteCars)
            if (kv.Key == LocalId || !_names.ContainsKey(kv.Key)) remove.Add(kv.Key);
        foreach (int id in remove)
        {
            if (IsInstanceValid(_remoteCars[id])) _remoteCars[id].QueueFree();
            _remoteCars.Remove(id);
        }
        foreach (var kv in _names)
        {
            if (kv.Key == LocalId) continue;
            if (!_remoteCars.TryGetValue(kv.Key, out var car))
                SpawnRemote(kv.Key, kv.Value);
            else car.SetPlayerName(kv.Value);
        }
    }

    private void UpdateInfo()
    {
        if (_hud == null) return;
        if (!InRoom)
        {
            _hud.SetNetInfo(false, "");
            return;
        }
        var ids = new List<int>(_names.Keys);
        ids.Sort();
        var names = new List<string>();
        foreach (int id in ids)
        {
            string nm = _names[id];
            if (id == 0 && IsHost) nm += " (host)";
            names.Add(nm);
        }
        string text = $"MIESTNOSŤ {_code} · HRÁČI {_names.Count}/{MaxPlayers}";
        if (names.Count > 0) text += " · " + string.Join(", ", names);
        _hud.SetNetInfo(true, text);
    }

    // ---------- HERNÝ LOOP ----------

    public override void _Process(double delta)
    {
        float dt = Mathf.Min((float)delta, 0.05f);
        if (!InRoom) return;

        PollSignal(dt);
        if (!InRoom) return;
        PollPeers(dt);
        if (!InRoom) return;

        if (_role == Role.Client && LocalId < 0)
        {
            _joinTimer += dt;
            if (_joinTimer > JoinTimeout)
                Fail($"Miestnosť {_code} nenájdená alebo hostiteľ neodpovedá.");
            return;
        }

        _stateT += dt;
        if (_stateT < StateInterval) return;
        _stateT = 0;
        if (_player == null || !_gameRunning()) return;

        float x = Mathf.Round(_player.X * 100f) / 100f;
        float y = Mathf.Round(_player.Y * 100f) / 100f;
        float z = Mathf.Round(_player.Z * 100f) / 100f;
        float h = Mathf.Round(_player.Heading * 1000f) / 1000f;
        var msg = new Dictionary<string, object>
        {
            ["t"] = "s", ["id"] = LocalId, ["x"] = x, ["y"] = y, ["z"] = z, ["h"] = h,
            ["b"] = _player.Braking ? 1 : 0,
        };
        if (IsHost)
        {
            foreach (var p in _peers.Values)
                if (p.Hello) SendData(p, msg);
        }
        else
        {
            var s = ClientSession();
            if (s != null) SendData(s, msg);
        }
    }

    // ---------- POMOCNÉ ----------

    private static string Str(JsonElement el, string key)
        => el.ValueKind == JsonValueKind.Object && el.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() : null;

    private static float Num(JsonElement el, string key, float def = 0f)
        => el.ValueKind == JsonValueKind.Object && el.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number
            ? v.GetSingle() : def;

    private string RandomCode() => RandChars(4);

    private string RandChars(int count)
    {
        var sb = new StringBuilder(count);
        for (int i = 0; i < count; i++)
            sb.Append(CodeChars[_rng.RandiRange(0, CodeChars.Length - 1)]);
        return sb.ToString();
    }

    private static string NormalizeCode(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var sb = new StringBuilder(4);
        foreach (char ch in raw.Trim().ToUpperInvariant())
        {
            if (CodeChars.IndexOf(ch) >= 0 && sb.Length < 4) sb.Append(ch);
        }
        return sb.ToString();
    }

    private static string CleanName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "Hráč";
        var sb = new StringBuilder();
        foreach (char ch in raw.Trim())
        {
            if (char.IsControl(ch)) continue;
            if (sb.Length >= 14) break;
            sb.Append(ch);
        }
        string name = sb.ToString().Trim();
        return name.Length == 0 ? "Hráč" : name;
    }
}
