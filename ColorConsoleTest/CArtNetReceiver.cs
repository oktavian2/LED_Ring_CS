// ArtNetReceiver.cs
// Empfängt ArtNet DMX-Pakete und konvertiert sie in LedFrame-Objekte.
//
// Kanal-Mapping (Universe 0, Startadresse 1):
//   Kanal   1–180  → Outer Ring, LED 0–59  (je R,G,B)
//   Kanal 181–360  → Inner Ring, LED 0–59  (je R,G,B)
//   Kanal 361–512  → ungenutzt
//
// Betriebsmodi (Option B):
//   ControlMode.Loop    → ArtNet-Input wird ignoriert, MainLoop steuert LEDs
//   ControlMode.ArtNet  → ArtNet-Input steuert LEDs, MainLoop ist inaktiv
//
// Umschalten:
//   receiver.SetMode(ControlMode.ArtNet);   // ArtNet aktiv
//   receiver.SetMode(ControlMode.Loop);     // MainLoop aktiv

using Haukcode.ArtNet;
using Haukcode.ArtNet.Internal;
using Haukcode.ArtNet.Packets;
using System.Net;
using System.Threading.Channels;

namespace LEDClock;

// ── Betriebsmodus ────────────────────────────────────────────────────────────

public enum ControlMode
{
    Loop,       // MainLoop steuert LEDs — ArtNet wird ignoriert
    ArtNet      // ArtNet-Input steuert LEDs — MainLoop ist inaktiv
}

// ── ArtNet Receiver ──────────────────────────────────────────────────────────

public class ArtNetReceiver : IDisposable
{
    // ── Konfiguration ────────────────────────────────────────────────────────

    private const int OUTER_OFFSET = 0;    // Kanal  0–179 (0-basiert intern)
    private const int INNER_OFFSET = 180;  // Kanal 180–359
    private const int CHANNELS_PER_LED = 3;    // R, G, B
    private const int TOTAL_LED_CHANNELS = 360;  // 120 LEDs × 3

    // ── Zustand ──────────────────────────────────────────────────────────────

    private readonly ArtNetClient _client;
    private readonly ushort _universe;
    private readonly MainLoop _mainLoop;

    private ControlMode _mode = ControlMode.Loop;

    // ── Events ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Wird gefeuert wenn ein ArtNet-Frame empfangen wurde UND Modus = ArtNet.
    /// LedOutput hängt sich hier ein.
    /// </summary>
    public event Action<LedFrame>? OnFrameReceived;

    /// <summary>
    /// Wird bei Moduswechsel gefeuert.
    /// WebSocketServer sendet daraus ein Status-Update an Node-RED.
    /// </summary>
    public event Action<ControlMode>? OnModeChanged;

    // ── Konstruktor ──────────────────────────────────────────────────────────

    /// <summary>
    /// Startet den ArtNet-Empfänger.
    /// </summary>
    /// <param name="localIp">
    ///   Eigene Netzwerk-IP (nicht 127.0.0.1).
    ///   Raspberry Pi: z.B. "192.168.1.42"
    /// </param>
    /// <param name="subnetMask">Subnetzmaske, z.B. "255.255.255.0"</param>
    /// <param name="mainLoop">MainLoop-Instanz — wird bei Moduswechsel gestoppt.</param>
    /// <param name="universe">ArtNet Universe (Standard: 0)</param>
    public ArtNetReceiver(
        string localIp,
        string subnetMask,
        MainLoop mainLoop,
        ushort universe = 0)
    {
        _universe = universe;
        _mainLoop = mainLoop;

        var channel = Channel.CreateUnbounded<ReceiveDataPacket>();

        _client = new ArtNetClient(
            localAddress: IPAddress.Parse(localIp),
            localSubnetMask: IPAddress.Parse(subnetMask),
            channelWriter: async p => await channel.Writer.WriteAsync(p),
            channelWriterComplete: () => channel.Writer.Complete()
        );

        Console.WriteLine($"[ArtNet] Lauscht auf {localIp}, Universe {universe}");
        Console.WriteLine($"[ArtNet] Modus: {_mode}");

        // Empfangs-Loop im Hintergrund
        Task.Run(async () => await ReceiveLoopAsync(channel));
    }

