# Web build

The browser build runs on MonoGame's WebGL2 platform (MonoGame 3.8.7-preview.1,
`MonoGame.Framework.Native` + `MonoGame.Runtime.Browser.WebGL2`). It compiles the same
game and JapeFramework sources as the desktop build with `WEB` defined. Desktop stays
on its own MonoGame version and is not affected by anything in this folder.

MonoGame's own notes on the platform: <https://docs.monogame.net/articles/getting_started/web.html>.

## Requirements

- .NET 10 SDK with the `wasm-tools` workload.
- Python 3 (the export script zips the result with it).

On a system where the SDK is owned by the package manager (Arch), the workload cannot be
installed without root. A private SDK works and leaves the system one alone:

```sh
mkdir -p ~/.local/share/dotnet-wasm
curl -fsSL https://builds.dotnet.microsoft.com/dotnet/Sdk/10.0.114/dotnet-sdk-10.0.114-linux-x64.tar.gz \
  | tar -xz -C ~/.local/share/dotnet-wasm
DOTNET_ROOT=~/.local/share/dotnet-wasm ~/.local/share/dotnet-wasm/dotnet workload install wasm-tools
```

`export-web.sh` uses that SDK when the one on `PATH` has no `wasm-tools`. Set
`WEB_DOTNET_ROOT` to point it somewhere else.

## Export

From the game directory:

```sh
./export-web.sh
```

This builds the content, publishes a Release build with ahead-of-time compilation to
`web/export/wwwroot`, and writes `web/beyond-the-belt-web.zip`. It takes five to seven
minutes, because the whole game is compiled to WebAssembly, and its memory use peaked at
7.3 GB when measured. Close games and other heavy programs first.

Extra arguments go to `dotnet publish`. `-p:SkipWebContent=true` reuses the content from
the last build, which is the quick way to rebuild after a code-only change.

## Test locally

The files must be served over HTTP; opening `index.html` from disk does not work.

```sh
python3 -m http.server 8080 --directory web/export/wwwroot
```

Open <http://localhost:8080>. Click the game once so the browser allows audio.

For a quicker, slower-running build while working on code, publish Debug. It skips the
ahead-of-time compile, so it builds in about a minute but runs far below real speed:

```sh
dotnet publish web/UntitledGemGame.Web.csproj -c Debug -o web/export -p:SkipWebContent=true
```

Judge performance only on the Release export.

## Upload to itch.io

Upload `web/beyond-the-belt-web.zip`, set the project's kind to HTML and tick "This file
will be played in the browser". The ZIP has `index.html` at its root and leaves out the
`.br`/`.gz` copies to stay under itch.io's 1,000-file limit. The script stops with an
error if the build grows past that.

For any other static host, upload the contents of `web/export/wwwroot`. All URLs are
relative, so the game also works from a subdirectory.

## How it fits together

| Path | What it is |
| --- | --- |
| `UntitledGemGame.Web.csproj` | The browser project. Compiles `../**/*.cs` with `WEB`. |
| `Program.cs`, `WebBootstrap.cs` | Entry point and the glue to the host page: canvas size, loading messages, saves. |
| `WebFontCreator.cs` | Menu font rasterizer in managed code (FreeType has no browser build). |
| `WebHudRenderScope.cs` | Scales Gum's drawing of the 4K HUD layout to the HUD target. |
| `GpuParticleGlRenderer.cs`, `wwwroot/gpu-particles.js` | The GPU particle draw, made on the game's WebGL2 context from JavaScript. Stands in for `../GpuParticleGlRenderer.cs`. |
| `wwwroot/index.html` | Host page: loading and error panels, `localStorage` saves. |
| `Framework/`, `Shapes/`, `Generators/` | JapeFramework, Apos.Shapes and the upgrade generator built for the browser, apart from the desktop `bin`/`obj`. |
| `ContentBuilder/` | The shared rules in `../ContentBuilder/Builder/Builder.cs`, run for WebGL2 with compression. |
| `ShaderBuilder/` | Compiles `Content/Shaders/**/*.fx` to `.mgfx` with ShadowDusk. Desktop compiles them at run time; a browser cannot. |
| `BuildContent.targets` | Runs both tools into `wwwroot/Content` before the web project builds. |

## What differs from desktop

