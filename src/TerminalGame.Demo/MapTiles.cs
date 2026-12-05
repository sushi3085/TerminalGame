using TerminalGame.Rpg.World;
using TerminalGame.Tui;
using TerminalGame.Tui.Widgets;

namespace TerminalGame.Demo;

/// <summary>
/// How terrain looks on a location map. Terrain is mostly color (background) with a sparse texture glyph, so the
/// people and things the party can interact with — drawn as bright wide characters (人, 店, 箱…) — stand out.
/// Each region (palette) tints the ground, floor and walls; water and lava shimmer.
/// </summary>
public static class MapTiles
{
    private sealed record Region(Color ground, Color floor, Color wall, Color wallInk);

    private static readonly Region defaultRegion = new(Color.rgb(70, 82, 60), Color.rgb(84, 66, 48), Color.rgb(96, 96, 104), Color.rgb(130, 130, 140));

    private static readonly Dictionary<string, Region> regions = new()
    {
        ["town"] = new(Color.rgb(74, 98, 62), Color.rgb(96, 76, 54), Color.rgb(110, 104, 96), Color.rgb(150, 142, 130)),
        ["forest"] = new(Color.rgb(36, 74, 40), Color.rgb(70, 56, 36), Color.rgb(70, 62, 50), Color.rgb(100, 90, 70)),
        ["deepForest"] = new(Color.rgb(22, 44, 32), Color.rgb(48, 40, 30), Color.rgb(44, 48, 44), Color.rgb(70, 76, 70)),
        ["cave"] = new(Color.rgb(46, 44, 52), Color.rgb(58, 54, 60), Color.rgb(28, 28, 36), Color.rgb(70, 70, 86)),
        ["river"] = new(Color.rgb(70, 96, 62), Color.rgb(110, 90, 62), Color.rgb(96, 100, 106), Color.rgb(140, 146, 150)),
        ["wreck"] = new(Color.rgb(40, 50, 54), Color.rgb(78, 58, 40), Color.rgb(48, 36, 28), Color.rgb(96, 74, 52)),
        ["desert"] = new(Color.rgb(150, 122, 74), Color.rgb(132, 104, 70), Color.rgb(120, 86, 52), Color.rgb(170, 130, 84)),
        ["ruins"] = new(Color.rgb(92, 56, 40), Color.rgb(104, 70, 50), Color.rgb(70, 34, 24), Color.rgb(120, 64, 44)),
        ["castle"] = new(Color.rgb(50, 40, 58), Color.rgb(60, 48, 66), Color.rgb(34, 24, 44), Color.rgb(84, 64, 104)),
    };

    private static readonly Color grass = Color.rgb(44, 92, 44);
    private static readonly Color grassInk = Color.rgb(96, 150, 80);
    private static readonly Color path = Color.rgb(112, 90, 60);
    private static readonly Color sand = Color.rgb(170, 144, 92);
    private static readonly Color water = Color.rgb(28, 70, 140);
    private static readonly Color waterInk = Color.rgb(120, 170, 230);
    private static readonly Color lava = Color.rgb(160, 46, 16);
    private static readonly Color lavaInk = Color.rgb(250, 190, 60);
    private static readonly Color wood = Color.rgb(116, 82, 46);

