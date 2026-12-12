# LabGame

A co-op roguelite for one to four heroes: three acts of rooms, a reward after each, portals
to pick the next room, shops, bosses with legendary rewards, and builds made of support gems
socketed into abilities, relics and small upgrades. Fight through moonlit ruins with four miniature heroes.

Commands run from this folder (`Games/LabGame`).

| Folder | What |
|---|---|
| `Sim/` | The simulation (rules, content, bots, `ISession`); no MonoGame. Its tests are `Tests/`. |
| `Client/`, `GameMain.cs` | This client: rendering, input, HUD and every screen. Talks to the game only through `ISession`. |
| `Net/`, `Server/` | Relay transport and the WebSocket relay (`Server/README.md`). |
| `Online/` | Online sessions over the relay: host and client (`Online/IOnlineSession.cs`). |
| `web/` | The browser build (MonoGame WebGL2). |

## Play (desktop)

```sh
dotnet build LabGame.csproj
dotnet bin/Debug/net10.0/LabGame.dll                 # or: dotnet run --project LabGame.csproj
```

Main menu: type your name, then **Play solo**, **Host game** or **Join game**. Solo opens the
lobby, where you pick a hero (the panel shows the full kit and the legendaries), add up to
three bot companions and start. The first run opens a short "how to play" card (shown once;
**Controls** on the main menu and in the pause menu shows it again). Default keys in a run:

| Input | Does |
|---|---|
| WASD | Move |
| Mouse | Aim |
| Hold LMB | Basic attack (never fires when the press starts over the HUD or a panel) |
| 1-5 | Hold to aim the ability (lane, circle or target ring with range), release or LMB to cast, RMB cancels. Settings has "cast on key press" |
| Tab | Build screen: drag or click gems into sockets (fitting sockets light up), right-click a socketed gem to take it out, "+1" merges two equal gems |
| R | Reward picker (opens by itself after a room) |
| B | Shop (in shop rooms) |
| Esc | Menu: pauses solo games (resume, settings, controls, restart, quit); online games keep running |
| Mouse wheel | Zoom: 2400 to 4000 world units across (default 2800; also in Settings as "View width") |

Every key above can be rebound in **Settings**: click a binding, then press a key or mouse
button (Esc cancels). A key already in use swaps with the old one, and the message line says
so; Esc always opens the menu, so it cannot be given to anything else. **Reset controls**
restores the defaults. The HUD key labels, tooltips, panel captions and the controls card all
show the current bindings.

After a room, every living hero steps into one of the four portals; each portal's label shows
the encounter, the reward type and elite affixes. A downed hero comes back after a few
seconds while lives last; with no lives left it stands up when the room is cleared.

A ready ability can interrupt a basic attack. Cast up to 150 ms before a cooldown or dash
ends to queue the next ability. The latest queued cast wins. The game checks the target
again when the cast starts. A brief pulse on the ability icon means it's ready.

**Settings** saves your preferences locally (in localStorage on the web). You can turn
off **Screen shake** and **Bloom and colour grading** independently. With bloom off,
spell trails, impact effects and warning outlines still draw. Use **View width** to get
closer to the action or see more of the room. A saved width takes precedence over the
new default of 2800.

Launch options (`--help` lists them all):

```sh
dotnet bin/Debug/net10.0/LabGame.dll --start lobby
dotnet bin/Debug/net10.0/LabGame.dll --start run --hero mage --players 4 --seed 7   # straight into a run with 3 bots
dotnet bin/Debug/net10.0/LabGame.dll --start run --bot                               # watch a bot play
```

Hero keys: `vanguard`, `marksman`, `mage`, `support`.

## Playing together (online)

Online games go through the relay in `Server/`. The host's game runs the simulation; the
others join with the room code shown in the lobby.

**Locally, two desktop windows:**

```sh
export DOTNET_ROOT=~/.local/share/dotnet-wasm PATH=~/.local/share/dotnet-wasm:$PATH   # the relay needs the private SDK
dotnet run --project Server/LabGame.Relay.csproj -- --port 8080      # terminal 1: the relay
dotnet bin/Debug/net10.0/LabGame.dll                                 # terminal 2: Host game
dotnet bin/Debug/net10.0/LabGame.dll                                 # terminal 3: Join game, type the code
```

The host's lobby shows the room code in large letters with a **Copy** button. On the join
screen, type it or paste it with Ctrl+V (case and dashes do not matter). When everyone is
ready the run starts. Shortcuts: `--host` hosts at once, `--join CODE` joins at once.

