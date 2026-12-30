# TOUGE: Midnight Run — Project guide

## Repository and workflow

- Unity racing game project: `STS-01/Highway-racing-game-retro-`, branch `unity`. The original Godot game remains on `main`; do not merge, overwrite or modify it for Unity work.
- Unity Editor 6000.7.1f1 (6.7), Universal Render Pipeline 17.7.0. Use the project version and package manifest as source of truth. Do not downgrade to the old security-warning editor, add obsolete legacy-input packages, or switch render pipelines without discussion.
- Open `Assets/Scenes/Touge.unity` and enter Play mode. An apparently empty edit-mode scene is expected: `PrototypeWorld` launches after scene load and constructs the playable world at runtime. `TOUGE/Initialize project` is the editor setup command, not an automated test.
- Developer prefers iterative, focused patches followed by their own manual Unity playtest, often with screenshots or videos. Automated playtesting and the separate proving ground were explicitly canceled. Do not reintroduce them. Static checks, code review, compilation checks when available, and a short manual regression checklist are welcome.
- Read the current implementation and recent Git history before tuning. Keep changes scoped to the request; preserve previous accepted tuning and controls. Explain changed behavior and anything not verified. Do not claim playtesting or video inspection unless actually performed.
- The user authorizes direct pushes to GitHub's `unity` branch for every completed project change. Check the diff, run relevant checks, commit the requested changes and push without asking again unless the user requests otherwise. Verify the remote update and report the commit or any blocker. The user pulls updates into Unity using GitHub Desktop. Keep replies focused on the game and skip reminders about the coding environment.
- Inspect branch, status and diff before editing. Preserve uncommitted work. Never reset, clean, overwrite local Unity settings or force-push. Do not commit Unity-generated Library, Temp, Logs, UserSettings, local caches, or unrelated editor rewrites. Keep necessary Unity .meta files with new assets.

## Creative direction

Original single-car night-time mountain touge arcade, with a compact 1980s Japanese hatchback silhouette, pop-up headlights, a forest road, tight hairpins, and a 1990s analog photographic look. The developer references Initial D arcade for the broad handling/turn-warning concepts, Deadline Delivery (GOOD1 Studios) for animated drift and body motion, FUMES for retro surface character, and art of rally for stylized lighting. Use only high-level inspiration and original implementations/art; do not copy proprietary assets, track layouts, UI, or game code.

- Low-poly shapes with textured materials and stylized night lighting. V toggles the manga treatment on paint, glass, lamp trails, the scene, speed strokes and Japanese tire squeal lettering. F independently toggles the analog grade. Both start enabled and remember the player's preference. No rain, racing-line overlay, or weather/road-condition HUD text.
- The 5 km route has 26 hairpins, including six linked pairs, on 11 m of asphalt. Keep the uphill start, store and parking behind the grid, and the finish lot. Check the graded parking areas for overlap with nearby switchbacks. Dense roadside forest, varied trees, grass and mountain terrain. Seamless starry sky and streetlights visible at a distance.
- Car: shorter body (not narrower), lowered and compact, separate wheel arches, opaque dark inner wheel wells, wider detailed tires/rims, visible coilovers, body-aligned wheel visuals that retain suspension movement. Flush headlight lids when closed; entire pop-up assembly moves together, with restrained opening height and broad forward light rather than a bright patch directly underneath. Brake lights respond to braking. Red tail-light trails fade in at high speed and during drifts.
- Avoid excessive visual clutter or air streaks (removed). Retain smooth skid marks following wheel contact, billowing smoke, subtle speed-related shake/FOV and motion blur. Japanese squeal lettering forms in the rear-tire smoke and dissipates in world space. Keep it off the HUD. Terrain and world signs must respect occlusion.

## Current controls and race rules

- W / Up: throttle; S / Down: brake, then reverse when stopped (quick 1/R engagement).
- A/D or Left/Right: steer. Space: handbrake. C: cycles chase, bumper and hood views (no steering-wheel view). H: headlights. F: toggle analog filter. V: toggle manga rendering. RMB drag: orbit chase camera; automatically returns after idle. R: optional radio only when an authorized user-provided clip exists at `Assets/Resources/radio_track`; do not fetch copyrighted music.
- START RUN button begins a reset to grid and 3–2–1–START countdown. Input locked until START; 6-minute timer starts at GO. Forward crossing of the actual finish gate produces FINISH; timeout produces RETIRE; RETRY starts a fresh run. Large original black/white manga-inspired lettering; HUD shows essentials. Small transient top-center turn sign, icon only, not permanently displayed.
- 120 km/h forward speed cap. Full forward braking uses 8.8 m/s² before grade. Reverse braking uses 6.05 m/s².

