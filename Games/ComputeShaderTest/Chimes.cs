using Microsoft.Xna.Framework.Audio;

namespace ComputeShaderTest;

internal enum Cue { Nova, Damage, Level, Boost }

internal sealed class Chimes(bool muted) : IDisposable
{
    private readonly Dictionary<Cue, SoundEffect> clips = [];
    public bool Muted { get; set; } = muted;

    public void Play(Cue cue)
    {
        if (Muted) return;
        try
        {
            if (!clips.TryGetValue(cue, out var sound))
                clips.Add(cue, sound = Synthesize(cue));
            sound.Play(0.35f, 0, 0);
        }
        catch (NoAudioHardwareException) { Muted = true; }
    }

    private static SoundEffect Synthesize(Cue cue)
    {
        const int rate = 22050;
        int[] notes = cue switch
        {
            Cue.Level => [523, 659, 784, 1047],
            Cue.Nova => [880, 659, 440, 220, 110],
            Cue.Damage => [180, 95, 55],
            _ => [660, 990]
        };
        var bytes = new byte[notes.Length * 3600];
        for (int i = 0; i < bytes.Length / 2; i++)
        {
            float t = (i % 1800) / 1800f;
            float phase = MathF.Tau * notes[i / 1800] * (i % 1800) / rate;
            float value = MathF.Sin(phase) + 0.26f * MathF.Sin(2 * phase);
            short sample = (short)(value * 15000 * Math.Min(1, t * 32) * (1 - t));
            bytes[i * 2] = (byte)sample;
            bytes[i * 2 + 1] = (byte)(sample >> 8);
        }
        return new SoundEffect(bytes, rate, AudioChannels.Mono);
    }

    public void Dispose()
    {
        foreach (var clip in clips.Values) clip.Dispose();
    }
}
