// SPDX-License-Identifier: CC0-1.0
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using HarmonyLib;

namespace KaiSoundTransfer
{
    // Only observe synchronous Enqueue calls inside a matched local fire callback.
    internal static class BeatWindow
    {
        // Loop recordings are assumed to contain 16 shots. Native singles bypass slicing.
        const float BeatFraction = 1f / 16f;
        const float BeatMillisecondsPerSecond = 1000f * BeatFraction;
        static FieldInfo queue = null!;
        static HashSet<AudioClip>? clips;
        static bool native;
        [ThreadStatic]
        internal static object? Player;
        static long limited, missed;
        static float last;
        internal static void Install(Assembly game, Type player, Harmony harmony)
        {
            var type = game.GetType("SuperBetterAudioQueue", true)!;
            queue = AccessTools.Field(player, "_queue") ?? throw new MissingFieldException("_queue");
            var enqueue =
                AccessTools.Method(type, "Enqueue",
                                   new[] { typeof(AudioClip), typeof(AudioClip), typeof(float),
                                           typeof(double), typeof(float), typeof(float), typeof(float) }) ??
                throw new MissingMethodException("SuperBetterAudioQueue.Enqueue");
            harmony.Patch(enqueue, prefix: new HarmonyMethod(typeof(BeatWindow), nameof(Limit)));
        }

        internal static void Reset()
        {
            TailEnd.Reset();
            clips = null;
            native = false;
        }
        static Array? Items(object item,
                            string key) => (item.GetType().GetField(key, BindingFlags.Instance |
                                                                             BindingFlags.NonPublic |
                                                                             BindingFlags.Public) ??
                                            throw new MissingFieldException(key))
                                               .GetValue(item) as Array;

        internal static void Prepare(object?[] banks, Action<string> log, bool isNative)
        {
            native = isNative;
            var found = new HashSet<AudioClip>();
            foreach (int slot in new[] { SoundTransfer.Body, SoundTransfer.BodySilenced })
            {
                var bank = banks[slot]!;
                float length = native ? 0f : (float)bank.GetType().GetProperty("ClipLength")!.GetValue(bank)!;
                if (!native && !(length > 0 && length < 32))
                    throw new Exception("Invalid bank length");
                int count = 0;
                foreach (var env in Items(bank, "Environments") ?? Array.Empty<object>())
                {
                    if (env == null)
                        continue;
                    foreach (var range in Items(env, "Clips") ?? Array.Empty<object>())
                    {
                        if (range == null)
                            continue;
                        foreach (var item in Items(range, "Clips") ?? Array.Empty<object>())
                        {
                            if (!(item is AudioClip c) || !c)
                                continue;
                            if (!(c.length > 0 && c.length < 60))
                                throw new InvalidOperationException(
                                    $"Length mismatch {c.name}: clip={c.length} bank={length}");
                            if (!native && Math.Abs(c.length - length) > 0.05f * length)
                                log($"Clip timing {c.name} clip={c.length} bank={length} beat_ms={c.length * BeatMillisecondsPerSecond:F3}");
                            found.Add(c);
                            count++;
                        }
                    }
                }
                log($"{((UnityEngine.Object)bank).name} slots={count} beat_ms={length * BeatMillisecondsPerSecond:F3}");
                if (count == 0)
                    throw new Exception("Missing audio clips");
            }
            clips = found;
        }

        static void Limit(object __instance, AudioClip? __0, AudioClip? __1, double __3, ref float __4,
                          float __6)
        {
            var p = Player;
            var set = clips;
            if (p == null || set == null)
                return;
            try
            {
                if (!ReferenceEquals(queue.GetValue(p), __instance))
                    return;
                if ((!__0 && !__1) || (__0 && !set.Contains(__0!)) || (__1 && !set.Contains(__1!)) ||
                    !(__4 > 0 && __4 < 60))
                {
                    missed++;
                    return;
                }
                // FireBullet already divides the selected clip length by pitch.
                if (!native)
                {
                    // For mixed clips EFT supplies the longer duration. Never
                    // let the shorter recording start its second beat.
                    if (__0 && __1 && !ReferenceEquals(__0, __1))
                    {
                        float a = __0!.length, b = __1!.length;
                        if (a > 0 && b > 0)
                            __4 *= Math.Min(a, b) / Math.Max(a, b);
                    }
                    __4 *= BeatFraction;
                    last = __4;
                    limited++;
                }
                Player = null;
                if (!native || TailEnd.Mode == "Source")
                    TailEnd.Arm(p, __instance, __3, __4, __6);
            }
            catch (Exception)
            {
                missed++;
                Player = null;
            }
        }
        internal static string Summary()
        {
            var text = $"limited={limited} rejected={missed} last_ms={last*1000:F3}";
            limited = missed = 0;
            last = 0;
            return text;
        }
    }
}
