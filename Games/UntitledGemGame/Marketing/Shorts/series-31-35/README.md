# Beyond the Belt · Shorts 31–35

[Download all five videos and covers](renders/Beyond-the-Belt-Shorts-31-35.zip) · [Steam page](https://store.steampowered.com/app/5084070/)

Each clip uses real 60 fps gameplay with the same caption style and Steam card as [Cleanup Crew](../30-cleanup-crew/README.md). I used a separate music track and timed sound effects for each clip. The numbers below are counts of loose gems from the game log. They exclude the currency balance.

## Posting copy

### 31 · [Takeback](../31-takeback/renders/Beyond-the-Belt-Takeback-v1.mp4) · [Cover at 2.77 s](../31-takeback/renders/cover.jpg)

**The planet wanted its gems back**

I left 4,227 gems lying around. Turns out a core fracture is a pretty good way to get a refund.

Beyond the Belt is my incremental space mining game. Wishlist it on Steam.

#IncrementalGame #IndieGame #BeyondTheBelt

### 32 · [One More Laser](../32-one-more-laser/renders/Beyond-the-Belt-One-More-Laser-v1.mp4) · [Cover at 4.76 s](../32-one-more-laser/renders/cover.jpg)

**How many mining lasers do I actually need?**

I tried one beam, then two, then four. Then I found the Planet Cracker button.

Wishlist Beyond the Belt on Steam.

#IncrementalGame #SpaceGame #BeyondTheBelt

### 33 · [Drag and Drop](../33-drag-and-drop/renders/Beyond-the-Belt-Drag-and-Drop-v1.mp4) · [Cover at 3.2 s](../33-drag-and-drop/renders/cover.jpg)

**I built a conveyor belt in space**

My favorite part of the Tractor Belt is that I can drag it to the next pile while the gems are still on their way home.

Wishlist Beyond the Belt on Steam.

#AutomationGame #IndieGame #BeyondTheBelt

### 34 · [Gem Printer](../34-gem-printer/renders/Beyond-the-Belt-Gem-Printer-v2.mp4) · [Cover at 1.35 s](../34-gem-printer/renders/cover.jpg)

**My ship keeps stealing the rings off my planet**

Genesis Pulse makes the rings. Graviton Cascade pulls them apart. I could watch these two upgrades all day.

Wishlist Beyond the Belt on Steam.

#IncrementalGame #IndieGame #BeyondTheBelt

### 35 · [One Shot](../35-one-shot/renders/Beyond-the-Belt-One-Shot-v1.mp4) · [Cover at 5.90 s](../35-one-shot/renders/cover.jpg)

**One cannon shot vs. one upgraded railgun shot**

I gave each gun one shot at the same planet. The railgun brought Doomsday and Shockwave. The cannon never stood a chance.

Wishlist Beyond the Belt on Steam.

#IncrementalGame #SpaceGame #BeyondTheBelt

## Editing notes

The game’s capture mode staged the loadouts, loose gems, abilities and fleet launches in temporary saves. These clips show individual features. Unlocking them during normal play takes longer. All five use the project logo, in-game effects and licensed Synthwave tracks. No additional artwork, voice, music or sound samples were generated.

| Short | Music | What to check on a fresh capture |
| --- | --- | --- |
| 31 | The Deep | The field has 4,227 gems at 3 s and 8,104 at 7.5 s. The pause resolves at the eruption on frame 382. The arrow marks the shard until the click on frame 537. |
| 32 | Neon City Vibe | Add the second and fourth beams at frames 117 and 231. Cut the hum at 351. The white Planet Cracker beam starts at 423. |
| 33 | Old Starship | Two clicks collect from the edge of the teal pile. The belt then feeds the ship and moves to the gold pile. Listen for the gap in deliveries as the intake moves. |
| 34 | Space Ship | The revised framing centres the planet at 54% of the width and gives the outer ring room to expand. Genesis Pulse makes 330 gems. Graviton Cascade collects 273 and leaves 57. Another two pulses take the field to 717. The electric cue starts the chain and the chimes follow deliveries. |
| 35 | A Magical Adventure | Start with zero gems and no crew. The cannon adds five. The railgun impact and shockwave take the field to 3,380. The counter subtracts the five existing gems at each quarter-second sample. That gives 3,375 from the railgun, or 675 times the cannon’s yield in this setup. |

Four clips use one continuous take each. Drag and Drop joins two recordings of the same script at frame 324 (5.4 s) after recording stopped early. I recovered the first 324 frames of the interrupted stream, replayed the same scene through that point during warmup, and recorded the remaining six seconds. The source named drag-and-drop_v1.mp4 is the assembled 684-frame take. Its second half has a separate capture log named belt_tail.capture.json. The scene file covers the full timeline.

## Rebuilding the videos

Run these commands from the game root with Python, Pillow, NumPy, FFmpeg and Fira Sans ExtraBold installed. The renderer reuses the title treatment in [Cleanup Crew](../30-cleanup-crew/render.py) and the project’s audio mixer and QC tools. Pick a fresh output name in each edit file before rendering another version.

```sh
python3 -B Marketing/Shorts/render_series.py 31 32 33 34 35
```

Omit numbers to render the full set. Each folder holds a scene, an edit and a sound cue sheet. Frames in the cue sheet start at zero at 60 fps. The lead time in milliseconds aligns a sound’s attack with the marked frame. The source takes, MP4s, contact sheets, covers and ZIP are local files in Git-ignored folders.

For new captures use the [marketing guide](../../README.md) with a private copy of the development build. For this batch the launcher set CaptureSession.RenderWidth and RenderHeight to 1080 and 1920 immediately after Configure and before creating GameMain. Keep that native portrait size to reproduce the framing. Run the following with the snapshot environment configured and a fresh output name in each scene.

```sh
python3 -B Marketing/Skills/beyond-the-belt-shorts/scripts/capture.py Marketing/Shorts/3[1-5]-*/scenes/*.json
```

Update the edit’s take path, check the fresh capture report’s active_gems samples, and spot the sound and shard positions again. Randomized trajectories change between takes.

## Export checks

The 17 December 2026 exports passed full-frame decoding, timing, freeze, black-frame and audio checks. Each video is 1080 × 1920 H.264 at 60 fps with 48 kHz stereo AAC. The ZIP passed an integrity check for all five MP4s, five covers and five posting texts.

| Short | Seconds | Frames | Integrated loudness | True peak |
| --- | ---: | ---: | ---: | ---: |
| Takeback | 12.50 | 750 | −14.1 LUFS | −2.4 dBTP |
| One More Laser | 11.70 | 702 | −14.1 LUFS | −2.2 dBTP |
| Drag and Drop | 11.35 | 681 | −14.1 LUFS | −2.3 dBTP |
| Gem Printer | 11.40 | 684 | −14.1 LUFS | −2.4 dBTP |
| One Shot | 10.55 | 633 | −14.1 LUFS | −2.6 dBTP |
