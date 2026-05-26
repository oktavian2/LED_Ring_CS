// BmpParser.cs
// Liest eine BMP-Datei und gibt ein vollständiges BmpData-Objekt zurück.
//
// BMP-Format (projektspezifisch):
//   - 120px breit × (1 + FrameCount) px hoch
//   - 24-bit BGR, unkomprimiert
//   - Zeile Y=0: Config-Zeile (Metadaten)
//   - Zeile Y=1..N: Frame 1..N (je 120 LEDs)
//
// BMP Config-Zeile (Y=0) — Pixel-Bedeutung:
//
// Pixel 0: G-Byte = FrameCount Low,  R-Byte = FrameCount High  (16-bit)
// Pixel 1: R-Byte = FPS
// Pixel 2: R-Byte = Loop  (0 = aus, 1 = an)
// Pixel 3: R-Byte = Format-Version  (aktuell immer 1)
// Pixel 4–119: reserviert (0, 0, 0)
//
// ╔══════════════════════════════════════════════════════════════════════════╗
// ║  PLATTFORM-WAHL — hier einmalig umschalten                             ║
// ║                                                                        ║
// ║  Windows:  USE_SYSTEM_DRAWING  aktiv lassen (Standard)                ║
// ║  Linux:    USE_SYSTEM_DRAWING  auskommentieren                        ║
// ║            USE_IMAGE_SHARP     einkommentieren                        ║
// ║            + einmalig: dotnet add package SixLabors.ImageSharp        ║
// ╚══════════════════════════════════════════════════════════════════════════╝

#define USE_SYSTEM_DRAWING   // ← Windows  (Standard)
// #define USE_IMAGE_SHARP   // ← Linux / Raspberry Pi

// ── Plattform-spezifische Imports ────────────────────────────────────────────

#if USE_SYSTEM_DRAWING
using System.Drawing;
// Kein NuGet nötig — ist Teil von .NET auf Windows.
// Auf Linux möglich, aber dann libgdiplus nötig:
//   sudo apt-get install -y libgdiplus

#elif USE_IMAGE_SHARP
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
// NuGet: dotnet add package SixLabors.ImageSharp
// Keine nativen Abhängigkeiten — läuft direkt auf Raspberry Pi.
#endif

namespace LEDClock;

public static class BmpParser
{
    // ── Öffentlicher Einstiegspunkt ──────────────────────────────────────────

    /// <summary>
    /// Lädt eine BMP-Datei und gibt alle Metadaten + Frames zurück.
    /// </summary>
    /// <param name="filePath">Absoluter oder relativer Pfad zur .bmp-Datei.</param>
    /// <exception cref="FileNotFoundException">Datei nicht gefunden.</exception>
    /// <exception cref="InvalidDataException">BMP-Format ungültig oder inkonsistent.</exception>
    public static BmpData Load(string filePath)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException($"BMP-Datei nicht gefunden: {filePath}");

#if USE_SYSTEM_DRAWING

        using var bmp = new Bitmap(filePath);
        Validate(bmp.Width, bmp.Height, filePath);
        var metadata = ParseMetadata_SD(bmp);
        ValidateHeight(bmp.Height, metadata.FrameCount);
        var frames = ParseAllFrames_SD(bmp, metadata.FrameCount);

#elif USE_IMAGE_SHARP

        using var bmp = Image.Load<Rgb24>(filePath);
        Validate(bmp.Width, bmp.Height, filePath);
        var metadata = ParseMetadata_IS(bmp);
        ValidateHeight(bmp.Height, metadata.FrameCount);
        var frames = ParseAllFrames_IS(bmp, metadata.FrameCount);

#endif

        return new BmpData { Metadata = metadata, Frames = frames };
    }

    /// <summary>
    /// Liest nur die Metadaten, ohne alle Frames zu laden.
    /// Nützlich für schnelle Datei-Vorschau im File Browser.
    /// </summary>
    public static BmpMetadata LoadMetadataOnly(string filePath)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException($"BMP-Datei nicht gefunden: {filePath}");

#if USE_SYSTEM_DRAWING

        using var bmp = new Bitmap(filePath);
        Validate(bmp.Width, bmp.Height, filePath);
        return ParseMetadata_SD(bmp);

#elif USE_IMAGE_SHARP

        using var bmp = Image.Load<Rgb24>(filePath);
        Validate(bmp.Width, bmp.Height, filePath);
        return ParseMetadata_IS(bmp);

