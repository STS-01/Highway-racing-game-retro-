# TOUGE | PASS SPORT

The goal is to make a small correction enough to bring the car back in line on a two-lane road. Try PASS SPORT first. Press **M** while stopped on the ground outside the countdown to cycle through **SLIP ANGLE** and **TOUGE ARCADE**. The mode name appears below the speed and RPM. Restarting a run keeps your current choice. A new play session starts in PASS SPORT.

## First hairpin

1. Approach on the outside half of the road with room between the car and the rail. Try **45–50 km/h** at turn-in. Use **S** before the bend, then release it. On a downhill approach, brake earlier.
2. Release **W** briefly as you steer. Try a run just using grip first. If you're already turning too tightly, ease up on the steering key.
3. On the next run, tap **Space** for about a tenth of a second after steering into the bend, then get back on **W**. Keep steering into the corner while the car takes a set. Watch where the car is travelling as well as where the headlights point.
4. As the exit comes into view, release the steering key. If the rear keeps coming around, briefly tap the opposite key and let it go. For a right turn, that means **D** in, **A** to correct. Let the steering unwind as you accelerate.

| What you see | What to try on the next run |
| --- | --- |
| The nose points at the exit, but the car slides toward the outside rail | Enter 5 km/h slower and shorten the Space tap. Adding more angle can use up the last of the road. |
| The rear overtakes the front | Release Space sooner and start the correction earlier. |
| The car dives at the inside rail | Unwind the steering sooner. Try the same corner on grip. |
| The car snaps into the opposite lane | End countersteer earlier. Keep Space released while catching the slide. |

## Why this setup

The route has 11 m of asphalt, two lanes and hairpins with a 9.5 m centerline radius and eased entries. At 50 km/h, following a 9.5 m circle requires about 20.3 m/s² of sideways acceleration in the game. At 60 km/h it takes about 29.2 m/s². That 10 km/h increase costs 44% more turning force. This is why reducing entry speed often helps more than increasing the steering angle.

These references describe player techniques, design goals and art production. The equations and tuning values below are original to TOUGE.

| Reference | What matters on a narrow mountain pass | Decision for TOUGE |
| --- | --- | --- |
| [SEGA, Initial D The Arcade](https://initiald.sega.jp/inidac/guide/tips/) and [Arcade Stage Zero](https://initiald.sega.jp/inid0/study/study02.html) | Braking before a tight turn, lifting on entry and carefully unwinding a small correction on exit are distinct skills. | Give a brief lift more turning authority, add more under braking and let a short opposite keypress arrest rotation. |
| [Touge Shakai, developer description](https://store.steampowered.com/app/2113900/Touge_Shakai/) | The designers deliberately reward drifting on most rear-drive cars while aiming for believable handling. | Let a moderate slide bend the path more tightly. A shallow bend still rewards keeping grip. The player gets no flat drift speed bonus. |
| [Tokyo Xtreme Racer DRIFT 2, tuning manual](https://www.videogamemanual.com/PS2/Tokyo%20Xtreme%20Racer-%20DRIFT%202%20%28USA%29.pdf#page=31) | Drive under acceleration and turning under deceleration can be tuned separately. | Keep straight-line power and reduce the surge from holding W at full steering lock. Unwinding returns acceleration. |
| [JDM: Japanese Drift Master](https://store.steampowered.com/app/1153410/JDM_Japanese_Drift_Master/) | The game spans rural passes and highways, with selectable levels of driving assistance. | Keep the previous two handling choices. Tune steering buildup for keyboard taps at speed and tight turns at lower speeds. |

### What changed in the controller

- **Steering** takes roughly 0.10 seconds to build from center to full input at low speed and 0.18 seconds at high speed. Opposite input moves quickly through center. Chassis rotation still has inertia.
- **Handbrake** leaves 34% of the lateral steering contribution at full pull, up from 13%. A full release now takes about 0.28 seconds to restore that contribution, down from 0.40. Holding Space continues slowing the car with W down. A long pull can still spin it.
- **Grip and drift** share one calculation. The solver measures the difference between the nose and travel direction. It can turn momentum more strongly as the slide develops. A correction against the slide damps yaw faster. There is no angle lock, route following or tire simulation.
- **Power** tapers progressively with steering and speed. At full steering above about 50 km/h, 34% of the normal forward thrust is available before handbrake, angle, grade and drag. Straight-line thrust, the 120 km/h cap, reverse, road geometry and collision footprint are unchanged.

### Calculated comparisons

Isolated controller calculations at 0.02 s per step on level ground, starting at 50 km/h with the throttle settled. Each row describes its own inputs. Radius uses speed divided by the rate of change of travel direction. Slip is the absolute difference in degrees between heading and travel.

| Input | SLIP ANGLE | PASS SPORT |
| --- | ---: | ---: |
| Full steering and W for 0.6 s, instantaneous radius at the end | 18.3 m | 12.5 m |
| Full steering and W for 0.8 s, holding the test speed constant to isolate turning ability | 12.5 m | 10.4 m |
| Full steering and S for 0.8 s, same constant-speed calculation | 11.9 m | 9.3 m |
| Hold W and full steering, tap Space from 0.40 to 0.52 s, then keep turning for 0.80 s. Peak slip | 43.6° | 33.2° |
| Same slide followed by 0.24 s of opposite steering with W. Remaining slip | 15.0° | 1.5° |
| Lift and steer for 0.20 s, add Space for 0.12 s, release Space and hold W with the same steering until travel turns 180°. Exit speed | 74.9 km/h | 57.0 km/h |

The last row illustrates the tradeoff. Stronger control at full steering gives up some exit speed. Straighten earlier to accelerate harder. These calculations exclude Unity contacts, camber, grade changes, camera movement and human timing. They cannot predict a clean run or the most enjoyable setting.

## Night art direction

[Hiroaki Matsuura's Legend 1 interview](https://animeanime.jp/article/2014/08/19/19871_2.html) describes reshaping the car to read well in individual shots. [His longer production interview](https://gigazine.net/news/20140814-hiroaki-matsuura-interview/) discusses drawn marks behind a moving car. [Clip Studio's manga guide](https://tips.clip-studio.com/en-us/articles/10107) explains how screen tones carry texture and shadow.

A player can orbit the moving car at arbitrary angles, so the body and collision shape stay consistent. The shader changes the drawing through the view angle and real streetlight positions. Paired highlights travel over blue-black glass and ivory paint. Hard shadow shapes and a broken brush stroke in the existing red lamp trails emphasize rotation. The chase camera keeps the road ahead clear of added speed lines.

**V** toggles the enamel, trail treatment, ink outlines and shadow dots. **F** independently toggles the analog grade. Both choices are saved. The textured surfaces and sky are part of the world in either mode. The original shaders and procedural maps use no film frames or game assets.

For a useful visual comparison, orbit under a lamp, then check the same bend in chase, bumper and hood views. Watch the rail against the forest, the edge paint under the headlights and the car's outline in the distance. The ink treatment shares the existing speed-blur pass and requires a screen copy at rest. Turning it off skips that copy when speed blur is inactive.
