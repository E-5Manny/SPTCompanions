using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace SPTCompanions.Client.Util;

// When the game's main thread stops drawing frames for a while, Mono is asked to write every thread's managed stack to
// a file. Made for the Factory freeze (2026-12-22): a native backtrace showed the main thread waiting forever on a
// lock (Monitor.Enter) while every other thread idled, but not whose lock. Mono's own thread dump names the managed
// frames. It is run by Mono's finalizer thread and written into the folder set with the debug option
// "thread-dump-dir", one .tdump file per dump. Without that option it would go to stdout, which nothing reads here.
internal static class HangWatch
{
    private const double StallSeconds = 20;
    private const int MaxDumps = 3;

    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static long _lastBeat;
    private static Thread _thread;
    private static string _folder;
    private static string _logFile;
    private static int _dumps;
    private static bool _dirSet;

    [DllImport("mono-2.0-bdwgc.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int mini_parse_debug_option(IntPtr option);

    [DllImport("mono-2.0-bdwgc.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern void mono_threads_request_thread_dump();

    internal static string Folder => _folder;

    // From the plugin's Awake
    internal static void Start(string bepInExRoot)
    {
        _folder = Path.Combine(bepInExRoot, "RheaHangDumps");
        _logFile = Path.Combine(_folder, "hangs.log");
        Directory.CreateDirectory(_folder);
        Interlocked.Exchange(ref _lastBeat, Clock.ElapsedTicks);
        _thread = new Thread(Watch) { IsBackground = true, Name = "Rhea hang watch" };
        _thread.Start();
    }

    // Every frame, from the plugin's Update
    internal static void Beat()
    {
        Interlocked.Exchange(ref _lastBeat, Clock.ElapsedTicks);
    }

    private static void Watch()
    {
        var dumpedThisStall = 0;
        while (true)
        {
            Thread.Sleep(1000);
            var since = (Clock.ElapsedTicks - Interlocked.Read(ref _lastBeat)) / (double)Stopwatch.Frequency;
            if (since < StallSeconds)
            {
                if (dumpedThisStall > 0)
                {
                    Note($"frames again after a stall ({dumpedThisStall} dump(s) taken)");
                }

                dumpedThisStall = 0;
                continue;
            }

            if (_dumps >= MaxDumps)
            {
                continue;
            }

            // One dump at 20 s and one at 40 s, so the two can be compared: the same frames twice is a real hang
            if ((dumpedThisStall == 0) || (dumpedThisStall == 1 && since >= StallSeconds * 2))
            {
                if (!Dump(since))
                {
                    return;
                }

                dumpedThisStall++;
            }
        }
    }

    private static bool Dump(double since)
    {
        try
        {
            if (!_dirSet)
            {
                // Mono keeps the pointer: never freed
                var option = Marshal.StringToHGlobalAnsi("thread-dump-dir=" + _folder);
                mini_parse_debug_option(option);
                _dirSet = true;
            }

            _dumps++;
            Note($"no frame for {since:0} s: asking Mono for a thread dump ({_dumps} of {MaxDumps}), into {_folder}");
            mono_threads_request_thread_dump();
            return true;
        }
        catch (Exception ex)
        {
            Note($"couldn't ask Mono for a thread dump: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    private static void Note(string line)
    {
        try
        {
            File.AppendAllText(_logFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
        }
        catch
        {
            // Nothing to tell it to
        }
    }
}
