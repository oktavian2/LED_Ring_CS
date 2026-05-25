// Program.cs
// Entry Point des DCS LED Clock Controllers.
//
// ╔══════════════════════════════════════════════════════════════════╗
// ║  DEBUG-MODUS — hier umschalten                                  ║
// ║                                                                 ║
// ║  true  → Konsolen-Debug: Keypresses, CAirclock Konsolenoutput  ║
// ║  false → Produktiv: WebSocket + ArtNet aktiv                   ║
// ╚══════════════════════════════════════════════════════════════════╝

using ColorConsoleTest;
using LEDClock;

// ── Konfiguration ────────────────────────────────────────────────────────────

const bool DEBUG_MODE = false;
const string TEST_BMP = @"C:\Users\maxgr\OneDrive\Desktop\test.bmp";  // ← anpassen "C:\Users\maxgr\OneDrive\Desktop\test.bmp"
const string WS_URL = "http://localhost:8765/";
const string LOCAL_IP = "127.0.0.1";   // ← eigene IP eintragen
const string SUBNET_MASK = "255.255.255.0";
const ushort ART_UNIVERSE = 1;

// Raspberry Pi:
// const string WS_URL   = "http://0.0.0.0:8765/";
// const string LOCAL_IP = "192.168.1.42";

// ── CAirclock + MainLoop aufbauen ────────────────────────────────────────────

var airClock = new CAirclock(consoleRadius: 30);
var mainLoop = new MainLoop();

// Jeden Frame-Tick direkt in CAirclock schreiben und anzeigen
mainLoop.OnFrameTick += frame => WriteFrameToAirclock(airClock, frame);

mainLoop.OnStatusChanged += status =>
{
    Console.WriteLine($"[Status] {status.StateString,-8} " +
                      $"Frame {status.CurrentFrame}/{status.FrameCount}  " +
                      $"{status.Fps} FPS  Loop={status.Loop}");
};

// ════════════════════════════════════════════════════════════════════════════
// DEBUG-MODUS — Keypresses, CAirclock als Konsolenoutput
// ════════════════════════════════════════════════════════════════════════════

if (DEBUG_MODE)
{
    PrintDebugHeader();

    try
    {
        Console.WriteLine($"[Debug] Lade Testdatei: {TEST_BMP}");
        mainLoop.LoadFile(TEST_BMP);
        Console.WriteLine("[Debug] Datei geladen — bereit.\n");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[Debug] ⚠ Datei konnte nicht geladen werden: {ex.Message}");
        Console.WriteLine("[Debug]   Testframe (F) funktioniert trotzdem.\n");
    }

    while (true)
    {
        var key = Console.ReadKey(intercept: true).Key;

        switch (key)
        {
            case ConsoleKey.P:
                Console.WriteLine("\n[Key P] → Play");
                mainLoop.Play();
                break;

            case ConsoleKey.U:
                Console.WriteLine("\n[Key U] → Pause");
                mainLoop.Pause();
                break;

            case ConsoleKey.S:
                Console.WriteLine("\n[Key S] → Stop");
                mainLoop.Stop();
                break;

            case ConsoleKey.F:
                Console.WriteLine("\n[Key F] → Testframe (Outer=Rot, Inner=Blau)");
                mainLoop.SendFrameDirect(BuildTestFrame());
                break;

            case ConsoleKey.M:
                if (mainLoop.CurrentBmp is not null)
                {
                    Console.WriteLine($"\n[Key M] → Metadaten:");
                    Console.WriteLine($"         {mainLoop.CurrentBmp.Metadata}");
                }
                else
                    Console.WriteLine("\n[Key M] → Kein BMP geladen.");
                break;

            case ConsoleKey.D1:
                SendSingleFrame(mainLoop, 1);
                break;

            case ConsoleKey.D2:
                SendSingleFrame(mainLoop, 2);
                break;

            case ConsoleKey.D3:
                SendSingleFrame(mainLoop, 3);
                break;

            case ConsoleKey.Q:
            case ConsoleKey.Escape:
                Console.WriteLine("\n[Debug] Beende...");
                mainLoop.Stop();
                return;

            default:
                Console.WriteLine($"\n[?] Unbekannte Taste — siehe Hilfe oben.");
                break;
        }
    }
}