**In the browser:** publish and serve the browser build as below (on a port other than the
relay's), open <http://localhost:8000>, and use Host game or Join game the same way; or open
`http://localhost:8000/?join=CODE` to join straight away. Browsers and desktops play together.

**Which relay:** in this order, `--relay <url>` (in the browser `?relay=<url>` in the page
address), then a deploy-time setting (desktop: the `LABGAME_RELAY` environment variable;
browser: `relayUrl` in `web/wwwroot/index.html`), then `ws://localhost:8080/ws`. The host and
join screens show the relay in use at the bottom. Builds must match: `RelayConfig.GameVersion`
in `Client/Session/RelayConfig.cs` is sent to the relay, and a mismatch refuses the join.

Online differences: nothing pauses (Esc opens the menu over the running game), there is no
restart, and leaving disposes the session (a host leaving ends the game for everyone; the
others see why). If the host goes quiet a client shows "Connection trouble" over the frozen
game and gives up after 15 s. A host that loses the relay keeps playing alone and sees why for
a few seconds. Joining fails with a clear reason for a wrong code, a full room, a run already
started, an unreachable relay or a version mismatch.

## Automated runs and captures

Two automated modes render offscreen at `--size` (default 1920x1080), open only a small
window, never touch the settings file (unless `--settings-dir <dir>` gives them one, for
testing bindings), skip the first-run card, and exit by themselves.

**Scripted frames** (deterministic, each frame advances exactly 1/60 s):

```sh
dotnet bin/Debug/net10.0/LabGame.dll --screenshot screenshots/shot.png --frames 300 --input my-input.txt --size 1280x720
```

The default input walks a loop and taps LMB and 1-5; the `--input` format is in
`Client/Automation/InputScript.cs` (keys, LMB, RMB, MMB). For example, a script that opens
Settings and rebinds two keys, saving into a test folder:

```sh
dotnet bin/Debug/net10.0/LabGame.dll --start menu --frames 200 --input rebind.txt --settings-dir /tmp/lg-settings \
  --screenshot shots/rebind.png
```

**Captures**: bots play (the local hero too) and the simulation fast-forwards until a state is
reached, then the view settles, a panel or tooltip opens and the frame is saved. Several
captures run in order in one session; `--timeout <game minutes>` (default 40) ends a run that
misses one with exit code 1.

```sh
dotnet bin/Debug/net10.0/LabGame.dll --seed 11 --players 4 --hero vanguard,marksman,mage,support \
  --capture lobby=shots/lobby.png --capture combat:6=shots/combat.png \
  --capture reward:1+rewards@reward:1=shots/reward-hover.png --capture doors+build=shots/build.png \
  --capture shop=shots/shop.png --capture boss:8=shots/boss.png --capture legendary+rewards=shots/legendary.png
dotnet bin/Debug/net10.0/LabGame.dll --size 1280x720 --hero mage --capture combat:4@aim:3=shots/aim.png \
  --capture down=shots/down.png --capture defeat=shots/defeat.png
dotnet bin/Debug/net10.0/LabGame.dll --capture menu+settings=shots/settings.png --capture menu+help=shots/help.png
dotnet bin/Debug/net10.0/LabGame.dll --seed 11 --players 4 --capture doors:2=shots/doors.png --capture reward:2+rewards=shots/doors-reward.png
```

A spec is `<until>[:param][+panel][@anchor]=<file.png>`:

| Part | Values |
|---|---|
| until | `menu` (first capture only), `lobby[:players]`, `entrance`, `combat[:seconds]`, `elite[:s]`, `boss[:s]`, `objective[:s]` (a room with a goal), `reward[:room]`, `legendary`, `doors[:room]` (portals open, from room N), `shop`, `down`, `room:N`, `act:N`, `defeat`, `victory`, `end`; online: `failed`, `ended` |
| panel | `rewards`, `build`, `shop`, `pause`, `settings`, `help` (the controls card; in a run, the first-run version), `join` (menu) |
| anchor | the mouse rests on a UI element, showing its tooltip: `ability:N` (0 = basic attack), `reward:N`, `shop:N`, `gem:N`, `socket:S:I`, `relic:N`, `hero:N`, `lobby.copy`, `menu.play`, `menu.controls`, `settings.bind.<Action>`, `help.close`; or `aim:N` holds ability key N aimed at the nearest enemy (or ally) |

Specs are reached in order, so `--capture act:3=a.png --capture boss:10=b.png` shows the act 3
boss. `--settle <frames>` (default 45) sets the wait between reaching a state and saving. Online
captures (`--host` or `--join CODE`, plus `--relay`) cannot fast-forward: both games run in real
time at 60 frames a second. The host prints `ROOM CODE XXXXX`; `--players 2` keeps its bot in
the lobby until the second player is in; `--name` names the player. For example:

```sh
dotnet bin/Debug/net10.0/LabGame.dll --size 960x540 --relay ws://127.0.0.1:8080/ws --host --name Host --players 2 \
  --hero vanguard --capture lobby:2=shots/host-lobby.png --capture combat:4=shots/host-combat.png --capture room:3=shots/host-later.png
dotnet bin/Debug/net10.0/LabGame.dll --size 960x540 --relay ws://127.0.0.1:8080/ws --join XXXXX --name Guest \
  --hero mage --capture lobby:2=shots/join-lobby.png --capture combat:4=shots/join-combat.png --capture ended=shots/host-left.png
```

**Stress test**: `--stress 3000,1000[,4]` draws a made-up horde through the real renderer:
3000 horde enemies pressing around 1 to 4 heroes who fire 1000 projectiles, a few captains and
elites in the crowd (one winding up a telegraph), a friendly zone, statuses, and a steady
stream of hits and deaths (enemies 1-20000, projectiles 0-20000). It prints CPU time per frame
split into simulation, client update and drawing (with the share spent handing batches to the
graphics driver), managed allocations, and the OpenGL renderer in use (a software renderer
such as llvmpipe makes the driver share large). 600 frames by default; add `--screenshot` to
see it, or `--window` to watch it live with a report every 300 frames. Measure on a Release
build (`dotnet build LabGame.csproj -c Release`, then `bin/Release/...`); Debug is about twice
as slow on the CPU side.

**Horde encounters**: `--encounter <key>` starts the run straight in that encounter: any
real one (`legion`, `fallenbastion`, `wardstone2`, `throneofash`, ...) or a test horde
(`test.horde300`, `test.horde1500`, `test.horde5000`). `--act N` and `--room N` (1-4) set the
scaling and the room's place in the act, `--layout <key>` (`ashfield`, `fen`, `plaza`, ...)
overrides the room. It works with `--start run`, `--frames`, `--capture` and `--host` (the host
and everyone who joins start in that encounter), e.g.
`--encounter fallenbastion --act 3 --room 4 --players 4 --bot --frames 1800 --screenshot h.png`.
Add `--profile` to any game for the same per-frame CPU report (every 300 frames), with the real
simulation's cost in the "sim" column, the atlas fill and a crowd motion line: per 1000
horde-body frames, the moves faster than any enemy runs (jumps: pops or snaps from network
corrections), moves back against the last frame's (jitter) and walkers that did not move
(stutter), measured before the renderer's speed limit for horde bodies smooths them, and the
same for your own hero. Online clients also print the interpolation delay, prediction error
and prediction snaps in the `[online]` status line that automated online runs print every 5 seconds.

## Browser, Debug (about a minute)

Needs the .NET `wasm-tools` workload. The system SDK here lacks it, so use the private SDK
(setup steps in `../UntitledGemGame/web/README.md`):

```sh
export DOTNET_ROOT=~/.local/share/dotnet-wasm PATH=~/.local/share/dotnet-wasm:$PATH
dotnet publish web/LabGame.Web.csproj -c Debug -o web/export -p:SkipWebContent=true
python3 -m http.server 8000 --directory web/export/wwwroot
```

Open <http://localhost:8000>. Debug runs interpreted and slowly; judge speed only on
Release. Drop `-p:SkipWebContent=true` the first time or after changing shaders.
<http://localhost:8000/?stress=3000,1000> runs the stress horde in the browser and logs the
same per-frame CPU split to the browser console every 300 frames (or 10 seconds);
`?zoom=3600` sets the view width. `?encounter=legion&act=3&players=4&bot&profile` starts a
solo run straight in an encounter (also `room`, `layout`, `seed`) with a bot playing and the
same report in the console.

## Browser, Release export

```sh
./export-web.sh
```

Release with ahead-of-time compilation to `web/export/wwwroot`, zipped to
`web/labgame-web.zip`. It takes minutes and several GB of RAM; run it on its own.

## Client structure

- `GameMain.cs`: the MonoGame `Game`; menus (main, settings, join, connecting) or a
  `GameScreen`. `LaunchOptions.cs` parses the command line (and, in the browser, the page address).
- `Client/Session/`: `ClientSession`, the client's handle on one game (an `ISession` plus
  pause, restart, room code, status and end reason). `LocalClientSession` runs the simulation
  in-process with bot companions; `OnlineClientSession` wraps an `IOnlineSession` (host or
  join); `RelayConfig` picks the relay and holds the network version.