    // ── Modus umschalten ─────────────────────────────────────────────────────

    /// <summary>
    /// Wechselt zwischen Loop- und ArtNet-Modus.
    /// Bei Wechsel zu ArtNet: MainLoop wird gestoppt.
    /// Bei Wechsel zu Loop: MainLoop kann per Play() gestartet werden.
    /// </summary>
    public void SetMode(ControlMode mode)
    {
        if (_mode == mode) return;

        _mode = mode;

        if (mode == ControlMode.ArtNet)
        {
            // MainLoop stoppen damit er nicht mit ArtNet kollidiert
            _mainLoop.Stop();
            Console.WriteLine("[ArtNet] Modus → ARTNET  (MainLoop gestoppt)");
        }
        else
        {
            Console.WriteLine("[ArtNet] Modus → LOOP  (ArtNet-Input pausiert)");
        }

        OnModeChanged?.Invoke(_mode);
    }

    /// <summary>Aktueller Betriebsmodus.</summary>
    public ControlMode CurrentMode => _mode;

    // ── Empfangs-Loop ────────────────────────────────────────────────────────

    private async Task ReceiveLoopAsync(Channel<ReceiveDataPacket> channel)
    {
        await foreach (var received in channel.Reader.ReadAllAsync())
        {
            // DEBUG: Jedes Paket loggen
            Console.WriteLine($"[ArtNet DEBUG] Paket: {received.Packet?.GetType().Name ?? "null"}");

            if (received.Packet is not ArtNetDmxPacket dmx)
            {
                Console.WriteLine("[ArtNet DEBUG] Kein DMX-Paket — übersprungen.");
                continue;
            }

            Console.WriteLine($"[ArtNet DEBUG] Universe: {dmx.Universe}, erwartet: {_universe}");
            if (dmx.Universe != _universe && dmx.Universe != (_universe - 1))
                continue;

            Console.WriteLine($"[ArtNet DEBUG] Modus: {_mode}");
            if (_mode == ControlMode.Loop)
                continue;

            Console.WriteLine($"[ArtNet DEBUG] Datenlänge: {dmx.DmxData.Length} Bytes");
            if (dmx.DmxData.Length < TOTAL_LED_CHANNELS)
            {
                Console.WriteLine($"[ArtNet] Paket zu kurz — ignoriert.");
                continue;
            }

            var frame = BuildFrame(dmx.DmxData);
            OnFrameReceived?.Invoke(frame);
        }
    }

    // ── DMX-Daten → LedFrame ─────────────────────────────────────────────────

    private static LedFrame BuildFrame(ReadOnlyMemory<byte> dmxData)
    {
        var data = dmxData.Span;
        var outer = new LedColor[60];
        var inner = new LedColor[60];

        // Outer Ring: Kanal 0–179 (0-basiert)
        for (int i = 0; i < 60; i++)
        {
            outer[i] = new LedColor(
                R: data[OUTER_OFFSET + i * CHANNELS_PER_LED + 0],
                G: data[OUTER_OFFSET + i * CHANNELS_PER_LED + 1],
                B: data[OUTER_OFFSET + i * CHANNELS_PER_LED + 2]
            );
        }

        // Inner Ring: Kanal 180–359 (0-basiert)
        for (int i = 0; i < 60; i++)
        {
            inner[i] = new LedColor(
                R: data[INNER_OFFSET + i * CHANNELS_PER_LED + 0],
                G: data[INNER_OFFSET + i * CHANNELS_PER_LED + 1],
                B: data[INNER_OFFSET + i * CHANNELS_PER_LED + 2]
            );
        }

        // Index 0 = kein BMP-Frame, direkter ArtNet-Input
        return new LedFrame { Index = 0, OuterRing = outer, InnerRing = inner };
    }

    // ── IDisposable ──────────────────────────────────────────────────────────

    public void Dispose()
    {
        _client.Dispose();
        Console.WriteLine("[ArtNet] Receiver gestoppt.");
    }
}