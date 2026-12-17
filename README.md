# TOUGE: Midnight Run — Godot 4 prototype

First playable milestone: primitive AE86-inspired placeholder car, short S-bend touge test road, custom arcade drift controller, four camera views, and a 15-minute test timer.

## Requirements
- Godot 4.2 or newer

## Run
1. Clone or download the repository.
2. Open Godot Project Manager.
3. Choose **Import** and select `project.godot`.
4. Run the project.

## Controls
- W / Up: accelerate
- S / Down: brake / reverse
- A,D / Left,Right: steer
- Space: handbrake
- C: cycle camera (chase → hood → bumper → cockpit)
- Click **START TEST RUN** to start the timer

## Prototype status
- Custom CharacterBody3D vehicle handling is used so lateral grip, yaw response, and handbrake response can be tuned directly.
- Road, scenery, and vehicle are procedural placeholders.
- This is a handling prototype, not a finished simulation.
- NPC opponent, main menu, garage, longer authored mountain course, finish-line state machine, audio, tire smoke and skid marks are next milestones.

## Next tuning targets
1. Improve slip-angle and lateral tire-force model.
2. Add drift-angle telemetry and countersteer feedback.
3. Tune weight transfer, grip curves, and recovery.
4. Add tire smoke, skid marks, engine and tire audio.
5. Build NPC path following with ten selectable skill presets.
