# Wispfall

A third-person MonoGame bullet heaven prototype. Survive six 15-second waves in an endless meadow. Your mage fires piercing spirals automatically. Jump over the swarm, aim at the red champions and release a nova when the crowd closes in.

## Run

Use the .NET 10 SDK and a desktop OpenGL 4.3 or newer driver on Linux or Windows. Run from this directory.

```sh
dotnet run -c Release
```

The game starts in 3D. Press **V** to switch between third-person and overhead views without restarting. Use `dotnet run -c Release -- --2d` to start overhead.

The game prints the OpenGL version and renderer at startup. MonoGame DesktopGL 3.8.5 manages the window, fixed 60 Hz simulation clock, input, audio and HUD. The project loads OpenGL entry points through the SDL2 library bundled with DesktopGL. It compiles the GLSL files at startup. No MonoGame fork, content build or separate shader compiler is needed.

## Play

| Control | Third person | Overhead |
| --- | --- | --- |
| WASD or arrows | Move relative to the camera | Move relative to the screen |
| Mouse / wheel | Orbit the mage / change camera distance | Move the pointer |
| Hold left mouse | Focus three streams straight ahead along the ground | Aim three streams at the pointer |
| Space | Jump, then press again in the air to double jump | Release a nova |
| Shift | Release a nova when charged | — |
| Hold Tab | View the whole field, with a cyan arrow pointing forward | View the whole field |
| V | Switch to overhead | Switch to third person |
| 1 / 2 / 3 | Damage, speed or healing at level-up | Same |
| P / R | Pause and release the mouse / restart | Same |
| M / Esc | Toggle sound / quit | Same |

Mouse look uses SDL relative motion while playing in 3D. The mouse is released on pause, at upgrade selection and when the window loses focus. The higher you jump, the taller the enemies you can clear. The cyan circle marks your position on the ground during jumps.

## The 3D arena

[Arena.cs](Arena.cs) renders an original low-poly landscape, mage and enemy meshes with a perspective camera and a depth buffer. [Models.cs](Models.cs) builds the geometry at startup. [world.vert](Shaders/world.vert) animates the mage, wings and death fragments, places the meshes on the rolling terrain, and renders glowing shot trails in world space.

Both views share the same ground-plane simulation. Enemies and projectiles follow the terrain. The compute shader compares the mage's jump height with enemy height before counting a contact. The scenery is decorative and has no collision. The camera pitch changes the view while the horizontal facing direction controls focused fire.

## Stress presets

Press **F1–F10** to restart at a different load. Use `dotnet run -c Release -- --preset 6` to jump straight to a million enemies. `--heavy` still selects F2. **`--max` now selects F10**. Use `--preset 3` for the previous maximum.

| Key | Enemy slots | Active shots | Firing positions | Shader storage |
| --- | ---: | ---: | ---: | ---: |
| F1 | 16,384 | 1,200 | 1 | 3.3 MiB |
| F2 | 65,536 | 9,000 | 1 | 4.5 MiB |
| F3 | 131,072 | 33,600 | 1 | 6.3 MiB |
| F4 | 262,144 | 65,536 | 2 | 19.0 MiB |
| F5 | 524,288 | 131,072 | 4 | 29.5 MiB |
| F6 | 1,048,576 | 262,144 | 8 | 40.0 MiB |
| F7 | 2,097,152 | 524,288 | 16 | 70.8 MiB |
| F8 | 4,194,304 | 1,048,576 | 32 | 131.0 MiB |
| F9 | 8,388,608 | 2,097,152 | 64 | 244.8 MiB |
| F10 | 8,388,608 | 8,388,608 | 256 | 388.8 MiB |

F1–F3 fill the projectile pool over five seconds. F4–F10 start at full load with staggered shot ages. Supporting casters fire around the player in a spiral across the larger field. Your mage controls the central volley. Each projectile has its own position, velocity and collision entry.

The bottom left shows living enemies, active shots and rendered FPS. Counts cover the entire simulation. Defeated enemies spend 0.3 seconds in a death animation before their slots respawn. The top right counts kills. Hold **Tab** to see the entire field. On F4–F10 the map shows enemy density in violet and pink, and shots in amber.

Start at a lower preset and step up while watching FPS. The highest settings are stress tests. F4–F10 run at most one 1/60-second simulation step per frame, so gameplay slows if the GPU falls behind. Storage estimates exclude textures, framebuffers and driver overhead. Each entity uses 16 bytes, so F10 fills two 128 MiB entity buffers. The game checks the driver's storage block limit at startup.

## Compute and rendering

1. [Loadout.cs](Loadout.cs) sets the counts and grid size. [Swarm.cs](Swarm.cs) allocates shader storage buffers. Workgroups are dispatched in two dimensions so a pool can reach 65,536 groups of 128 invocations.
2. [shots.comp](Shaders/shots.comp) moves one projectile per invocation and builds an atomic linked list per 32-unit cell. New volleys recycle the oldest shots.
3. [horde.comp](Shaders/horde.comp) moves one enemy per invocation. It samples last tick's crowd grid for soft separation and checks the projectile lists intersecting the enemy's hit circle. Each crowd cell keeps one representative, so separation is approximate. Crowded projectile cells can still cost more.
4. [project.comp](Shaders/project.comp) collects visible entity IDs and writes two indirect draw commands. The 3D renderer uses the camera heading to restrict the visible area, then draws instanced enemies and projectiles. The overhead view uses [swarm.vert](Shaders/swarm.vert) for sprites. At map scale on the larger presets the same compute pass bins every live enemy and projectile into screen pixels for [map.frag](Shaders/map.frag).
5. Storage and command barriers make writes visible between passes. Only three 32-bit counters return to C# in normal play. Fenced snapshots keep the CPU from waiting for the current tick. The HUD and damage response can lag by a few ticks.

[Gl.cs](Gl.cs) contains the native bindings. [Shaders/common.glsl](Shaders/common.glsl) defines the buffer layouts.

## Verify

```sh
dotnet run -c Release -- --smoke --max --capture
```

Use `--preset N` in place of `--max` to check a particular preset. The test replays movement, aiming, pause, nova and zoom through the game loop. In 3D it also exercises the camera, jumping and live view switching. Add `--2d` to run the original overhead test. F1–F3 run for 368 ticks to fill and recycle the shot pool. The prefilled F4–F10 run for 26 ticks. The test checks GL errors, indirect draw counts and projectile kills, then downloads both entity buffers once to check enemy counts, finite positions and every projectile's speed. For F4–F10 it also sums both map layers and compares them with the entity buffers. A failed check exits with an error. Omit `--capture` to skip PNG frames in `artifacts/`. The smoke test advances one tick per frame with vsync disabled, so use normal play to measure gameplay FPS.

On Linux with Mesa, the same test can run offscreen with software OpenGL.

```sh
SDL_VIDEODRIVER=offscreen EGL_PLATFORM=surfaceless LIBGL_ALWAYS_SOFTWARE=1 ALSOFT_DRIVERS=null \
  dotnet run -c Release -- --smoke --max --capture
```