// ════════════════════════════════════════════════════════════════════════════
// PRODUKTIV-MODUS — WebSocket + ArtNet + CAirclock
// ════════════════════════════════════════════════════════════════════════════

else
{
    var artNet = new ArtNetReceiver(LOCAL_IP, SUBNET_MASK, mainLoop, ART_UNIVERSE);
    var wsServer = new WebSocketServer(WS_URL, mainLoop, artNet);

    artNet.OnFrameReceived += frame => WriteFrameToAirclock(airClock, frame);
    artNet.OnModeChanged += mode => Console.WriteLine($"[Mode] → {mode}");

    Console.CancelKeyPress += (_, e) =>
    {
        e.Cancel = true;
        Console.WriteLine("\n[Start] Ctrl+C — fahre herunter...");
        mainLoop.Stop();
        wsServer.Cancel();
        artNet.Dispose();
    };

    PrintProductiveHeader(WS_URL, LOCAL_IP, ART_UNIVERSE);
    await wsServer.StartAsync();
    Console.WriteLine("[Start] Controller beendet.");
}

// ── CAirclock schreiben ───────────────────────────────────────────────────────

static void WriteFrameToAirclock(CAirclock clock, LedFrame frame)
{
    clock.ClearAll();

    for (int i = 0; i < 60; i++)
    {
        var c = frame.OuterRing[i];
        clock.SetOuter(i, c.R, c.G, c.B);
    }

    for (int i = 0; i < 60; i++)
    {
        var c = frame.InnerRing[i];
        clock.SetInner(i, c.R, c.G, c.B);
    }

    clock.Update();
}

// ── Hilfsfunktionen ──────────────────────────────────────────────────────────

static void SendSingleFrame(MainLoop loop, int index)
{
    if (loop.CurrentBmp is null)
    {
        Console.WriteLine($"\n[Key {index}] Kein BMP geladen.");
        return;
    }
    try
    {
        var frame = loop.CurrentBmp.GetFrame(index);
        Console.WriteLine($"\n[Key {index}] → Frame {index} ausgeben");
        loop.SendFrameDirect(frame);
    }
    catch (Exception ex)
    {
        Console.WriteLine($"\n[Key {index}] Fehler: {ex.Message}");
    }
}

static LedFrame BuildTestFrame() => new LedFrame
{
    Index = 0,
    OuterRing = Enumerable.Range(0, 60).Select(_ => new LedColor(255, 0, 0)).ToArray(),
    InnerRing = Enumerable.Range(0, 60).Select(_ => new LedColor(0, 0, 255)).ToArray()
};

static void PrintDebugHeader()
{
    Console.WriteLine("╔══════════════════════════════════════════════════╗");
    Console.WriteLine("║   DCS LED Clock — DEBUG MODUS                   ║");
    Console.WriteLine("╠══════════════════════════════════════════════════╣");
    Console.WriteLine("║  P      → Play                                  ║");
    Console.WriteLine("║  U      → Pause (Resume mit P)                  ║");
    Console.WriteLine("║  S      → Stop                                  ║");
    Console.WriteLine("║  F      → Testframe (Outer=Rot, Inner=Blau)     ║");
    Console.WriteLine("║  M      → BMP Metadaten anzeigen                ║");
    Console.WriteLine("║  1/2/3  → Frame 1/2/3 direkt ausgeben           ║");
    Console.WriteLine("║  Q/ESC  → Beenden                               ║");
    Console.WriteLine("╚══════════════════════════════════════════════════╝");
    Console.WriteLine();
}

static void PrintProductiveHeader(string wsUrl, string localIp, ushort universe)
{
    Console.WriteLine("╔══════════════════════════════════════════════════╗");
    Console.WriteLine("║   DCS LED Clock Controller                      ║");
    Console.WriteLine("╚══════════════════════════════════════════════════╝");
    Console.WriteLine($"WebSocket : {wsUrl}");
    Console.WriteLine($"ArtNet    : Universe {universe} auf {localIp}");
    Console.WriteLine("Ctrl+C    : Beenden");
    Console.WriteLine();
}