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

- Low-poly shapes with textured materials and stylized night lighting. V toggles the manga treatment on paint, glass, lamp trails and the scene. F independently toggles the analog grade. Both start enabled and remember the player's preference. No rain, racing-line overlay, or weather/road-condition HUD text.
- Start area uphill with convenience store and parking behind the grid; finish parking area. Dense roadside forest, varied trees, grass and mountain terrain. Seamless starry sky and streetlights visible at a distance.
- Car: shorter body (not narrower), lowered and compact, separate wheel arches, opaque dark inner wheel wells, wider detailed tires/rims, visible coilovers, body-aligned wheel visuals that retain suspension movement. Flush headlight lids when closed; entire pop-up assembly moves together, with restrained opening height and broad forward light rather than a bright patch directly underneath. Brake lights respond to braking. Red tail-light trails fade in at high speed and during drifts.
- Avoid excessive visual clutter or air streaks (removed). Retain smooth skid marks following wheel contact, billowing smoke, subtle speed-related shake/FOV and motion blur. Terrain and world signs must respect occlusion.

## Current controls and race rules

- W / Up: throttle; S / Down: brake, then reverse when stopped (quick 1/R engagement).
- A/D or Left/Right: steer. Space: handbrake. C: cycles chase, bumper and hood views (no steering-wheel view). H: headlights. F: toggle analog filter. RMB drag: orbit chase camera; automatically returns after idle. R: optional radio only when an authorized user-provided clip exists at `Assets/Resources/radio_track`; do not fetch copyrighted music.
- START RUN button begins a reset to grid and 3–2–1–START countdown. Input locked until START; 6-minute timer starts at GO. Forward crossing of the actual finish gate produces FINISH; timeout produces RETIRE; RETRY starts a fresh run. Large original black/white manga-inspired lettering; HUD shows essentials. Small transient top-center turn sign, icon only, not permanently displayed.
- 120 km/h forward speed cap. The two Rigidbody modes use 8.8 m/s² at full forward braking before grade. The original controller's brakeStrength is 6.05 m/s². Maintain manageable keyboard controls.

## Handling: accepted arcade behavior

PASS SPORT starts by default for evaluation. Press M while stopped on the ground outside the countdown to cycle through SLIP ANGLE, TOUGE ARCADE and back to PASS SPORT. The HUD shows the active mode. Keep the previous modes available for comparison. Do not restore the old rally, rolling-sphere or AWD experiments.

- PASS SPORT and SLIP ANGLE use a dynamic Rigidbody and separate momentum and yaw calculations in FixedUpdate. Keep them strictly arcade. Avoid WheelColliders, individual tire forces, slip curves and realistic tire simulation. Wheel suspension is visual.
- PASS SPORT adds speed-sensitive keyboard steering, more turn authority on lift and brake, reduced thrust at full steering lock, partial grip during a handbrake pull and extra yaw damping during countersteer. See [the tuning notes](Docs/PassSport.md) for the comparison.
- In both Rigidbody modes, a handbrake pull weakens lateral grip. Steering, throttle, existing angular velocity and travel direction determine the slide. Countersteer to catch it, or continue through center with reduced grip to transfer. Excess rotation can spin the car. Keep drift detection and visual countersteering separate from physics. Do not add a drift latch, target angle, scripted transfer or automatic grip catch to these modes.
- TOUGE ARCADE retains the CharacterController, custom movement, footprint sweeps and separate visual chassis pose.

### Original TOUGE ARCADE only

- Normal steering with throttle should grip; lift-off/braking can produce a little controlled slip, not an automatic sustained drift. Fresh Space press arms/latches a drift, rear lock increases rotation, and drift persists after release. Holding Space should not be required to sustain drift.
- Preserve inertia, steerable drift and controllable hairpins; avoid sudden opposite yaw at handbrake release, snap-to-angle behavior or a block-like rotation. Ease visually into the maximum angle, smoothly recover grip, and retain restored (pre-reduction) drift steering sensitivity.
- Countersteer without Space restores grip before perfect alignment. Progressive throttle recovery also restores grip; countersteer WITH Space instead transfers the drift direction. Powered drifts should retain acceleration when Space is released; drifting without W can gradually scrub speed.

