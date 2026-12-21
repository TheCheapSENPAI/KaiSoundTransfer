# Kai Sound Transfer · 0.8.0 Public Beta

**The “Cheap” SENPAI & The “Synthetic” KAI**

Give one weapon the firing sound of another in single-player SPT. Try a shotgun sound on your favorite rifle. The target weapon still controls when shots are fired.

This is unfinished software. No guarantees. No warranty. It's “Cheap.”

## Install

1. For SPT 4.1.6 on Windows, use the bundled BepInEx, Harmony and F12 Configuration Manager. No server component or weapon pack is required.
2. Close the game. Move older KaiSoundTransfer plug-ins outside BepInEx/plugins. Test builds have a different GUID and can conflict.
3. Extract KaiSoundTransfer-0.8.0.zip into the SPT root. Check for exactly one copy at BepInEx/plugins/KaiSoundTransfer/KaiSoundTransfer.dll.
4. Start SPT and reach the stash. Open F12 and find TheCheapSENPAI-KaiSoundTransfer. Reopen F12 if the list was still loading.

## Use

1. Before entering a raid, set **Target Weapon** to the gun you will fire.
2. Under **Sound Source**, select the gun you want to hear. Check template IDs for similar names.
3. Wait for **Ready Native** or **Ready OneBeat**. Start at low volume. Try one shot, then a burst.
4. While idle, set **Tail Mode** to Source (default, use donor decay), Target (original decay for loop donors), or Off (no added tail). Missing tails are skipped. Decay recorded into a clip remains audible.
5. Disable **Enabled** or choose (None) to restore the original sound. To uninstall, close the game and remove the plugin folder.

## Limits and diagnostics

- One template pair at a time. Mod weapons may appear even if their audio is incompatible. The source needs both Body and BodySilenced banks. An unsupported selection may leave original audio active.
- In-raid changes depend on which assets are available. Select the pair in the stash for best results.
- Native single shots retain their clip. For loop donors the plugin assumes 16 beats per recording and limits the queued duration to one beat. A different recording can produce clipped sounds or extra hits.
- Diagnostics defaults to off. Enable it to collect timing and counters in BepInEx/LogOutput.log. A queue count cannot verify audible output. If playback sticks or controls lock, stop testing and restart with the plugin removed.
- The public GUID is com.thecheapsenpai.kaisoundtransfer. Re-select both weapons when upgrading from a private test build.

## Build from source

On Windows use a .NET SDK supporting netstandard2.1 and modern C# (for example .NET 8 SDK), Windows PowerShell and a local SPT 4.1.6 installation. From the folder containing KaiSoundTransfer.csproj run:

```bat
build.cmd "C:\SPT"
```

Pass your actual SPT root if different. The project references BepInEx, Harmony and Unity assemblies from that installation. The script builds Release and packages the plugin, README and LICENSE in release/KaiSoundTransfer-0.8.0.zip. No game audio, game binaries or third-party plugins are bundled.

## Source map

- Plugin.cs loads the selected donor and manages the active target.
- Picker.cs draws the two F12 lists.
- SoundTransfer.cs defines the bank layout, swaps the firing banks and restores them after the call.
- BeatWindow.cs limits matching audio queue entries to one beat for loop recordings.
- TailEnd.cs schedules the optional decay after a shot or burst.
- Metrics.cs aggregates diagnostic counters and timing.

## Credits and CC0

The “Cheap” SENPAI directed the design and tested the development builds in SPT. The “Synthetic” KAI is the credit for ChatGPT, which generated the code and assisted with debugging and documentation.

The original plugin code and documentation are dedicated to the public domain under CC0 1.0 Universal. See LICENSE. Modify it, fix it, redistribute it, or publish your own version. If you make it better, that's exactly what we hoped for. Third-party software and game assets remain subject to their own terms.
