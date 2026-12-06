# Regular upgrade progression

## Human baseline and a full-game estimate (2026-11-22)

A recorded human run (`tools/record_run.py`, the developer playing the demo build from a fresh save, 34 minutes): first point 8:05, four points by 9:27, first extraction 10:38, eight points (the demo cap) by 20:58, demo ending 23:52. Purchases came in visits about 22 s apart (about 6 a visit), clicks about 2.4/s (about 40% on the planet until Trigger Finger, after which every click fires a shell anyway), the Tractor Belt was placed 28 times, fleet commands never, and each extraction came about 2 minutes after the run's last point.

Autoplay can now follow such a run (`"profile"`, the `autoplay-profile.json` that `record_run.py` writes): that run's purchase order (saving up for the next gem purchase, at most `patience` seconds), talents in the player's order within a tier, `commands: false`, `belt_delay` (an intake placed deep in the field), `trigger_finger_share`, `talent_seconds`, the `"bar"` extraction rule (the ExtractionGuide's flat-bar test) and `warp_minutes` (save up for Repair Warp Drive once the run's income would pay for it in that time). Captures no longer buy unreleased weapons (Flak), which the dev build otherwise allows.

Demo, three repeats each (`click_rate` 2.4, `shop_every` 22, `planet_share` 0.6, `trigger_finger_share` 0, `extract` "bar", `stall_minutes` 1.93, `min_run_minutes` 0, `belt_delay` 5, `talent_seconds` 29):

| | Human | Old pacing bot | Profile bot |
|---|---:|---:|---:|
| First point | 8:05 | 9:40 | 6:36-6:47 |
| First extraction | 10:39 | 19:49 | 9:40-10:58 |
| Second extraction | 23:37 | 34:54 | 18:45-26:20 |
| Demo ending | 23:52 | about 50 | 35:20-44:24 (or later) |
| Points per run | 4, 4 | 3, 3, 2 | 2-3, 1-2, ... |

The profile bot keeps the human's tempo (runs of the same length) but earns fewer points: 2-3 a run where the human earned 4. Its income levels off at about 400K/min late in run 1. The human let a large field build up, then harvested it in a burst with Sweeping Rail (gems held went from 284K to 583K in 15 s), and the ladder rewards that spike. Runs recorded from now on log an economy sample every 10 s, clicks, belt placements, commands and refunds, which should show the human's income curve.

Full game (demo limits off, one take each):

| | Profile bot A | Profile bot B | Old pacing bot (+ `warp_minutes` 20) |
|---|---:|---:|---:|
| Point 8 | 0:42 | 0:47 | 0:40 |
| Shipyard (first tier 3 talent) | 0:37 | 0:41 | 0:36 |
| Signals (first tier 4 talent) | 1:09 | 1:11 | 1:06 |
| Point 20 | 2:10 | 2:05 | 1:53 |
| First tier 6 talent | 2:23 | 2:18 | 2:07 |
| Repair Warp Drive and escape | 2:43 | 2:53 | 2:16 |
| Points / extractions | 30 / 17 | 30 / 17 | 29 / 8 |

Each take reached the escape soon after tier 6, when income passed 5e13-1.5e14/min. The old bot's long runs (at least 15 minutes, 5 minutes without a point) finished half an hour sooner than the profile bot's short ones (2 minutes after the last point, mostly 1 point a run from the fifth run on): extracting at every point is not the fast way through the full game.

Estimate for the human: the profile bot reached the 8th point about twice as slowly as the human (0:42-0:47 against 0:21) and the demo ending 1.5-1.9 times as slowly. If that ratio holds, the human would escape in about 1:25-1:50 of play; if the lead were only the first 20 minutes, about 2:25. Best guess about 1:45 for the developer. This extrapolates one demo run past the point the human data covers, and a new player would be slower.

## Demo cut (2026-11-16)

The demo (`DemoLimits` in `Demo.cs`, on when `Demo.IsDemo` and not `Demo.IsDev`) plays the first two talent tiers and stops one step short of the Shipyard:

- **Talents**: tiers 3-6 can't be learned and pay no free rewards (no Shipyard, signals or Expand Space 3+). Tier 3 shows in full with "FULL GAME"; tiers 4-6 show names only.
- **Prestige points**: the ladder stops at 8 points ever earned (`DemoLimits.PrestigePoints`), enough for 8 of the 14 open talents.
- **Upgrades**: Unlock Prospector, Unlock Trove Hunter, Warp Drive and Repair Warp Drive are flagged `lockedindemo`, which also keeps everything behind them out. The Railgun is held back like an unreleased weapon.
- **Ship systems** (added 2026-12-07): the Drone Swarm is held back (`DemoLimits.LocksSystem`). Its tab shows last in the Systems window, every talent marked "Available in the full game"; Graviton Cascade, Genesis Pulse and Core Drill stay. The autoplay timings below were measured before this, with the Drone Swarm available.
- **Ending**: once 5 points are spent (what tier 3 needs), the next extraction closes on the end-of-demo dialog, once per save. If all 8 points are earned before that, a run with tier 2 open ends on it too. Play goes on afterwards.

Autoplay from a fresh save with `"demo": true` in the scene (stall rule, 5 min without a point in runs of 15+ min):

