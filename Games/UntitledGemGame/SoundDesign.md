# Sound effects first pass

34 Shapeform stock clips now cover 48 events. Selection used the recording names,
duration, onset, RMS/peak level and spectral energy. This is a measured first pass;
the final subjective balance still needs a listening playtest against the music.
F8 previews each assignment in the sound effects lab; use gameplay to assess
throttling and ducking. The existing four saved silent impact assignments in
`Content/SFX/EventDefaults.json` remain in effect.

| Events | Selection and reason |
| --- | --- |
| Windows, errors, refunds | Future UI soft open/close, subtle error popup and currency tick; short, distinct responses without long notification tails. |
| Signals and manual commands | Radar Ping, Target Lock and Activate Hologram Warm Short; scan/confirmation contrast and a warmer command sound. |
| Module equip/unequip and reveal | Micro Mechanism extend/release; short latch-like motion. Target Lock for common salvage, Reward Unlock for rarer reveals. |
| Manual and automatic cannon | Spacecraft Boost Percussive Transient: about 0.1 seconds, immediate onset. Manual fire is louder and lower; automatic fire is quiet background punctuation. |
| Cannon impacts, criticals and ricochets | Clean Kick Thud, Asteroid Impact Thud and Metallic Transient; low thuds distinguish damage from the brighter shot/ricochet transient. |
| Rockets and clusters | Thruster Ignite Short and Short Puff; brief propulsion cues, with Explosive Boost Impact Soft for explosions. Small explosions use less gain and a higher pitch. |
| Railgun | Pneumatic charge followed by Explosive Propulsion Layer; separates anticipation from the heavier discharge. |
| Harpoon, lightning and laser surge | Mechanism movement and Aeon Electric Arc Sparks; electrical texture is filtered and quiet because it repeats. |
| Speedboost, magnet, drones and gem spawner | Short boost whoosh, phased motion, servo rise and particle materialization; each activation gets a different texture. |
| Core drill and wing launch | Aeon charge mechanism, stone/debris impacts and a short propulsion burst. |
| Cargo, merge and jackpots | Soft holographic ping, short chime and Reward Unlock; small income sounds stay subtle, with a richer cue for a jackpot and a deeper, heavier one for a whole carrier hold landing. |
| Warp and overload | Short combined warp and dark energy release; longer transitions are trimmed to avoid persistent wash. |

Imports total about 1.5 MiB as mono 44.1 kHz 16-bit WAV. Leading silence and long
tails are shortened, sub-bass and harsh highs filtered, and gain bounded by both
-18 dBFS RMS and -1 dBFS sample peak. Source paths and per-file measurements are
in [SOURCES.md](Content/SFX/Shapeform/SOURCES.md); the deterministic import script
and selection manifest are under `tools/audio/`. These are processed asset-pack
recordings, with no synthesized sound.

## Mix budgets

`SoundMix.cs` classifies events independently of their editable asset category.
Manual cannon hits carry their player origin through to the impact. Automatic
ship abilities use the automation budget even when triggered frequently by
progression upgrades. Manual refueling keeps protected click feedback; a fleet
refuel click produces one start sound rather than a sound per ship.

| Bus | Live voices | Sustained starts/second | Initial burst |
| --- | ---: | ---: | ---: |
| Player controls and direct actions | 8 | 30 | 8 |
| Automatic weapons, abilities and notifications | 6 | 10 | 3 |
| Pickups, merges and cargo | 2 | 5 | 1 |
| Planet/core/intro/ending milestones | 4 | 8 | 4 |

These limits are shared by all events on a bus. Event cooldowns also coalesce
repetition across frames: roughly 0.18–0.3 seconds for automatic weapons,
0.65–0.8 seconds for frequent notifications and refueling, and 0.4 seconds for
deliveries/merges. Intentional layers of one event remain intact.

The bounded pending queue admits player actions ahead of background requests,
even if automation filled it first. Repeated same-frame events coalesce without
building a backlog. Quiet scenes retain full background gain. Dense activity
lowers background gain smoothly, down to 40%; player sounds temporarily duck it
to 35% of its current gain for 180 ms, then it recovers over about 120 ms.
Pickup ducking is gentler. Limits and ducking apply to already playing tails,
and the SFX setting updates active voices too. The optional refuel hum has a
separate two-voice cap and count-normalized gain that follows the background mix.

Audio updates continue during pause, intro and ending states. Leaving gameplay
stops and disposes its active voices and discards pending requests.

## Mix levels

Both volume sliders default to 50%, and the mix is balanced there. The music
mixer's master gain (0.4 in `RadioMixer.cs`) puts the music at about -28 LUFS
at that setting. Effect levels below are the loudest 100 ms of a cue
(K-weighted) at the 50% slider and full bus gain, relative to the music:

| Role | Level against the music | Examples |
| --- | --- | --- |
| Set pieces and reveals | +3 to +13 dB | core fracture, time loop, railgun, signal and module reveals |
| Player actions | +2 to +6 dB | manual cannon, upgrade purchase, equip, tractor belt, commands |
| Repeated player input and UI | -3 to +1 dB | gem click, menu hover and click, window open/close |
| Rewards and notifications | 0 to +6 dB, 8 dB less when busy | jackpot, salvage ready, prestige point, refuel request |
| Automatic weapons and abilities | 0 to +7 dB, 8 dB less when busy | cannon fire and impacts, rockets, harpoon, drill |
| Pickups and deliveries | -6 to 0 dB, 4 dB less when busy | gem pickup, merge, cargo |

"Busy" is the background floor from the mix budgets above, which is the normal
state from the mid game on. Tooltip, window-open and shard-click ticks are too
short to reach these levels; they are set by peak instead.

Cue volumes stay at or below 1.0 so the upper half of the effects slider still
raises every sound (a voice cannot play above its file's level). Sources too
quiet for that were raised with plain gain: the Shapeform set by 5 dB, and
`gem.wav` (it peaked at -53 dBFS), `Abstract1.wav`, `swoosh_4.wav`,
`hover_tooltip.wav`, `test3.wav`, `blip.wav` and the two Minimalist clicks by
8 to 43 dB. Six imported sounds were re-saved louder under new hash names.

The levels were set by measurement, not by ear: a recorded 34-minute run's sound
log was replayed with the new values. Typical effects went from about 12 LU
under the music to about 1 LU under, and are at or above it 38% of the time.

## Validation

`--sound-mix-check` exercises a saturated queue, manual feedback, intentional
layers, dense pickups, long tails, reserved milestone capacity, ducking, live
mute, asset replacement and teardown. Over five seconds of saturated automation,
30, 60 and 144 FPS each admitted 52 starts. The existing `--sound-effects-check`
also covers lab imports, tuning, save/reload, silent overrides and refuel loops.

For listening, compare a fresh run with a late progression debug preset. Try
clicking the planet, collecting gems, refueling, buying upgrades and triggering
commands while weapons and the fleet are busy. Player responses should remain
clear while the automated mix settles into quiet background texture.
