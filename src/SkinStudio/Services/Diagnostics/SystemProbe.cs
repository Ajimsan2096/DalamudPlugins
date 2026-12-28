using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using SkinStudio.Core;

namespace SkinStudio.Services;

/// <summary>Asks Windows how busy the processor, the memory and the graphics card are. What it doesn't say (in Wine, some of it) is null.</summary>
internal sealed unsafe class SystemProbe : IDisposable
{
    private readonly Process process = Process.GetCurrentProcess();
    private nint query, engines, adapter;
    private long cpuAt;
    private TimeSpan cpuGame;
    private ulong idle, busy;

    /// <summary>The graphics card the game runs on.</summary>
    public string? Card { get; private set; }
    public long CardMemory { get; private set; }

    /// <param name="device">The game's Direct3D device.</param>
    public SystemProbe(nint device)
    {
        try
        {
            if (PdhOpenQueryW(0, 0, out query) == 0 && PdhAddEnglishCounterW(query, @"\GPU Engine(*)\Utilization Percentage", 0, out engines) == 0)
                PdhCollectQueryData(query);
            else
                engines = 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            engines = 0;
        }
        try
        {
            FindCard(device);
        }
        catch (Exception ex)
        {
            DiagLog.Debug(ex, "Body Studio: the graphics card could not be asked");
        }
        Cpu();
    }

    private static readonly Guid DxgiDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c"), DxgiAdapter3 = new("645967a4-1392-4310-a798-8053ce3e93fd");

    private static nint Method(nint of, int at) => (*(nint**)of)[at];

    private static nint Query(nint of, Guid id)
    {
        nint got = 0;
        return ((delegate* unmanaged<nint, Guid*, nint*, int>)Method(of, 0))(of, &id, &got) >= 0 ? got : 0;
    }

    private static void Release(nint of)
    {
        if (of != 0)
            ((delegate* unmanaged<nint, uint>)Method(of, 2))(of);
    }

    private void FindCard(nint device)
    {
        if (device == 0)
            return;
        var dxgi = Query(device, DxgiDevice);
        if (dxgi == 0)
            return;
        nint plain = 0;
        // IDXGIDevice::GetAdapter
        var ok = ((delegate* unmanaged<nint, nint*, int>)Method(dxgi, 7))(dxgi, &plain) >= 0 && plain != 0;
        Release(dxgi);
        if (!ok)
            return;
        CardAbout about;
        // IDXGIAdapter::GetDesc
        if (((delegate* unmanaged<nint, CardAbout*, int>)Method(plain, 8))(plain, &about) >= 0)
        {
            Card = new string(about.Name).Trim();
            CardMemory = (long)about.Dedicated;
        }
        adapter = Query(plain, DxgiAdapter3);
        Release(plain);
    }

    /// <summary>What the game has in the card's memory, and how much Windows lets it have.</summary>
    public (long? Used, long? Budget) VideoMemory()
    {
        if (adapter == 0)
            return (null, null);
        VideoInfo info;
        // IDXGIAdapter3::QueryVideoMemoryInfo, of the card's own memory
        return ((delegate* unmanaged<nint, uint, int, VideoInfo*, int>)Method(adapter, 14))(adapter, 0, 0, &info) >= 0 ? ((long)info.Usage, (long)info.Budget) : (null, null);
    }

    /// <summary>The use of all the cores since the last time, of the game and of everything.</summary>
    public (double? Game, double? All) Cpu()
    {
        process.Refresh();
        var (now, spent) = (Stopwatch.GetTimestamp(), process.TotalProcessorTime);
        double? game = cpuAt == 0 ? null : Math.Clamp((spent - cpuGame) / Stopwatch.GetElapsedTime(cpuAt, now) / Environment.ProcessorCount * 100, 0, 100);
        (cpuAt, cpuGame) = (now, spent);
        double? all = null;
        if (GetSystemTimes(out var i, out var k, out var u))
        {
            // The time of the system has the idle one in it.
            var total = k + u;
            if (busy != 0 && total > busy)
                all = Math.Clamp(100 - (i - idle) * 100.0 / (total - busy), 0, 100);
            (idle, busy) = (i, total);
        }
        return (game, all);
    }

    public (long Game, long? Free, long? Total) Memory()
    {
        var status = new MemoryStatus { Length = (uint)sizeof(MemoryStatus) };
        var ok = GlobalMemoryStatusEx(ref status);
        return (process.PrivateMemorySize64, ok ? (long)status.Free : null, ok ? (long)status.Total : null);
    }

    public (double? Game, double? All) Gpu()
    {
        if (engines == 0 || PdhCollectQueryData(query) != 0)
            return (null, null);
        uint size = 0, count = 0;
        const uint asDouble = 0x200 | 0x8000;
        if (PdhGetFormattedCounterArrayW(engines, asDouble, ref size, ref count, null) != MoreData || size == 0)
            return (null, null);
        // Others start meanwhile.
        size += 4096;
        var room = new byte[size];
        fixed (byte* at = room)
        {
            if (PdhGetFormattedCounterArrayW(engines, asDouble, ref size, ref count, at) != 0)
                return (null, null);
            var items = (Counter*)at;
            var list = new List<(string, double)>((int)count);
            for (var i = 0; i < count; i++)
                if (items[i].Status is 0 or 1)
                    list.Add((new string(items[i].Name), items[i].Value));
            return PerfVerdict.Gpu(list, Environment.ProcessId);
        }
    }

    public void Dispose()
    {
        if (query != 0)
            PdhCloseQuery(query);
        query = engines = 0;
        Release(adapter);
        adapter = 0;
        process.Dispose();
    }

    private const uint MoreData = 0x800007D2;

    [StructLayout(LayoutKind.Sequential)]
    private struct Counter
    {
        public char* Name;
        public uint Status;
        public double Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CardAbout
    {
        public fixed char Name[128];
        public uint Vendor, Device, SubSystem, Revision;
        public nuint Dedicated, DedicatedSystem, Shared;
        public long Luid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VideoInfo
    {
        public ulong Budget, Usage, Available, Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, Load;
        public ulong Total, Free, TotalPage, FreePage, TotalVirtual, FreeVirtual, FreeExtended;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQueryW(nint source, nint user, out nint query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(nint query, string path, nint user, out nint counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(nint query);

    [DllImport("pdh.dll")]
    private static extern uint PdhGetFormattedCounterArrayW(nint counter, uint format, ref uint size, ref uint count, byte* items);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(nint query);
}
