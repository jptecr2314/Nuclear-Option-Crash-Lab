# Changelog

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
