using Godot;
using System;
using System.Text.Json;

namespace Kuros.Companions;

/// <summary>单客户端本机接口。只在用户主动开启后监听，配对码不经过模型或存档。</summary>
[GlobalClass]
public partial class NekoLocalSocket : Node
{
    [Export] public NekoTaskBridge? Bridge { get; set; }
    [Export(PropertyHint.Range, "1024,65535,1")] public int Port { get; set; } = 48917;
    [Export(PropertyHint.Range, "1,30,1")] public double HandshakeSeconds { get; set; } = 6;
    private TcpServer? _listener;
    private WebSocketPeer? _client;
    private ulong _deadline;
    private int _attempts;
    public bool Listening => _listener != null;
    public bool Paired { get; private set; }
    public string PairCode { get; private set; } = "";
    public Error StartListening()
    {
        if (Listening) return Error.AlreadyInUse;
        if (!IsInstanceValid(Bridge) || !Bridge!.IsInsideTree() || Port is < 1024 or > 65535)
            return Error.InvalidParameter;
        var socket = new TcpServer();
        var error = socket.Listen((ushort)Port, "127.0.0.1");
        if (error != Error.Ok) { socket.Dispose(); return error; }
        _listener = socket;
        PairCode = System.Security.Cryptography.RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
        _attempts = 0;
        return Error.Ok;
    }

    private void Drop()
    {
        if (_client != null)
        {
            _client.Close(-1);
            _client.Dispose();
            _client = null;
        }
        if (Paired && IsInstanceValid(Bridge)) Bridge!.Disconnected();
        Paired = false;
    }

    public void StopListening()
    {
        Drop();
        _listener?.Stop();
        _listener?.Dispose();
        _listener = null;
        PairCode = "";
    }

    public override void _ExitTree() => StopListening();

    private bool ValidPair(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            return root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("op", out var op) && op.ValueKind == JsonValueKind.String && op.GetString() == "pair"
                && root.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String && code.GetString() == PairCode;
        }
        catch (JsonException) { return false; }
    }

    public override void _Process(double delta)
    {
        if (_listener == null) return;
        if (!IsInstanceValid(Bridge) || !Bridge!.IsInsideTree()) { StopListening(); return; }
        if (_listener.IsConnectionAvailable())
        {
            var incoming = _listener.TakeConnection();
            if (_client != null) incoming.DisconnectFromHost();
            else
            {
                _client = new WebSocketPeer { InboundBufferSize = 32768, MaxQueuedPackets = 16 };
                if (_client.AcceptStream(incoming) != Error.Ok) { Drop(); return; }
                _deadline = Time.GetTicksMsec() + (ulong)(1000 * HandshakeSeconds);
            }
        }
        if (_client == null) return;
        _client.Poll();
        var state = _client.GetReadyState();
        if (state is WebSocketPeer.State.Closed or WebSocketPeer.State.Closing ||
            !Paired && Time.GetTicksMsec() > _deadline) { Drop(); return; }
        if (state != WebSocketPeer.State.Open) return;
        for (int n = 0; n < 4 && _client.GetAvailablePacketCount() > 0; n++)
        {
            var packet = _client.GetPacket();
            if (!_client.WasStringPacket() || packet.Length > 8192) { Drop(); return; }
            var json = System.Text.Encoding.UTF8.GetString(packet);
            if (!Paired)
            {
                if (!ValidPair(json))
                {
                    Drop();
                    if (++_attempts >= 5) StopListening();
                    return;
                }
                Paired = true;
                _attempts = 0;
                _client.SendText("{\"ok\":true}");
                continue;
            }
            if (_client.SendText(Bridge.HandleJson(json)) != Error.Ok) { Drop(); return; }
        }
    }
}
