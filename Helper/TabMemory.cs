using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace All_in_One_Messenger.Helper;

/// <param name="Idle">How long nobody has used the tab.</param>
/// <param name="IsAsleep">False for a page that could not be suspended: it still runs its scripts.</param>
public record IdleTab<T>(T Tab, TimeSpan Idle, bool IsAsleep);

/// <summary>
/// Decides when a hidden tab without notifications is closed. A sleeping tab needs hardly any RAM
/// and opens at once, so it is only closed when it was forgotten or when Windows runs out of memory.
/// </summary>
public static class TabMemory
{
    public static readonly TimeSpan MaxAsleep = TimeSpan.FromHours(4);
    public static readonly TimeSpan MaxAwake = TimeSpan.FromMinutes(10);

    /// <summary>A tab used more recently stays open even when memory is short: opening it again would cost more.</summary>
    public static readonly TimeSpan MinBeforeEarlyClose = TimeSpan.FromMinutes(10);

    /// <summary>From this share of the memory Windows can hand out on, tabs are closed early.</summary>
    public const double FullAt = 0.85;

    /// <summary>Call regularly: for lack of memory only one tab is closed each time, the longest unused first.</summary>
    public static List<T> TabsToClose<T>(IEnumerable<IdleTab<T>> tabs, double memoryLoad)
    {
        var longestFirst = tabs.OrderByDescending(t => t.Idle).ToList();
        var forgotten = longestFirst.Where(t => t.Idle >= (t.IsAsleep ? MaxAsleep : MaxAwake)).Select(t => t.Tab).ToList();
        if (forgotten.Count > 0 || memoryLoad < FullAt) return forgotten;
        return longestFirst.Where(t => t.Idle >= MinBeforeEarlyClose).Take(1).Select(t => t.Tab).ToList();
    }

    /// <summary>
    /// The share of RAM and page file that Windows has handed out, 0 when it is not known.
    /// RAM alone says little: what sleeping tabs hold is mostly in the page file.
    /// </summary>
    public static double ReadLoad()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref status) || status.TotalPageFile == 0) return 0;
        return 1 - (double)status.AvailPageFile / status.TotalPageFile;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
}
