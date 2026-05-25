// BmpModels.cs
// Datenstrukturen für den BMP-Parser und alle anderen Controller-Komponenten.
// Wird von BmpParser, MainLoop, WebSocketServer und LedOutput gemeinsam genutzt.

namespace LEDClock;

// ── Einzelne LED-Farbe ───────────────────────────────────────────────────────

/// <summary>
/// Farbe einer einzelnen LED als RGB-Tripel (0–255 pro Kanal).
/// Schwarz (#000000) bedeutet LED aus.
/// </summary>
public record LedColor(byte R, byte G, byte B)
{
    /// <summary>LED ist aus (schwarz).</summary>
    public static readonly LedColor Black = new(0, 0, 0);

    /// <summary>Gibt die Farbe als Hex-String zurück, z.B. "#FF8800".</summary>
    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";

    /// <summary>True wenn die LED aus ist (alle Kanäle 0).</summary>
    public bool IsOff => R == 0 && G == 0 && B == 0;
}

// ── Ein Frame (120 LEDs) ─────────────────────────────────────────────────────

/// <summary>
/// Ein einzelner Animations-Frame mit den Farben aller 120 LEDs.
/// OuterRing[0..59] = äußerer Ring, InnerRing[0..59] = innerer Ring.
/// </summary>
public class LedFrame
{
    /// <summary>Frame-Nummer, 1-basiert (entspricht Zeile im BMP).</summary>
    public int Index { get; init; }

    /// <summary>Äußerer Ring: 60 LEDs, Index 0–59.</summary>
    public LedColor[] OuterRing { get; init; } = new LedColor[60];

    /// <summary>Innerer Ring: 60 LEDs, Index 0–59.</summary>
    public LedColor[] InnerRing { get; init; } = new LedColor[60];

    /// <summary>
    /// Flat-Zugriff auf alle 120 LEDs (0–59 = Outer, 60–119 = Inner).
    /// Entspricht dem Pixel-Mapping im BMP.
    /// </summary>
    public LedColor GetLed(int flatIndex)
    {
        if (flatIndex < 0 || flatIndex >= 120)
            throw new ArgumentOutOfRangeException(nameof(flatIndex), "Muss zwischen 0 und 119 liegen.");

        return flatIndex < 60
            ? OuterRing[flatIndex]
            : InnerRing[flatIndex - 60];
    }

    /// <summary>
    /// Alle 120 LEDs als flaches Array (0–59 Outer, 60–119 Inner).
    /// Nützlich für Hardware-Ausgabe und WebSocket-Übertragung.
    /// </summary>
    public LedColor[] ToFlatArray()
    {
        var result = new LedColor[120];
        OuterRing.CopyTo(result, 0);
        InnerRing.CopyTo(result, 60);
        return result;
    }
}

// ── Metadaten aus der Config-Zeile ───────────────────────────────────────────

/// <summary>
/// Metadaten aus Zeile 0 (Y=0) des BMP.
/// Pixel 0: FrameCount (G=Low, R=High) | Pixel 1: FPS (R) |
/// Pixel 2: Loop (R!=0) | Pixel 3: Version (R)
/// </summary>
public record BmpMetadata(
    int FrameCount,
    int Fps,
    bool Loop,
    int Version,
    int ImageHeight,
    int ImageWidth
)
{
    /// <summary>Dauer eines Frames in Millisekunden (gerundet).</summary>
    public int FrameDurationMs => Fps > 0 ? (int)Math.Round(1000.0 / Fps) : 0;

    /// <summary>Gesamtlaufzeit der Animation in Millisekunden.</summary>
    public int TotalDurationMs => FrameDurationMs * FrameCount;

    public override string ToString() =>
        $"Frames={FrameCount}, FPS={Fps}, Loop={Loop}, Version={Version}, " +
        $"FrameDuration={FrameDurationMs}ms, Total={TotalDurationMs}ms";
}

// ── Komplette BMP-Datei ───────────────────────────────────────────────────────

/// <summary>
/// Vollständig geparste BMP-Datei: Metadaten + alle Frames.
/// Wird von BmpParser.Load() zurückgegeben.
/// </summary>
public class BmpData
{
    /// <summary>Metadaten aus der Config-Zeile.</summary>
    public BmpMetadata Metadata { get; init; } = null!;

    /// <summary>
    /// Alle Frames, 0-basiert im Array.
    /// Frames[0] entspricht Frame 1 im BMP (Zeile Y=1).
    /// </summary>
    public LedFrame[] Frames { get; init; } = [];

    /// <summary>
    /// Zugriff per 1-basiertem Frame-Index (wie im BMP und in der UI).
    /// </summary>
    public LedFrame GetFrame(int oneBasedIndex)
    {
        if (oneBasedIndex < 1 || oneBasedIndex > Frames.Length)
            throw new ArgumentOutOfRangeException(nameof(oneBasedIndex),
                $"Frame {oneBasedIndex} existiert nicht (1–{Frames.Length}).");

        return Frames[oneBasedIndex - 1];
    }

    /// <summary>Anzahl der Frames (Kurzform).</summary>
    public int FrameCount => Frames.Length;
}