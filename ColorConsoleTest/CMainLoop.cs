// MainLoop.cs
// Zeitgesteuerte Animations-Schleife für den LED-Ring-Controller.
//
// Verantwortlichkeiten:
//   - Frames aus einem geladenen BmpData taktgenau abspielen
//   - Play / Pause / Stop von außen steuerbar (z.B. via WebSocketServer)
//   - Loop-Verhalten aus BMP-Metadaten übernehmen
//   - Pro Tick: aktuellen LedFrame nach außen liefern (via Callback/Event)
//   - Direktes Setzen eines einzelnen Frames (für UI-Live-Vorschau)
//
// Was MainLoop NICHT macht:
//   - Hardware ansteuern  → das macht LedOutput
//   - WebSocket lesen     → das macht WebSocketServer
//   - BMP parsen          → das macht BmpParser

namespace LEDClock;

public enum LoopState { Stopped, Playing, Paused }

public class MainLoop
{
    // ── Öffentliche Eigenschaften ────────────────────────────────────────────

    /// <summary>Aktueller Zustand der Wiedergabe.</summary>
    public LoopState State { get; private set; } = LoopState.Stopped;

    /// <summary>Aktuell geladene BMP-Daten (null = kein Projekt geladen).</summary>
    public BmpData? CurrentBmp { get; private set; }

    /// <summary>Aktueller Frame-Index, 1-basiert. 0 = kein Frame aktiv.</summary>
    public int CurrentFrameIndex { get; private set; } = 0;

    /// <summary>
    /// Wird bei jedem Tick mit dem aktuellen Frame aufgerufen.
    /// LedOutput hängt sich hier ein und schreibt auf die Hardware.
    /// </summary>
    public event Action<LedFrame>? OnFrameTick;

    /// <summary>
    /// Wird bei jeder Zustandsänderung aufgerufen (Play/Pause/Stop/FrameChange).
    /// WebSocketServer sendet daraus Status-Updates an Node-RED.
    /// </summary>
    public event Action<LoopStatus>? OnStatusChanged;

    // ── Interner Timer ───────────────────────────────────────────────────────

    private System.Timers.Timer? _timer;
    private readonly object _lock = new();  // Thread-Safety für Timer-Callback

    // ── BMP laden ────────────────────────────────────────────────────────────

    /// <summary>
    /// Lädt eine BMP-Datei und macht sie bereit zum Abspielen.
    /// Stoppt eine laufende Wiedergabe automatisch.
    /// </summary>
    public void LoadFile(string filePath)
    {
        Stop();

        var data = BmpParser.Load(filePath);
        CurrentBmp = data;
        CurrentFrameIndex = 0;

        Console.WriteLine($"[MainLoop] Geladen: {filePath}");
        Console.WriteLine($"           {data.Metadata}");

        NotifyStatus();
    }

    // ── Steuerung ────────────────────────────────────────────────────────────

    /// <summary>
    /// Startet oder setzt die Wiedergabe fort.
    /// Wenn noch kein Frame gesetzt ist, beginnt bei Frame 1.
    /// </summary>
    public void Play()
    {
        if (CurrentBmp is null)
        {
            Console.WriteLine("[MainLoop] Play ignoriert — kein BMP geladen.");
            return;
        }

        if (State == LoopState.Playing)
            return;

        // Bei erneutem Play nach Stop: Frame 1
        if (State == LoopState.Stopped || CurrentFrameIndex == 0)
            CurrentFrameIndex = 1;

        State = LoopState.Playing;

        StartTimer(CurrentBmp.Metadata.FrameDurationMs);

        Console.WriteLine($"[MainLoop] Play — Frame {CurrentFrameIndex}/{CurrentBmp.FrameCount}, " +
                          $"{CurrentBmp.Metadata.Fps} FPS");
        NotifyStatus();
    }