    /// <summary>
    /// The tile for <paramref name="terrain"/> at <paramref name="p"/>. <paramref name="phase"/> counts animation
    /// steps (a few per second) for water and lava.
    /// </summary>
    public static Tile terrain(Terrain terrain, GridPoint p, string palette, int phase)
    {
        Region region = regions.GetValueOrDefault(palette, defaultRegion);
        int noise = hash(p.x, p.y);
        return terrain switch
        {
            Terrain.Void => Tile.empty,
            Terrain.Ground => textured(region.ground, noise % 9 == 0 ? " ." : "  ", lighter(region.ground, 40)),
            Terrain.Grass => textured(grass, (noise % 9) switch { 0 => " ,", 1 => "' ", _ => "  " }, grassInk),
            Terrain.Path => textured(path, noise % 7 == 0 ? " ·" : "  ", lighter(path, 40)),
            Terrain.Flowers => textured(grass, noise % 2 == 0 ? "* " : " *", noise % 3 == 0 ? Color.rgb(250, 220, 90) : Color.rgb(250, 140, 180)),
            Terrain.Floor => textured(region.floor, noise % 11 == 0 ? " ." : "  ", lighter(region.floor, 30)),
            Terrain.Bridge => textured(wood, "＝", lighter(wood, 50)),
            Terrain.Sand => textured(sand, noise % 6 == 0 ? " ." : "  ", lighter(sand, 50)),
            Terrain.Wall => textured(region.wall, noise % 3 == 0 ? "▒▒" : "░░", region.wallInk),
            Terrain.Tree => textured(palette is "town" or "river" or "" ? grass : region.ground, noise % 4 == 0 ? "♠ " : "♣ ",
                palette switch
                {
                    "deepForest" => Color.rgb(60, 130, 80),
                    "desert" => Color.rgb(110, 170, 80), // palms
                    "castle" or "ruins" => Color.rgb(130, 120, 100), // dead
                    _ => Color.rgb(90, 180, 90),
                },
                TextAttributes.Bold),
            Terrain.Water => textured(water, (p.x + p.y + phase) % 4 == 0 ? "～" : (p.x * 3 + p.y + phase) % 5 == 0 ? " ~" : "  ", waterInk),
            Terrain.Rock => textured(region.ground, "▲ ", Color.rgb(150, 140, 130)),
            Terrain.Lava => textured(lava, (p.x + 2 * p.y + phase) % 3 == 0 ? "≈≈" : " ≈", lavaInk),
            Terrain.Pillar => textured(region.floor, "▐▌", lighter(region.wallInk, 40)),
            Terrain.Crate => textured(region.floor, "▣ ", Color.rgb(180, 130, 70)),
            Terrain.House => textured(Color.rgb(176, 150, 110), noise % 4 == 0 ? "▫ " : "  ", Color.rgb(90, 70, 50)),
            Terrain.Roof => textured(Color.rgb(140, 54, 40), "▲▲", Color.rgb(180, 80, 60)),
            Terrain.Fence => textured(region.ground, "┼─", Color.rgb(170, 130, 80)),
            _ => Tile.empty,
        };
    }

    /// <summary>Background of the terrain, for drawing a sprite over it.</summary>
    public static Color groundColor(Terrain terrain, string palette) =>
        terrain.Equals(Terrain.Void) ? Color.transparent : MapTiles.terrain(terrain, default, palette, 0).style.background;

    /// <summary>The party leader, a spot, or an exit drawn over the terrain at the same place.</summary>
    public static Tile sprite(string glyph, Color ink, Color background, bool bold = true) =>
        new(glyph, Style.of(ink, background, bold ? TextAttributes.Bold : TextAttributes.None));

    /// <summary>"→" at a map edge in the direction the exit leads; a doorway (門) inside the map.</summary>
    public static string exitGlyph(GridPoint p, int width, int height) =>
        p.x == 0 ? "←" : p.x == width - 1 ? "→" : p.y == 0 ? "↑" : p.y == height - 1 ? "↓" : "門";

    private static Tile textured(Color background, string glyph, Color ink, TextAttributes attributes = TextAttributes.None) =>
        new(glyph, Style.of(ink, background, attributes));

    private static Color lighter(Color color, int amount) => color.lerp(Color.white, amount / 255.0);

    /// <summary>Stable per-tile noise so texture does not shimmer as the camera moves.</summary>
    private static int hash(int x, int y)
    {
        unchecked
        {
            int h = x * 73856093 ^ y * 19349663;
            h ^= h >> 13;
            h *= 0x5bd1e995 & 0x7fffffff;
            return (h >> 7) & 0x7fffffff;
        }
    }
}
