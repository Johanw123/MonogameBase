# Cleanup Crew · Beyond the Belt

[Watch the revised mix](renders/Beyond-the-Belt-Cleanup-Crew-v2.mp4) · [Original mix](renders/Beyond-the-Belt-Cleanup-Crew-v1.mp4) · [Cover frame](renders/cover.jpg) · [Review the cut](renders/Beyond-the-Belt-Cleanup-Crew-v1.sheet.jpg)

The local export is 1080 × 1920 H.264 with 48 kHz stereo AAC. The full decode passed all 900 frames at 60 fps. Audio measured −14.3 LUFS integrated and −2.1 dBTP.

## Posting copy

**Shorts title**

I upgraded the weapons and forgot about this guy

**TikTok, Reels or Shorts caption**

He was keeping up just fine until I unlocked the rockets.

Beyond the Belt is my incremental space mining game. Wishlist it on Steam.

#IncrementalGame #IndieGame #BeyondTheBelt

[Steam page](https://store.steampowered.com/app/5084070/) · Select 0:08.4 as the cover if the platform needs a frame from the video.

## What shaped the cut

Public figures checked 17 December 2026. Direct video playback was unavailable. The comparisons use YouTube titles, creator descriptions, indexed view counts and published TikTok breakdowns. Counts are snapshots. They can't tell us what caused a video to take off.

| Reference | Reported views | Idea used here |
| --- | ---: | --- |
| [Seanie Dew on Cookie Clicker's weakest unit](https://www.youtube.com/watch?v=a_B-HooRVvk) | 674,517 | Make a seemingly unimportant unit the main character. The close-up follows the same Drifter twice. |
| [Indie Game Joe on 10 Million Pixels](https://www.tiktok.com/@indiegamejoe/video/7672151935981653250) | [766,300 on Overshot](https://overshot.io/video/7672151935981653250) | The contrast between a single target and a huge field is instantly understandable. Here it's one worker and the growing pile. |
| [Seanie Dew's Cookie Clicker speedrun short](https://www.youtube.com/watch?v=ZIUCEnjIkhs) | 1,235,182 | Use a concrete number for the surprise. The game log gives the ending its exact headcount. |
| [boorbon_games on A Game About Chopping Trees](https://www.tiktok.com/@boorbon_games/video/7660888609775504673) | [294,100 in Trapster's paid campaign](https://www.trapster.gg/case-studies/chopping-trees-spaghetti-cat) | Let the satisfying work loop play in the first few seconds. This was paid creator distribution. |

## Production

A single real-time portrait capture from the local development build. The capture script stages weapons, crew, fuel and Overdrive. The elapsed time shows the action only. Buying the upgrades in a normal run takes longer. The fleet goes from one Drifter to 14 Drifters, nine Seekers and seven Prospectors. The lens enlarges the same source frame as the wide view. All gameplay, sound effects, music (Old Starship) and logo come from the project.

The source recorder stopped before finalizing its container. The first 906 complete frames were recovered from the H.264 stream and stored losslessly after decoding. The edit uses the first 900 at 60 fps. The first mix used a replay log. The second mix uses frame numbers from the finished picture. The two exports have identical H.264 video streams.

In `sound.json`, frames start at zero and run at 60 fps. The laser starts on frame 275 and disappears on frame 375. The first fleet wave leaves on frame 607. The solo pickup and return markers follow the Drifter’s turns. Each fleet collection entry gives the first frame, number of chimes and stereo pan for a visible patch of gems clearing. The fleet chimes represent groups of pickups. The sound effects are edited for the short, including the continuous beam layered from existing game effects. The edit uses existing assets only, with captions and a moving detail view. See the [game asset credits](../../../AI_GENERATED_CONTENT.txt) for existing generated content.

Run `python3 -B Marketing/Shorts/30-cleanup-crew/render.py` from the game root to render with the original take. Choose a new output name in `edit.json` for a revision. The script uses FFmpeg, Pillow, NumPy, Fira Sans ExtraBold and the repo's capture audio and quality tools. It leaves the music out from 7.8 to 10.2 seconds so the ship gets one bar to itself.

The local `takes/` and `renders/` media are ignored by Git. To record again, use the development capture launcher described in [the marketing guide](../../README.md) with `python3 Marketing/Skills/beyond-the-belt-shorts/scripts/capture.py Marketing/Shorts/30-cleanup-crew/scenes/shift.json`. Set a new take name in the scene and edit first. The ship takes a different route each run. Recheck the sound markers in `sound.json` and update `track.json` against the fresh footage before rendering. Each tracking point gives seconds, x and y in the 1080 × 1920 frame.
