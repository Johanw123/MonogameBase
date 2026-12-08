# Demo store page screenshots (2 December 2026)

Thirteen frames of my recorded demo run (`btb-runs/2026-11-22_1500_baseline-1`, 34 minutes,
3840×2160 at 60 fps). Nothing is staged: every frame is the game as I played it.

Upload the JPEGs in `screenshots-upload/` (3840×2160, each under 4.9 MB). The PNG masters are
in `screenshots/` (git-ignored). `screenshots-overview.jpg` shows all of them.

| # | File | Shows | Video time |
|---|---|---|---|
| 1 | `01_genesis_pulse.jpg` | Genesis Pulse rings of gems around the planet, mining laser and fleet at work | 19:16 |
| 2 | `02_gem_flood.jpg` | The field flooded with gems after a core collapse | 8:12 |
| 3 | `03_full_arsenal.jpg` | Late run: weapons firing together, drones and tractor belts hauling | 33:38 |
| 4 | `04_golden_field.jpg` | A field of golden gems | 16:52 |
| 5 | `05_core_extraction.jpg` | Extracting the planet's core | 10:51 |
| 6 | `06_upgrade_tree.jpg` | The upgrade tree | 29:14 |
| 7 | `07_weaponry.jpg` | Weaponry: the ship's mounts and a weapon's own upgrade tree | 27:32 |
| 8 | `08_tractor_belt.jpg` | A Tractor Belt carrying gems to the ship | 6:38 |
| 9 | `09_core_collapse.jpg` | The core collapsing | 8:10 |
| 10 | `10_ship_systems.jpg` | Ship systems: the Drone Swarm talents | 22:14 |
| 11 | `11_permanent_talents.jpg` | Permanent talents chosen after an extraction | 10:58 |
| 12 | `12_black_hole.jpg` | The planet becomes a black hole and the fleet moves on | 10:53 |
| 13 | `13_first_fracture.jpg` | Early game: the first core fracture | 3:16 |

The order is a suggestion: action first, the screens in the middle, so the first four
thumbnails are all gameplay.

## Things to know

- The frames come from a 35 Mbit/s recording, not from lossless capture stills like the
  November set. They hold up at full size, but they are a little softer.
- The recording predates Tidal Pull's new ring. Its old spiral is in none of these frames.
- `07_weaponry` shows the line "Weapon modules are disabled in this version." and
  `11_permanent_talents` shows the "FULL GAME" labels on later tiers. Both were what the demo
  showed when the set was made. Since 2026-12-08 the Weaponry line reads "Each mount takes
  three modules that add fire rate or fire power to its weapon." over "Available in the full
  game", and the terminal frame no longer has coloured lights, so every frame here with the
  ship terminal open predates that.
- Also since 2026-12-08, titles and labels are no longer in capitals ("Graviton Cascade",
  "Online • Equipped", "Tier 1"). Frames 6, 7, 10 and 11 show the old capitals. Callouts in
  the field ("JACKPOT!") are unchanged.
- Steam asks for at least five gameplay screenshots, 1920×1080 or larger, 16:9
  (checked 25 October 2026, not re-checked).

`python3 make_screenshots.py` writes whatever is missing; add or move a frame in its `SHOTS`
table.
