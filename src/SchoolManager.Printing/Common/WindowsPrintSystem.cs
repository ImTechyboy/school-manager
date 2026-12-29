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
    private const int Millimetres100th = 3;
    private const int MillimetreUnit = 6;
    private const int BlackBrush = 4;
    private const int NoPen = 8;

    // The thread's DPI awareness for one ruler page: the way the app runs, then system aware, then not aware.
    private static readonly IntPtr[] RulerAwareness = [IntPtr.Zero, new(-2), new(-1)];

    /// <summary>
    /// Issue 168: three pages. Each has three bars that should be 100 mm long: the first counts GDI+ pixels as the
    /// receipts do, the second lets GDI+ count in millimetres, the third lets plain Windows GDI count in millimetres.
    /// Page 1 is printed as the app runs, page 2 with the printing thread system DPI aware, page 3 with it not DPI aware.
    /// Page n has n small squares at the right.
    /// </summary>
    public void Ruler(string printer)
    {
        Numbers = null;

        for (var page = 0; page < RulerAwareness.Length; page++)
        {
            var before = RulerAwareness[page] == IntPtr.Zero ? IntPtr.Zero : SetThreadDpiAwarenessContext(RulerAwareness[page]);

            try
            {
                using var paper = new DeviceContext(printer, Portrait);
                var number = page;
                Job(paper, 1, _ => RulerPage(paper, number));
            }
            finally
            {
                if (before != IntPtr.Zero)
                {
                    _ = SetThreadDpiAwarenessContext(before);
                }
            }
        }
    }

    /// <summary>
    /// Issue 168: the same picture of a whole A4 sheet, sent three ways. Page 1 as receipts are sent, page 2 with the
    /// source rectangle and unit given, page 3 after telling GDI+ the picture's dots per inch are the printer's.
    /// </summary>
    public void RulerPictures(string printer, byte[][] pictures)
    {
        using var page = new DeviceContext(printer, Portrait);
        Numbers = null;
        Job(page, pictures.Length, i => Draw(
            page,
            pictures[i],
            (x, y) => PrintGeometry.A4(page.Get(DotsPerInchX), page.Get(DotsPerInchY), page.Get(UnprintedLeft), page.Get(UnprintedTop), x, y),
            sharp: false,
            variant: i));
    }

    private static void RulerPage(DeviceContext page, int number)
    {
        var left = page.Get(UnprintedLeft) * 25.4 / page.Get(DotsPerInchX);
        var top = page.Get(UnprintedTop) * 25.4 / page.Get(DotsPerInchY);
        var surface = IntPtr.Zero;
        var brush = IntPtr.Zero;

        try
        {
            CheckDrawing(GdipCreateFromHDC(page.Handle, out surface));
            CheckDrawing(GdipCreateSolidFill(0xFF000000, out brush));

            // Pixels, counted as the printer's own dots, measured as the receipts do.
            CheckDrawing(GdipSetPageUnit(surface, Pixels));
            _ = GdipGetVisibleClipBounds(surface, out var clip);
            var dotsX = page.Get(DotsPerInchX) / 25.4 * PrintGeometry.PixelsPerDot(clip.Width, page.Get(PrintableDotsAcross));
            var dotsY = page.Get(DotsPerInchY) / 25.4 * PrintGeometry.PixelsPerDot(clip.Height, page.Get(PrintableDotsDown));

            foreach (var (x, y, width, height) in PrintGeometry.RulerShapes(0, number))
            {
                CheckDrawing(GdipFillRectangleI(
                    surface, brush, (int)Math.Round((x - left) * dotsX), (int)Math.Round((y - top) * dotsY),
                    (int)Math.Round(width * dotsX), (int)Math.Round(height * dotsY)));
            }

            // GDI+ counting in millimetres.
            CheckDrawing(GdipSetPageUnit(surface, MillimetreUnit));

            foreach (var (x, y, width, height) in PrintGeometry.RulerShapes(1, number))
            {
                CheckDrawing(GdipFillRectangle(surface, brush, (float)(x - left), (float)(y - top), (float)width, (float)height));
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

        // Plain Windows GDI, in hundredths of a millimetre. Up is positive in this map mode, so the distances down are negative.
        _ = SetMapMode(page.Handle, Millimetres100th);
        _ = SelectObject(page.Handle, GetStockObject(BlackBrush));
        _ = SelectObject(page.Handle, GetStockObject(NoPen));

        foreach (var (x, y, width, height) in PrintGeometry.RulerShapes(2, number))
        {
            _ = Rectangle(
                page.Handle, (int)Math.Round((x - left) * 100), (int)Math.Round(-(y - top) * 100),
                (int)Math.Round((x + width - left) * 100), (int)Math.Round(-(y + height - top) * 100));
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
    private static Drawn Draw(DeviceContext page, byte[] png, Func<double, double, DrawRectangle> place, bool sharp, int variant = 0)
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

            if (variant == 2)
            {
                CheckDrawing(GdipBitmapSetResolution(picture, page.Get(DotsPerInchX), page.Get(DotsPerInchY)));
            }

            if (variant == 1)
            {
                CheckDrawing(GdipDrawImageRectRectI(
                    surface, picture, where.Left, where.Top, where.Width, where.Height, 0, 0, (int)pictureWidth, (int)pictureHeight,
                    Pixels, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero));
            }
            else
            {
                CheckDrawing(GdipDrawImageRectI(surface, picture, where.Left, where.Top, where.Width, where.Height));
            }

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
    private static extern int GetDeviceCaps(IntPtr context, int what);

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
    private static extern int GdipBitmapSetResolution(IntPtr bitmap, float dpiX, float dpiY);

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
