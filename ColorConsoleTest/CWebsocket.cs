// WebSocketServer.cs
// Empfängt JSON-Befehle von Node-RED und leitet sie an MainLoop / ArtNetReceiver weiter.
// Sendet Status-Updates (ack, status, mode, error) zurück an Node-RED.
//
// Eingehendes Format (von SKYYR UI-Komponente):
//   {
//     "UIType": "UiJsonObject",
//     "Name":   "MyData",
//     "Tag":    "",
//     "Event":  {
//       "UiEventType": "OnJsonObject",
//       "Parameter":   [ "{\"cmd\":\"play\"}" ]   ← innerer JSON-String
//     }
//   }
//
// Innere Befehle:
//   { "cmd": "play"  }
//   { "cmd": "pause" }
//   { "cmd": "stop"  }
//   { "cmd": "file",  "path": "/pfad/zur/datei.bmp" }
//   { "cmd": "frame", "leds": ["#FF0000", ...] }   ← 120 Hex-Strings
//   { "cmd": "mode",  "mode": "loop"   }            ← MainLoop übernimmt
//   { "cmd": "mode",  "mode": "artnet" }            ← ArtNet übernimmt
//
// Ausgehendes Format (an Node-RED):
//   { "type": "ack",    "cmd": "play", "success": true }
//   { "type": "status", "state": "playing", "currentFrame": 3, ... }
//   { "type": "mode",   "mode": "artnet" }
//   { "type": "error",  "code": "PARSE_ERROR", "message": "..." }

using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LEDClock;

public class WebSocketServer
{
    // ── Konfiguration ────────────────────────────────────────────────────────

    private readonly string _url;
    private readonly MainLoop _mainLoop;
    private readonly ArtNetReceiver _artNetReceiver;

    private HttpListener? _listener;
    private WebSocket? _socket;    // aktuelle Verbindung (eine zur Zeit)
    private CancellationTokenSource _cts = new();

    // JSON-Optionen: camelCase, Enums als String
    private static readonly JsonSerializerOptions _jsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    // ── Konstruktor ──────────────────────────────────────────────────────────

    public WebSocketServer(string url, MainLoop mainLoop, ArtNetReceiver artNetReceiver)
    {
        _url = url;
        _mainLoop = mainLoop;
        _artNetReceiver = artNetReceiver;

        // Status-Events von MainLoop und ArtNetReceiver → sofort an Node-RED
        _mainLoop.OnStatusChanged += SendStatus;
        _artNetReceiver.OnModeChanged += SendModeStatus;
    }

    // ── Start / Stop ─────────────────────────────────────────────────────────