| Player | Points per run | 5 points spent | Dialog | 8th point |
|---|---|---:|---:|---:|
| Pacing bot (3 clicks/s, shops every 10 s) | 3, 3, 2 | 35 min | 50 min, after run 3 | 42 min |
| Slower (1.5 clicks/s, shops every 25 s) | 2, 2, 2, 1 | 66 min | 81 min, after run 4 | 84 min |

Ship systems came online in run 2 (bot) and run 3 (slower), so both played at least one full run with them before the dialog. An earlier trigger (points for tier 3 earned, not spent) fired a run sooner, at 36 and 58 min, before any tier 2 talent had been played. With the limits on, neither player reached the Prospector lock by the dialog; the bot played on to 150 min and was still buying regular upgrades (Rimrunner Delivery Value at 200M), so the regular tree does not run dry after the cap.

## Late-game collection (2026-11-11)

Weapons out-produced collection late: on the "Late game: fleet" preset about 5M gems a second came off the planet and a tenth of that was collected, with the field full and the rest lost. Three changes:

- **Ships collect along their path.** A ship used to collect once per step at its position, so past about 600 units/s extra speed added nothing. It now sweeps the segment it flew (not warps). "Late game: fleet" income went from 3.3e15 to 4.4e16 a minute; slower fleets are unchanged. Update time on that preset rose from 0.54 to about 1.1 ms a step.
- **Buried gems** (`BuriedGems`). Damage that finds no room on the field is buried in a per-run pool (capped at 20x the field size) instead of lost. Deep Scoops (fleet), Deep Grip (hand, Magnet Cursor, Tidal Pull) and Deep Rails (belt) dig up 1, 2, 4, 8 ... 512 buried gems beside every pickup, each worth what the pickup was worth, without using cargo. Collection therefore scales up to what the weapons produce and no further: Deep Scoops at rank 5 (x17) gave x1.9 on "Late game: fleet", at rank 10 (x513) x6.3; on "Mid game: logistics" rank 10 gave x40.
- **New nodes.** Deep Scoops/Grip/Rails (10 ranks, 2e9 to 1.5e19 and 5e8 to 5e18), Fleet Afterburners (+25% fleet speed x8) and Bulk Holds (+50% fleet cargo x8) after Trove Hunter Count, Gem Link III, Pulse Frequency III, Belt Speed II and Cargo Pods II. Later ranks need Expand Space 1-5. The top prices sit just under the 1.8e19 ceiling of the gem counter.

Core Shard picks for collection: **Tidal Pull** (every 8 s the home base draws in a tenth of the field: x3.3 on "Developing fleet", x2.1 on "Mid game: logistics"), **Magnet Cursor** (the cursor collects up to 10 hovered gems every 0.1 s without clicking) and **Express Line** (belt speed and pod size x3). Magnet Cursor and Express Line need a pointer and were not measured.

Not checked with a playthrough: how the prestige ladder and the Warp Drive price (1e15) hold up now that late income is 10-80x higher.

### Drop Pods replaces Slipstream (tier 1 talent)

Slipstream (+50% speed for ships passing each other) is removed. Drop Pods: once per trip a
fleet ship with a full hold launches it home and keeps collecting. Measured with and without the
talent (two runs each, no modules, 6 game minutes): gems collected ×1.71 on "Developing fleet"
and ×1.70 on "Mid game: logistics". Income rose ×2.13 because learning any tier 1 talent also
raises gem value ×1.25 through Gem Lore. Both presets sit on a full field, where holds fill at
once and the return trip is most of a ship's time, so this is the talent's best case.

## Fleet consolidation (2026-10-05)

The harvester side now mirrors the weapons side: fewer, stronger nodes on a clean layout. It supersedes the fleet prices in "Live calibration and fleet tiers" below.

- **Layout.** One spine runs right from Home Base: Drifter → Seeker → Prospector → Trove Hunter, each as unlock then Count. Each class's Engines, Cargo and Delivery Value sit in a row beside its spine section, with its specials beyond. Rimrunners mirror Seekers below the spine. Fleet-wide Logistics sits above Home Base.
- **One node per stat per class** (69 fleet nodes → 39, the same as the weapons). Drifters, the starter class like the cannon, get deep 10-rank nodes. Every other class gets 5-rank nodes; Count adds two ships per rank.
- **Fuel and range are fleet-wide.** Max fuel and fuel efficiency only ever multiplied each other, so both became Fuel Tanks; per-class range became Tractor Scoops. Refuel speed is no longer a tree upgrade: refuelling takes 2 s, and the Refuel signal and Quick Coupler module still speed it up. Fleet Refuel, Dockside Reclamation and Emergency Autopilot (a Core Shard pick until 2026-10-09, now 10K gems) cover refuelling quality of life.
- **Prices.** Ranks grow ×2.7–2.8, like the weapons' fire power and sharper than the old ×1.6–2.2. Each class's nodes start near its unlock price, where Prospector and Trove Hunter nodes used to be far cheaper than their unlocks. Unlocks: Seeker/Rimrunner 50K, Prospector 750K, Trove Hunter 10M, alongside the Harpoon/Rockets/Railgun. Maxing a class costs a few hundred times its unlock, as maxing a weapon does. Fully upgrading the fleet costs about 5.9B (Trove Hunters 5.4B) instead of about 1.2 trillion.

