// SPDX-License-Identifier: CC0-1.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;

namespace KaiSoundTransfer
{
    internal static class SoundTransfer
    {
        private const string PatchOwner = Plugin.Id + ".SoundTransfer";
        private const string Tag = "[KaiSoundTransfer]";
        private static HashSet<string> TargetIds = null!;
        // Keep the game's normal and suppressed groups in the same order for reads and writes.
        internal const int Body = 0, Tail = 1, BodySilenced = 3, TailSilenced = 4;
        private static readonly string[] BankNames =
        {
            "Body", "Tail", "Doublet", "BodySilenced", "TailSilenced", "DoubletSilenced"
        };

        internal static object?[] ReadBanks(object player, Func<object, string, object?> read)
        {
            return BankNames.Select(name => read(player, name)).ToArray();
        }

        private static readonly HashSet<string> Warnings = new HashSet<string>();
        private static ManualLogSource? Log;
        private static FieldInfo[] BankFields = Array.Empty<FieldInfo>();
        private static FieldInfo NonAuto = null!, Firing = null!;
        private static PropertyInfo? WeaponProperty;
        private static bool Disabled;
        private static PropertyInfo? TemplateId;
        private static object?[]? DonorBanks;
        private static bool Installed;

        private sealed class Snapshot
        {
            public object Player = null!;
            public object? Normal, Suppressed, Mode;
        }

        internal static void Install(ManualLogSource Logger, HashSet<string> targets)
        {
            TargetIds = targets;
            Log = Logger;
            try
            {
                // Game metadata/fields are accessed only at runtime. No game
                // assets, game DLLs, or Resound binaries are distributed with this mod.
                var game = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name ==
                                                                               "Assembly-CSharp");
                var controller = game.GetType("EFT.Player+FirearmController", true) ??
                                 throw new InvalidOperationException("FirearmController not found.");
                var playerType = game.GetType("WeaponSoundPlayer", true) ??
                                  throw new InvalidOperationException("WeaponSoundPlayer not found.");
                BankFields = BankNames
                                 .Select(name =>
                                         {
                                             var field =
                                                 AccessTools.Field(playerType, name) ??
                                                 throw new MissingFieldException(playerType.FullName, name);
                                             if (field.IsStatic || field.IsInitOnly || field.IsLiteral)
                                                 throw new InvalidOperationException(
                                                     name + " is not a writable instance field.");
                                             return field;
                                         })
                                 .ToArray();
                NonAuto = AccessTools.Field(playerType, "Non_auto");
                Firing = AccessTools.Field(playerType, "_isFiring");
                if (NonAuto == null || Firing == null || NonAuto.FieldType != typeof(bool) ||
                    Firing.FieldType != typeof(bool) || NonAuto.IsStatic || Firing.IsStatic ||
                    NonAuto.IsInitOnly)
                    throw new InvalidOperationException("Invalid audio mode fields.");
                WeaponProperty = AccessTools.Property(controller, "Weapon") ??
                                 throw new MissingMemberException(controller.FullName, "Weapon");
                var methods =
                    controller
                        .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                        .Where(m => m.Name == "PlayFireBulletSound" &&
                                    m.GetParameters().Count(p => p.ParameterType == playerType) == 1)
                        .ToArray();
                if (methods.Length != 1 || methods[0].GetParameters()[0].ParameterType != playerType)
                    throw new InvalidOperationException(
                        "Expected one PlayFireBulletSound overload with WeaponSoundPlayer; found " +
                        methods.Length + ".");
                var patch = AccessTools.Method(typeof(SoundTransfer), nameof(BeforeFire)) ??
                            throw new MissingMethodException(nameof(BeforeFire));
                var cleanup = AccessTools.Method(typeof(SoundTransfer), nameof(AfterFire)) ??
                              throw new MissingMethodException(nameof(AfterFire));
                var harmony = new Harmony(PatchOwner);
                BeatWindow.Install(game, playerType, harmony);
                TailEnd.Install(playerType, harmony, Logger);
                harmony.Patch(methods[0], prefix: new HarmonyMethod(patch),
                              finalizer: new HarmonyMethod(cleanup));
                Installed = true;
                Logger.LogInfo(Tag + " READY: " + methods[0]);
                Logger.LogInfo(Tag + " v0.8.0 BeatWindow active");
            }
            catch (Exception ex)
            {
                Logger.LogError(Tag + " INIT FAILED. Sound transfer unavailable. Restart the client after fixing the error. " + ex);
            }
        }