## Handling: accepted arcade behavior

PASS SPORT is the only handling model. The comparison modes and M key have been removed. Keep the arcade Rigidbody model with independent chassis yaw and momentum in FixedUpdate. Avoid realistic tire simulation, WheelColliders, routing assistance, target angles and drift latches. Wheel suspension is visual.

- Maintain speed-sensitive steering, added turn authority on lift and brake, tapered power at full steering and a progressive return of grip after handbrake release.
- Let a player recover tail-first slides with W and steering. Keep drift detection, RPM, smoke and wheelspin active through 90° and 180° and distinguish sliding backward from selecting reverse. Visual steering and RPM do not steer or accelerate the car. See [the tuning notes](Docs/PassSport.md).
- Holding Space must progressively slow the car even with W held or in reverse. The minimum commanded slowdown at full lock is 1.55 m/s².
- Grounded chassis should follow the four-wheel terrain support plane and pitch/roll over asphalt/grass transitions; visual weight transfer rolls outward, not toward the turn. Front wheels visually countersteer during drift without overriding player input. Suspensions should not let wheels visibly phase into the body.
- Collision footprint must cover the compact car without creating guardrail snagging or abruptly canceling tangential motion. Protect against poles/props trapping the car, including near finish; preserve legitimate collisions and manual recovery. Resting car should not creep sideways.

## File map (read current source before editing)

| File | Responsibility |
| --- | --- |
| `Assets/Scripts/DriveController.cs` | Inputs, race reset, drift state and visual suspension |
| `Assets/Scripts/DriveController.PassSport.cs` | Rigidbody, ground support, reverse, recovery, instruments and yaw |
| `Assets/Scripts/CarPresentation.cs` | Procedural car geometry, fenders, wheels/coilovers, lamps, smoke and skid/trail visuals |
| `Assets/Scripts/DrivingCamera.cs` | Chase follow/orbit/return, rigid bumper mounting, hood view, filter, speed FOV/blur/shake |
| `Assets/Scripts/PrototypeWorld.cs` | Runtime world bootstrap, route/terrain/forest/grass, road/rails, stage areas, turn cue data, streetlights and car spawn |
| `Assets/Scripts/CourseDetails.cs` | Additional course details/props |
| `Assets/Scripts/DriveHud.cs` | HUD, turn warnings, race phase/timing, finish gate, optional radio |
| `Assets/Scripts/RaceBannerArt.cs` | Original generated countdown and race banner artwork, katakana stroke samples for smoke |
| `Assets/Scripts/WorldSignText.cs` | Depth-tested world signs |
| `Assets/Scripts/TougeWeather.cs` | Night environment/weather-related code; rain is not an active player feature |
| `Assets/Scripts/TougeSpeedBlurFeature.cs` | URP depth outlines, screen tones and speed-dependent screen blur |
| `Assets/Resources/Touge*.shader` | Original shader effects including sky, road light, sign text, trails, contact shadows, speed blur, panel and asphalt strokes |
| `Assets/Settings/TougeURP.asset`, `TougeRenderer.asset` | URP and renderer configuration |
| `Assets/Editor/ProjectSetup.cs` | Editor initialization |

## Regression checklist (manual, only as relevant to a patch)

- Enter Play mode, check Console for new errors, start race, verify countdown/input lock/timer and finish/retire/retry.
- Compare a short Space tap and a long pull. Check W + Space slowdown and W + countersteer recovery from both directions beyond 90°. Check that the front wheels and camera stay smooth through 180°, wheelspin follows throttle and V hides the stroke and lettering treatments.
- Test reverse, standstill/no creep, tight hairpins, shallow guardrail grazes and collisions with roadside/finish props, grass slopes.
- Cycle cameras, orbit/recenter chase, rigid bumper view, usable hood view, headlight open/close and brake lamps.
- Check distant streetlight pools (regression reported in the past), wide headlight beams, sky, depth-tested signs, speed effects, wheel attachment and terrain visual alignment.
- Keep reported symptoms separate from verified defects. Ask for a new manual test if the effect of a tuning change is uncertain.

This file summarizes development decisions through December 2026. Update it when the developer changes a durable preference or accepted mechanic; use current code and recent commits for exact tunable values.