    /// <summary>
    /// Pausiert die Wiedergabe. Frame-Position bleibt erhalten.
    /// </summary>
    public void Pause()
    {
        if (State != LoopState.Playing)
            return;

        StopTimer();
        State = LoopState.Paused;

        Console.WriteLine($"[MainLoop] Pause — eingefroren auf Frame {CurrentFrameIndex}.");
        NotifyStatus();
    }

    /// <summary>
    /// Stoppt die Wiedergabe und setzt Frame-Position zurück.
    /// </summary>
    public void Stop()
    {
        StopTimer();
        State = LoopState.Stopped;
        CurrentFrameIndex = 0;

        Console.WriteLine("[MainLoop] Stop.");
        NotifyStatus();
    }

    /// <summary>
    /// Setzt einen einzelnen Frame direkt auf die Hardware — ohne den Loop zu stören.
    /// Wird für den "aktuellen UI-State übertragen"-Befehl verwendet.
    /// Loop läuft danach weiter (wenn er lief), oder bleibt gestoppt.
    /// </summary>
    public void SendFrameDirect(LedFrame frame)
    {
        Console.WriteLine($"[MainLoop] Direkter Frame-Output (Index {frame.Index}).");
        OnFrameTick?.Invoke(frame);
        // Kein NotifyStatus — das ist kein Loop-Zustandswechsel
    }

    // ── Timer-Logik ──────────────────────────────────────────────────────────

    private void StartTimer(int intervalMs)
    {
        StopTimer();

        _timer = new System.Timers.Timer(intervalMs);
        _timer.Elapsed += OnTimerTick;
        _timer.AutoReset = true;
        _timer.Start();
    }

    private void StopTimer()
    {
        if (_timer is null) return;
        _timer.Stop();
        _timer.Elapsed -= OnTimerTick;
        _timer.Dispose();
        _timer = null;
    }

    private void OnTimerTick(object? sender, System.Timers.ElapsedEventArgs e)
    {
        // Lock verhindert Race Condition wenn Pause/Stop während Tick kommt
        lock (_lock)
        {
            if (State != LoopState.Playing || CurrentBmp is null)
                return;

            var frame = CurrentBmp.GetFrame(CurrentFrameIndex);
            OnFrameTick?.Invoke(frame);

            AdvanceFrame();
        }
    }

    private void AdvanceFrame()
    {
        if (CurrentBmp is null) return;

        CurrentFrameIndex++;

        if (CurrentFrameIndex > CurrentBmp.FrameCount)
        {
            if (CurrentBmp.Metadata.Loop)
            {
                // Loop: zurück zu Frame 1
                CurrentFrameIndex = 1;
                Console.WriteLine("[MainLoop] Loop — zurück zu Frame 1.");
            }
            else
            {
                // Kein Loop: am Ende stoppen
                StopTimer();
                State = LoopState.Stopped;
                CurrentFrameIndex = 0;
                Console.WriteLine("[MainLoop] Ende erreicht — gestoppt.");
                NotifyStatus();
            }
        }
    }

    // ── Status-Reporting ─────────────────────────────────────────────────────

    private void NotifyStatus()
    {
        var status = new LoopStatus(
            State: State,
            CurrentFrame: CurrentFrameIndex,
            FrameCount: CurrentBmp?.FrameCount ?? 0,
            Fps: CurrentBmp?.Metadata.Fps ?? 0,
            Loop: CurrentBmp?.Metadata.Loop ?? false
        );
        OnStatusChanged?.Invoke(status);
    }
}

// ── Status-DTO (geht später an WebSocketServer) ──────────────────────────────

/// <summary>
/// Snapshot des aktuellen Loop-Zustands.
/// Wird von WebSocketServer als JSON an Node-RED gesendet.
/// </summary>
public record LoopStatus(
    LoopState State,
    int CurrentFrame,
    int FrameCount,
    int Fps,
    bool Loop
)
{
    /// <summary>Zustand als String wie vom Node-RED Protokoll erwartet.</summary>
    public string StateString => State switch
    {
        LoopState.Playing => "playing",
        LoopState.Paused => "paused",
        LoopState.Stopped => "stopped",
        _ => "unknown"
    };
}