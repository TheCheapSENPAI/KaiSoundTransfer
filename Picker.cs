// SPDX-License-Identifier: CC0-1.0
using System;
using System.Reflection;
using BepInEx.Configuration;
using UnityEngine;

namespace KaiSoundTransfer
{
    public sealed class ConfigurationManagerAttributes
    {
        public Action<ConfigEntryBase> CustomDrawer = null!;
        public int? Order;
        public bool? HideSettingName = true;
        public bool? HideDefaultButton = true;
    }

    internal sealed class Picker
    {
        readonly string title;
        readonly string[] names, labels;
        static Picker? expanded;
        static object? manager;
        static PropertyInfo? window;
        static bool checkedManager;
        Vector2 scroll;
        float width = 480;
        float[] offsets = Array.Empty<float>();
        float measuredWidth;
        bool reveal;
        GUIStyle? row;
        public Picker(string title, string[] names)
        {
            this.title = title;
            this.names = names;
            labels = Array.ConvertAll(names, Display);
        }
        public ConfigurationManagerAttributes Tags() => new ConfigurationManagerAttributes {
            CustomDrawer = Draw, Order = title == "Target Weapon" ? 30 : 20
        };

        static string Display(string value)
        {
            int i = value.LastIndexOf(" [", StringComparison.Ordinal);
            return i < 0 ? value : value.Substring(0, i) + "\n" + value.Substring(i + 1);
        }

        static float MenuWidth()
        {
            try
            {
                if (!checkedManager)
                {
                    checkedManager = true;
                    foreach (var info in BepInEx.Bootstrap.Chainloader.PluginInfos.Values)
                    {
                        var instance = info.Instance;
                        if (instance == null ||
                            instance.GetType().FullName != "ConfigurationManager.ConfigurationManager")
                            continue;
                        manager = instance;
                        window = instance.GetType().GetProperty("SettingWindowRect",
                                                                BindingFlags.Public | BindingFlags.NonPublic |
                                                                    BindingFlags.Instance);
                        break;
                    }
                }
                if (window?.GetValue(manager) is Rect r && r.width > 160)
                    return Mathf.Clamp(r.width - 86, 100, 900);
            }
            catch
            {
                window = null;
            }
            return Mathf.Clamp(Screen.width * 0.28f, 160, 480);
        }

        void Draw(ConfigEntryBase raw)
        {
            var entry = (ConfigEntry<string>)raw;
            if (Event.current.type == EventType.Layout)
                width = MenuWidth();
            var style = row ??= new GUIStyle(GUI.skin.button) { alignment = TextAnchor.MiddleLeft,
                                                                wordWrap = true,
                                                                richText = false,
                                                                fixedHeight = 0,
                                                                fixedWidth = 0,
                                                                stretchWidth = false };
            bool open = expanded == this;
            string caption = (open ? "[-] " : "[+] ") + title + "\n" + Display(entry.Value);
            float head = Mathf.Ceil(style.CalcHeight(new GUIContent(caption), width)) + 8;
            float height = Mathf.Clamp(Screen.height * 0.28f, 120, 300);
            // Reserve a single explicit slot so the host cannot shrink the column to the shortest label.
            Rect box = GUILayoutUtility.GetRect(width, head + (open ? height : 0), GUILayout.Width(width),
                                                GUILayout.ExpandWidth(false));
            if (GUI.Button(new Rect(box.x, box.y, width, head), caption, style))
            {
                expanded = open ? null : this;
                reveal = !open;
            }
            if (!open)
                return;
            float inner = width - 28;
            if (offsets.Length == 0 || measuredWidth != inner)
            {
                measuredWidth = inner;
                offsets = new float[names.Length + 1];
                for (int i = 0; i < names.Length; i++)
                    offsets[i + 1] =
                        offsets[i] + Mathf.Ceil(style.CalcHeight(new GUIContent(labels[i]), inner)) + 9;
            }
            int selected = Array.IndexOf(names, entry.Value);
            float total = offsets[names.Length];
            if (reveal)
            {
                scroll.y =
                    Mathf.Clamp(offsets[Math.Max(0, selected)] - height / 3, 0, Mathf.Max(0, total - height));
                reveal = false;
            }
            scroll = GUI.BeginScrollView(new Rect(box.x, box.y + head, width, height), scroll,
                                         new Rect(0, 0, inner, total), false, true);
            try
            {
                for (int i = 0; i < names.Length; i++)
                {
                    if (offsets[i + 1] < scroll.y)
                        continue;
                    if (offsets[i] > scroll.y + height)
                        break;
                    Rect line = new Rect(0, offsets[i], inner, offsets[i + 1] - offsets[i] - 2);
                    if (GUI.Toggle(line, i == selected, labels[i], style) != (i == selected))
                    {
                        expanded = null;
                        entry.Value = names[i];
                        break;
                    }
                }
            }
            finally
            {
                GUI.EndScrollView();
            }
        }
    }
}