**Why the late classes moved down.** Live-game measurements from the capture tool (progression presets, no clicking, preset meta replaced by the 23 real tier talents) found income levelling off at roughly 12–35M gems/min once the weapons are maxed (~25M). A fully maxed regular tree earned about the same with or without Prospectors and Trove Hunters; removing the Railgun cost about 20%. In the mid game the gem field keeps filling, so the fleet, not the weapons, is the bottleneck there. Late classes therefore pay off as mid-run collection capacity. At the old prices (Prospector 400M, Trove Hunter 12B with ranks to 240B) they were out of reach before income levelled off. The old presets' late-game incomes (100B+/min) came from legacy meta nodes that are no longer purchasable.

The single-run simulator now buys in this order: Laser → Harpoon → Rockets → Seeker/Rimrunner → Railgun → Prospector, with Trove Hunters in later, talent-boosted runs.

Balance pass: 2026-09-16. Prices remain economic gates: prestige makes late upgrades practical, but there is no mandatory prestige-count lock on regular purchases. Existing purchases are retained when loading saves; the quality-node migration is described below.

## Color and quality progression

Color unlocks now alternate with single-rank quality nodes on one branch:

Light Green → Quality → Blue → Quality → Teal → Quality → Lilac → Quality → Purple → Quality → Gold → Quality → Dark Blue → four final quality ranks.

There are ten purchasable quality ranks in total, plus the starting quality. At the minimum prerequisites, each new color has an immediate spawn chance: Light Green 8%, Blue 5%, Teal 5%, Lilac 2%, Purple 1%, Gold 1%, Dark Blue 0.5%. Rolls for still-locked colors pay red gems. Every intervening quality rank also increases the expected value of already unlocked colors, so it has an immediate benefit before the next unlock. The final four ranks improve the mix of all eight colors.

The six intervening quality purchases cost 100 / 800 / 4,000 / 16,000 / 60,000 / 300,000 red gems. Final ranks cost 2M / 8M / 32M / 128M. Color prices are retained. Spawn cooldown, capacity and gem value remain side branches; they no longer let colors bypass the quality path.

The old five-rank `GSQ1` is split across the intervening nodes when loading saves. Any ranks missing beneath an already unlocked color are supplied without a charge, ensuring that saved color unlocks work immediately. Subsequent loads do not grant extra ranks. Automated checks cover minimum-prerequisite spawn chances, probability totals, useful quality purchases, all combinations of old paid ranks and color progress, and the fully upgraded new branch.

## Live calibration and fleet tiers

The user completed all upgrades from a fresh save in about **50 minutes with roughly 10 prestiges**. This supersedes the earlier simulation estimates as the actual playtime benchmark. The calibration runs below used no clicking or a constant manual collection rate. The simulator now defaults to heavier early manual collection that tapers with fleet size (see README). It omits click area, cluster targeting and most active abilities; those differences have not yet been measured well enough to predict a new completion time.

This pass separates fleet price ranges so finishing a type is generally cheaper than entering the next one. It changes only harvester prices; effects, reveal rules, purchase prerequisites and prestige scaling are retained.

| Transition | Most expensive individual rank in previous type | First ship of next type | Entry / previous peak |
|---|---:|---:|---:|
| Standard → Advanced | 450,000 | 2,000,000 | 4.44x |
| Advanced → Expert | 32,000,000 | 400,000,000 | 12.5x |
| Expert → Ultimate | 2,500,000,000 | 12,000,000,000 | 4.8x |

The previous entry prices were 3,000, 500,000 and 50 million, allowing types to overlap heavily. All ranks, reinforcement nodes and specialization milestones are included in the tier comparison. Standard prices stay intact. Advanced and Expert entries now have their own rising count curves, and Ultimate reinforcement ends at 240 billion. Smaller support upgrades after an expensive entry provide a period of more frequent purchases.

This remains a price incentive: a player can choose to save for the next fleet early. No max-level prerequisite or prestige requirement was added. Existing purchases are retained without retroactive charges.

Validation: every first purchase of Advanced, Expert and Ultimate in the zero-click run and a flat 500-gems/sec manual-collection stress run occurred only after every rank and specialization for the preceding fleet was bought **in that same run**. The stress rate is deliberately an arbitrary high-throughput check, not an estimate of the player's click rate. Because this bot buys cheapest-first, these checks establish the intended price ordering rather than proving that every human will follow it. JSON validation also confirmed that this pass changed only prices, retained all ranks and prerequisites, and kept every node's costs increasing.

```sh
dotnet run --project Simulation -- --data Content/Data --hours 24 --clicks 0 --output Simulation/results/fleet-tiers-idle
dotnet run --project Simulation -- --data Content/Data --hours 24 --clicks 500 --output Simulation/results/fleet-tiers-click-stress
```

## Intended rhythm

- Keep the starter fleet, basic spawning and quality affordable. A player saving for the next fleet should still have useful smaller purchases available in the current type.
- Show a few distant goals early, with their real effects and prices. Previewing an upgrade does not satisfy its purchase prerequisite.
- Stretch Expert, Ultimate and the final passive-income branch across later runs. Higher ranks grow more expensive within each tier.
- Permanent value multipliers should turn previously daunting prices into achievable purchases. Deeper prestige runs should fund multiple permanent upgrades.

