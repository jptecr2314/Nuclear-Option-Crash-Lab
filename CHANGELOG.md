# Changelog

## 0.6.1

- Enable Free run in Scenario to run without the trial timer. Finish & save freezes the scene and saves results, even if the trial is already paused.
- When you prepare another aircraft or exit the lab, the active trial is saved first. Batch runs still use timed scenarios.
- The Timeline tab shows first contact, damage and detachment, native ejections, and when tracked physical pieces are removed. Entries are saved in timeline.json. A removal entry does not establish its cause.
- Free runs retain a rolling sample of up to 60,000 frames for the performance report and report how many earlier samples were dropped.

## 0.6.0

- Closing Esc restores the trial's audio and prior simulation speed. A trial paused in the lab stays paused until Resume.
- Choose a destination on the Scenario tab's waypoint map and watch a supported fixed-wing aircraft fly toward it with its native autopilot. The panel reports measured G load.
- Launch from a fixed terrain or arena-floor point using the prepared bearing and distance.
- Save and load named presets in Files. The panel shows their path, and Default can still read the previous preset.json.
- Cockpit view uses the intact native seat and cockpit renderer layers. Leaving restores renderer state. This is a diagnostic seat view without the full flight HUD.
- Fire again after the previous missile is gone, or retire an active miss. Reports identify each shot.

## 0.5.1

- Added Camera > Manual Follow and Orbit controls in BepInEx config, also discoverable by Configuration Manager.
- When enabled: W/S moves closer/farther, A/D and Q/E adjust position, Shift boosts movement, RMB orbits and the wheel zooms. The camera keeps following the target; automatic Orbit rotation stops.
- Manual offsets are temporary. Applying the camera preset, preparing/repeating a trial or disabling the option restores preset framing without overwriting saved scenario offsets.
- Recorded the initial camera-control setting in each take's camera-settings.json. Native vehicle physics and damage remain unchanged.

## 0.5.0

- Fixed free-camera jumps across native floating-origin shifts.
- Native Input System camera movement, mouse look, speed and sensitivity.
- K launches the selected native missile from the camera heading.
- J fires a selected native ballistic round, with bounded active projectiles.
- C toggles native cockpit/free diagnostic view; text entry is protected.

## 0.4.0 - First public preview

- Native CRASH LAB button below WORKSHOP; no F8 shortcut.
- Vanilla, selected-mod and all-enabled startup modes.
- Automatic required dependencies and isolated BepInEx profiles.
- Native collisions, damage and missile trials; loadouts, liveries and telemetry.
- HDR-to-SDR screenshots and optional FFmpeg video recording.
