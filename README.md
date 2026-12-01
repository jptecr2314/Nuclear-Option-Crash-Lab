# Nuclear Crash Lab 0.6.1

[Published releases](https://github.com/jptecr2314/Nuclear-Option-Crash-Lab/releases) | [Repository and source](https://github.com/jptecr2314/Nuclear-Option-Crash-Lab)

An offline damage-testing laboratory inside Nuclear Option. No external launcher,
separate game copy or PowerShell is required to use the mod.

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

Enable **Free run · finish manually** in **Scenario** to run without the trial
timer. **Finish & save** stops the simulation at its current pose and saves the
trial, even while paused. Timed scenarios can also be ended early. Batch runs
require a duration. Preparing another trial or leaving the lab saves an active
trial before the scene is cleared.

The **Timeline** tab shows the first contact, first damage and detachment,
observed native ejections, and removal of tracked pieces. The same entries are
saved in `timeline.json` with the trial. A removal entry means a tracked physical
object ceased to exist. The lab does not infer a cleanup cause or treat a piece
leaving the camera view as removal. Free runs keep a rolling frame sample of up
to 60,000 frames and report any older samples dropped from the performance report.

In **Scenario**, enable **Fly toward a waypoint** and click the arena map or
enter X/Z offsets and altitude. The native fixed-wing autopilot steers the test
aircraft on the next run. For a powered turn, set an initial speed, turn the
engines on and set throttle. The panel shows distance, signed normal G load and
the peak absolute load. The same values are saved in `telemetry.csv`.

In **Files**, enter a name and choose **Save named preset** or **Load named preset**.
The panel shows the presets folder and the path of the file saved or loaded.
Presets go to `Presets/<name>.json` inside the results folder. Load **Default**
to read an existing `preset.json` when there is no named Default file yet.

In **Missile**, **Launch from ground** fixes the launch position at the prepared
bearing and distance, on the terrain or test arena floor. The position needs
solid ground. The automatic delay schedules the first shot. Use **Fire missile
now** after the previous missile is gone, or **Retire active missile** to retry
after a miss. Missile reports identify each shot.

## Camera and camera-fired weapons

- **Free**: WASD moves, Q/E lowers/raises the camera; Shift boosts speed.
  Hold RMB to look. Speed and mouse sensitivity are adjustable in the Camera tab.
  Free-camera position is stored in the game's global coordinates, so floating
  origin shifts do not snap it back to an old local position. Movement works while paused.
- **Follow / Orbit**: manual controls are disabled by default. To opt in, set
  **Camera > Manual Follow and Orbit controls** to `true` in Configuration Manager,
  or edit `BepInEx/config/jp.nuclearoption.crashlab.cfg` while the game is closed:

  ```ini
  [Camera]
  Manual Follow and Orbit controls = true
  ```

  With this enabled, W/S moves closer/farther, A/D and Q/E adjust the position
  around the target, Shift boosts movement, RMB orbits and the mouse wheel zooms.
  Both views keep tracking the target; Orbit's automatic rotation stops.
  These are the laboratory's Free-view controls, not bindings imported from the
  game's control settings. Camera-tab speed and sensitivity also apply here.
  Manual offsets are temporary: applying a camera preset, preparing/repeating a
  trial or disabling the setting restores the preset. The saved scenario is not
  overwritten. The initial setting is recorded in each take's `camera-settings.json`.
  Leave this option disabled to retain the preset Follow and automatic Orbit views.
- **C** toggles cockpit/free view. Cockpit uses the vehicle's native seat viewpoint
  and follows its structure; it is a diagnostic view without the full flight HUD/MFD system.
  Vehicles without a cockpit viewpoint fall back to Free.
- **K** launches the selected missile from the camera in its current direction.
  Native seeker, guidance, fuze and damage remain active. One missile can be in
  flight at a time, and you can fire again in the same trial when it is gone.
- **J** fires one round from the selected native ballistic gun/ammunition.
  BulletSim supplies trajectory, penetration and damage; guided gun projectiles
  are excluded from this ballistic list. At most 64 camera-fired shells can be active.

Select ammunition in the Camera tab. Camera firing requires a running, unpaused
trial and a muzzle point outside the test vehicle. Buttons provide the same actions.
Hotkeys ignore text entry and unfocused game windows; they are configurable in
the mod configuration and remain inactive outside the laboratory. F8 is not used.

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

## Validation of 0.6.1

10 native checks passed on this DLL. Native offline free run, manual finish while paused, timed control, native crash and ejection milestones, saves before replacement or exit. Private command handlers. No long-duration, debris-cleanup or video-recording stress test. `validation.json` records the exact binary. Earlier profile/aircraft tests belong to their respective versions; these representative Windows tests are not universal mod or hardware certification. The NOMM community catalogue is a separate publication step.