| Milestone | Revealed by first purchase of | Purchase prerequisite | Red cost |
|---|---|---|---:|
| Launch Thrusters | Harvester Count | Harvester Count | 25,000 |
| Quantum Cargo Hold | Harvester Count | Treasure Scanner | 25,000,000 |
| Cosmic Clusters | Cluster Gems | Gem Comet Frequency | 2,000,000,000 |
| Warp Drive | Advanced Count | Ultimate Speed | 4,000,000,000 |
| Return Gate | Warp Drive | Warp Drive | 32,000,000,000 |

Milestone buttons are enlarged. Their extra tooltips describe the progression role; revealed but blocked nodes also name the missing prerequisite. Reveals update on purchase as well as save restoration. Connections from still-invisible prerequisites stay hidden.

Advanced Count starts at 2 million and reaches 16 million on its first node; its reinforcement node ends at 32 million. Expert Count starts at 400 million and reaches 2.2 billion on its first node; its reinforcement node ends at 2.5 billion. Ultimate Count starts at 12 billion and reaches 80 billion, with final reinforcement costing 240 billion. Chain Collection costs 100 million. All stat increments remain unchanged.

## Supporting prestige scaling

The first purple gem still requires 100,000 run earnings. Rewards are now `floor((earnings / 100000)^0.3)`, up from exponent 0.2. For example, 100 million run earnings pay 7 purple instead of 3, and 10 billion pay 31 instead of 10. The reward preview uses the same function as the payout.

Gem Value Multiplier now reaches 3x / 6x / 12x / 24x / 48x across its five ranks (previously 2x through 6x). Fleet Refinery reaches 1.5x / 2.25x / 3.5x / 5.5x / 8.5x (previously 1.4x through 3x). Their purple prices and space requirements are unchanged. These are independent multipliers, combined with collection improvements and regular gem value.

Purchases and tooltip affordability now retain 64-bit prices. Fleet cargo also retains 64-bit value so stronger permanent scaling cannot wrap a loaded ship's cargo at 4.29 billion.

## Historical simulation results (2026-09-14, superseded prices)

The following results predate the fleet-tier changes above and were contradicted as live playtime predictions by the 50-minute playtest. They document model behavior only, not the expected length of the game.

These are deterministic economy estimates, not measured playthrough times. The bot buys the cheapest affordable upgrade or HUD ability point, expands immediately when affordable, then repeats prestige at a selected reward while meta upgrades remain. It does not optimize investments, reserve milestone costs or model most active abilities. See [README.md](README.md) for the full model and limitations.

The simulator was updated to use the current HUD ability-point shop and to stop resetting when all meta upgrades are bought. Earlier results from its obsolete AP-node policy are not a valid baseline.

| Scenario | Regular tree completion, excluding prestige actions |
|---|---:|
| Previous balance, prestige at 10 purple | 6.43 hours |
| Previous balance, no prestige | 4.71 hours |
| Revised balance, prestige at 10 purple | 4.63 hours |
| Revised balance, prestige at 3 purple | 4.64 hours |
| Revised balance, prestige at 25 purple | 7.64 hours |
| Revised balance, slower collection and longer travel | 8.04 hours |
| Revised balance, 0.5-second simulation steps | 4.60 hours |
| Revised balance, no prestige | Still missing the last two Ultimate Count ranks after 200 hours |

In that old model run, the first fleet preview appeared at about 1.6 minutes and Cosmic Clusters at 3.8 minutes. Thrusters were bought at about 58 minutes, the first expansion at 62 minutes, and Quantum Cargo at 178 minutes. The real player finished the game before the model's first expansion, demonstrating that these timestamps are not suitable pacing targets.

The bot's default run uses 34 resets, many very short near the end. This is a policy artifact worth checking in playtests: human purchase priorities and reset animation/menu time can change that result substantially. The fine-step check changes reset ordering/count but keeps regular completion close. The estimates intentionally do not claim full ability-tree completion; late ability prices remain a separate balance concern.

Run the same scenarios against the current prices from the game directory after building the game (these will not reproduce the historical table):

```sh
dotnet run --project Simulation -- --data Content/Data --hours 24 --output Simulation/results/final
dotnet run --project Simulation -- --data Content/Data --hours 24 --prestige 3 --output Simulation/results/final-prestige3
dotnet run --project Simulation -- --data Content/Data --hours 12 --prestige 25 --output Simulation/results/final-prestige25
dotnet run --project Simulation -- --data Content/Data --hours 24 --efficiency 0.35 --distance 300 --output Simulation/results/final-slow
dotnet run --project Simulation -- --data Content/Data --hours 8 --step 0.5 --output Simulation/results/final-fine
dotnet run --project Simulation -- --data Content/Data --hours 200 --no-prestige --output Simulation/results/final-no-prestige
```

In-game follow-up: check early preview visibility and tooltip space, the feel of saving for Thrusters, the acceleration after buying permanent value, and whether late fleet abilities remain satisfying once unlocked. The simulator omits their spatial effects, including warp, return gates and chain collection.