### All modes

- Holding Space must progressively slow the car even with W held or in reverse. The minimum commanded slowdown at full lock is 1.55 m/s².
- Grounded chassis should follow the four-wheel terrain support plane and pitch/roll over asphalt/grass transitions; visual weight transfer rolls outward, not toward the turn. Front wheels visually countersteer during drift without overriding player input. Suspensions should not let wheels visibly phase into the body.
- Collision footprint must cover the compact car without creating guardrail snagging or abruptly canceling tangential motion. Protect against poles/props trapping the car, including near finish; preserve legitimate collisions and manual recovery. Resting car should not creep sideways.

## File map (read current source before editing)

| File | Responsibility |
| --- | --- |
| `Assets/Scripts/DriveController.cs` | Shared inputs, drift state, instruments, mode selection, visual suspension and original TOUGE ARCADE solver |
| `Assets/Scripts/DriveController.Slip.cs` | PASS SPORT and SLIP ANGLE Rigidbody, ground support, reverse, speed, slip feedback and yaw |
| `Assets/Scripts/CarPresentation.cs` | Procedural car geometry, fenders, wheels/coilovers, lamps, smoke and skid/trail visuals |
| `Assets/Scripts/DrivingCamera.cs` | Chase follow/orbit/return, rigid bumper mounting, hood view, filter, speed FOV/blur/shake |
| `Assets/Scripts/PrototypeWorld.cs` | Runtime world bootstrap, route/terrain/forest/grass, road/rails, stage areas, turn cue data, streetlights and car spawn |
| `Assets/Scripts/CourseDetails.cs` | Additional course details/props |
| `Assets/Scripts/DriveHud.cs` | HUD, turn warnings, race phase/timing, finish gate, optional radio |
| `Assets/Scripts/RaceBannerArt.cs` | Original generated countdown and race banner artwork |
| `Assets/Scripts/WorldSignText.cs` | Depth-tested world signs |
| `Assets/Scripts/TougeWeather.cs` | Night environment/weather-related code; rain is not an active player feature |
| `Assets/Scripts/TougeSpeedBlurFeature.cs` | URP depth outlines, screen tones and speed-dependent screen blur |
| `Assets/Resources/Touge*.shader` | Original shader effects including sky, road light, sign text, trails, contact shadows, speed blur |
| `Assets/Settings/TougeURP.asset`, `TougeRenderer.asset` | URP and renderer configuration |
| `Assets/Editor/ProjectSetup.cs` | Editor initialization |
 
The older README controls list is stale (N rain and L racing line were removed); use actual code and the controls above.

## Regression checklist (manual, only as relevant to a patch)

- Enter Play mode, check Console for new errors, start race, verify countdown/input lock/timer and finish/retire/retry.
- In PASS SPORT and SLIP ANGLE, compare a short Space tap with a long pull while turning. Check recovery by easing off and countersteering, powered slides, momentum through a direction change and spinouts. In TOUGE ARCADE, check the classic latch, throttle recovery and handbrake transfer. Check W + Space slowdown in all three.
- Test reverse, standstill/no creep, tight hairpins, shallow guardrail grazes and collisions with roadside/finish props, grass slopes.
- Cycle cameras, orbit/recenter chase, rigid bumper view, usable hood view, headlight open/close and brake lamps.
- Check distant streetlight pools (regression reported in the past), wide headlight beams, sky, depth-tested signs, speed effects, wheel attachment and terrain visual alignment.
- Keep reported symptoms separate from verified defects. Ask for a new manual test if the effect of a tuning change is uncertain.

This file summarizes development decisions through December 2026. Update it when the developer changes a durable preference or accepted mechanic; use current code and recent commits for exact tunable values.
