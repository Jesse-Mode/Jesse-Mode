using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace JesseMode
{
    // Measurements of how the program really behaves (stage 0 of the Rust study): the microphone and output loops, thread wake-up delays
    // (which is what a garbage collection looks like from outside), memory, processor, and the time to open. It is OFF unless the file
    // %APPDATA%\JesseMode\perf.on exists (or JESSE_PERF=1). When off, nothing runs and nothing changes. The report goes to perf.log beside it.
    static class Perf
    {
        public static readonly bool On = Check();
        static bool Check()
        {
            try { return Environment.GetEnvironmentVariable("JESSE_PERF") == "1" || File.Exists(Path.Combine(Settings.Dir, "perf.on")); }
            catch (Exception) { return false; }
        }

        public static long Now() { return Stopwatch.GetTimestamp(); }
        public static double Ms(long ticks) { return ticks * 1000.0 / Stopwatch.Frequency; }

        // Times in milliseconds, written by one thread and read by the reporter (a rare torn read only blurs a diagnostic)
        public class Stat
        {
            public long Count, Over2, Over5, Over10, Over20; public double Sum, Max;
            public void Add(double ms)
            {
                Count++; Sum += ms; if (ms > Max) Max = ms;
                if (ms > 2) Over2++; if (ms > 5) Over5++; if (ms > 10) Over10++; if (ms > 20) Over20++;
            }
            public void Take(Stat to) { if (to != null) to.Merge(this); Count = Over2 = Over5 = Over10 = Over20 = 0; Sum = Max = 0; }
            public void Merge(Stat o) { Count += o.Count; Sum += o.Sum; if (o.Max > Max) Max = o.Max; Over2 += o.Over2; Over5 += o.Over5; Over10 += o.Over10; Over20 += o.Over20; }
            public string Text()
            {
                return string.Format("n={0} avg={1:0.000} max={2:0.0} >2ms={3} >5ms={4} >10ms={5} >20ms={6}", Count, Count == 0 ? 0 : Sum / Count, Max, Over2, Over5, Over10, Over20);
            }
        }

        // Work of one microphone packet, and the time between two packets (should be about 10 ms)
        public static readonly Stat MicWork = new Stat(), MicGap = new Stat();
        // The same for the main output
        public static readonly Stat OutWork = new Stat(), OutGap = new Stat();
        // How late a thread that asked to sleep 1 ms was woken
        public static readonly Stat Wake = new Stat();
        public static long GcStalls; // late wake-ups (over 5 ms) during which a garbage collection happened
        public static Func<string> Extra; // set by the engine: frames captured and played

        static readonly Stat[] all = { MicWork, MicGap, OutWork, OutGap, Wake };
        static readonly string[] names = { "mic work", "mic gap", "out work", "out gap", "wake-up delay" };
        static readonly Stat[] total = { new Stat(), new Stat(), new Stat(), new Stat(), new Stat() };
        static Thread probe, report; static volatile bool stop; static string path; static long totalGcStalls;
        static int startUnder, startReset, gc0, gc1, gc2;

        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);

        static void Write(string line)
        {
            try { File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + line + "\r\n", Encoding.UTF8); } catch (Exception) { }
        }

        // The time from the start of the process to this point
        public static void Mark(string what)
        {
            if (!On) return;
            try { Write(string.Format("start: {0} after {1:0} ms", what, (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds)); } catch (Exception) { }
        }

        public static void Start()
        {
            if (!On || probe != null) return;
            try
            {
                path = Path.Combine(Settings.Dir, "perf.log"); Directory.CreateDirectory(Settings.Dir);
                var os = Environment.OSVersion.Version;
                Write(string.Format("---- session {0}  cores {1}  Windows {2}  64-bit {3}  GC {4} latency {5}", Assembly().Version, Environment.ProcessorCount, os, Environment.Is64BitProcess, System.Runtime.GCSettings.IsServerGC ? "server" : "workstation", System.Runtime.GCSettings.LatencyMode));
                startUnder = SyncRing.Underruns; startReset = SyncRing.Resets; gc0 = GC.CollectionCount(0); gc1 = GC.CollectionCount(1); gc2 = GC.CollectionCount(2);
                timeBeginPeriod(1);
                probe = new Thread(Probe) { IsBackground = true, Name = "jm-perf-probe", Priority = ThreadPriority.AboveNormal }; probe.Start();
                report = new Thread(Report) { IsBackground = true, Name = "jm-perf-report" }; report.Start();
            }
            catch (Exception) { }
        }
        static System.Reflection.AssemblyName Assembly() { return System.Reflection.Assembly.GetExecutingAssembly().GetName(); }

        static void Probe()
        {
            long last = Now(); int g = GC.CollectionCount(0);
            while (!stop)
            {
                Thread.Sleep(1);
                long t = Now(); double late = Ms(t - last) - 1; last = t;
                if (late < 0) late = 0;
                Wake.Add(late);
                int now = GC.CollectionCount(0);
                if (late > 5 && now != g) { GcStalls++; }
                g = now;
            }
        }

        static void Report()
        {
            var me = Process.GetCurrentProcess(); TimeSpan cpu = me.TotalProcessorTime; long at = Now();
            while (!stop)
            {
                for (int i = 0; i < 60 && !stop; i++) Thread.Sleep(500); // every 30 s
                if (stop) break;
                Line(me, ref cpu, ref at, "interval");
            }
        }

        static void Line(Process me, ref TimeSpan cpu, ref long at, string label)
        {
            try
            {
                me.Refresh(); TimeSpan c = me.TotalProcessorTime; long t = Now();
                double secs = Math.Max(0.001, Ms(t - at) / 1000), used = (c - cpu).TotalSeconds; cpu = c; at = t;
                var b = new StringBuilder();
                b.Append(label).Append(": ").AppendFormat("{0:0} s  processor {1:0.0}% of one core ({2:0.0}% of all)  memory {3:0} MB (private {4:0} MB)  threads {5}  handles {6}\r\n", secs, used / secs * 100, used / secs * 100 / Environment.ProcessorCount, me.WorkingSet64 / 1048576.0, me.PrivateMemorySize64 / 1048576.0, me.Threads.Count, me.HandleCount);
                for (int i = 0; i < all.Length; i++) b.Append("    ").Append(names[i].PadRight(14)).Append(all[i].Text()).Append("\r\n");
                for (int i = 0; i < all.Length; i++) all[i].Take(total[i]);
                long gs = GcStalls; GcStalls = 0; totalGcStalls += gs;
                b.AppendFormat("    late wake-ups with a GC: {0}   output ran dry (total): {1}   too much queued (total): {2}   GC runs gen0/1/2 (total): {3}/{4}/{5}", gs, SyncRing.Underruns - startUnder, SyncRing.Resets - startReset, GC.CollectionCount(0) - gc0, GC.CollectionCount(1) - gc1, GC.CollectionCount(2) - gc2);
                var ex = Extra; if (ex != null) { try { b.Append("   ").Append(ex()); } catch (Exception) { } }
                Write(b.ToString());
            }
            catch (Exception) { }
        }

        // The whole session, written when the program closes
        public static void Stop()
        {
            if (!On || probe == null || stop) return;
            stop = true;
            try
            {
                var me = Process.GetCurrentProcess(); TimeSpan cpu = me.TotalProcessorTime; long at = Now() - Stopwatch.Frequency; // one second, so no division by zero
                Line(me, ref cpu, ref at, "last part");
                var b = new StringBuilder("SESSION TOTAL\r\n");
                for (int i = 0; i < all.Length; i++) b.Append("    ").Append(names[i].PadRight(14)).Append(total[i].Text()).Append("\r\n");
                b.AppendFormat("    late wake-ups with a GC: {0}   output ran dry: {1}   too much queued: {2}   GC runs gen0/1/2: {3}/{4}/{5}", totalGcStalls, SyncRing.Underruns - startUnder, SyncRing.Resets - startReset, GC.CollectionCount(0) - gc0, GC.CollectionCount(1) - gc1, GC.CollectionCount(2) - gc2);
                Write(b.ToString());
                timeEndPeriod(1);
            }
            catch (Exception) { }
        }
    }
}