## Normal Gem Value prices

The three normal Gem Value nodes retain their entry prices and now multiply cost by 10 per rank to slow repeat purchases and income growth. Bonuses and prerequisites are unchanged.

| Node | Rank 1 | Rank 2 | Rank 3 | Rank 4 | Rank 5 |
|---|---:|---:|---:|---:|---:|
| GV1 | 150 | 1,500 | 15,000 | 150,000 | 1,500,000 |
| GV2 | 5,000 | 50,000 | 500,000 | 5,000,000 | 50,000,000 |
| GV3 | 500 | 5,000 | 50,000 | 500,000 | 5,000,000 |

Prices are red gems. These curves have been validated structurally; their effect on completion time still needs live play calibration.

## Ship Systems (2026-10-05)

Abilities are now **Ship Systems**, bought with **power cells** (the HUD point shop, formerly ability points) and unlocked by **Auxiliary Power** (`SSU1`), a free reward of talent tier 3. Cells, their price curve and every system talent now reset when the core is extracted, so each run is a fresh build.

The three sprawling trees (148 nodes, 158 levels) were compressed into one fixed tab per system (46 nodes, 96 levels), laid out in `ShipSystems.cs`: a core talent that brings the system online, three columns that each chain down through a mechanic to a five-cell capstone, and tiers that need 1/4/7/10/14/19 cells spent above them in the same system. Repeated single-level nodes were merged into three-rank nodes whose ranks add up to the stat's old maximum, so a fully learned system matches the old fully upgraded one; only Arc Reach and Rapid Discharge (Storm Drones range and interval) were dropped. Ability Slot nodes are gone: online systems fill up to three HUD slots automatically.

**Not balanced yet.** Rank values, the 2/5-cell mechanic and capstone prices, the tier requirements and the cell price curve (`AbilityPointProgression`) are first guesses for the planned balance pass. A full system costs 46–49 cells, so the per-run cell budget decides how many capstones a run can reach.

### Core Drill (2026-10-05)

A fourth system, unbalanced like the rest. Its pod curves from the homebase around the planet and drills on the far side, away from the weapon lane. Base: 1.5 gems/s for 4 s every 8 s, two quality layers deeper than the cannon (Genesis Pulse: 5 gems every 5 s at cannon quality). `Tests/CoreDrillChecks.cs` keeps the trade-off: the drill must knock loose fewer gems per second than Genesis Pulse, both unlearned and fully learned (about 0.75 vs 1, and 35 vs 125 gems/s), while every drilled gem comes from deeper layers. Paths: Fault Lines → Tectonic Rupture (cracks leak gems, then burst all around the planet), Pressure Build → Core Tap (depth ramps while drilling, then a geyser of core gems four layers deeper at 3× value), Seismic Resonance → Hollow World (weapon hits mine deeper while it drills; every finished drill adds 3% to all planet hits for the run, up to 45%). With four systems the HUD now equips up to four.

## Prestige talent overhaul (2026-10-05)

The prestige tree was rebuilt around weapons and systems that set each other off, inspired by The Gnorp Apologue's talents (cross-unit triggers such as "gatling bullets can spawn rockets", talents that do several things at once). Every talent still costs one point, the tier gates (0/3/5/10/16 earlier points) and the free Expand Space per tier are unchanged. 27 talents:

| Tier | Talents |
|---|---|
| 1 Directives | Command Center, Auxiliary Power, Shipyard, Deep-Core Munitions, Overloaded Holds, **Thermite Rounds** |
| 2 Infrastructure | Deep Space Signals, Cargo Catapult, Matter Compression, Quantum Touch, **Lightning Rod** |
| 3 Reactions | **Beam Riders**, **Magma Detonation**, **Echo Protocol**, **Armed Escorts**, **Gravity Mastery**, Combo Supernova |
| 4 Convergence | Project Constellation, **Main Battery Relay**, **Drone Gunships**, **Kamikaze Drones**, **Command Nexus** |
| 5 Transcendence | **Shard Reactor**, **Signal Resonance**, **Planetary Overload**, Singularity Collapse, Weaponized Compression |

New or reworked (bold): Thermite Rounds (cannon hits leave molten craters; laser scars burn twice as long), Lightning Rod (cannon hits add pulses to the anchored harpoon; faster harpoon reload), Beam Riders (laser beams launch rockets that use every rocket upgrade), Magma Detonation (rockets and the Railgun burst scars and craters), Echo Protocol (replaces both multicast talents: 25% double cast, every system activation fires a cannon volley), Gravity Mastery (Mobile Singularity + Event Horizon), Main Battery Relay (the Railgun makes every weapon fire), Drone Gunships (drones fire cannon shells), Armed Escorts (fleet deliveries fire one cannon shell per fitted module: the Shipyard feeds the arsenal), Command Nexus (now includes Command Chain, no global cooldown), Shard Reactor (+20% weapon damage per unspent Core Shard; collecting a shard fires every weapon), Signal Resonance (+1% weapon gems per signal, deeper every 25), Planetary Overload (every 500 weapon gems: a quake ring and every weapon fires, at most every 8 s). Shipyard and Deep Space Signals are back in the tree; they had dropped out of the tiers and could not be bought.

