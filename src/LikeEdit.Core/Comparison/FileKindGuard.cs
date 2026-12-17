using System.ComponentModel;
using System.Runtime.InteropServices;

namespace LikeEdit.Core.Comparison;

public static partial class ComparisonService
{
    private static string? SpecialEntryReason(string path)
    {
        FileAttributes attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.Device) != 0) return "Device entries are not compared: " + path;
        if (!OperatingSystem.IsLinux()) return null;

        // Unix FileAttributes does not distinguish a regular file from a FIFO or socket.
        // Query metadata before any stream open so those entries cannot block waiting for
        // a peer. statx has a fixed 256-byte Linux UAPI layout, independent of CPU word size.
        // Reference: https://man7.org/linux/man-pages/man2/statx.2.html and linux/stat.h.
        LinuxFileStatus status;
        try
        {
            const int atCurrentDirectory = -100, noFollowOrAutomount = 0x100 | 0x800;
            const uint typeMask = 0x00000001;
            if (LinuxStatx(atCurrentDirectory, path, noFollowOrAutomount, typeMask, out status) != 0)
                throw new IOException("Cannot determine filesystem entry type: " + path,
                    new Win32Exception(Marshal.GetLastPInvokeError()));
            if ((status.Mask & typeMask) == 0)
                throw new IOException("The filesystem did not report the entry type: " + path);
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            throw new NotSupportedException("This Linux host lacks statx support required to safely inspect comparison inputs.", ex);
        }

        const int fileTypeMask = 0xf000, regularFile = 0x8000, directory = 0x4000;
        int kind = status.Mode & fileTypeMask;
        return kind is regularFile or directory ? null : "Non-regular filesystem entry (pipe, socket, device or link) is not compared: " + path;
    }

    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct LinuxFileStatus
    {
        [FieldOffset(0)] public uint Mask;
        [FieldOffset(28)] public ushort Mode;
    }

    [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
    private static extern int LinuxStatx(int directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        int flags, uint mask, out LinuxFileStatus status);
}
