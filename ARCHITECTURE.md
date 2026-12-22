# Kai Sound Transfer · Developer guide

**0.8.0 public beta** · Tested in SPT 4.1.6 and 4.1.7 · [CC0 1.0](LICENSE)

Start with the [README](README.md) for installation and F12 settings. This guide follows one shot through the plugin. The **target** is the weapon you fire. The **source** (called the donor in code) supplies the sound. A **body** is the main report of a shot. A **tail** is the sound that trails off afterward.

## How can a rifle fire at its own rate with another gun's sound?

The target still triggers each shot. For the duration of the game's firing sound callback, KST lends the target two sound banks from the source. The game picks the sound and queues it. KST can shorten the queued playback, then restores the original fields before leaving the callback. The plugin uses the game's loaded audio assets. It ships no recordings.

For a first read, open [SoundTransfer.cs](SoundTransfer.cs) and follow **BeforeFire → game callback → AfterFire**. The timing adjustment happens *inside* the game callback, while it queues the sound.

## 1. From the F12 menu to Ready

[Picker.cs](Picker.cs) handles the selection UI. [Plugin.cs](Plugin.cs) owns the active pair and asset lifetime.

1. Follow `Update` when the selection changes. It clears the active target IDs and donor banks, retires old playback state and releases assets. Disabling the plugin, selecting the same weapon twice or choosing an unknown entry returns to original audio.
2. `Begin` starts loading the source. When the pending load completes, `Update` checks that the requested selection still matches the load before calling `Apply`. Preserve this check when changing the menu. A user can pick a different source while the first one loads.
3. `Apply` finds the sound player on the source prefab. Both `Body` and `BodySilenced` must be alive, even if the user only plans to fire unsuppressed. Missing tail banks are a separate issue.
4. The source player's `Non_auto` flag determines the playback path. KST selects tails, prepares clips when needed, installs the donor bank references and registers the target template ID. Look for **Ready Native** or **Ready OneBeat**.

## 2. One shot, step by step

In [SoundTransfer.cs](SoundTransfer.cs), `Install` locates the `PlayFireBulletSound` overload on EFT's firearm controller that takes a weapon sound player. Harmony runs a prefix and a finalizer around that method.

- **BeforeFire** checks the weapon template ID. It skips the swap if the donor is incomplete or the sound player is already firing. Matching uses the template ID, so two copies of the same weapon can match.
- **Snapshot** holds the player's original mode and both body banks. KST sets `Non_auto` to true on the sound player, substitutes both donor bodies and marks the player in a thread-local field. The weapon's mechanical fire mode stays under game control.
- **During playback**, [BeatWindow.cs](BeatWindow.cs) observes synchronous queue calls. `Limit` checks the marked player's queue, the selected clips and the requested duration. A different queue or an unrecognized clip must keep its own timing.
- **AfterFire** clears the marker, restores both banks and the mode, then calls `TailEnd.After`. The Harmony finalizer provides a cleanup path even if the game callback throws. If you borrow another field, add it to both the snapshot and restoration paths.

## 3. Why a loop can sound wrong

`BeatWindow.Prepare` collects clips from the donor banks. `Limit` works with the playback duration the game has already adjusted for pitch.

| Source path | What KST does |
| --- | --- |
| Native | Keeps the supplied duration for a single-shot recording. |
| OneBeat | Assumes a loop contains 16 evenly spaced shots and uses 1/16 of the duration. |
| OneBeat with two distinct clips | First scales the supplied duration by shorter length / longer length, then divides by 16. This reduces the risk of hearing the shorter recording's second shot. |

**Worked example at pitch 1.** A 1.6-second loop gives a 100 ms window. If mixed with a 1.2-second loop, the window becomes 75 ms. The next shot still starts when the target fires again.

Sixteen is an assumption in `BeatFraction`. KST does not detect peaks or count shots in the recording. A different beat count, leading silence or uneven spacing can produce clipping or an extra report. Before changing the global fraction for one unusual weapon, compare several donors. A per-source override would need a default for existing pairs.

## 4. What happens after the last shot?

[TailEnd.cs](TailEnd.cs) tracks one pending tail. `Arm` records the player, queue, pitch and expected end time. Each new arm replaces the pending one. `After` checks for a released trigger, `Break` handles an interruption, and `Tick` provides a fallback using Unity's audio clock.

| F12 mode | Extra tail behavior |
| --- | --- |
| Source | Uses the donor's normal or suppressed tail when available. Native playback can also arm this path. |
| Target | Uses the target's normal or suppressed tail for OneBeat playback. Native playback skips this extra tail. |
| Off | Disables KST's additional tail. Any decay already recorded in the body remains audible. |

`Finish` checks that the player is active, still owns the queue, is no longer firing and has not missed the deadline by more than 250 ms. It picks clips using environment and distance. A missing clip can leave the body audible without a tail. A tail processing exception disables extra tails for the session.

## 5. Where to start debugging

Enable Diagnostics in F12 and inspect the BepInEx log. [Metrics.cs](Metrics.cs) provides timing and allocation measurements. Compare the same pair and firing pattern before and after an edit.

| Symptom | First place to inspect |
| --- | --- |
| No Ready status | Plugin.Apply — prefab, sound player and both body banks |
| Ready but original sound | SoundTransfer.BeforeFire — template ID, live donor references and firing guard |
| Extra shot or clipped report | BeatWindow.Prepare and Limit — actual clip lengths, queue identity and beat fraction |
| Missing decay after a burst | TailEnd.Arm and Finish — mode, suppression, trigger state and deadline |
| INIT FAILED after a game update | SoundTransfer.Install and the other Install methods — reflected types, fields and overloads |
| RESTORE FAILED | Restart the client before retesting. Inspect the named field in Restore. |

**Planning multiple weapon pairs?** Adding IDs to the target set alone would make them share one donor. Review the selection and asset lifetime, donor bank storage, prepared clip set and single pending tail together. Test rapid switching before releasing old assets.

## 6. Build and check a change

Use a separate SPT test installation and a .NET SDK that can build the [netstandard2.1 project](KaiSoundTransfer.csproj). From the repository root in Windows Command Prompt, pass the actual test root to [build.cmd](build.cmd). The default without an argument is `C:\SPT`.

```bat
build.cmd "C:\SPT_TEST"
```

Check `build.log` and the new `release\KaiSoundTransfer.dll`. Close the game before replacing the test plugin. Keep only one copy of the DLL in the test installation.

Suggested regression checks for a fork:

- [ ] Establish the original sound with KST disabled. Select a different source, wait for Ready and compare with the same target.
- [ ] Try a Native source and a OneBeat source. Fire single shots, short bursts and a sustained burst. Listen for doubled shots and a clean stop.
- [ ] Repeat with a suppressor. Compare Source, Target and Off against the table above.
- [ ] Fire an unrelated weapon, then disable KST. Check that the original sounds return.
- [ ] Change the source twice while loading. Confirm the final choice wins. Inspect the log for initialization, runtime or restoration errors.

These checks are a starting point for contributors. Compatibility with every modded weapon and multiplayer setup remains unverified.