Retired from the tree (definitions kept as legacy, unbuyable): Target Painter, Jackpot Haul, Fleet Requisition, Combined Arms, Resonance Cascade, Quantum Entanglement, Multicast Protocol, Multicast Mastery, Command Chain, Event Horizon. Presets and the simulator now only buy talents in the tree.

**Kamikaze Drones** (added later, Convergence) swaps the Drone Swarm ship system for the **Kamikaze Wing**, in the same tab slot: bomber drones (3, 12 s base cooldown) dive into the planet, each detonating for 12× the strongest weapon's fire power, one quality layer deeper. Blasts count as rocket hits (Incendiary Warheads, Magma Detonation), Drone Gunships fires a shell per launch, and drone count and drone cooldown signals apply. Its tree mirrors Core Drill's shape and 49-cell cost: Wing Size, Shaped Warheads and Rapid Rearm; Cluster Bombs (bomblets hop across the surface at 30% each), Volatile Payload (20% critical blasts at 3×) and Second Sortie (25% chance a blast launches another bomber); ranks for bomblet count, critical chance and power, sortie chance, depth and dive speed; and the capstones Firestorm (every blast leaves a molten crater), Doomsday Drone (the wing's last bomber hits 8× and quakes the planet) and Hive Mind (each blast takes 1 s off the other systems' cooldowns). Values are first guesses; a maxed wing is very strong.

Two new Core Shard upgrades build on the talents: **Incendiary Warheads** (rockets leave molten craters) and **Tesla Coil** (every harpoon pulse arcs to every molten scar and crater). Example builds: *Barrage* (Quad Lasers, Rocket Swarm, Beam Riders, Project Constellation, Main Battery Relay); *Firestorm* (Thermite Rounds, Gatling Cannon, Incendiary Warheads, Magma Detonation); *Storm* (Lightning Rod, Gatling Cannon or Drone Gunships, Tesla Coil, Thermite Rounds); *Systems* (Auxiliary Power, Echo Protocol, Drone Gunships, Core Drill Seismic Resonance); *Hoarder* (Shard Reactor holding Core Shards instead of spending them). All values are first guesses for the balance pass; the simulator does not model these effects.


## Mothership Protocol (2026-11-04)

