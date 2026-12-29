using System.ComponentModel;
using System.Runtime.InteropServices;

namespace SchoolManager.Printing.Common;

/// <summary>
/// Calls the print system that is part of Windows: the spooler, GDI, and GDI+ to draw the picture.
/// No extra package is needed.
/// </summary>
internal sealed class WindowsPrintSystem : IPrintSystem
{
    private const int LocalAndConnectedPrinters = 0x2 | 0x4;
    private const uint OfflineStatus = 0x80;
    private const uint WorkOffline = 0x400;

    // GetDeviceCaps numbers.
    private const int DotsPerInchX = 88;
    private const int DotsPerInchY = 90;
    private const int PaperWidth = 110;
    private const int PaperHeight = 111;
    private const int UnprintedLeft = 112;
    private const int UnprintedTop = 113;
    private const int PrintableDotsAcross = 8;
    private const int PrintableDotsDown = 10;

    // GDI+: a dot of the picture stays a dot, with no grey between two.
    private const int NearestNeighbour = 5;
    private const int HalfPixelOffset = 4;

    private const int Pixels = 2;

    // DEVMODE, the Windows printer settings: where two of its fields are, and the values used here.
    private const int SettingsFields = 72;
    private const int SettingsOrientation = 76;
    private const int OrientationGiven = 0x1;
    private const int SettingsPaperSize = 78;
    private const int SettingsPaperLength = 80;
    private const int SettingsPaperWidth = 82;
    private const int PaperGiven = 0x2 | 0x4 | 0x8;
    private const short OwnPaper = 256;
    private const int ReadSettings = 0x2;
    private const int ApplySettings = 0x8;

    internal const short Portrait = 1;

    // Set by tests only: a file for "Microsoft Print to PDF", and leave to use its default paper.
    internal string? OutputFile { get; init; }

    internal bool AnyPaper { get; init; }

    public PrintNumbers? Numbers { get; private set; }

