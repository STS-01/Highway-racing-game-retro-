# TOUGE | PASS SPORT

PASS SPORT is the game's only handling model. Use small corrections to bring the car back in line on the two-lane road.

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

## Recovering a reverse entry

When the tail swings past 90°, release **Space**, keep **W** down and steer against the rotation. Ease off the steering as the car lines up. At exactly 180°, steering chooses which way the car turns. Holding W without steering while sliding straight backward slows the car before it pulls forward. Save **S** for braking or selecting reverse from rest.

Beyond about 55° the controller gradually changes how grip redirects momentum. Throttle keeps the rear wheels turning under power and a steering correction can turn the car even when the sideways speed is zero. The HUD shows RPM and drift angle together. Holding Space still locks the rear wheels and costs speed.

## Why this setup

The 5 km route has two lanes on 11 m of asphalt and 26 hairpins with eased entries. Six pairs have just 14 m between turns. Start unwinding the steering as you exit the first turn so you have time to change direction. The other gaps between hairpins range from 103 to 253 m.

The tightest bends have an 8.75 m centerline radius. At 50 km/h, following that radius requires about 22.0 m/s² of sideways acceleration in the game. At 60 km/h it takes about 31.7 m/s². That 10 km/h increase costs 44% more turning force. This is why reducing entry speed often helps more than increasing the steering angle.

These references describe player techniques, design goals and art production. The equations and tuning values below are original to TOUGE.

| Reference | What matters on a narrow mountain pass | Decision for TOUGE |
| --- | --- | --- |
| [SEGA, Initial D The Arcade](https://initiald.sega.jp/inidac/guide/tips/) and [Arcade Stage Zero](https://initiald.sega.jp/inid0/study/study02.html) | Braking before a tight turn, lifting on entry and carefully unwinding a small correction on exit are distinct skills. | Give a brief lift more turning authority, add more under braking and let a short opposite keypress arrest rotation. |
| [Touge Shakai, developer description](https://store.steampowered.com/app/2113900/Touge_Shakai/) | The designers deliberately reward drifting on most rear-drive cars while aiming for believable handling. | Let a moderate slide bend the path more tightly. A shallow bend still rewards keeping grip. The player gets no flat drift speed bonus. |
| [Tokyo Xtreme Racer DRIFT 2, tuning manual](https://www.videogamemanual.com/PS2/Tokyo%20Xtreme%20Racer-%20DRIFT%202%20%28USA%29.pdf#page=31) | Drive under acceleration and turning under deceleration can be tuned separately. | Keep straight-line power and reduce the surge from holding W at full steering lock. Unwinding returns acceleration. |
| [JDM: Japanese Drift Master](https://store.steampowered.com/app/1153410/JDM_Japanese_Drift_Master/) | The game spans rural passes and highways, with selectable levels of driving assistance. | Tune steering buildup for keyboard taps at speed and tight turns at lower speeds. |

### What changed in the controller

- **Steering** takes roughly 0.10 seconds to build from center to full input at low speed and 0.18 seconds at high speed. Opposite input moves quickly through center. Chassis rotation still has inertia.
- **Handbrake** leaves 34% of the lateral steering contribution at full pull, up from 13%. A full release now takes about 0.28 seconds to restore that contribution, down from 0.40. Holding Space continues slowing the car with W down. A long pull can still spin it.
- **Grip and drift** share one calculation. The solver measures the difference between the nose and travel direction. It can turn momentum more strongly as the slide develops. A correction against the slide damps yaw faster. There is no angle lock, route following or tire simulation.
- **Power** tapers progressively with steering and speed. At full steering above about 50 km/h, 34% of the normal forward thrust is available before handbrake, angle, grade and drag. Straight-line thrust, the 120 km/h cap, reverse, road geometry and collision footprint are unchanged.

### Controller checks

These are isolated calculations at 0.02 s per step on level ground, starting at 50 km/h. The first two start on a straight with W held. For the last two, the car starts tail-first at 180° with full steering and handbrake, full power demand and 3 rad/s of angular velocity in the direction of the turn. Release the handbrake and apply opposite steering with W held.

| Measurement | PASS SPORT |
| --- | ---: |
| Full steering and W with a Space tap from 0.40 to 0.52 s, then another 0.80 s turning. Peak slip | 33.2° |
| Same slide followed by 0.24 s of opposite steering with W. Remaining slip | 1.5° |
| Time for the reverse entry to return within 15° of travel | 0.88 s |
| Minimum speed during that recovery | 46.9 km/h |

These calculations exclude Unity contacts, changes in grade and player timing. A reverse entry can still run wide, especially if the front is already pointing toward the guardrail.

## Night art direction

[Hiroaki Matsuura's Legend 1 interview](https://animeanime.jp/article/2014/08/19/19871_2.html) describes reshaping the car to read well in individual shots. [His longer production interview](https://gigazine.net/news/20140814-hiroaki-matsuura-interview/) discusses drawn marks behind a moving car. [Clip Studio's manga guide](https://tips.clip-studio.com/en-us/articles/10107) explains how screen tones carry texture and shadow.

A player can orbit the moving car at arbitrary angles, so the body and collision shape stay consistent. The shader changes the drawing through the view angle and real streetlight positions. Paired highlights travel over blue-black glass and ivory paint. Hard shadow shapes and a broken brush stroke in the existing red lamp trails emphasize rotation. The chase camera keeps the road ahead clear of added speed lines.

**V** toggles the enamel, lamp trails' brush effect, depth outlines, shadow dots, panel strokes, asphalt marks and **ギャァァッ** tire squeal lettering. The lettering forms in the smoke of a skidding rear tire, then rises, spreads and fades behind the car. It is easiest to see in chase view. Ordinary tire smoke remains visible with V off. The speed strokes follow the body panels and the actual road surface. **F** independently toggles the analog grade. Both preferences are saved.

For a useful visual comparison, orbit under a lamp, then check the same bend in chase, bumper and hood views. Watch the rail against the forest, the edge paint under the headlights and the car's outline in the distance. The ink treatment shares the existing speed-blur pass and requires a screen copy at rest. Turning it off skips that copy when speed blur is inactive.
