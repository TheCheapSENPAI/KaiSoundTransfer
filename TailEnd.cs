// SPDX-License-Identifier: CC0-1.0
using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BepInEx.Logging;

namespace KaiSoundTransfer
{
    // One pending end per local transfer. Never replace Tail fields.
    internal static class TailEnd
    {
        static UnityEngine.Object? normal, silenced;
        static long normalCount, silencedCount;
        internal static bool HasSource => normal != null || silenced != null;
        internal static void Select(object? dry, object? suppressed, Action<string> log)
        {
            Clear();
            normal = dry as UnityEngine.Object;
            silenced = suppressed as UnityEngine.Object;
            log("Source Tail=" + (normal ? normal!.name : "none") +
                " TailSilenced=" + (silenced ? silenced!.name : "none"));
        }
        internal static void Reset()
        {
            Clear();
            normal = silenced = null;
        }
        static object? player, queue;
        static double end, deadline;
        static float pitch;
        static bool fresh, broken;
        internal static bool Enabled;
        internal static string Mode = "Source";
        static long starts, breaks, idle, missing, discard, fail;
        static ManualLogSource logger = null!;
        static MethodInfo enqueue = null!;
        static FieldInfo queueField = null!;
        static Type? bridgeType;
        static MemberInfo? bridge, trigger;
        const BindingFlags Flags =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;

        static MemberInfo Find(Type t, string key)
        {
            for (Type? b = t; b != null; b = b.BaseType)
            {
                MemberInfo? m = (MemberInfo?)b.GetField(key, Flags) ?? b.GetProperty(key, Flags);
                if (m != null)
                    return m;
            }
            foreach (var i in t.GetInterfaces())
                if (i.GetProperty(key) is PropertyInfo prop)
                    return prop;
            throw new MissingMemberException(t.FullName, key);
        }
        static object? Read(object obj, MemberInfo m) => m is FieldInfo f ? f.GetValue(obj)
                                                                          : ((PropertyInfo)m).GetValue(obj);
        static object? Get(object obj, string key) => Read(obj, Find(obj.GetType(), key));

        internal static void Install(Type t, Harmony harmony, ManualLogSource log)
        {
            logger = log;
            try
            {
                queueField = (FieldInfo)Find(t, "_queue");
                enqueue = AccessTools.Method(queueField.FieldType, "Enqueue",
                                             new[] { typeof(AudioClip), typeof(AudioClip), typeof(float),
                                                     typeof(double), typeof(float), typeof(float),
                                                     typeof(float) }) ??
                          throw new MissingMethodException("Enqueue");
                bridge = Find(t, "playersBridge");
                harmony.Patch(AccessTools.Method(t, "OnBreakLoop"),
                              postfix: new HarmonyMethod(typeof(TailEnd), nameof(Break)));
                log.LogInfo("[KST] Selectable tail hook installed");
            }
            catch (Exception e)
            {
                Error(e);
            }
        }
        internal static void Clear()
        {
            player = queue = null;
            fresh = false;
        }
        internal static void Arm(object p, object q, double at, float length, float speed)
        {
            if (!Enabled || broken || !(speed > 0 && speed < 10))
                return;
            player = p;
            queue = q;
            pitch = speed;
            end = at + length;
            deadline = at + Math.Max(0.19, length + 0.035);
            fresh = true;
        }
        internal static void After(object p)
        {
            if (!fresh || !ReferenceEquals(player, p))
                return;
            fresh = false;
            try
            {
                var b = Read(p, bridge!) ?? throw new Exception("No player bridge");
                if (b.GetType() != bridgeType)
                {
                    bridgeType = b.GetType();
                    trigger = Find(bridgeType, "isWeaponTriggerPressed");
                }
                if (!(bool)Read(b, trigger!)!)
                    Finish(0);
            }
            catch (Exception e)
            {
                Error(e);
            }
        }
        static void Break(object __instance)
        {
            if (ReferenceEquals(player, __instance))
                Finish(1);
        }
        internal static void Tick()
        {
            if (player == null)
                return;
            if (!Enabled)
            {
                Clear();
                return;
            }
            if (AudioSettings.dspTime >= deadline)
                Finish(2);
        }
        static void Error(Exception e)
        {
            Clear();
            broken = true;
            fail++;
            logger.LogWarning("[KST] Tail disabled for session. Body unaffected. " + e);
        }
        static void Finish(int reason)
        {
            var p = player;
            var q = queue;
            Clear();
            if (!Enabled || broken || p == null || q == null)
                return;
            try
            {
                double now = AudioSettings.dspTime;
                if (!(p is Component c) || !c || !c.gameObject.activeInHierarchy ||
                    !ReferenceEquals(queueField.GetValue(p), q) || now > deadline + 0.25 ||
                    (bool)Get(p, "_isFiring")!)
                {
                    discard++;
                    return;
                }
                bool suppressed = (bool)Get(p, "IsSilenced")!;
                var tail = Mode == "Target"
                               ? (Get(p, suppressed ? "TailSilenced" : "Tail") as UnityEngine.Object)
                               : (suppressed ? silenced : normal);
                if (!tail)
                {
                    missing++;
                    return;
                }
                var bank = tail!;
                var b = Read(p, bridge!);
                if (b == null)
                {
                    discard++;
                    return;
                }
                var args = new object?[] { null, null, Get(p, "_balance"),
                                           Convert.ToInt32(Get(b, "Environment")), Get(p, "Distance") };
                AccessTools.Method(bank.GetType(), "PickClipsByDistance").Invoke(bank, args);
                var a = args[0] as AudioClip;
                var d = args[1] as AudioClip;
                float duration = Math.Max(a ? a!.length : 0, d ? d!.length : 0) / pitch;
                if (!(duration > 0 && duration < 30))
                {
                    missing++;
                    return;
                }
                double at = Math.Max(end, now + 0.005);
                var release = (FieldInfo)Find(p.GetType(), "_releaseTime");
                double until = (double)release.GetValue(p)!;
                enqueue.Invoke(q,
                               new object?[] { a, d, args[2], at, duration, Get(bank, "BaseVolume"), pitch });
                if (until < at + duration + 0.1)
                    release.SetValue(p, at + duration + 0.1);
                if (suppressed)
                    silencedCount++;
                else
                    normalCount++;
                if (reason == 0)
                    starts++;
                else if (reason == 1)
                    breaks++;
                else
                    idle++;
            }
            catch (Exception e)
            {
                Error(e);
            }
        }
        internal static string Summary()
        {
            string line =
                $"tailImmediate={starts} tailBreak={breaks} tailIdle={idle} tailMissing={missing} tailDiscard={discard} tailErrors={fail} tailMode={Mode} normalQueued={normalCount} silencedQueued={silencedCount}";
            normalCount = silencedCount = starts = breaks = idle = missing = discard = fail = 0;
            return line;
        }
    }
}