#endif
    }

    // ── Gemeinsame Validierung (plattformunabhängig) ─────────────────────────

    private static void Validate(int width, int height, string filePath)
    {
        if (width != 120)
            throw new InvalidDataException(
                $"'{filePath}': BMP muss genau 120px breit sein, ist {width}px.");

        if (height < 2)
            throw new InvalidDataException(
                $"'{filePath}': BMP muss mindestens 2 Zeilen haben " +
                $"(Config-Zeile + mind. 1 Frame), hat aber nur {height}.");
    }

    private static void ValidateHeight(int actualHeight, int frameCount)
    {
        int expectedHeight = frameCount + 1;
        if (actualHeight != expectedHeight)
            throw new InvalidDataException(
                $"BMP-Höhe ({actualHeight}px) stimmt nicht mit " +
                $"FrameCount ({frameCount}) + 1 überein. Erwartet: {expectedHeight}px.");
    }

    private static BmpMetadata BuildMetadata(
        byte p0g, byte p0r,   // FrameCount Low/High
        byte p1r,             // FPS
        byte p2r,             // Loop
        byte p3r,             // Version
        int imageHeight,
        int imageWidth)
    {
        int frameCount = p0g + (p0r << 8);
        int fps = p1r;
        bool loop = p2r != 0;
        int version = p3r;

        if (frameCount <= 0)
            throw new InvalidDataException(
                $"FrameCount aus Config-Zeile ist {frameCount} — ungültig.");

        if (fps <= 0)
            throw new InvalidDataException(
                $"FPS aus Config-Zeile ist {fps} — ungültig.");

        return new BmpMetadata(frameCount, fps, loop, version, imageHeight, imageWidth);
    }

    private static LedFrame BuildFrame(
        Func<int, (byte R, byte G, byte B)> getPixel,
        int frameIndex)
    {
        var outer = new LedColor[60];
        var inner = new LedColor[60];

        for (int x = 0; x < 120; x++)
        {
            var (r, g, b) = getPixel(x);
            var color = new LedColor(r, g, b);

            if (x < 60)
                outer[x] = color;   // Äußerer Ring: Pixel 0–59
            else
                inner[x - 60] = color;   // Innerer Ring: Pixel 60–119
        }

        return new LedFrame { Index = frameIndex, OuterRing = outer, InnerRing = inner };
    }

    // ════════════════════════════════════════════════════════════════════════
    // VARIANTE A — System.Drawing  (Windows)
    // ════════════════════════════════════════════════════════════════════════
#if USE_SYSTEM_DRAWING

    // Zeile Y=0: Config-Pixel auslesen
    private static BmpMetadata ParseMetadata_SD(Bitmap bmp)
    {
        var p0 = bmp.GetPixel(0, 0);  // FrameCount
        var p1 = bmp.GetPixel(1, 0);  // FPS
        var p2 = bmp.GetPixel(2, 0);  // Loop
        var p3 = bmp.GetPixel(3, 0);  // Version

        return BuildMetadata(p0.G, p0.R, p1.R, p2.R, p3.R, bmp.Height, bmp.Width);
    }

    private static LedFrame[] ParseAllFrames_SD(Bitmap bmp, int frameCount)
    {
        var frames = new LedFrame[frameCount];
        for (int f = 0; f < frameCount; f++)
        {
            int row = f + 1;  // Y=0 ist Config, Frame 1 liegt auf Y=1
            frames[f] = BuildFrame(
                x => { var px = bmp.GetPixel(x, row); return (px.R, px.G, px.B); },
                frameIndex: f + 1
            );
        }
        return frames;
    }

#endif

    // ════════════════════════════════════════════════════════════════════════
    // VARIANTE B — ImageSharp  (Linux)
    // ════════════════════════════════════════════════════════════════════════
#if USE_IMAGE_SHARP

    // Zeile Y=0: Config-Pixel auslesen
    private static BmpMetadata ParseMetadata_IS(Image<Rgb24> bmp)
    {
        var p0 = bmp[0, 0];   // FrameCount  (Rgb24: .R .G .B)
        var p1 = bmp[1, 0];   // FPS
        var p2 = bmp[2, 0];   // Loop
        var p3 = bmp[3, 0];   // Version

        return BuildMetadata(p0.G, p0.R, p1.R, p2.R, p3.R, bmp.Height, bmp.Width);
    }

    private static LedFrame[] ParseAllFrames_IS(Image<Rgb24> bmp, int frameCount)
    {
        var frames = new LedFrame[frameCount];
        for (int f = 0; f < frameCount; f++)
        {
            int row = f + 1;  // Y=0 ist Config, Frame 1 liegt auf Y=1
            frames[f] = BuildFrame(
                x => { var px = bmp[x, row]; return (px.R, px.G, px.B); },
                frameIndex: f + 1
            );
        }
        return frames;
    }

#endif
}