        private static bool Alive(object? o)
        {
            if (o is null)
                return false;
            if (o is UnityEngine.Object unityObject && unityObject == null)
                return false;
            return true;
        }

        private static void WarnOnce(string message)
        {
            if (Warnings.Add(message))
                Log?.LogWarning(Tag + " " + message);
        }

        // Harmony passes the snapshot to AfterFire even if the original fire callback throws.
        private static void BeforeFire(object __instance, object __0, out Snapshot? __state)
        {
            __state = null;
            if (Disabled || DonorBanks == null)
                return;
            bool measure = Metrics.Enabled;
            long before = measure ? Metrics.Memory() : 0, start = measure ? Metrics.Now() : 0;
            try
            {
                if (!Alive(__0))
                    return;
                var weapon = WeaponProperty!.GetValue(__instance);
                if (!Alive(weapon))
                    return;
                if (TemplateId == null || !TemplateId.DeclaringType!.IsInstanceOfType(weapon))
                    TemplateId = AccessTools.Property(weapon!.GetType(), "TemplateId");
                string? id = TemplateId?.GetValue(weapon)?.ToString();
                if (id == null || !TargetIds.Contains(id))
                    return;
                if (!DonorComplete(DonorBanks) || (bool)Firing.GetValue(__0)!)
                {
                    Metrics.Skipped++;
                    return;
                }
                __state = new Snapshot { Player = __0, Mode = NonAuto.GetValue(__0),
                                         Normal = BankFields[Body].GetValue(__0),
                                         Suppressed = BankFields[BodySilenced].GetValue(__0) };
                NonAuto.SetValue(__0, true);
                BankFields[Body].SetValue(__0, DonorBanks[Body]);
                BankFields[BodySilenced].SetValue(__0, DonorBanks[BodySilenced]);
                BeatWindow.Player = __0;
                Metrics.Applied++;
            }
            catch (Exception ex)
            {
                if (__state != null)
                    Restore(__state);
                __state = null;
                Disabled = true;
                WarnOnce("RUNTIME FAILED: " + ex);
            }
            finally
            {
                if (measure)
                    Metrics.Add(start, before);
            }
        }

        internal static bool DonorComplete(object?[]? banks)
        {
            return banks != null && banks.Length == BankNames.Length && Alive(banks[Body]) && Alive(banks[BodySilenced]);
        }

        internal static void SelectBanks(object?[]? banks)
        {
            if (banks != null && (!Installed || Disabled || !DonorComplete(banks)))
                throw new InvalidOperationException("Incompatible banks or patch unavailable");
            DonorBanks = banks;
        }
        private static void AfterFire(Snapshot? __state)
        {
            if (__state != null)
            {
                BeatWindow.Player = null;
                Restore(__state);
                TailEnd.After(__state.Player);
            }
        }

        private static void Restore(Snapshot state)
        {
            void Put(FieldInfo field, object? value)
            {
                try
                {
                    field.SetValue(state.Player, value);
                }
                catch (Exception e)
                {
                    Disabled = true;
                    Log?.LogError(Tag + " RESTORE FAILED. Restart client. " + field.Name + " " + e.Message);
                }
            }
            Put(BankFields[Body], state.Normal);
            Put(BankFields[BodySilenced], state.Suppressed);
            Put(NonAuto, state.Mode);
        }
    }
}