    public IReadOnlyList<string> Printers()
    {
        // The first call asks how much room is needed.
        EnumPrinters(LocalAndConnectedPrinters, null, 4, IntPtr.Zero, 0, out var needed, out _);

        if (needed == 0)
        {
            return [];
        }

        var buffer = Marshal.AllocHGlobal(needed);

        try
        {
            Check(EnumPrinters(LocalAndConnectedPrinters, null, 4, buffer, needed, out _, out var count));

            return Enumerable.Range(0, count)
                .Select(i => Marshal.PtrToStructure<PrinterName>(buffer + (i * Marshal.SizeOf<PrinterName>())))
                .Select(p => Marshal.PtrToStringUni(p.Name)!)
                .ToArray();
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public PrinterState State(string printer)
    {
        if (IsOffline(printer))
        {
            return PrinterState.Off;
        }

        var (width, height) = PaperSize(printer);

        if (AnyPaper || IsA4(width, height))
        {
            return PrinterState.Ready;
        }

        // Upright pages are asked for, so this is a driver that will not turn its landscape setting.
        return IsA4(height, width) ? PrinterState.Landscape : PrinterState.NotA4;
    }

    /// <summary>The paper in millimetres, as the printer would be used with the given orientation.</summary>
    internal (double Width, double Height) PaperSize(string printer, short orientation = Portrait)
    {
        using var page = new DeviceContext(printer, orientation);
        return (Millimetres(page.Get(PaperWidth), page.Get(DotsPerInchX)), Millimetres(page.Get(PaperHeight), page.Get(DotsPerInchY)));
    }

    public StripPaper? Strip(string printer, double length)
    {
        if (IsOffline(printer))
        {
            return null;
        }

        using var asSet = new DeviceContext(printer, Portrait);
        var paper = Measure(asSet);

        if (AnyPaper)
        {
            return paper with { Width = 80, PrintableWidth = 72 };
        }

        if (!paper.Is80Millimetres)
        {
            return paper;
        }

        using var asLong = new DeviceContext(printer, Portrait, (paper.Width, length));
        return Measure(asLong);
    }

    private static StripPaper Measure(DeviceContext page)
    {
        var across = page.Get(DotsPerInchX);
        var down = page.Get(DotsPerInchY);

        return new(
            Millimetres(page.Get(PaperWidth), across), Millimetres(page.Get(PrintableDotsAcross), across),
            Millimetres(page.Get(PrintableDotsDown), down), across, down);
    }

    public void PrintStrip(string printer, IReadOnlyList<StripPage> pages, double length)
    {
        double width;

        using (var asSet = new DeviceContext(printer, Portrait))
        {
            width = Measure(asSet).Width;
        }

        // The length is only asked for: a driver that will not give it keeps its own, and the
        // pages were cut to what it gives.
        using var page = new DeviceContext(printer, Portrait, AnyPaper ? null : (width, length));
        Numbers = null;
        Job(page, pages.Count, i =>
        {
            var drawn = Draw(page, pages[i].Png, (x, y) => PrintGeometry.Dots(pages[i].Width, pages[i].Height, x, y), sharp: true);
            Numbers ??= Note(page, drawn);
        });
    }

    private static bool IsA4(double width, double height) => Math.Abs(width - 210) <= 3 && Math.Abs(height - 297) <= 3;

    public void Print(string printer, byte[]?[] pages)
    {
        using var page = new DeviceContext(printer, Portrait);
        Numbers = null;

        // True size: the picture is of a whole A4 sheet, so it is drawn 210 x 297 mm from the paper's
        // corner, which lies outside the printable area by the unprinted edge. The drawing system may
        // count its pixels differently from the printer's dots (issue 168), so each is measured, not assumed.
        Job(page, pages.Length, i =>
        {
            var drawn = Draw(
                page,
                pages[i]!,
                (x, y) => PrintGeometry.A4(page.Get(DotsPerInchX), page.Get(DotsPerInchY), page.Get(UnprintedLeft), page.Get(UnprintedTop), x, y),
                sharp: false);
            Numbers ??= Note(page, drawn);
            pages[i] = null;
        });
    }

    // GDI+ page units and GDI map modes used by the ruler pages.
    private const int ColourOnColour = 3;
    private const int Halftone = 4;
    private const int Millimetres100th = 3;
    private const int MillimetreUnit = 6;
    private const int BlackBrush = 4;
    private const int NoPen = 8;

    // The thread's DPI awareness for one ruler sheet: the way the app runs, then system aware, then not aware.
    private static readonly IntPtr[] RulerAwareness = [IntPtr.Zero, new(-2), new(-1)];

    // The ways of sending a picture, one per strip on a ruler sheet. Strip 0 is not a picture but a bar filled by GDI+.
    private static readonly string[] RulerWays =
    [
        "bar filled by GDI+",
        "GDI+ DrawImage, picture of 600 dpi, one dot to a dot",
        "GDI+ DrawImage, picture of 300 dpi stretched to twice",
        "GDI+ DrawImage, counting in millimetres",
        "GDI+ DrawImage with the source rectangle given",
        "GDI StretchDIBits",
        "GDI SetDIBitsToDevice",
    ];

    /// <summary>
    /// Issue 168: three sheets. Each has seven strips 15 mm from the left, 22 mm apart, each with a bar that should be 100 mm long.
    /// Strip 0 is a bar filled by GDI+. Strips 1 to 6 are pictures of a bar sent six different ways, with that many small squares under the bar.
    /// Sheet 1 is printed as the app runs, sheet 2 with the printing thread system DPI aware, sheet 3 with it not DPI aware.
    /// Sheet n has n small squares at the right edge. Every strip lies inside what the printer can print.
    /// </summary>
    /// <returns>What did not work, and for each sheet the DPI awareness the printing thread really had and the printer's numbers.</returns>
    /// <param name="strip">The picture of a strip for a way (1 to 6) and a number of dots per inch (600 or 300), as a PNG.</param>
    public RulerReport Ruler(string printer, Func<int, int, byte[]> strip)
    {
        Numbers = null;
        var notes = new List<string>();
        var lines = new List<string>();

        for (var sheet = 0; sheet < RulerAwareness.Length; sheet++)
        {
            var before = RulerAwareness[sheet] == IntPtr.Zero ? IntPtr.Zero : SetThreadDpiAwarenessContext(RulerAwareness[sheet]);

            if (RulerAwareness[sheet] != IntPtr.Zero && before == IntPtr.Zero)
            {
                notes.Add($"Sheet {sheet + 1}: Windows would not change the DPI awareness of the printing thread, so this sheet is printed as the app runs.");
            }

            try
            {
                using var paper = new DeviceContext(printer, Portrait);
                var number = sheet;
                lines.Add(string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"Ruler sheet {sheet + 1}: thread dpi awareness {ThreadAwareness()}; dpi {paper.Get(DotsPerInchX)}x{paper.Get(DotsPerInchY)}; printable dots {paper.Get(PrintableDotsAcross)}x{paper.Get(PrintableDotsDown)}; unprinted {paper.Get(UnprintedLeft)},{paper.Get(UnprintedTop)}"));
                Job(paper, 1, _ => RulerSheet(paper, number, strip, notes));
            }
            finally
            {
                if (before != IntPtr.Zero)
                {
                    _ = SetThreadDpiAwarenessContext(before);
                }
            }
        }

        return new(notes, lines);
    }

    private static void RulerSheet(DeviceContext page, int number, Func<int, int, byte[]> strip, List<string> notes)
    {
        var dotsX = page.Get(DotsPerInchX) / 25.4;
        var dotsY = page.Get(DotsPerInchY) / 25.4;
        var leftOffset = page.Get(UnprintedLeft);
        var topOffset = page.Get(UnprintedTop);
        var surface = IntPtr.Zero;
        var brush = IntPtr.Zero;

        try
        {
            CheckDrawing(GdipCreateFromHDC(page.Handle, out surface));
            CheckDrawing(GdipCreateSolidFill(0xFF000000, out brush));
            CheckDrawing(GdipSetPageUnit(surface, Pixels));
            CheckDrawing(GdipSetInterpolationMode(surface, NearestNeighbour));
            CheckDrawing(GdipSetPixelOffsetMode(surface, HalfPixelOffset));
            _ = GdipGetVisibleClipBounds(surface, out var clip);
            var ratioX = PrintGeometry.PixelsPerDot(clip.Width, page.Get(PrintableDotsAcross));
            var ratioY = PrintGeometry.PixelsPerDot(clip.Height, page.Get(PrintableDotsDown));

            // The sheet number, as squares at the right edge, drawn the plain way.
            for (var count = 0; count <= number; count++)
            {
                CheckDrawing(GdipFillRectangleI(
                    surface, brush, Dot(165, dotsX, leftOffset, ratioX), Dot(15 + (count * 10), dotsY, topOffset, ratioY),
                    (int)Math.Round(5 * dotsX * ratioX), (int)Math.Round(5 * dotsY * ratioY)));
            }

            for (var way = 0; way < RulerWays.Length; way++)
            {
                var left = Dot(15, dotsX, leftOffset, ratioX);
                var top = Dot(15 + (way * 22), dotsY, topOffset, ratioY);
                var width = (int)Math.Round(110 * dotsX);
                var height = (int)Math.Round(12 * dotsY);

                try
                {
                    DrawStrip(page, surface, brush, way, strip, (left, top, width, height), (ratioX, ratioY));
                }
                catch (Exception error) when (error is ExternalException or Win32Exception or InvalidOperationException)
                {
                    notes.Add($"Sheet {number + 1}, strip {way}: {RulerWays[way]} did not work: {error.Message}");
                }
            }
        }
        finally
        {
            if (brush != IntPtr.Zero)
            {
                _ = GdipDeleteBrush(brush);
            }

            if (surface != IntPtr.Zero)
            {
                _ = GdipDeleteGraphics(surface);
            }
        }
    }

    private static int Dot(double millimetres, double dotsPerMillimetre, int unprinted, double ratio) =>
        (int)Math.Round(((millimetres * dotsPerMillimetre) - unprinted) * ratio);

    private static void DrawStrip(
        DeviceContext page, IntPtr surface, IntPtr brush, int way, Func<int, int, byte[]> strip,
        (int Left, int Top, int Width, int Height) place, (double X, double Y) ratio)
    {
        var (left, top, width, height) = place;

        if (way == 0)
        {
            CheckDrawing(GdipFillRectangleI(surface, brush, left, top, (int)Math.Round(width * 100 / 110.0), (int)Math.Round(height * 5 / 12.0)));
            return;
        }

        var png = strip(way, way == 2 ? 300 : 600);
        var stream = SHCreateMemStream(png, png.Length);
        Check(stream != IntPtr.Zero);
        var picture = IntPtr.Zero;

        try
        {
            CheckDrawing(GdipCreateBitmapFromStream(stream, out picture));
            _ = GdipGetImageWidth(picture, out var pictureWidth);
            _ = GdipGetImageHeight(picture, out var pictureHeight);

            switch (way)
            {
                case 1 or 2:
                    CheckDrawing(GdipDrawImageRectI(surface, picture, left, top, width, height));
                    break;
                case 3:
                    // Millimetres from the corner of what can be printed, so the strip is moved there from its dots.
                    CheckDrawing(GdipSetPageUnit(surface, MillimetreUnit));
                    var perMillimetre = page.Get(DotsPerInchX) / 25.4 * ratio.X;
                    CheckDrawing(GdipDrawImageRect(surface, picture, (float)(left / perMillimetre), (float)(top / (page.Get(DotsPerInchY) / 25.4 * ratio.Y)), 110f, 12f));
                    CheckDrawing(GdipSetPageUnit(surface, Pixels));
                    break;
                case 4:
                    CheckDrawing(GdipDrawImageRectRectI(
                        surface, picture, left, top, width, height, 0, 0, (int)pictureWidth, (int)pictureHeight,
                        Pixels, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero));
                    break;
                default:
                    var area = new Area { X = 0, Y = 0, Width = (int)pictureWidth, Height = (int)pictureHeight };
                    var data = new PixelData();
                    CheckDrawing(GdipBitmapLockBits(picture, ref area, ReadOnlyLock, Format32bppArgb, ref data));

                    try
                    {
                        var info = new DeviceBitmap
                        {
                            Size = Marshal.SizeOf<DeviceBitmap>(), Width = (int)pictureWidth, Height = -(int)pictureHeight,
                            Planes = 1, BitCount = 32,
                        };
                        var done = way == 5
                            ? StretchDIBits(page.Handle, left, top, width, height, 0, 0, (int)pictureWidth, (int)pictureHeight, data.Scan0, ref info, 0, 0x00CC0020)
                            : SetDIBitsToDevice(page.Handle, left, top, (uint)pictureWidth, (uint)pictureHeight, 0, 0, 0, (uint)pictureHeight, data.Scan0, ref info, 0);
                        Check(done != 0);
                    }
                    finally
                    {
                        _ = GdipBitmapUnlockBits(picture, ref data);
                    }

                    break;
            }
        }
        finally
        {
            if (picture != IntPtr.Zero)
            {
                _ = GdipDisposeImage(picture);
            }

            Marshal.Release(stream);
        }
    }

    private void Job(DeviceContext page, int pages, Action<int> draw)
    {
        var input = new StartInput { Version = 1 };
        CheckDrawing(GdiplusStartup(out var drawing, ref input, IntPtr.Zero));

        try
        {
            var job = new DocumentInfo
            {
                Size = Marshal.SizeOf<DocumentInfo>(),
                Name = "School Manager receipt",
                Output = OutputFile,
            };
            Check(StartDoc(page.Handle, ref job) > 0);

            try
            {
                for (var i = 0; i < pages; i++)
                {
                    Check(StartPage(page.Handle) > 0);
                    draw(i);
                    Check(EndPage(page.Handle) > 0);
                }

                Check(EndDoc(page.Handle) > 0);
            }
            catch
            {
                _ = AbortDoc(page.Handle);
                throw;
            }
        }
        finally
        {
            GdiplusShutdown(drawing);
        }
    }

    // 0 not aware, 1 system, 2 per monitor. -1 when this Windows does not say.
    private static int ThreadAwareness()
    {
        try
        {
            return GetAwarenessFromDpiAwarenessContext(GetThreadDpiAwarenessContext());
        }
        catch (Exception error) when (error is EntryPointNotFoundException or DllNotFoundException)
        {
            return -1;
        }
    }

    private static PrintNumbers Note(DeviceContext page, Drawn drawn) => new(
        page.Get(DotsPerInchX), page.Get(DotsPerInchY), page.Get(PrintableDotsAcross), page.Get(PrintableDotsDown),
        page.Get(PaperWidth), page.Get(PaperHeight), page.Get(UnprintedLeft), page.Get(UnprintedTop),
        drawn.PictureWidth, drawn.PictureHeight, drawn.DpiX, drawn.DpiY, drawn.ClipAcross, drawn.ClipDown, drawn.Where, ThreadAwareness());

    /// <param name="place">Gives the rectangle, from how many of the drawing system's pixels one printer dot is, across and down.</param>
    private static Drawn Draw(DeviceContext page, byte[] png, Func<double, double, DrawRectangle> place, bool sharp)
    {
        var stream = SHCreateMemStream(png, png.Length);
        Check(stream != IntPtr.Zero);
        var picture = IntPtr.Zero;
        var surface = IntPtr.Zero;

        try
        {
            CheckDrawing(GdipCreateBitmapFromStream(stream, out picture));
            CheckDrawing(GdipCreateFromHDC(page.Handle, out surface));
            CheckDrawing(GdipSetPageUnit(surface, Pixels));

            if (sharp)
            {
                CheckDrawing(GdipSetInterpolationMode(surface, NearestNeighbour));
                CheckDrawing(GdipSetPixelOffsetMode(surface, HalfPixelOffset));
            }

            // How the drawing system counts the printable area, to compare with the printer's own dots.
            var across = 0.0;
            var down = 0.0;
            float dpiX = 0, dpiY = 0;

            if (GdipGetVisibleClipBounds(surface, out var clip) == 0)
            {
                across = clip.Width;
                down = clip.Height;
            }

            _ = GdipGetDpiX(surface, out dpiX);
            _ = GdipGetDpiY(surface, out dpiY);
            _ = GdipGetImageWidth(picture, out var pictureWidth);
            _ = GdipGetImageHeight(picture, out var pictureHeight);

            var where = place(
                PrintGeometry.PixelsPerDot(across, page.Get(PrintableDotsAcross)),
                PrintGeometry.PixelsPerDot(down, page.Get(PrintableDotsDown)));

            // The picture is handed to the printer's own drawing (device dots), not to GDI+, because GDI+ drew
            // pictures 1.25 times too big on a 125% screen scale (issue 168) while this comes out true.
            DrawInDots(page, picture, place(1, 1), (int)pictureWidth, (int)pictureHeight, sharp);
            return new((int)pictureWidth, (int)pictureHeight, dpiX, dpiY, across, down, where);
        }
        finally
        {
            if (surface != IntPtr.Zero)
            {
                _ = GdipDeleteGraphics(surface);
            }

            if (picture != IntPtr.Zero)
            {
                _ = GdipDisposeImage(picture);
            }

            Marshal.Release(stream);
        }
    }

    private static void DrawInDots(DeviceContext page, IntPtr picture, DrawRectangle at, int pictureWidth, int pictureHeight, bool sharp)
    {
        var area = new Area { X = 0, Y = 0, Width = pictureWidth, Height = pictureHeight };
        var data = new PixelData();
        CheckDrawing(GdipBitmapLockBits(picture, ref area, ReadOnlyLock, Format32bppArgb, ref data));

        try
        {
            var info = new DeviceBitmap
            {
                Size = Marshal.SizeOf<DeviceBitmap>(), Width = pictureWidth, Height = -pictureHeight, Planes = 1, BitCount = 32,
            };
            _ = SetStretchBltMode(page.Handle, sharp ? ColourOnColour : Halftone);
            Check(StretchDIBits(page.Handle, at.Left, at.Top, at.Width, at.Height, 0, 0, pictureWidth, pictureHeight, data.Scan0, ref info, 0, 0x00CC0020) != 0);
        }
        finally
        {
            _ = GdipBitmapUnlockBits(picture, ref data);
        }
    }

    private static bool IsOffline(string printer)
    {
        Check(OpenPrinter(printer, out var handle, IntPtr.Zero));

        try
        {
            // Level 6 is the status alone, and level 5 holds the "Use Printer Offline" choice.
            return (ReadNumber(handle, 6, 0) & OfflineStatus) != 0
                || (ReadNumber(handle, 5, 2 * IntPtr.Size) & WorkOffline) != 0;
        }
        finally
        {
            ClosePrinter(handle);
        }
    }

    private static uint ReadNumber(IntPtr printer, int level, int offset)
    {
        GetPrinter(printer, level, IntPtr.Zero, 0, out var needed);
        Check(needed > 0);
        var buffer = Marshal.AllocHGlobal(needed);

        try
        {
            Check(GetPrinter(printer, level, buffer, needed, out _));
            return (uint)Marshal.ReadInt32(buffer, offset);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    // The user's own printer settings with only the orientation changed, for this job alone.
    // Zero means the driver gave none, and the printer's own settings are then used as they are.
    private static IntPtr Settings(string printer, short orientation, (double Width, double Length)? paper)
    {
        Check(OpenPrinter(printer, out var handle, IntPtr.Zero));

        try
        {
            var size = DocumentProperties(IntPtr.Zero, handle, printer, IntPtr.Zero, IntPtr.Zero, 0);

            if (size <= 0)
            {
                return IntPtr.Zero;
            }

            var settings = Marshal.AllocHGlobal(size);

            if (DocumentProperties(IntPtr.Zero, handle, printer, settings, IntPtr.Zero, ReadSettings) >= 0)
            {
                Marshal.WriteInt32(settings, SettingsFields, Marshal.ReadInt32(settings, SettingsFields) | OrientationGiven);
                Marshal.WriteInt16(settings, SettingsOrientation, orientation);

                if (paper is { } own)
                {
                    // In tenths of a millimetre.
                    Marshal.WriteInt32(settings, SettingsFields, Marshal.ReadInt32(settings, SettingsFields) | PaperGiven);
                    Marshal.WriteInt16(settings, SettingsPaperSize, OwnPaper);
                    Marshal.WriteInt16(settings, SettingsPaperWidth, Tenths(own.Width));
                    Marshal.WriteInt16(settings, SettingsPaperLength, Tenths(own.Length));
                }

                // The driver checks the change and updates its own private part to match.
                if (DocumentProperties(IntPtr.Zero, handle, printer, settings, settings, ApplySettings | ReadSettings) >= 0)
                {
                    return settings;
                }
            }

            Marshal.FreeHGlobal(settings);
            return IntPtr.Zero;
        }
        finally
        {
            ClosePrinter(handle);
        }
    }

    private static short Tenths(double millimetres) => (short)Math.Clamp(Math.Ceiling(millimetres * 10), 1, short.MaxValue);

    private static double Millimetres(int dots, int dotsPerInch) => dots * 25.4 / dotsPerInch;

    private static void Check(bool worked)
    {
        if (!worked)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
    }

    private static void CheckDrawing(int status)
    {
        if (status != 0)
        {
            throw new ExternalException($"Windows could not draw the page (GDI+ status {status}).");
        }
    }

    private sealed class DeviceContext : IDisposable
    {
        public DeviceContext(string printer, short orientation, (double Width, double Length)? paper = null)
        {
            var settings = Settings(printer, orientation, paper);

            try
            {
                Handle = CreateDC("WINSPOOL", printer, null, settings);
                Check(Handle != IntPtr.Zero);
            }
            finally
            {
                Marshal.FreeHGlobal(settings);
            }
        }

        public IntPtr Handle { get; }

        public int Get(int what) => GetDeviceCaps(Handle, what);

        public void Dispose() => DeleteDC(Handle);
    }

    private sealed record Drawn(int PictureWidth, int PictureHeight, double DpiX, double DpiY, double ClipAcross, double ClipDown, DrawRectangle Where);

    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds
    {
        public float X;
        public float Y;
        public float Width;
        public float Height;
    }

    private const uint ReadOnlyLock = 1;
    private const int Format32bppArgb = 0x26200A;

    [StructLayout(LayoutKind.Sequential)]
    private struct Area
    {
        public int X;
        public int Y;
        public int Width;
        public int Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PixelData
    {
        public uint Width;
        public uint Height;
        public int Stride;
        public int PixelFormat;
        public IntPtr Scan0;
        public IntPtr Reserved;
    }

    // BITMAPINFOHEADER, the description of a picture for GDI.
    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceBitmap
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short BitCount;
        public int Compression;
        public int ImageSize;
        public int PixelsPerMeterX;
        public int PixelsPerMeterY;
        public int ColoursUsed;
        public int ColoursImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PrinterName
    {
        public IntPtr Name;
        public IntPtr Server;
        public uint Attributes;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DocumentInfo
    {
        public int Size;
        public string Name;
        public string? Output;
        public string? DataType;
        public uint Type;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartInput
    {
        public uint Version;
        public IntPtr DebugCallback;
        public int SuppressBackgroundThread;
        public int SuppressExternalCodecs;
    }

    [DllImport("winspool.drv", EntryPoint = "EnumPrintersW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumPrinters(int flags, string? name, int level, IntPtr buffer, int size, out int needed, out int count);

    [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenPrinter(string name, out IntPtr printer, IntPtr defaults);

    [DllImport("winspool.drv", EntryPoint = "GetPrinterW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPrinter(IntPtr printer, int level, IntPtr buffer, int size, out int needed);

    [DllImport("winspool.drv")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ClosePrinter(IntPtr printer);

    [DllImport("winspool.drv", EntryPoint = "DocumentPropertiesW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int DocumentProperties(IntPtr window, IntPtr printer, string name, IntPtr output, IntPtr input, int mode);

    [DllImport("gdi32.dll", EntryPoint = "CreateDCW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDC(string driver, string device, string? port, IntPtr settings);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(IntPtr context);

    [DllImport("gdi32.dll")]
    private static extern int SetStretchBltMode(IntPtr context, int mode);

    [DllImport("gdi32.dll")]
    private static extern int GetDeviceCaps(IntPtr context, int what);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int StretchDIBits(
        IntPtr context, int x, int y, int width, int height, int sourceX, int sourceY, int sourceWidth, int sourceHeight,
        IntPtr bits, ref DeviceBitmap info, uint usage, uint operation);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int SetDIBitsToDevice(
        IntPtr context, int x, int y, uint width, uint height, int sourceX, int sourceY, uint startScan, uint lines,
        IntPtr bits, ref DeviceBitmap info, uint usage);

    [DllImport("gdi32.dll")]
    private static extern int SetMapMode(IntPtr context, int mode);

    [DllImport("gdi32.dll")]
    private static extern IntPtr GetStockObject(int what);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr context, IntPtr item);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Rectangle(IntPtr context, int left, int top, int right, int bottom);

    [DllImport("gdi32.dll", EntryPoint = "StartDocW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int StartDoc(IntPtr context, ref DocumentInfo document);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int StartPage(IntPtr context);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int EndPage(IntPtr context);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int EndDoc(IntPtr context);

    [DllImport("gdi32.dll")]
    private static extern int AbortDoc(IntPtr context);

    [DllImport("shlwapi.dll")]
    private static extern IntPtr SHCreateMemStream(byte[] data, int length);

    [DllImport("user32.dll")]
    private static extern IntPtr GetThreadDpiAwarenessContext();

    [DllImport("user32.dll")]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    [DllImport("user32.dll")]
    private static extern int GetAwarenessFromDpiAwarenessContext(IntPtr context);

    [DllImport("gdiplus.dll")]
    private static extern int GdiplusStartup(out IntPtr token, ref StartInput input, IntPtr output);

    [DllImport("gdiplus.dll")]
    private static extern void GdiplusShutdown(IntPtr token);

    [DllImport("gdiplus.dll")]
    private static extern int GdipCreateBitmapFromStream(IntPtr stream, out IntPtr bitmap);

    [DllImport("gdiplus.dll")]
    private static extern int GdipCreateFromHDC(IntPtr context, out IntPtr graphics);

    [DllImport("gdiplus.dll")]
    private static extern int GdipSetPageUnit(IntPtr graphics, int unit);

    [DllImport("gdiplus.dll")]
    private static extern int GdipSetInterpolationMode(IntPtr graphics, int mode);

    [DllImport("gdiplus.dll")]
    private static extern int GdipSetPixelOffsetMode(IntPtr graphics, int mode);

    [DllImport("gdiplus.dll")]
    private static extern int GdipDrawImageRectI(IntPtr graphics, IntPtr image, int x, int y, int width, int height);

    [DllImport("gdiplus.dll")]
    private static extern int GdipDrawImageRectRectI(
        IntPtr graphics, IntPtr image, int x, int y, int width, int height, int sourceX, int sourceY, int sourceWidth, int sourceHeight,
        int sourceUnit, IntPtr attributes, IntPtr callback, IntPtr callbackData);

    [DllImport("gdiplus.dll")]
    private static extern int GdipDrawImageRect(IntPtr graphics, IntPtr image, float x, float y, float width, float height);

    [DllImport("gdiplus.dll")]
    private static extern int GdipBitmapLockBits(IntPtr bitmap, ref Area area, uint flags, int format, ref PixelData data);

    [DllImport("gdiplus.dll")]
    private static extern int GdipBitmapUnlockBits(IntPtr bitmap, ref PixelData data);

    [DllImport("gdiplus.dll")]
    private static extern int GdipGetVisibleClipBounds(IntPtr graphics, out Bounds bounds);

    [DllImport("gdiplus.dll")]
    private static extern int GdipGetDpiX(IntPtr graphics, out float dpi);

    [DllImport("gdiplus.dll")]
    private static extern int GdipGetDpiY(IntPtr graphics, out float dpi);

    [DllImport("gdiplus.dll")]
    private static extern int GdipGetImageWidth(IntPtr image, out uint width);

    [DllImport("gdiplus.dll")]
    private static extern int GdipGetImageHeight(IntPtr image, out uint height);

    [DllImport("gdiplus.dll")]
    private static extern int GdipCreateSolidFill(uint colour, out IntPtr brush);

    [DllImport("gdiplus.dll")]
    private static extern int GdipFillRectangle(IntPtr graphics, IntPtr brush, float x, float y, float width, float height);

    [DllImport("gdiplus.dll")]
    private static extern int GdipFillRectangleI(IntPtr graphics, IntPtr brush, int x, int y, int width, int height);

    [DllImport("gdiplus.dll")]
    private static extern int GdipDeleteBrush(IntPtr brush);

    [DllImport("gdiplus.dll")]
    private static extern int GdipDeleteGraphics(IntPtr graphics);

    [DllImport("gdiplus.dll")]
    private static extern int GdipDisposeImage(IntPtr image);
}
