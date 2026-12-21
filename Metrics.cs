// SPDX-License-Identifier: CC0-1.0
using System;
using System.Diagnostics;
namespace KaiSoundTransfer
{
    internal static class Metrics
    {
        static readonly Func<long>? Alloc = Counter();
        static Func<long>? Counter()
        {
            try
            {
                var m = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", Type.EmptyTypes);
                var fn = (Func<long>?)m?.CreateDelegate(typeof(Func<long>));
                fn?.Invoke();
                return fn;
            }
            catch
            {
                return null;
            }
        }
        internal static bool Enabled;
        internal static long Applied, Skipped;
        static long samples, ticks, max, bytes;
        internal static long Now() => Stopwatch.GetTimestamp();
        internal static long Memory() => Alloc?.Invoke() ?? 0;
        internal static void Add(long start, long before)
        {
            long elapsed = Now() - start;
            samples++;
            ticks += elapsed;
            max = Math.Max(max, elapsed);
            bytes += Memory() - before;
        }
        internal static string Summary()
        {
            double us = 1000000.0 / Stopwatch.Frequency;
            string result =
                $"prefixCalls={samples} applied={Applied} skipped={Skipped} mean_us={ticks*us/Math.Max(1,samples):F2} max_us={max*us:F2} managedBytes={(Alloc==null?"n/a":bytes.ToString())}";
            samples = ticks = max = bytes = Applied = Skipped = 0;
            return result + " " + BeatWindow.Summary() + " " + TailEnd.Summary();
        }
    }
}
