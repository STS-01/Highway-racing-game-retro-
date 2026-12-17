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


## Driving presentation update
- Original procedural low-poly AE86-inspired liftback body; no third-party game model has been copied.
- Low-poly mountain ridge silhouettes, pine trees, fog and segmented guardrails.
- Twin forward-facing spotlights on the player car.
- Rotating wheel assemblies and steering-wheel input animation.
- Arcade body roll / pitch and subtle suspension bob as a first-pass weight-transfer visual.
- Handbrake drift tire smoke and short-lived skid-mark strips.
- Cockpit dashboard, steering wheel and radio face.
- Radio toggle on the HUD or with R. To hear music, place a properly licensed audio file at `audio/radio_track.ogg`.

## Asset licensing
The vehicle and environment meshes in this prototype are generated from original primitive geometry. Models or music taken from other indie games should only be added when their creators explicitly permit reuse and redistribution under a suitable license. Do not extract assets from a game's files without permission.

## Current limitations
- The car is still a stylized procedural placeholder, not a finished custom sculpted mesh.
- Weight transfer is currently visual/arcade feedback, not a full four-wheel suspension simulation.
- Radio playback is wired for a local OGG track; no copyrighted music is bundled.
- Headlight spotlights and particle effects should be performance-tested in the target renderer.


## Touge course and collision update
- Replaced the short route with a long procedural mountain pass built from Catmull-Rom-smoothed centerline samples.
- The route is designed for a race with a 15-minute countdown and a finish trigger at the far end.
- Road deck collision is generated in short sections along the smoothed centerline.
- Guardrails now use matching StaticBody3D / BoxShape3D collision segments and collision-enabled support posts. The barriers should physically stop the player car.
- Added a procedural wet-look asphalt shader, road edge markings, roadside Japanese-style signs, finish gantry, rocks, terrain patches and forest props distributed along the longer route.
- Pop-up headlight pods now animate open and closed when toggled with H.

## Testing note
These changes were committed to the repository, but have not been run in the Godot editor/runtime in this environment. Please import the latest commit and check the Output panel for any GDScript or shader errors. The procedural course length and 15-minute timer are design targets and may need tuning after a playtest.


## Mountain switchback road update
- Replaced the old sine-wave route with nine long alternating mountain traverses connected by eight broad 180-degree hairpins.
- Added gentle sweeping bends along the long traverses and gradual elevation loss across the pass.
- Road asphalt remains one continuous ribbon mesh; the static road collider is generated from that same mesh as a single concave trimesh.
- Edge markings and both continuous swept guardrail paths are offset from the same smoothed centreline.
- Added reflective hairpin apex markers and aligned the player spawn and finish gantry to the route direction.
- The new route is approximately 9 km including hairpin arcs, designed for the existing 15-minute race limit.

Please test the new build in Godot 4.8. In particular, check that the player spawns on the first road lane, the road collider is solid, and the guardrail collision behaves correctly at the hairpin joins. The source changes have been committed but have not been runtime-tested here.
