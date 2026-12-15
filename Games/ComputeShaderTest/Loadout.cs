namespace ComputeShaderTest;

internal readonly record struct Loadout(int Enemies, int Arms, int Copies, int Radius, int Sources = 1)
{
    public bool Large => Sources > 1;
    public int Volleys => Large ? 128 : 150;
    public int VolleySize => Arms * Copies * Sources;
    public int Shots => VolleySize * Volleys;

    // Round up to whole 256-cell tiles, with room for respawn and separation.
    public int GridSide => Math.Max(512, (Radius + 384 + 4095) / 4096 * 256);

    public static readonly Loadout[] Presets =
    [
        new(16_384, 8, 1, 3100),
        new(65_536, 12, 5, 5800),
        new(131_072, 16, 14, 7600),
        new(262_144, 16, 16, 9600, 2),
        new(524_288, 16, 16, 12000, 4),
        new(1_048_576, 16, 16, 15000, 8),
        new(2_097_152, 16, 16, 18000, 16),
        new(4_194_304, 16, 16, 22000, 32),
        new(8_388_608, 16, 16, 26000, 64),
        new(8_388_608, 16, 16, 26000, 256)
    ];

    public static int Select(string[] args)
    {
        int flag = Array.IndexOf(args, "--preset");
        if (flag < 0) return args.Contains("--max") ? Presets.Length - 1 : args.Contains("--heavy") ? 1 : 0;
        if (flag + 1 >= args.Length || !int.TryParse(args[flag + 1], out int number) ||
            number < 1 || number > Presets.Length)
            throw new ArgumentException($"Use --preset 1 through {Presets.Length}.");
        return number - 1;
    }
}
