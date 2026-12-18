# Scene files (game capture mode)

One JSON file = one take. The game boots offscreen, stages a save, simulates
`warmup` seconds, then records `duration` seconds at a fixed timestep (slow
encoding never changes the pacing) and exits.

```
dotnet bin/Debug/net10.0/UntitledGemGame.dll --capture scene.json [--overwrite]
dotnet bin/Debug/net10.0/UntitledGemGame.dll --capture-list catalog.json
```
Use `scripts/capture.py` instead of calling these directly (it sets the
offscreen environment, rebuilds when needed, writes game audio and a sheet).

## Example

```json
{
  "output": "../takes/fleet_swarm.mp4",
  "preset": "Late game: fleet",
  "width": 2160, "height": 3840, "fps": 60,
  "warmup": 8, "duration": 10,
  "zoom": 1.6,
  "save": {
    "gems": 2.5e12,
    "upgrades": {"HC1": "max", "AHC1": 3},
    "abilities": {"GS1": 1, "CM1": "max"},
    "equip": ["spawner", "chain"]
  },
  "stats": {"MaxGemCount": 20000, "AutoRefuel": true},
  "actions": [
    {"at": 1.0, "do": "click_gems", "dur": 3, "rate": 3},
    {"at": 4.5, "do": "ability", "id": "chain"},
    {"at": 6.0, "do": "manual", "id": "Collector Swarm"},
    {"at": 8.0, "do": "zoom", "value": 0.6, "dur": 2}
  ]
}
```

Keys are snake_case; unknown keys are an error (typos fail before booting).
Comments (`//`) and trailing commas are allowed (also in edit files).

## Top level