- `Client/Screens/GameScreen.cs`: one game from lobby to summary; owns the scene, effects,
  HUD, panels and input. It only sees `ClientSession`, so solo and online share it unchanged.
- `Client/Render/`: `Scene` (snapshots interpolated by id through flat id tables, no
  per-entity dictionaries), `WorldRenderer` (room, zones, units, projectiles, aim indicators;
  culls to the view and orders by a linear counting sort), `SpriteAtlas` + `QuadBatch` (the
  crowd renderer batches miniature sprites, projectile trails, spell lights and particles),
  `Effects` (numbers, flashes, bursts, shake; horde damage merges into rolling totals per patch
  of ground, all capped), `WorldOverlay` (bars, name tags, portal labels; none for horde
  enemies). Looks come from definitions (`UnitLook`), with fallbacks for anything new. With a
  crowd on screen, captains/elites/bosses and, above them, heroes draw over it on a dark
  backing with a coloured ring, the local hero gets a chevron, and hostile telegraphs draw their outline and
  countdown edge above it.
- `Client/Hud/`, `Client/Panels/`: HUD, lobby, reward, build, shop, menus, join screen.
- `Client/Input/`: key bindings and the cast controller (aim, cast, cancel, failure messages).
- `Client/Automation/`: scripted runs, the capture director and the stress session.

