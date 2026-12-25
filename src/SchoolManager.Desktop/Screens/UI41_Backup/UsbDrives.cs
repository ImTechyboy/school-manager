using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SchoolManager.Desktop.Screens.UI41_Backup;

/// <summary>A USB stick or USB disk that is plugged in.</summary>
/// <param name="Root">Such as <c>E:\</c>.</param>
/// <param name="Name">The name it has in Windows, and its letter.</param>
public sealed record UsbDrive(string Root, string Name, long FreeBytes)
{
    /// <summary>Backups go in a folder of their own.</summary>
    public string BackupFolder => Path.Combine(Root, "School Manager backups");
}

public static class UsbDrives
{
    private const uint QueryProperty = 0x002D1400;
    private const uint ShareReadAndWrite = 3;
    private const uint OpenExisting = 3;
    private const int BusTypeAt = 28;
    private const int Usb = 7;

    /// <summary>The disk Windows runs from is never one of them.</summary>
    public static IReadOnlyList<UsbDrive> Find()
    {
        var windows = Path.GetPathRoot(Environment.SystemDirectory);
        var found = new List<UsbDrive>();

        foreach (var drive in DriveInfo.GetDrives().Where(drive => drive.Name != windows))
        {
            try
            {
                // Windows calls a large USB disk "fixed", so how it is connected is asked too.
                if (drive.IsReady && (drive.DriveType == DriveType.Removable
                    || (drive.DriveType == DriveType.Fixed && IsOnUsb(drive.Name))))
                {
                    var label = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? "USB drive" : drive.VolumeLabel;
                    found.Add(new UsbDrive(drive.Name, $"{label} ({drive.Name[..2]})", drive.AvailableFreeSpace));
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Pulled out while it was being looked at.
            }
        }

        return found;
    }

    private static bool IsOnUsb(string root)
    {
        using var disk = CreateFile($@"\\.\{root[..2]}", 0, ShareReadAndWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);

        // STORAGE_PROPERTY_QUERY for the device itself is all zeros. The answer has the bus at byte 28.
        var question = new byte[12];
        var answer = new byte[1024];

        return !disk.IsInvalid
            && DeviceIoControl(
                disk, QueryProperty, question, question.Length, answer, answer.Length, out var length, IntPtr.Zero)
            && length >= BusTypeAt + 4
            && BitConverter.ToInt32(answer, BusTypeAt) == Usb;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle device, uint code, byte[] input, int inputLength, byte[] output, int outputLength,
        out int returned, IntPtr overlapped);
}