| key | default | meaning |
|---|---|---|
| `output` | required | `.mp4`, relative to the scene file. Writes `<name>.capture.json` beside it. |
| `width`, `height` | 2160, 3840 | Output size. The world always renders at the pixel area of a 4K screen in this aspect (9:16 -> 2160x3840, 1:1 -> 2880x2880), so framing does not depend on output size; smaller outputs are scaled down. |
| `fps` | 60 | Slow motion needs the edit's fps divided by the slowest speed: 120 for `speed: 0.5`, 240 for 0.25 (`speed` and `ramp` in `references/editing.md`). |
| `time_scale` | 1 | Time-lapse: the game simulates N real steps per recorded frame (6 = six times speed; label it on screen). `duration` and action times are footage seconds. |
| `warmup` | 6 | Simulated seconds before recording. The landing intro + logo take ~3.5 s; ≥5 s skips them. `0` records the intro (a good hook). |
| `warmup_render_interval` | 1 | Draw only every Nth simulation step during warmup. All simulation steps and actions still run, and the final warmup second renders normally to settle effects and HUD layout. Useful for naturally filling a gem field on software renderers. Recorded frames are unaffected. |
| `duration` | 10 | Recorded seconds. |
| `preset` | Beginning | A progression preset name or index, or a feature preset name (list below / `--capture-list`). |
| `save` | | Changes to the preset's save before loading (below). |
| `stats` | | Raw stat values by short or property name (`"CameraZoomScale": 2.0`, `"HCE": true`), applied after loading, like the debug stat sliders. Kept on top of later upgrades. |
| `auto_fractures` | true | `false` stops damage from setting off core fractures on its own (weapon showcases deal plenty); the `fracture` action still works. |
| `zoom` | 1 | Multiplies the camera zoom after loading. Gameplay happens in the camera view, so zooming in also makes the play area smaller and denser; zooming out gives more space. |
| `frame_planet` | | Portrait framing: the planet's width as a share of the frame width (`0.46`). Sets the camera zoom from the staged planet's size (never closer than 3) and puts the ship just inside the left edge and the whole planet inside the right edge. Use it on every portrait world shot instead of `stats.CameraZoomScale`: the game spaces ship and planet for 16:9, so a grown late-game planet is otherwise half off the frame. `zoom` still multiplies the result. |
| `frame_planet_x` | | Optional planet centre as a fraction of the frame width from the left (0–1). Requires `frame_planet`. The ship stays on the left and the planet stays between the ship and the usual right margin. For Genesis Pulse, use `frame_planet: 0.184` and `frame_planet_x: 0.54` on a starting planet to leave room for the expanding rings. |
| `hud` | false | Compose the real HUD over the world. Needs a 16:9 size (renders 3840x2160). For upgrade trees, shipyard, signals. |
| `hud_inset` | false | Keep gems out of the HUD strip even without a HUD. Off: the whole frame is play area. |
| `main_menu` | false | Record the title screen from the moment it appears (the fleet warping in) instead of a staged session; `preset`, `save` and `stats` are ignored. Use `hud: true` to include the logo and buttons, and `warmup: 0` to catch the arrival. |
| `encoder` | auto | `nvenc` (fast, default when available) or `x264`. |
| `quality` | 16 | CQ/CRF; lower is better. Takes are intermediates, keep it high. |
| `stills` | | Seconds of recorded footage to also save as lossless PNGs beside the take (`<take>_<t>s.png`, full capture size): store screenshots from the same frames the video gets. |
| `benchmark` | false | Measure instead of record: no video, the game runs unthrottled and `<name>.capture.json` gets a `benchmark` block (frame/update/draw times, GC, draw calls, every frame's time). Stills still work; their frames and the two after them are left out of the timings. Used by `benchmark.sh` with the scenes in `tools/benchmark/scenes`. |
| `autoplay` | | A stand-in player for pacing playthroughs (Capture/Autoplay.cs): `click_rate` (3/s; shards first, the planet while the cannon is manual or the field is thin, else gem clusters), `shop_every` (10 s; Core Shard upgrades, then the cheapest affordable upgrade or power cell, then system talents), `planet_share` (0.15), `extract` (`never`, `points` with `points`, or `stall`: no new point for `stall_minutes` after `min_run_minutes`, and at least `min_points` pending, default 0, so `1` plays a pointless run on instead of extracting it), `loops` (max extractions), `shards` (Core Shard upgrades to buy, in order, and only those; `[]` buys none; unset uses its own priority, then any). After an extraction it learns talents (highest open tier first) and starts the next run. Logs `point`, `shard`, `buy`, `command`, `extract`, `talent` and `run` events, and `idle` for a shopping round that bought nothing (id: the cheapest open upgrade, its price and the gems held, or `none`). Use with `benchmark: true`, a small size and a high `time_scale` (60 plays 4 hours in about 10 minutes); start from the `Beginning` preset for a fresh save. |

## save

| key | meaning |
|---|---|
| `gems`, `earned_this_run`, `ability_points`, `prestige_points` | Currencies (numbers, `1e12` ok). `earned_this_run` defaults to at least `gems` (manual abilities unlock from it). |
| `prestige_earned`, `prestige_pending`, `prestige_echo` | The prestige ladder: points ever earned (each raises the next one's income bar), this run's unpaid points (the extraction panel's `+N`) and the dim part of its bar remembered from earlier loops (`0`–`1`). Presets set `prestige_earned` to their permanent budget. |
| `extractions` | Core extractions so far. From the first one on, learned talents grant Gem Lore and Expand Space (presets with permanent points set it; `Beginning` has 0). |
| `active_gems` | Gems on the field at load. |
| `upgrades`, `abilities`, `meta` | `{id: level}` per tree; level is a number or `"max"`, `0` removes. `"GS*": "max"` sets every node starting with GS, `"*"` the whole tree (a fully built ability needs its sub-nodes, not just the root). Blocking prerequisites are added at level 1. Ids from `--capture-list` (`upgrades[].id`, `tree`). |
| `equip` | Abilities to equip, by id or name: `spawner`/`GS1` (Genesis Pulse), `chain`/`CM1` (Graviton Cascade), `drones`/`Drones1`, `drill`/`CoreDrill1` (Core Drill), `kamikaze`/`KW1` (Kamikaze Wing, which replaces Drone Swarm; its talents in `abilities` imply the Kamikaze Drones talent). Each must be unlocked in `abilities`. In game every online ship system takes a slot, so systems left out of this list are taken offline (`[]` = none). (Speed1/HBM1 exist in code but have no tree node.) Equip only what the shot is about: built-out abilities fire every 1.5-3 s on their own. |
| `modules` | `"all"` or module names to own (unlocks the shipyard). |
| `fit` | Modules fitted per fleet class, owned for you: `{"harvester": ["Rocket Rack", "Gun Pod"], "advanced": ["Laser Uplink"]}` (up to 4 per class; each module fits once; slots past two add the Module Bays talent). Replaces the preset's whole loadout, so `{"harvester": []}` strips every class. |
| `reveal` | Module names queued as sealed discoveries (inspect them in the shipyard's Discovery tab: legendary reveals take 3.6 s and end on an impact). |
| `signals` | `[{"name": "Prismatic Core", "rarity": "Legendary", "count": 2}]` (unlocks signals; `count: 0` adds up to three initial pending choices). |
| `signal_scans` | `[{"name": "Tractor Array", "rarity": "Rare"}, ...]` queued offers (in groups of three) popped in order when clicking `scan` during capture. |
| `core_fractures` | Core fractures already this run: the planet starts cracked and swollen (7% per fracture, up to 8), without its shell. |
| `shell` | The share of the planet's shell left, `1` untouched to `0.1` badly cracked. Each run's planet starts sealed in a dark shell with a violet edge glow; weapon damage cracks it (250 damage in total) until it shatters and the planet shows. Unset, the shell is already gone, so scenes show the planet unless they ask for the shell. It breaks on its own damage even with `auto_fractures: false`. |

## Presets

Progression: Beginning, First upgrades, First prestige, Developing fleet,
Mid game: logistics, Mid game: abilities, Late game: production, Late game:
fleet, Early game: clicking, Mid game: clicking, Late game: clicking, Uber
endgame (everything maxed, deliberately unrealistic). Feature sandboxes:
Abilities: starter / fully upgraded, Shipyard: Drifters / Seekers / Prospectors
/ Trove hunters / Rimrunners, Modules: discovery queue, Signals: pending choice,
Manual collection, Weapons: all unlocked. These are developer snapshots, not play times.

## actions

`at` is seconds of recorded footage (negative = during warmup). Positions are
normalized frame coordinates `[x, y]` (0..1, top left). `target: "gems"` aims at
a weighted gem cluster, `"home"` at the homebase, `"planet"` at the planet. The pointer starts hidden; the
game's own click cursor ring follows it while visible.

| do | fields | effect |
|---|---|---|
| `pointer` | `pos`/`target`/`ui`, `dur` | Show the pointer and glide there (eased). `target`: `gems`, `home`, `planet`, or `shard` (a Core Shard waiting after a `fracture`). |
| | `ui` | With `hud: true`, aim at a named HUD element via the game's own layout: `nav:upgrades/abilities/shipyard/signals/talents` (talents: the run's prestige talents, read-only, once any are owned), `discovery`, `inspect`, `reveal_skip`, `reveal_continue`, `reveal_shipyard`, `ship:<class>`, `slot:<0-3>`, `module:<name>`, `scan`, `card:<0-2>`, `signal_tile:<0-N>`, `command:<0-4|name>` (the manual fleet command buttons; a click fires the command through the game's own input), `node:<id>` (a node of the open upgrade tree, e.g. `node:LZQ1`; glide there, then buy it with `upgrade`). `damage` is the Damage button at the right end of the HUD bar (hidden while the upgrade tree is open): a click opens or closes the panel above it listing the planet's damage by source (closed by default in captures). `collection` is the chevron on the HUD's left edge that opens or closes the Collection panel: gems by ship, clicks, Tractor Belt, talent, upgrade and module, in one table under the total. `extract` is the Extract Core panel: hovering shows its tooltip, a `hold` of 1.5 s extracts the core through the game's own input (needs a prestige point on the first loop). `buy_cell` is Buy +1 power cell in the Ship Systems window (open it with the `panel` action, id `abilities`). Works on pointer, click and hold (drag a module = hold on `module:X` + pointer to `slot:N`). The capture draws a mouse cursor in HUD shots. |
| `hide` | | Hide the pointer (no cursor ring). |
| `click` | `pos`/`target` | One left click. |
| `click_gems` | `dur`, `rate` (clicks/s, 3) | A player clicking through gem clusters. |
| `hold` | `pos`/`target`, `dur` | Hold left (sustained harvest when unlocked). |
| `belt` | `pos`/`target`, `dur` | Tractor Belt (when unlocked): holds right, which places an intake there (or grabs the one under the pointer). A `pointer` glide during the hold drags it. Each placement runs for its own time unless Fixed Installation is owned. |
| `ability` | `id` | Fire an equipped automatic ability now (resets its cooldown to 0). |
| `manual` | `id` (name or slot 0-4) | Trigger a manual fleet ability: Overdrive, Planet Cracker, Collector Swarm, Fault Scan, System Surge. Fails if locked or recharging. |
| `upgrade` | `id` | Buy through the real purchase path (cost, sounds, animation). Fails if locked or unaffordable. |
| `level` | `id`, `value` (level or "max"; default +1) | Set a level instantly (debug path, no cost). Good for "and now 3 more ships". |
| `stat` | `id`, `value` | Change a raw stat mid-shot. |
| `zoom` | `value` (multiplier), `dur` | Smooth camera zoom, e.g. 0.6 pulls out to reveal more space. |
| `panel` | `id`: none/upgrades/abilities/meta/shipyard/signals; `value`: tab index for abilities (Ship Systems: 0 Drone Swarm, 1 Graviton Cascade, 2 Genesis Pulse, 3 Core Drill, 4 Kamikaze Wing; 0 opens the Kamikaze Wing when it has replaced Drone Swarm) | Open a HUD window (use with `hud`). Ship Systems need an online system (`save.abilities`), which grants Auxiliary Power. |
| `prestige` | | Start the prestige sequence. |
| `fracture` | | While the planet still has its shell (`save.shell`), shatter it: about 0.9 s of strain as light floods its cracks, then its plates fly apart over 1.6 s; nothing freezes and no shard comes out. Otherwise start a core fracture now: weapons and ships freeze, the planet shakes and pulls the field back in, then erupts, blowing the fleet to the screen edges, and releases a Core Shard (about 4.5 s until everything moves again; click the shard with `target: shard`). |
| `new_run` | | After a prestige: start the next run (what the permanent-upgrade tree's Apply button does). |
| `marker` | `name` | Only logs a named event. |
| `event` | `id`: cannon, rockets or railgun | Fire a main ship weapon at the planet now, through the game's own weapon code: one cannon shot, a rocket salvo or a Railgun round (works even before the weapon is unlocked; its upgrades set the size). An owned railgun first winds up on its turret (0.85 s at its base fire rate, shorter when fire rate is high) and the round lands about 0.1 s after it fires; one that is not owned fires at once. |
| `gems` | `points` [[x, y], ...], `gem` (Blue, DarkBlue, Gold, LightGreen, Lilac, Purple, Red, Teal), `from` ("" in place, "home", "edges"), `order` (left/random/center), `dur` | Real gems at exact frame positions; with `from` each one is launched and stops on its point (~0.4 s), spawns spread over `dur`. |
| `gem_image` | `image` (path from the scene), `gem` (list of types), `colour` ("x": bands left to right; "nearest"), `cols` (70), `width`, `pos`, `alpha` (140), `from`, `order`, `dur` | Any image (e.g. the logo) built from gems: opaque pixels sampled on a dot grid (capture.py expands it into `gems`). |
| `gem_text` | `text` (`\n` lines), `gem` (type or one per line), `pos` (block centre), `width` (0.86), `rows` (dots per line, 11), `gap` (line heights between lines), `from`, `order`, `dur` | Text spelled in gems (expanded to `gems` by capture.py: a heavy font sampled on a dot grid). For a clean frame keep the weapons quiet (`"stats": {"AutoCannon": false, "MaxGemCount": 3000}`, `"save": {"active_gems": 0, "upgrades": {"HU1": 0}}`). Collect it afterwards with `manual: Homebase Magnetizer` (all of it in ~1.3 s; needs `earned_this_run` >= 5e6). |

## Capture log (`<take>.capture.json`)

`collection`: gems collected while recording by Collection panel row (ship classes, clicks, and each talent, upgrade or module that pulls gems in); `collection_late` counts the second half only. `events`: `{t, type, ...}` with `action`, `click` (`pos`), `ability` (automatic
activations, id), `sound` (`file`, `volume`, `pitch`, `pan`). `samples` every
0.25 s: `gems`, `gems_per_minute`, `earned_this_run`, `sustained_income` (gem income
over the last minute, which earns prestige points), `prestige_bar` (the extraction
panel's bar, `1` earns a point), `prestige_pending`, `active_gems`. Use the
events for cut points ("chain fired at 4.53 s") and the samples for honest
numbers in text. `scripts/sfx.py` rebuilds the game audio from the sound events
(`capture.py` does this automatically: `<take>.sfx.wav`).

## Limits

- Offscreen rendering is silent; game audio is rebuilt from the log (all
  one-shot sounds; no music from the game).
- Randomness is not seeded: takes differ every run. Record longer and choose.
- HUD clicks are not simulated; use `panel`, `upgrade`, `level` instead.
- The HUD is laid out for 16:9 only.
- Rarely the game hangs on shutdown after a finished take; capture.py stops it
  15 s after "CAPTURE DONE" (the take is complete) and has an overall timeout.

Capture samples also include `fleet_ships`, `ships_waiting_for_fuel` (OutOfFuel
or RequestingFuel) and `ships_refueling`. Use these with visual review to check
showcase fleets. Brief automatic refueling is normal; sustained waiting is not.
For portrait shots use `"frame_planet": 0.46` so the ship and the whole planet are
in frame (user feedback 2026-11-10: shots with half a planet and no ship do not
show what the game is about). A fixed `stats.CameraZoomScale: 2.8` only fits the
small first-run planet. Recheck each scene's framing in a preview.

World-only captures disable pointer hit-testing against the hidden HUD; use `hud`
or `hud_inset` when scripting named HUD targets.

`encoder_preset` selects an x264 speed preset (default `medium`). On software-only
hosts, `veryfast` with `quality: 14` reduces encoding work and produces larger,
high-quality source files; resolution and simulation frame rate remain unchanged.

The `upgrade` action confirms the node level increased, so zero-cost unlocks
(such as `HB` and `HU1` after extraction) work as well as paid upgrades.

`dismiss_tooltip` calls the normal upgrade-tooltip dismissal API. Use it after
scripted purchases when returning to gameplay; `hide` only hides the pointer,
so it does not dismiss a tooltip left by the purchase API.