Replaces Jackpot as a tier 6 capstone. It is a playstyle talent: presets and autoplay never buy it, and Lone Operator rules it out because it docks the fleet there would be to combine. Each fleet type flies as one carrier (the type's hull drawn 3× size, 0.5× speed) and three shuttles per purchased ship. Shuttles fly at ship speed, burn no fuel and hold a third of a ship's load; the carrier holds a full ship's load per shuttle, so cargo modules and every other capacity bonus grow both. A carrier flies its type's usual route, holds station while there is about a gem per shuttle in reach (20 s at most), and heads home when its hold fills or its trip reaches 60 s. Only carriers deliver. Cargo Catapult queues 400 slugs instead of 40 and fires every 0.1 s instead of 0.25 s, so a whole hold's salvo is not lost.

The leash is the larger of 260 and 1.5 s of carrier flight. A fixed leash failed badly: by the late game the field is two to three times wider and shuttles fly past 1,000 units a second, so carriers stripped a tiny patch and waited. Shuttles also unload part-filled once their patch is empty, since a late shuttle's hold (400+ gems) is far more than a patch gives it.

Three shuttles stand in for one ship, which keeps modules from multiplying. A shuttle's module trip lasts the carrier's whole cycle, or small loads would fire Final Sweep, Supernova and Event Horizon three times as often per gem; travel charges (Thunder God, Arc Emitter) gain a third as much per distance; World Eater is the carrier's alone, as a black hole per shuttle swallowed the field. Effects that fire on delivery (Armed Escorts, Rocket Rack, Laser Uplink, Detonator Charge) fire once per carrier delivery, which is the talent's real cost.

Measured live, 3 minutes of play at steady state with Auto Refuel, on a full 100K gem field (the talent's best case: fleets are limited by travel, not by gem supply). Values are first guesses; `ShuttlesPerShip`, `CarrierSpeedMultiplier` and `ShuttleLeashCarrierSeconds` are the levers.

| Preset | Ships | Income/min without | With | Ratio | Cargo Catapult damage |
|---|---|---|---|---|---|
| Developing fleet | 13 | 1.29B | 4.20B | 3.3× | 1.6× |
| Mid game: logistics | 26 | 9.04T | 15.5T | 1.7× | 2.0× |
| Late game: fleet | 60 | 186T | 454T | 2.4× | 1.9× |
| Late game: fleet, no modules | 60 | 184T | 477T | 2.6× | 2.0× |

The simulator does not model this talent.


## Core fractures replace run objectives (2026-10-05)

Weapons now deal **damage**: a hit's damage is what its fire power, shot count and yield bonuses used to make in gems, and each point knocks one gem loose while the field has room. Weapons keep firing at a full field (the Railgun and harpoon no longer hold their shots, the laser no longer stalls); the damage still counts, it just spills no gems. Run objectives are gone. Core Shards come from **core fractures** instead: when the damage dealt over the last minute reaches `CoreFracture.Threshold(n) = 1K × 4^n`, the planet shakes, swallows every loose gem, erupts with twice as many (at least five seconds of the damage that caused it) two layers below the strongest weapon, keeps a crack for the rest of the run, and releases a Core Shard to click (it flies home on its own after 12 s). Weapons, ships and ship systems freeze from the first tremor until the shard is out, and the eruption's shockwave blows the fleet out to the screen edges. The player is never shown the damage or the thresholds, so each fracture is a surprise. Each fracture also swells the planet by 7% (up to eight fractures, +56%): ships, weapons, debris and clicks use the new size at the eruption, the sprite balloons out to it, and gems left inside are pushed to the edge of the debris ring. Fractures and shards reset at extraction.

Measured live (capture presets, damage over a full minute): First upgrades 645/min, First prestige 1.2K, Developing fleet 12K, Mid game 90K–155K, Late game: fleet 128K, Late game: production 1.0M, Uber endgame 7.6M. The ×4 curve therefore pays about 2 shards by the developing fleet, 4 in mid game, 5 at the late-game snapshot and 6 once a run passes 1.02M (what the six objectives paid), and 7 at the extreme endgame, so no run affords all nine Core Shard upgrades. Builds that favor the fleet over weapons earn fewer shards; Shard Reactor (holding shards) and weapon talents earn more.

## Prestige loops (2026-10-09)

Prestige points come from sustained gem income on a lifetime ladder (`PrestigeProgression`). Pacing is now tuned with **autoplay playthroughs**: the capture tool's stand-in player (`Capture/Autoplay.cs`, scene key `autoplay`) plays the real game from a fresh save. It clicks about 3 times a second (Core Shards, the planet while the cannon is manual, gem clusters otherwise), fires fleet commands, shops every 10 s (Core Shard upgrades, then the cheapest affordable upgrade or power cell, then system talents), extracts after 5 minutes without a new point (runs of at least 15 minutes), and learns talents in the highest open tier. Five game hours take about 20 minutes at `time_scale` 60 with `benchmark: true`. Price-only models and the simulator missed clicking, Midas Touch and commands, and underestimated a real first run about 20×.

Before this tuning a first run earned 10 points in 23 minutes: income went from 4K/min at 5 minutes to 350K at 15 minutes, and talents barely raised it, so later loops added nothing. Changes:

- **Passive income removed for now**: the Gem Synthesizer, Synth Overclock and Tap Dynamo nodes are gone from the tree (their definitions stay; passive signals drop out at zero passive income).
- **Price inflation** (`PriceInflation`): every price above 20K is multiplied by price / 20K, at most ×300. It is baked into `upgrades_buttons.json` and applied to power cells and signal scans, so a run levels off (about 300K/min after 15 minutes in a first run).
- **Gem Lore**: a free reward in every talent tier. Each talent learned in the tier multiplies gem value by ×1.25, ×1.3, ×1.35, ×2, ×2 and ×2.2 (tiers 1–6), from the first extraction on. Gem value grows slowly at first and steeply later, and every point spent makes the next loop a little richer. Values are whole numbers, so the roll rounds the multiplied value at random in proportion.
- **Ladder** 100K × 1.6^n gems/min, with each step 2.5% steeper than the last (`GrowthSteepening`).
- **Core fractures** also steepen: ×4 per fracture, each step 25% more (1K, 4K, 20K, 125K, 977K, 9.5M).
- **Midas Touch** ×2 instead of ×3.

Final playthrough (5 hours, autoplay as above):

| Run | Start | Points | Total | Peak income | Gem Lore |
|---:|---:|---|---:|---:|---:|
| 1 | 0:00 | 2 (14, 17 min) | 2 | 257K | ×1 |
| 2 | 0:22 | 2 | 4 | 531K | ×2 |
| 3–6 | 0:37 | 1, 1, 1, 2 | 9 | 12.7M | ×6 |
| 7–11 | 1:37 | 1 each | 14 | 405M | ×118 |
| 12 | 2:53 | 2 | 16 | 1.5B | ×237 |
| 13–20 | 3:10 | 1 each (later in each run) | 24 | 3.3T | ×161K |

Tier 6 (20 points) arrives at about 4 hours 10 minutes. Since this playthrough the system unlocks moved down a tier, one per tier from tier 2 (Command Center at 3 points, Auxiliary Power at 5, Shipyard at 10, Deep Space Signals at 16), so the first extraction adds no new system; by the table that puts the Shipyard near 1:50 and signals near 3:10, not yet measured with a playthrough. Core Shards per run go 2 → 3 → 4. Earlier tries: tier-sized multipliers (×2 per tier and up) made each new tier a burst and the gaps between them walls; per-talent factors of ×2.5–3 in tiers 5–6 sped the late game up to 2–3 points a loop. Retune with `FirstThreshold`/`ThresholdGrowth`/`GrowthSteepening`, `CoreExtraction.GemLore` and `CoreFracture.GrowthSteepening`, and check with a playthrough.

### First-run Core Shard picks (2026-10-09)

Autoplay from a fresh save (settings as above, one playthrough per plan, 75 game minutes), with its new `shards` option fixing which shard upgrades it buys. The weapon shard upgrades now wait for Expand Space 1, so a first run picks from Midas Touch, Trigger Finger, Golden Holds, Emergency Autopilot, Gatling Cannon and Critical Cascade.

| Shard plan | 1st point | 3rd point | 3 points banked | Idle |
|---|---:|---:|---:|---:|
| Midas Touch + Trigger Finger | 15:24 | 19:21 | 24:21 | 22% |
| same, Rocket Swarm in run 2 | 13:39 | 17:22 | 22:22 | 25% |
| Gatling + Critical Cascade | 22:03 | 26:24 | 33:08 | 37% |
| Midas Touch + Golden Holds (default) | 16:59 | 27:46 | 39:14 | 26% |
| Golden Holds + Emergency Autopilot | 32:35 | not in 75 min | - | 32% |
| none | 33:57 | 73:31 | - | 32% |

"Idle" is the share of shopping rounds (every 10 s) with nothing affordable, until 3 points were banked. It comes in short waits: almost all under 30 s, the longest about a minute (saving 80K-120K for Long Reach or Unlock Seeker on about 60-100K/min). Every run starts with 20-30 s of nothing affordable while the first gems come in. The two identical first runs differ by about 10%. The fleet picks did no better than none: autoplay collects mostly by hand, so delivery value and refuelling barely count, while Midas Touch doubles every hand pickup. Autoplay clicks 3 times a second all run, which flatters the click picks. Since then Emergency Autopilot is a 10K gem upgrade and Golden Holds follows Seeker Delivery Value (first reached 36-52 minutes in, in run 2 or 3), so neither is a first-run shard pick.

## Weapon archetypes and baselines (2026-10-10)

A new weapon used to arrive at 5% or less of the cannon a player had by then, and fully upgraded the starter cannon out-damaged every weapon but the Railgun. Each weapon now scales its damage on top of fire power (which still sets gem quality), so it shows its character the moment it is bought (`MainShipWeapons`):

- **Laser**: a big stream of plain gems. `LaserGemsPerSecond` 8 (was 0.6, then 0.9), and each fire power above 1 adds half the base stream (`LaserPowerDamage`), so the stream stays big while colors improve slowly. It hits 20 times a second per beam (`LaserHitsPerSecond`), never more than a point per hit. Magma Scars deal the beam's damage again (`MagmaShare` 1).
- **Arc Harpoon**: each pulse deals 16 fire powers (`HarpoonPulseDamage`).
- **Rocket Pods**: 3 rockets of fire power 5 (were 2 of 3), each dealing 12 fire powers (`RocketPayload`).
- **Railgun**: `RailgunPayload` 25 (was 6): about 1,100 gems of fire power 15 per shot at unlock.
- Every non-starter weapon upgrade costs 4x more (unlock prices unchanged). It made no measurable difference to pacing, because from the second run on every weapon unlocks within minutes.

Damage per minute in the live game at unlock (beside the cannon a player has then) and fully upgraded with no prestige and no Core Shards:

| Weapon | At unlock | Cannon then | Fully upgraded |
|---|---:|---:|---:|
| Plasma Repeater (cannon) | | | 9.5K |
| Mining Laser (+ scars) | 480 | 1,078 | 17K |
| Arc Harpoon (+ Conductor Round) | 1,024 | 2,680 | 26K (+17K) |
| Rocket Pods | 1,080 | 2,680 | 27K |
| Railgun (+ Tectonic Shockwave) | 3,375 | 7,304 | 47K |

Before, fully upgraded: cannon 9.75K, laser 1.8K, harpoon 2.8K, rockets 1.8K, railgun 9.5K.

Autoplay, 5 hours, settings as in "Prestige loops": 3 points at 0:16, 10 at 0:43, 16 at 1:25, 20 at 2:11, 24 at 3:26, 25 at 3:54, then no new points (runs 17-20 earn 0 at 9T/min and Gem Lore x710K). That is about twice as fast as the tuned curve above, and it reaches the late wall (each talent's Gem Lore, x2-2.2, falls behind a ladder step of about x3) around 4 hours instead of past 5. Short plans from a fresh save: click shards 3rd point 16:16 (was 19:21), no shards 59:57 (was 73:31). Idle shopping rounds 19-28%, none over a minute.

Ladder retuned for the stronger weapons (2026-10-10, not yet checked with a playthrough): `FirstThreshold` 150K, `ThresholdGrowth` 1.8, `GrowthSteepening` 1.01, and a new `MaxThresholdStep` 2.2 (equal to the best Gem Lore factor) that stops the steps steepening, so a late talent always keeps up with the next point. A model fitted to the playthrough above (income about 7-12M x Gem Lore from run 3 on, talents learned highest tier first) predicts 2, 3 and 4 points in the first three runs, then one per run with no empty runs through 5 hours.

## Belt Network; Cargo Catapult moves to tier 5 (2026-11-09)

**Belt Network** (`BNW1`, tier 1) doubles how many Tractor Belt intakes run at once: two, or four with Branch Line. It sits last in tier 1, so autoplay (which learns a tier left to right and never right-clicks) reaches it last. **Cargo Catapult** moved to tier 5 (16 earlier points), since a slug per 250 deliveries was far stronger than the other first-tier seeds. Presets now take Tractor Tails as their third tier-1 point (Belt Network last) and Cargo Catapult second in tier 5, after Executioner. Not yet checked with a playthrough.