## Art and audio

The desktop and browser builds ship the same PNG sheets, key lists, fonts and PCM sounds
from `Content/`. The tools below are only needed when changing the assets.

- `Tools/Art/bake.sh` builds the artwork with a C++20 compiler, OpenMP, Embree 4, libpng
  and Cairo. Run it from the project directory. It replaces the artwork under `Content/Art/`.
- `python3 Tools/Art/sound.py` uses NumPy to regenerate `Content/Audio/`. Each effect is
  a mono 32 kHz, 16-bit WAV. The mixer in `Client/Soundscape.cs` uses one voice per cue,
  positions feedback relative to the local hero and limits repeated hits. **Settings**
  includes a saved **Sound effects** switch.
- `Content/Fonts/` contains Liberation Serif Bold and its license. Smaller text uses
  Roboto from JapeFramework.

### Miniatures, environments and icons

`Tools/Art/miniatures.cpp` constructs meshes and renders orthographic views offline.
Hero sheets have eight directions, an idle pose, four stride poses and a casting pose.
The portraits use the same models. Enemy and summon variants share some base meshes.
The order of `cast.txt` matches the groups of eight directions in `beasts.png`.
Add enemy keys and their model choices to the baker's `beasts` table.

`Tools/Art/engraving.cpp` draws the moonlit citadel, the three act floors and the symbols.
Keep the `Mark` enum and `icons` table in the same order. The baker emits `symbols.txt`
and a nine-column sheet of 128-pixel cells. `Client/Render/Art.cs` resolves keys from
the simulation definitions. Legendary rewards use the symbol of the ability they modify.

### Rendering and performance

`Pawns` draws heroes and large enemies from their sheets. `SpriteAtlas` caches smaller
enemies alongside their ground shadows, silhouettes for hit flashes, projectile shapes
and particle sprites on a single 2048-pixel page. Each horde body takes one quad, plus
a second during a hit flash. Keep per-enemy work inside the batch when adding new looks.

The shape shader handles straight-alpha art and silhouette masks. The quad shader uses
ordinary texture coordinates for the sprite atlas and extra UV ranges for analytical
lights. Keep `SpellLight` in `QuadBatch.cs` in sync with `Content/Shaders/Sprites/quads.fx`.
`ProjectileRenderer.Emission` supplies the palette for projectiles and casts. `Effects`
uses simulation events for impacts, arcs and trails. `ZoneRenderer` places ground
effects and times falling spells against the zone countdown.

`WorldLighting` extracts bright areas at quarter width and height, blurs in two passes
and composites the result with the world in `Content/Shaders/World/radiance.fx`. The HUD
and floating text draw afterwards. Switching off bloom skips all four passes.

`WorldRenderer` reduces friendly trail size as projectile counts rise, and draws hostile
telegraph edges over the crowd. To check a change, run `--stress 3000,1000,4` on desktop
or `?stress=3000,1000,4` in the browser.
