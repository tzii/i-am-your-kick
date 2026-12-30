# Dropkick for I Am Your Beast

A BepInEx mod that turns your airborne kick into a two-footed flying dropkick, with hit-stop, ragdoll launches and an optional Overkill mode.

![Dropkick at the moment of impact](docs/overkill.png)

This is an unofficial fan mod. It needs your own Windows copy of the game and includes no game files.

Jump, aim at a guard's chest and press your existing **Kick** binding while airborne. Try starting about 4–5 metres away. Sprinting adds speed and launch force. Look down to dive off a ledge. You get one dropkick per jump. If a guard is in your reticle within 7 metres, the dive turns up to 8° toward them and can climb slightly to reach stairs and low ledges. Ground kicks still use the original move.

The game keeps a short grace timer after you lose the ground. While it runs, the mod keeps your normal kick if you touched ground within the last three physics steps (about 60 ms) or there is a walkable surface within 85 cm of your feet. This covers stairs, downhill sprints and standing on a ledge edge. On very steep slopes the game itself sometimes treats you as airborne, and so does the mod. Jumping upward or clearing the ledge lets you dive. Reaching a perch or climbing restores your kick. With no guard ahead or in your reticle, a dive older than 0.18 seconds gives way to a perch or climb. If you land a miss, pressing Kick again immediately starts a normal kick. A slide out of a dive is capped at the game's sprint speed plus its slide bonus.

Nearby switches, hazards, equipment and snowmen use the game's original kick when detected at the normal kick point. Explosive barrels and used-up switches are ignored, because the original kick does nothing to them. A guard under your reticle within 7 metres always gets the dropkick. A dive already in progress targets guards and breaks destructible props in its path, but never sets off explosive barrels.

**Press F8 during a level, while it isn't paused, to switch between Standard and Overkill.** A short on-screen label confirms the choice. The setting persists across restarts. A switch takes effect on your next kick.

* **Standard** is the default. A direct hit launches a guard at 26 m/s before the sprint bonus. Flying guards can knock others down, ready for a stomp.
* **Overkill** doubles the default launch speed to 52 m/s from a standstill or up to 68 m/s at a full sprint. It adds lift, full-body spin, a longer hit pause (about 121 ms), stronger camera recoil, a second impact sound and a hit indicator. A guard traveling at least 12 m/s can launch others with a weaker impulse, including guards already on the ground. Each one lands with its own impact sound, rumble and shake. Slower impacts down to 5 m/s knock guards down. Chains are limited to two generations and four guards total per kick.

In both modes, a guard flying at 12 m/s or more sets off explosive barrels and breaks destructible props. Guards caught in the blast earn the game's own explosion reward.

**Kills add time to the level timer**, each with its own icon in the HUD and on the results screen:

| Kill | Seconds | Setting |
| --- | --- | --- |
| Dropkick Kill, a direct hit | 0.8 | `KillBonus` |
| Bowling Kill, a guard killed by a flying guard | 1.0 | `BowlingBonus` |

A full Overkill strike of four guards pays 3.8 seconds. For comparison, the game pays 0.3 for a plain kill, 0.8 for a stomp and at most 1.0 for any kill. Set either value from 0 to 5 seconds, in steps of 0.1. In horde mode each second is worth 100 points. Set one to 0 for the game's plain reward of 0.3 seconds. A bonus replaces that reward and is never added on top. Knocking a guard down pays nothing.

Version 1.2 paid 1.0 seconds for a direct hit. The first start of 1.3 changes a `KillBonus` of exactly 1 to 0.8, once. Any other value is kept, and you can set it back to 1 afterwards.

![Dropkick Kill timer popup](docs/kill-bonus.png)

Direct hits and Overkill chain launches are lethal, including against armored guards. They use the game's melee kill, weapon drop and ragdoll systems. Walls and tents can cut flights short. Expect this to affect ordinary mission scores and objectives. Use unmodded play for competitive runs.

## Installation and settings