    /// <summary>
    /// Startet den WebSocket-Server. Läuft bis Cancel() aufgerufen wird.
    /// </summary>
    public async Task StartAsync()
    {
        _cts = new CancellationTokenSource();
        _listener = new HttpListener();
        _listener.Prefixes.Add(_url);
        _listener.Start();

        Console.WriteLine($"[WebSocket] Lauscht auf {_url}");

        while (!_cts.Token.IsCancellationRequested)
        {
            try
            {
                // Auf HTTP-Request warten, dann auf WebSocket upgraden
                var context = await _listener.GetContextAsync();
                var wsContext = await context.AcceptWebSocketAsync(subProtocol: null);
                _socket = wsContext.WebSocket;

                Console.WriteLine("[WebSocket] Node-RED verbunden.");
                await ReceiveLoopAsync(_socket, _cts.Token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[WebSocket] Verbindungsfehler: {ex.Message}");
                await Task.Delay(1000);
            }
        }

        _listener.Stop();
        Console.WriteLine("[WebSocket] Server gestoppt.");
    }

    /// <summary>Stoppt den Server sauber.</summary>
    public void Cancel() => _cts.Cancel();

    // ── Empfangs-Loop ────────────────────────────────────────────────────────

    private async Task ReceiveLoopAsync(WebSocket socket, CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];  // 64 KB — reicht für 120 Hex-Strings

        while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            try
            {
                var result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), ct);

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    Console.WriteLine("[WebSocket] Node-RED hat Verbindung geschlossen.");
                    await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "OK", ct);
                    break;
                }

                if (result.MessageType == WebSocketMessageType.Text)
                {
                    var raw = Encoding.UTF8.GetString(buffer, 0, result.Count);
                    await HandleMessageAsync(raw);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[WebSocket] Empfangsfehler: {ex.Message}");
                break;
            }
        }

        _socket = null;
        Console.WriteLine("[WebSocket] Verbindung getrennt.");
    }

    // ── Nachricht verarbeiten ────────────────────────────────────────────────

    private async Task HandleMessageAsync(string raw)
    {
        LedCommand command;

        try
        {
            command = ParseCommand(raw);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[WebSocket] Parse-Fehler: {ex.Message}");
            Console.WriteLine($"            Rohtext: {raw}");
            await SendErrorAsync("PARSE_ERROR", ex.Message);
            return;
        }

        Console.WriteLine($"[WebSocket] Befehl: {command.Cmd}");

        try
        {
            await DispatchCommandAsync(command);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[WebSocket] Ausführungsfehler ({command.Cmd}): {ex.Message}");
            await SendErrorAsync("EXEC_ERROR", ex.Message);
        }
    }

    // ── Parser: Äußerer Wrapper → Innerer Befehl ────────────────────────────

    private static LedCommand ParseCommand(string raw)
    {
        // Schritt 1: Äußeren SKYYR-Wrapper parsen
        var wrapper = JsonSerializer.Deserialize<UiJsonWrapper>(raw, _jsonOpts)
            ?? throw new InvalidDataException("JSON konnte nicht deserialisiert werden.");

        if (wrapper.Event?.Parameter is null || wrapper.Event.Parameter.Length == 0)
            throw new InvalidDataException("Event.Parameter ist leer oder fehlt.");

        // Schritt 2: Inneren Befehl parsen (Parameter[0] ist selbst ein JSON-String)
        var innerJson = wrapper.Event.Parameter[0];
        var command = JsonSerializer.Deserialize<LedCommand>(innerJson, _jsonOpts)
            ?? throw new InvalidDataException("Inneres JSON konnte nicht deserialisiert werden.");

        if (string.IsNullOrWhiteSpace(command.Cmd))
            throw new InvalidDataException("Feld 'cmd' fehlt oder ist leer.");

        return command;
    }

    // ── Dispatcher: Befehl → MainLoop / ArtNetReceiver ───────────────────────

    private async Task DispatchCommandAsync(LedCommand command)
    {
        switch (command.Cmd.ToLowerInvariant())
        {
            case "play":
                _mainLoop.Play();
                await SendAckAsync("play", success: true);
                break;

            case "pause":
                _mainLoop.Pause();
                await SendAckAsync("pause", success: true);
                break;

            case "stop":
                _mainLoop.Stop();
                await SendAckAsync("stop", success: true);
                break;

            case "file":
                if (string.IsNullOrWhiteSpace(command.Path))
                    throw new InvalidDataException("Befehl 'file' braucht ein 'path'-Feld.");

                _mainLoop.LoadFile(command.Path);
                await SendAckAsync("file", success: true);
                break;

            case "frame":
                if (command.Leds is null || command.Leds.Length != 120)
                    throw new InvalidDataException(
                        $"Befehl 'frame' braucht genau 120 LEDs, hat {command.Leds?.Length ?? 0}.");

                var frame = BuildLedFrame(command.Leds);
                _mainLoop.SendFrameDirect(frame);
                await SendAckAsync("frame", success: true);
                break;

            case "mode":
                if (string.IsNullOrWhiteSpace(command.Mode))
                    throw new InvalidDataException(
                        "Befehl 'mode' braucht ein 'mode'-Feld: \"loop\" oder \"artnet\".");

                var newMode = command.Mode.ToLowerInvariant() switch
                {
                    "loop" => ControlMode.Loop,
                    "artnet" => ControlMode.ArtNet,
                    _ => throw new InvalidDataException(
                                    $"Unbekannter Modus: '{command.Mode}'. " +
                                    $"Erlaubt: \"loop\" oder \"artnet\".")
                };

                _artNetReceiver.SetMode(newMode);
                await SendAckAsync("mode", success: true);
                break;

            default:
                throw new InvalidDataException($"Unbekannter Befehl: '{command.Cmd}'.");
        }
    }

    // ── LedFrame aus Hex-Array aufbauen ─────────────────────────────────────

    private static LedFrame BuildLedFrame(string[] leds)
    {
        var outer = new LedColor[60];
        var inner = new LedColor[60];

        for (int i = 0; i < 120; i++)
        {
            var color = ParseHex(leds[i], i);

            if (i < 60)
                outer[i] = color;
            else
                inner[i - 60] = color;
        }

        // Index 0 = kein BMP-Frame, direkter UI-State
        return new LedFrame { Index = 0, OuterRing = outer, InnerRing = inner };
    }

    private static LedColor ParseHex(string hex, int ledIndex)
    {
        var clean = hex.TrimStart('#');

        if (clean.Length != 6 || !int.TryParse(clean,
                System.Globalization.NumberStyles.HexNumber, null, out int rgb))
            throw new InvalidDataException(
                $"LED[{ledIndex}]: Ungültiger Hex-Wert '{hex}'. Erwartet: #RRGGBB.");

        return new LedColor(
            R: (byte)((rgb >> 16) & 0xFF),
            G: (byte)((rgb >> 8) & 0xFF),
            B: (byte)(rgb & 0xFF)
        );
    }

    // ── Senden: Ack / Status / Mode / Error ──────────────────────────────────

    private async Task SendAckAsync(string cmd, bool success)
    {
        var payload = new { type = "ack", cmd, success };
        await SendJsonAsync(payload);
    }

    private void SendStatus(LoopStatus status)
    {
        // Wird von MainLoop-Event aufgerufen (nicht async) → fire-and-forget
        var payload = new
        {
            type = "status",
            state = status.StateString,
            currentFrame = status.CurrentFrame,
            frameCount = status.FrameCount,
            fps = status.Fps,
            loop = status.Loop
        };
        _ = SendJsonAsync(payload);
    }

    private void SendModeStatus(ControlMode mode)
    {
        // Wird von ArtNetReceiver-Event aufgerufen → fire-and-forget
        var payload = new
        {
            type = "mode",
            mode = mode.ToString().ToLowerInvariant()   // "loop" oder "artnet"
        };
        _ = SendJsonAsync(payload);
    }

    private async Task SendErrorAsync(string code, string message)
    {
        var payload = new { type = "error", code, message };
        await SendJsonAsync(payload);
    }

    private async Task SendJsonAsync(object payload)
    {
        if (_socket is null || _socket.State != WebSocketState.Open)
        {
            Console.WriteLine("[WebSocket] Senden nicht möglich — keine Verbindung.");
            return;
        }

        try
        {
            var json = JsonSerializer.Serialize(payload, _jsonOpts);
            var bytes = Encoding.UTF8.GetBytes(json);
            await _socket.SendAsync(
                new ArraySegment<byte>(bytes),
                WebSocketMessageType.Text,
                endOfMessage: true,
                cancellationToken: _cts.Token
            );
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[WebSocket] Sendefehler: {ex.Message}");
        }
    }
}

// ── Datenklassen für JSON-Deserialisierung ───────────────────────────────────

/// <summary>Äußerer SKYYR UI-Wrapper.</summary>
internal record UiJsonWrapper(
    string UIType,
    string Name,
    string Tag,
    UiEvent Event
);

/// <summary>Event-Objekt im Wrapper.</summary>
internal record UiEvent(
    string UiEventType,
    string[] Parameter
);

/// <summary>
/// Innerer Befehl (steckt in Parameter[0] als JSON-String).
/// Path, Leds und Mode sind optional — nur beim jeweiligen Befehl befüllt.
/// </summary>
internal record LedCommand(
    string Cmd,
    string? Path,   // nur bei "file"
    string[]? Leds,   // nur bei "frame", Länge 120
    string? Mode    // nur bei "mode": "loop" oder "artnet"
);