- The world renders at 1920×1080 instead of 3840×2160 (`RenderQuality`).
- The HUD target follows the canvas: it is twice the size the HUD is shown at, up to
  3840×2160, and is filtered down when shown (`BaseGame.FitHudTarget`). A target of a
  fixed size is stretched to fit the canvas and its text turns soft; one of exactly the
  shown size loses thin lines and icon detail on a small canvas. HUD layout and input keep
  the 4K coordinates, and drawing scales by `BaseGame.HudRenderScale`
  (`HudLayout.RenderTransform`, `WebHudRenderScope`). HUD drawing that follows something
  in the field asks `HudLayout.FromWorld` where it is: the camera answers in pixels of
  the bound target, which is neither the world's size nor the layout's.
- No Steam, capture mode, pop-out upgrade window, sound or sprite labs, or ImGui tools.
- GPU particles run the same simulation and the same two draw shaders as desktop
  (`../GPU_PARTICLES.md`), but the draw call is made by `wwwroot/gpu-particles.js`. They
  need float render targets (`EXT_color_buffer_float`). A browser without them gets no
  particles: `GpuParticleSystem.Supported` is false, the effect is not loaded and every
  pool stays empty, as when the effect fails to load on desktop.
- Bloom is sized from the 1080p scene instead of the window, because the canvas follows
  the page and can change size at any time.
- The canvas has an alpha channel and the page shows through wherever it is not opaque.
  The blur behind the pause menu and the terminal lowers alpha, so `GameMain.Draw`
  always ends by making the canvas opaque (desktop only does this for transparent
  windows).
- Single-threaded: content loads synchronously and the simulation does not use
  `Parallel.For`.
- Progress and settings are kept in the browser's `localStorage` for the hosting origin.
  The game writes its normal files to the in-memory file system and `WebBootstrap` copies
  them out once a second and when the tab is hidden.
- All content under `wwwroot/Content` is downloaded before the game starts.

## Workarounds for the platform preview

MonoGame 3.8.7-preview.1 has five problems the build works around. Check them again
when moving to a newer MonoGame, and remove the workaround if it is fixed.

- **The asset stream ignores the read offset.** `TitleContainer.OpenStream` returns a
  stream whose `Read(buffer, offset, count)` always writes at the start of the buffer.
  Anything that fills a buffer in pieces gets corrupt data: NVorbis fails with "Could not
  load the specified container", and MonoGame's own LZ4 decoder makes `Content.Load` fail
  with "Could not load ... asset!" for compressed content. `JapeFramework/TitleFiles.cs`
  hands out in-memory copies instead, `WebContentManager` does the same for `Content.Load`,
  and `WebBootstrap.InstallGumFiles` for Gum. In shared code, open game files with
  `TitleFiles.OpenStream`, not `TitleContainer.OpenStream`.
- **Pixel shaders default to medium precision.** Desktop OpenGL ignores that, WebGL does
  not: with 16-bit floats the scrolling background broke up into blocks. `ShaderBuilder`
  rewrites the compiled shaders to ask for high precision. MonoGame's built-in effects
  (SpriteBatch and so on) still use medium precision.
- **Pixel shader outputs and samplers are not high precision.** The platform declares
  every pixel shader output as `mediump`, and GLSL makes a sampler `lowp` unless told
  otherwise. That is fine for colours but not for a shader that stores numbers in a float
  render target: the particle simulation lost the fractions of its positions, and its
  packed colours (values up to 16.7 million) became infinite, so nothing was drawn. For
  the effects listed in `ShaderBuilder` (`floatStateEffects`), the compiled shaders
  declare their own high-precision outputs and samplers. Add an effect to that list if it
  writes anything but colours.
- **No textures in vertex shaders.** The platform reports zero vertex texture slots, so
  an effect cannot read the particle state where the quads are placed. The game binds the
  two state textures with an ordinary draw and `gpu-particles.js` then draws with its own
  program, putting back the program and vertex array MonoGame had bound.
- **Binding two render targets asks the browser whether the framebuffer is complete,
  every time.** `checkFramebufferStatus` waits for the browser's GPU process. The particle
  simulation binds a pair of targets twice per frame, and on the menu that took a frame
  from 0.9 ms to 6 ms of main-thread time. `gpu-particles.js` remembers which sets of
  attachments were complete and answers those itself (`rememberFramebufferStatus`).
  Single render targets are not affected: the platform already validates those once.

## Known limits of the platform preview

From MonoGame's notes for 3.8.7-preview.1: no mouse lock, no extra mouse buttons, no
gamepad vibration, and a lost WebGL context cannot be recovered without a reload.
