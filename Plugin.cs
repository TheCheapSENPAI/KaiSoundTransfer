// SPDX-License-Identifier: CC0-1.0
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace KaiSoundTransfer
{
    [BepInPlugin(Id, "TheCheapSENPAI-KaiSoundTransfer", "0.8.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Id = "com.thecheapsenpai.kaisoundtransfer";
        readonly HashSet<string> targetIds = new HashSet<string>();
        readonly Dictionary<string, (string id, object key)> catalog =
            new Dictionary<string, (string, object)>();
        ConfigEntry<string> target = null!, donor = null!, status = null!;
        ConfigEntry<string> tail = null!;
        ConfigEntry<bool> diag = null!;

        long loadStart;
        float report;
        string phase = "Idle";
        void Trace(string text)
        {
            if (diag.Value)
                Logger.LogInfo("[KST] " + text);
        }
        void Flush()
        {
            if (Metrics.Enabled)
                Logger.LogInfo("[KST] " + phase + " " + Metrics.Summary());
        }
        void Retire()
        {
            BeatWindow.Reset();
        }
        void OnDestroy()
        {
            Flush();
            targetIds.Clear();
            SoundTransfer.SelectBanks(null);
            Retire();
        }
        static ConfigDescription Option(string hint, int priority) => new ConfigDescription(
            hint, null,
            new ConfigurationManagerAttributes { Order = priority, HideSettingName = false,
                                                 HideDefaultButton = false });

        ConfigEntry<bool> enable = null!;
        Type ext = null!, sound = null!, singleton = null!, factory = null!, objects = null!, weapon = null!;
        object? lease;
        Task? pending;
        object? assets;
        string selection = "", loading = "";
        float next;
        static object? Read(object o, string key)
        {
            var t = o.GetType();
            var field = AccessTools.Field(t, key);
            if (field != null)
                return field.GetValue(o);
            return AccessTools.Property(t, key)?.GetValue(o);
        }
        object? Instance(Type t) =>
            AccessTools.Property(singleton.MakeGenericType(t), "Instance").GetValue(null);
        void State(string s)
        {
            status.Value = s;
            Logger.LogInfo("[KST] " + s);
        }
        void Awake()
        {
            status = Config.Bind("Transfer", "Status", "Starting", Option("Runtime state", 10));
            tail = Config.Bind(
                "Transfer", "Tail Mode", "Source",
                new ConfigDescription(
                    "Source: donor tail. Target: original target tail for loop donors. Off: no added tail. Change while idle.",
                    new AcceptableValueList<string>("Source", "Target", "Off"),
                    new ConfigurationManagerAttributes { Order = 5, HideSettingName = false,
                                                         HideDefaultButton = false }));
            TailEnd.Mode = tail.Value;
            Logger.LogInfo("[KST] 0.8.0 Tail Mode=" + tail.Value);
            diag = Config.Bind("Transfer", "Diagnostics", false,
                               Option("Aggregate prefix timing every 15s. Toggle to flush.", 0));
            enable = Config.Bind("Transfer", "Enabled", true, Option("Switch while idle.", 50));
            var a =
                AppDomain.CurrentDomain.GetAssemblies().Single(x => x.GetName().Name == "Assembly-CSharp");
            singleton = AccessTools.TypeByName("Comfort.Common.Singleton`1") ??
                        throw new Exception("Singleton unavailable");
            factory = a.GetType("EFT.ItemFactory", true)!;
            objects = a.GetType("EFT.ObjectsFactory", true)!;
            weapon = a.GetType("EFT.InventoryLogic.WeaponTemplate", true)!;
            ext = a.GetType("EFT.EasyAssetsExtensions", true)!;
            sound = a.GetType("WeaponSoundPlayer", true)!;
            SoundTransfer.Install(Logger, targetIds);
            State("Waiting for item database");
        }
        bool Catalog()
        {
            var f = Instance(factory);
            if (f == null || !(Read(f, "ItemTemplates") is IEnumerable db))
                return false;
            Type[] types;
            try
            {
                types = factory.Assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = ex.Types.Where(x => x != null).Cast<Type>().ToArray();
            }
            var loc = types.Where(t => t.IsAbstract && t.IsSealed)
                          .SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.Public))
                          .FirstOrDefault(m => m.Name == "Localized" && m.ReturnType == typeof(string) &&
                                               !m.ContainsGenericParameters && m.GetParameters().Length > 0 &&
                                               m.GetParameters()[0].ParameterType == typeof(string) &&
                                               m.GetParameters().Skip(1).All(p => p.IsOptional));
            // KeyValuePair exposes properties. Resolve them once per catalog
            // instead of probing for missing fields for every item template.
            PropertyInfo? keyProperty = null;
            PropertyInfo? valueProperty = null;
            foreach (object pair in db)
            {
                valueProperty ??= pair.GetType().GetProperty("Value")
                    ?? throw new MissingMemberException(pair.GetType().FullName, "Value");
                object? t = valueProperty.GetValue(pair);
                if (t == null || !weapon.IsInstanceOfType(t))
                    continue;
                keyProperty ??= pair.GetType().GetProperty("Key")
                    ?? throw new MissingMemberException(pair.GetType().FullName, "Key");
                string id = keyProperty.GetValue(pair)!.ToString();
                var key = Read(t, "Prefab");
                if (key == null || string.IsNullOrEmpty(Read(key, "path") as string))
                    continue;
                string name = Read(t, "Name")?.ToString() ?? id;
                if (loc != null)
                    try
                    {
                        string k = id + " Name";
                        var l = loc.Invoke(
                            null,
                            loc.GetParameters().Select((p, i) => i == 0 ? (object)k : Type.Missing).ToArray())
                                    as string;
                        if (!string.IsNullOrWhiteSpace(l) && l != k)
                            name = l!;
                    }
                    catch
                    {
                    }
                catalog[name.Replace('\n', ' ').Replace('\r', ' ') + " [" + id + "]"] = (id, key);
            }
            if (catalog.Count == 0)
                return false;
            var names = new[] { "(None)" }.Concat(catalog.Keys.OrderBy(s => s)).ToArray();
            ConfigEntry<string> Menu(string label) =>
                Config.Bind("Transfer", label, names[0],
                            new ConfigDescription("Select one weapon. Reopen F12 after reaching stash.",
                                                  new AcceptableValueList<string>(names),
                                                  new Picker(label, names).Tags()));
            target = Menu("Target Weapon");
            donor = Menu("Sound Source");
            State("Catalog " + catalog.Count);
            return true;
        }
        MethodInfo Method(string name, Func<ParameterInfo[], bool> match) =>
            ext.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Single(m => m.Name == name && match(m.GetParameters()));
        void Release()
        {
            if (lease == null)
                return;
            if (lease is IDisposable d)
                d.Dispose();
            else
                (AccessTools.Method(lease.GetType(), "Release", Type.EmptyTypes) ??
                 throw new MissingMethodException("Release"))
                    .Invoke(lease, null);
            lease = null;
        }
        void Begin()
        {
            loadStart = Metrics.Now();
            var obj = Instance(objects) ?? throw new Exception("ObjectsFactory unavailable");
            assets = Read(obj, "EasyAssets") ?? throw new Exception("EasyAssets unavailable");
            var path = (string)Read(catalog[donor.Value].key, "path")!;
            var retain = Method("Retain", p => p.Length == 4 && p[1].ParameterType != typeof(string));
            lease =
                retain.Invoke(null, new object?[] { assets, new[] { path }, null, CancellationToken.None }) ??
                throw new Exception("No token");
            pending = (Task)Method("LoadBundles", p => p.Length == 1 && !p[0].ParameterType.IsArray)
                          .Invoke(null, new[] { lease })!;
            loading = selection;
            State("Loading " + path);
        }
        void Apply()
        {
            var key = catalog[donor.Value].key;
            var get = Method("GetAsset", p => p.Length == 2 && p[1].ParameterType.IsInstanceOfType(key));
            var prefab =
                get.MakeGenericMethod(typeof(GameObject)).Invoke(null, new[] { assets, key }) as GameObject;
            if (!prefab)
            {
                State("Unsupported weapon sound. No prefab.");
                return;
            }
            var player = prefab!.GetComponentInChildren(sound, true);
            if (!player)
            {
                State("Unsupported weapon sound. No sound player.");
                return;
            }
            var banks = SoundTransfer.ReadBanks(player, Read);
            bool native = (bool)Read(player, "Non_auto")!;
            Trace("target=" + target.Value + " source=" + donor.Value + " nativeSingle=" + native);
            if (!SoundTransfer.DonorComplete(banks))
            {
                Trace("Unsupported: Body=" + ((banks[0] as UnityEngine.Object) ? "yes" : "no") +
                      " BodySilenced=" + ((banks[3] as UnityEngine.Object) ? "yes" : "no"));
                State("Unsupported weapon sound. Sound transfer failed.");
                return;
            }
            long start = Metrics.Now();
            TailEnd.Select(banks[SoundTransfer.Tail], banks[SoundTransfer.TailSilenced], Trace);
            if (!native || TailEnd.HasSource)
                BeatWindow.Prepare(banks, Trace, native);
            Trace($"prepare_ms={(Metrics.Now()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency:F2}");
            string id = catalog[target.Value].id;
            SoundTransfer.SelectBanks(banks);
            targetIds.Add(id);
            phase = id + " <- " + catalog[donor.Value].id;
            State("Ready " + (native ? "Native" : "OneBeat") + " " + id);
        }
        void LateUpdate()
        {
            if (tail != null)
            {
                if (TailEnd.Mode != tail.Value)
                {
                    Flush();
                    TailEnd.Clear();
                    TailEnd.Mode = tail.Value;
                    Logger.LogInfo("[KST] Tail Mode=" + tail.Value);
                }
                TailEnd.Enabled = tail.Value != "Off" && enable.Value;
                TailEnd.Tick();
            }
        }
        void Update()
        {
            if (Time.unscaledTime < next)
                return;
            next = Time.unscaledTime + 0.3f;
            try
            {
                if (Metrics.Enabled != diag.Value)
                {
                    Flush();
                    Metrics.Summary();
                    Metrics.Enabled = diag.Value;
                    Logger.LogInfo("[KST] Diagnostics=" + Metrics.Enabled);
                    report = Time.unscaledTime + 15;
                }
                if (Metrics.Enabled && Time.unscaledTime >= report)
                {
                    report = Time.unscaledTime + 15;
                    if (targetIds.Count > 0)
                        Flush();
                }
                if (target == null)
                {
                    next += 2;
                    if (!Catalog())
                        return;
                }
                // Catalog binds both settings once the item database is available.
                if (target == null || donor == null)
                    throw new InvalidOperationException("Weapon selection settings were not initialized.");
                string wanted = enable.Value ? target.Value + "|" + donor.Value : "Off";
                if (pending != null)
                {
                    if (!pending.IsCompleted)
                        return;
                    var done = pending;
                    pending = null;
                    done.GetAwaiter().GetResult();
                    if (wanted == loading)
                    {
                        Trace(
                            $"load_observed_ms={(Metrics.Now()-loadStart)*1000.0/System.Diagnostics.Stopwatch.Frequency:F1}");
                        Apply();
                        return;
                    }
                }
                if (selection == wanted)
                    return;
                Flush();
                phase = "Idle";
                targetIds.Clear();
                SoundTransfer.SelectBanks(null);
                Retire();
                selection = wanted;
                Release();
                if (!enable.Value || target.Value == donor.Value || !catalog.ContainsKey(target.Value) ||
                    !catalog.ContainsKey(donor.Value))
                {
                    State("Original");
                    return;
                }
                Begin();
            }
            catch (Exception e)
            {
                targetIds.Clear();
                SoundTransfer.SelectBanks(null);
                Retire();
                State("Original - see LogOutput.log");
                Logger.LogError("[KST] " + e);
                if (target == null)
                    enabled = false;
                next += 3;
            }
        }
    }
}
