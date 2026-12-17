# TOUGE: Midnight Run — Godot 4 prototype

First playable handling milestone for a single-player retro touge drifting game.

## Current prototype
- Procedurally generated night-time S-bend mountain test road.
- Original low-poly coupe placeholder (not an official vehicle model).
- Custom `CharacterBody3D` vehicle controller.
- World-momentum/local-tire-grip drift model: chassis yaw changes while world momentum persists, creating a controllable slip angle.
- Handbrake reduces lateral grip and increases yaw response to initiate a slide.
- Countersteering changes chassis yaw while tire grip progressively recovers the car.
- Four camera views: chase, hood, front bumper, and cockpit position.
- On-screen speed and slip-angle telemetry.
- 15-minute test timer, started by clicking **START TEST RUN**.

## Requirements
- Godot 4.2 or newer (Godot 4.x).

## Run
1. Clone or download this repository.
2. Open Godot Project Manager.
3. Choose **Import** and select `project.godot`.
4. Run the project with F6 or F5.

## Controls
- W / Up: accelerate
- S / Down: brake / reverse
- A,D / Left,Right: steer
- Space: handbrake
- C: cycle camera (chase → hood → bumper → cockpit)
- Click **START TEST RUN** to start the 15-minute test timer

## Known prototype limitations
- The car, road, trees, and scenery are procedural placeholders.
- The handling is an arcade prototype and has not yet been play-tested/tuned in the Godot editor.
- Camera and cockpit positions are functional placeholders; the cockpit still needs a dashboard and steering-wheel mesh.
- Race opponent AI, main menu, garage, authored mountain route, proper finish-line logic, tire smoke, skid marks, audio, and effects are not implemented yet.
- The timer currently demonstrates a race-time limit; a full race state machine will be added with the NPC milestone.

## Next development milestone
1. Import into Godot and tune steering, grip, and countersteer with real play-testing.
2. Add visible drift state, tire smoke, and skid marks.
3. Add wheel rotation, suspension/body response, and engine/tire audio.
4. Build the NPC racer with ten skill presets.
5. Implement race start, course checkpoints, finish detection, and results.