1. Close the game. Extract the [BepInEx 5.4.23.6 Windows x64 archive](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6) into the game folder, next to `I Am Your Beast.exe`.
2. Download `Dropkick.dll` from the [latest release](https://github.com/tzii/i-am-your-kick/releases/latest) and put it in `BepInEx/plugins`. Create the `plugins` folder if it is missing.
3. Start the game. The settings file appears after the first launch.

To remove the mod, delete `Dropkick.dll` from that folder. To build it yourself, see [Rebuild](#rebuild).

The 75 m/s ceiling applies after adding up to 8 m/s from sprinting and doubling for Overkill. For the full 2× multiplier at any sprint speed, keep `LaunchSpeed` at or below 29.5. At the maximum base setting of 65, a full sprint gives 73 m/s in Standard and 75 m/s in Overkill.

The Windows x64 Mono build was tested with Unity 2022.3.62f2 and BepInEx 5.4.23.6. The plugin reads the game's existing leg rig, sound and impact effects at runtime. No game assets are bundled. The dropkick and bowling icons are original, drawn by `assets/make_icon.py`.

* Launch normally for audio. To play silently for one session, start the game executable with `-dropkick-silent`. This mutes the game listener and its audio sources without changing saved volume sliders.
* With the game closed, edit `BepInEx/config/local.iayb.dropkick.cfg`. Set `Overkill = true` to enable it directly or `EnableF8 = false` to disable the shortcut. Set `Bowling = false` to turn off secondary hits and barrel hits by flying guards. Set `AimHelp = false` to stop dives turning toward the reticle guard. Both modes respect `CameraMotion = 0` and `HitStop = 0`. The base launch and hit pause settings are applied before Overkill multipliers, with final limits of 75 m/s and 240 ms.
* If you installed from source, you can also uninstall by closing the game and running `./Install.ps1 -Uninstall`. This removes only Dropkick.dll, including its silent launch option. The loader and settings stay installed.

## Rebuild

Use a .NET 9 SDK, the game files, and the [official BepInEx Windows x64 archive](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6) extracted to `.deps/loader`. The installer copies the loader into the game if it is missing.

```powershell
dotnet build Dropkick.csproj -c Release
if ($LASTEXITCODE -eq 0) { ./Install.ps1 }
```

The default game path is `D:\Games\I Am Your Beast`. For another path, pass `"-p:GameDir=..." ` to the build and `-GameDir` to the installer. Add `-PlaySilent` to launch the game muted straight after installing.

## Test harness

The separate project in tests is for a disposable copy only. Never install Probe.dll in the main game. It requires batch mode and a test-profile folder in the copy, redirects save and settings paths, skips device-specific menu UI, loads Aggressive Surveillance, and simulates Kick. The installer copies only Dropkick.dll and the loader. No test hooks are shipped in the mod.

Use a fresh test profile and default mod settings, with `-batchmode -dropkick-silent`. Run `-probe-suite=dive`, `-probe-suite=bowling`, `-probe-suite=ground` and `-probe-suite=overhead` for full coverage. Each starts with a direct hit, a normal ground kick and a miss, and checks the time paid for the kill. At 60 fps it also saves the timer popup as `hud.png`. The dives check the payout at 0.8, 0.5 and 0 seconds, and that a chain pays the kick once and 1.0 for each bowled guard. The bowling suite checks aim help on and off, a guard on higher ground, downed guards in both modes, a body falling onto a guard, a barrel hit fast, slowly and after a full chain, a downed guard hit slowly and then fast, kept reward amounts, a zero bowling bonus, a quick hop after a miss, when a late dive yields to a climb, and F8 while paused. The dive suite presses F8 via a simulated keyboard, compares the maximum forward displacement of the waist bone in the first 0.9 seconds of game time from takeoff in clear air, and checks a three-guard chain, the four-guard cap against a line of five, Standard bowling, a wall rebound, three close overhead dives, and a 50° dive with a guard below and with a guard on higher ground who must not be hit. The overhead suite repeats the close overhead dives 15 times, because guards duck at random. Travel here is not a guaranteed range in a real arena. Add `-probe-impact` to capture just the initial kick with the mode set in the test config. Launch with `-batchmode -probe-normal` without the silent flag to check that session muting hooks stay off.

Use `-probe-fps=30`, `-probe-fps=60` or `-probe-fps=144` to set the simulated frame rate. The default 60 fps run also captures rendered frames. The probe checks the loaded DLL hash and all three mute hooks. The ground suite reads the mod's ground decision for 36 frames each in the middle of a platform, past its edge, and sprinting down 12°, 25° and 35° slopes, and fails if the mod says airborne while the game still allows a jump. On the first three it also presses Kick 36 times and counts native kicks. It then checks recovery input, a real landing slide, a perch state transition, a live switch, a guard ahead of a switch, a switch beside a highlighted barrel, a real explosive barrel, a used-up switch and a low pass over a crate. The probe makes the player invulnerable and blocks level failure. Branching off a real tree, or into one late in a dive, still needs hands-on testing.

Check impact feel, sound balance with audio enabled, controller rumble and weapon visibility by playing.

## License

The code and both icons are under the [MIT License](LICENSE). The screenshots show the game, which belongs to its owners.
