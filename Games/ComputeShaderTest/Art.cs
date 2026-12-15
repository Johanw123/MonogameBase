using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ComputeShaderTest;

internal static class Art
{
    public const int SheetWidth = 48, SheetHeight = 72;
    public static Color Ink(int hex) => new((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex);

    // Sprites are drawn on a small pixel grid. Each row of the sheet has two poses.
    public static Color[] Monsters()
    {
        var sheet = new Color[SheetWidth * SheetHeight];
        const string bat = """
            ..#...........#..
            ..##.........##..
            ..#h#..###..#h#..
            ..#bh##bbb##hb#..
            ...#bblhhhlbb#...
            ...#blhhhhhll#...
            ..#blblllllllb#..
            ..#bb##bbb##bb#..
            ..#b#yy###yy#b#..
            ..#d#yw###wy#d#..
            ...#d#######d#...
            ....#bdwvwdb#....
            ....#dbbbbdd#....
            ...#bd######d#...
            ...##........#...
            """;
        const string wingUp = """
            ..#....
            .#l##..
            .#bll##
            .#dbbbl
            #ddbddd
            ###dd#d
            ..##..#
            """;
        const string wingDown = """
            ....###
            ..##llb
            .#llbbd
            #bdbddd
            #dd##d#
            ###..##
            #......
            """;
        const string fire = """
            ........#....
            .....#.#l#...
            ....#h#ll#...
            ..#.#lhhl#.#.
            .#l##blllb#l#
            .#bblhhhhhll#
            .#blhhllhlbb#
            #bllbbbbbbbd#
            #bb#######bb#
            #d#yy###yy#d#
            #d#yww#wwy#d#
            #bd#######db#
            .#bbddwddbb#.
            .#dbbbbbbdd#.
            ..##ddddd##..
            ....#####....
            """;
        const string brute = """
            .......###.......
            .##..##lhl##..##.
            .#h##llhhlll##h#.
            .#bhllbhyhbllhb#.
            .#blbbbbybbbblb#.
            ..#dblllllllbd#..
            .#lb#ddddddd#bl#.
            .#lb#yy###yy#bl#.
            .#bd#hyw#wyh#db#.
            ..#dd#######dd#..
            .##dbbwvvvwbbd##.
            #ll#dbbdddbbd#ll#
            #lbbllddyddllbbl#
            #bbd#bblhlbb#dbb#
            .#d##ddbbbdd##d#.
            .###b#######b###.
            ...##.......##...
            """;

        for (int frame = 0; frame < 2; ++frame)
        {
            int dx = 24 * frame;
            Blit(frame == 0 ? wingUp : wingDown, dx, 5 + frame * 6, 0);
            Blit(frame == 0 ? wingUp : wingDown, dx + 23, 5 + frame * 6, 0, -1);
            Blit(bat, dx + 4, 4 - frame * 2, 0);
            Blit(fire, dx + 5, 24 + 3 + frame * 2, 1);
            Blit(brute, dx + 4, 48 + 2 + frame, 2);
        }
        return sheet;

        void Blit(string shape, int x, int y, int type, int dir = 1)
        {
            foreach (var row in shape.Split('\n'))
            {
                for (int i = 0; i < row.Length; ++i)
                {
                    int hex = row[i] switch
                    {
                        '#' => 0x141128, 'w' => 0xfff9cd, 'y' => 0xffb54a, 'v' => 0xb2537d,
                        'd' => type == 1 ? 0x722049 : 0x37224f,
                        'b' => type == 1 ? 0xc53559 : type == 2 ? 0x543d83 : 0x6841a1,
                        'l' => type == 1 ? 0xff625d : type == 2 ? 0x9654a5 : 0xa264df,
                        'h' => type == 1 ? 0xffb45c : type == 2 ? 0xf881b0 : 0xd695fa,
                        _ => 0
                    };
                    if (hex != 0) sheet[x + i * dir + y * SheetWidth] = Ink(hex);
                }
                y++;
            }
        }
    }
    public static Texture2D Sprite(GraphicsDevice device, string rows)
    {
        string[] lines = rows.Split('\n');
        int w = lines.Max(line => line.Length);
        Color[] pixels = new Color[w * lines.Length];
        for (int y = 0; y < lines.Length; ++y)
        for (int x = 0; x < lines[y].Length; ++x)
        {
            int hex = lines[y][x] switch
            {
                '#' => 0x0d1022, 'n' => 0x23304b, 'd' => 0x344c6d, 's' => 0x7d93a7,
                'w' => 0xfff9db, 'W' => 0xffffff, 'b' => 0xb9cbd2, 'g' => 0xffce52,
                'o' => 0xe1802b, 'a' => 0x945028, 't' => 0x136079, 'c' => 0x21c1c5,
                'l' => 0x78fff3, 'r' => 0xeb355a, 'p' => 0xff7981, 'm' => 0x8e264a,
                _ => 0
            };
            if (hex != 0) pixels[x + y * w] = Ink(hex);
        }
        var result = new Texture2D(device, w, lines.Length);
        result.SetData(pixels);
        return result;
    }

    public const string Hero = """
        ..........###...........
        ........##bww##......w..
        .......#bwwWwww#....wgw.
        ......#bwwwwggww#..wgwgw
        ......#bwwwwogww#...wgw.
        .....#bwwb######w#.#owo#
        .....#bwb#nnnnnn##.#oga#
        .....#bs#nn#nn#nn#..#a#.
        .....#bs#nlg#nlg##..#o#.
        .....#bs##gg##gg##..#g#.
        ......#sb########...#o#.
        ..#####ccclllllc####ga#.
        .#lccllttcccccgt#wb#o#..
        .##tcc##ttttgogct##go#..
        #ctt##bwtc#tggttc##o#...
        ###..#sb#cttttcttc#a#...
        ....##b#ttctttctct#a#...
        ...#sccttttcttccc#go#...
        ...#tllcctttccllg#o#....
        ..#tttcllllllgg##.##....
        ..###########nn#........
        .......#nn#.#dd#........
        .......#dd#.####........
        .......####.............
        """;
    public const string Heart = """
        ..###...###..
        .#ppp#.#prr#.
        #pwppp#prrrr#
        #pwpprrrrrrr#
        #pprrrrrrrrm#
        #rrrrrrrrrmm#
        .#rrrrrrrmm#.
        ..#rrrrrmm#..
        ...#rrrmm#...
        ....#rmm#....
        .....#m#.....
        ......#......
        """;
    public const string Skull = """
        ....#####....
        ..##wwwww##..
        .#wWWwwwwwb#.
        .#wWwwwwwwb#.
        #wwwwwwwwwbb#
        #ww###w###bb#
        #bw###w###bb#
        .#bw#www#bb#.
        ..#wwb#bww#..
        ...#bbbbb#...
        ...#w#w#w#...
        ....#####....
        """;
    public const string Bolt = """
        ......g...
        .....gwg..
        .....gwg..
        ....gwWwg.
        .gggwWWWwg
        ....gwWwg.
        .....gwg..
        .....gwg..
        ......g...
        """;

    public static Texture2D Gradient(GraphicsDevice device, bool vignette)
    {
        const int size = 256;
        var pixels = new Color[size * size];
        for (int i = 0; i < pixels.Length; ++i)
        {
            var p = new Vector2(i % size, i / size) / (size - 1) * 2 - Vector2.One;
            float a = vignette ? Math.Clamp(p.LengthSquared() * 0.41f - 0.13f, 0, 1)
                               : MathF.Pow(Math.Max(0, 1 - p.Length()), 2.2f);
            pixels[i] = (vignette ? Ink(0x04081b) : Color.White) * a;
        }
        var result = new Texture2D(device, size, size);
        result.SetData(pixels);
        return result;
    }

    // Five columns per glyph, low bit at the top. One atlas keeps the HUD batched.
    public const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789:.-/+!?,";
    public static Texture2D Font(GraphicsDevice device)
    {
        string[] glyphs =
        [
            "7E0909097E","7F49494936","3E41414122","7F4141221C","7F49494941","7F09090901",
            "3E4149497A","7F0808087F","00417F4100","204040403F","7F08142241","7F40404040",
            "7F020C027F","7F0408107F","3E4141413E","7F09090906","3E4151215E","7F09192946",
            "2649494932","01017F0101","3F4040403F","1F2040201F","3F4038403F","6314081463",
            "0708700807","6151494543","3E4141413E","00427F4000","6251494946","2241494936",
            "1814127F10","2745454539","3E49494930","0171090503","3649494936","064949493E",
            "0024240000","0060600000","0808080808","6010080403","08083E0808","00005F0000","0201510906","0040301000"
        ];
        int width = Alphabet.Length * 5;
        var pixels = new Color[width * 7];
        for (int i = 0; i < glyphs.Length; ++i)
        {
            byte[] columns = Convert.FromHexString(glyphs[i]);
            for (int x = 0; x < 5; x++)
            for (int y = 0; y < 7; y++)
                if ((columns[x] & (1 << y)) != 0) pixels[i * 5 + x + y * width] = Color.White;
        }
        var result = new Texture2D(device, width, 7);
        result.SetData(pixels);
        return result;
    }
}
