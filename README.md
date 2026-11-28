# Nuclear Crash Lab 0.4.0

An offline damage-testing laboratory inside Nuclear Option. No external launcher,
separate game copy or PowerShell is required to use the mod.

[Download v0.4.0](https://github.com/jptecr2314/Nuclear-Option-Crash-Lab/releases/download/v0.4.0/NuclearCrashLab-NOMM.zip) | [Releases](https://github.com/jptecr2314/Nuclear-Option-Crash-Lab/releases)

## Install and open

Requires Nuclear Option 0.34.6 and BepInEx 5. Aircraft mods keep their own
dependencies; Blueprinter is not required for testing vanilla vehicles.

- Catalogue installation: when the entry is published, install **Nuclear Crash
  Lab** in NOMM. The release ZIP is a plugin-folder archive, not a game-root
  archive or a modpack.
- Local installation through NOMM: extract the ZIP, then use **Add From Files**
  and select `NativeCrashLab.dll`. NOMM can enable/disable this local DLL. Do not
  select the ZIP itself: that command copies files and does not extract it.
- To retain the supplied NOMM metadata for a manual/local installation, place
  all ZIP contents in `BepInEx/plugins/jp.nuclearoption.crashlab/`, then refresh
  NOMM. Do not keep another copy of the DLL active elsewhere.

Close the game before installing or updating. On the main menu, click
**CRASH LAB**, directly below **WORKSHOP** in the left column. Choose:

- **Start without mods**: vanilla vehicles and Crash Lab only.
- **Choose specific mods**: select one or more enabled packages, then start.
  Required package and plugin dependencies are included automatically.
- **Start with all enabled mods**: use every mod already loaded in this game.

The first two options prepare a private BepInEx profile and restart the game
into the laboratory. Ending that session restarts the normal game with its
original mod set. This unloads unselected mod assemblies instead of merely
hiding vehicles in the catalog. The all-mods option starts in the current process.
Normal plugin files, enabled states and configuration files are not edited.
Profiles copy the loader and chosen mod files locally under the results folder;
game data is reused from the installation. No game files or third-party mods
are included in this release ZIP. Do not use the BepInEx directory as the results
folder. Profiles and their logs remain available there for inspection.

No keyboard shortcut
is assigned by default. Use **Hide panel** and **Show Crash Lab controls** during
a trial. Old F8 bindings are cleared automatically. It deliberately does not
start from an existing mission or multiplayer.
The laboratory creates its own named offline mission. It does not copy the game
or overwrite ordinary missions.

Choose a vehicle and scenario, then **Prepare / pause** and **Release**, or
**Run / repeat**. Loadout/livery changes apply to the next prepared vehicle.
Pause/Resume control an active trial. **End laboratory and return to menu**
restores the normal interface and session settings. An isolated mod profile also
restarts the normal game; the all-mods session returns to the menu directly.

## Results and capture

By default, results are saved in `NuclearCrashLab` under the game's persistent
data folder. The output directory and panel key are configurable in
`BepInEx/config/jp.nuclearoption.crashlab.cfg`.

Each trial saves scenario/configuration, native damage and joint events,
contacts, missile tracking and wall-clock frame timing. Actual seeker tracking
and detonation evidence must be checked separately from simple proximity.
Repeatable starting conditions do not guarantee identical physics outcomes.
The ballistic prediction is approximate and omits future aerodynamic forces.

PNG screenshots use a floating-point HDR target through native post processing,
then convert to SDR sRGB. Native exposure and shared volume profiles are preserved.
If the native camera has no tonemapping, a private Neutral SDR fallback is
recorded in the capture receipt. Capture requires an HDR-capable rendering preset.

MP4 is optional. Supply your own trusted FFmpeg executable in the panel's
**Files** tab or configuration. No encoder is downloaded or bundled. A bounded
background writer drains queued frames; if it cannot keep up, recording stops
with an explicit error rather than silently dropping frames. Try 1280x720/30
first. Video uses a fixed simulation capture cadence: exported video FPS is
not real-time game FPS. Leave recording off when measuring real-time performance.

## Validation

The 0.4.0 build passed 31 native checks covering all-enabled, vanilla, PB-22-only
and PB-22 + Courier startup, dependency inclusion, physical damage, normal-game
restoration and unchanged source plugin/configuration files. NOMM 5.6 recognized
the package. The included source rebuilds to the tested DLL SHA-256 recorded in
`validation.json`. These are representative Windows cases.

The release can be installed locally through NOMM; publication in its community
catalogue is a separate step and is not claimed here.

## Scope and source

This is a single-player offline diagnostic tool, not a multiplayer gameplay mod.
Physics, damage, missiles and vehicle resistance are handled by the native game
and the enabled aircraft mods. Lab patches apply only during the lab session;
native cockpit-only UI is replaced by the laboratory camera and panel.

The accompanying source archive contains the runtime and reproducible build
script. Build using your own game/BepInEx managed assemblies and C# compiler:

```powershell
./tools/crash-lab/build.ps1 -GamePath 'C:/Games/Nuclear Option' -CompilerPath 'C:/SDK/Roslyn/csc.exe' -OutputPath './artifacts'
```

Only the plugin is built by default. Historical WinForms launcher sources are
not required or included in this distribution. No game/Unity binaries, original
game levels, third-party plugins or FFmpeg binaries are redistributed.

Developed with substantial AI assistance. Game, BepInEx, Harmony and optional
aircraft/encoder dependencies retain their respective ownership and terms.
Source is supplied for review; no new project-wide open-source license is implied.

Tested on Windows with representative native aircraft and a selected aircraft
mod. This does not certify every aircraft, operating system or weak-PC workload.
