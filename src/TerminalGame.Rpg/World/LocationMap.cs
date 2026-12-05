using TerminalGame.Rpg.Data;
using TerminalGame.Rpg.State;

namespace TerminalGame.Rpg.World;

/// <summary>A tile position on a location's map; x grows to the right, y downwards.</summary>
public readonly record struct GridPoint(int x, int y)
{
    public GridPoint offset(int dx, int dy) => new(x + dx, y + dy);

    /// <summary>Up, down, left, right.</summary>
    public IEnumerable<GridPoint> neighbors()
    {
        yield return offset(0, -1);
        yield return offset(0, 1);
        yield return offset(-1, 0);
        yield return offset(1, 0);
    }

    public int distanceTo(GridPoint other) => Math.Abs(x - other.x) + Math.Abs(y - other.y);
}

/// <summary>What a map character stands for. Presentation (glyphs, colors) is up to the UI.</summary>
public enum Terrain
{
    /// <summary>Outside the map / nothing there. Blocks.</summary>
    Void,

    Ground,
    Grass,
    Path,
    Flowers,
    Floor,
    Bridge,
    Sand,

    Wall,
    Tree,
    Water,
    Rock,
    Lava,
    Pillar,
    Crate,
    House,
    Roof,
    Fence,
}

/// <summary>
/// The walkable layout of a location (<see cref="LocationDef.map"/>): one character per tile.
/// <list type="bullet">
/// <item>Terrain: <c>. , : * _ = s</c> can be walked on (ground, grass, path, flowers, floor, bridge, sand);
/// <c># t ~ ^ l | % h r f</c> and space block (wall, tree, water, rock, lava, pillar, crates, house, roof, fence, void).</item>
/// <item><c>@</c>: where the party appears when it did not walk in through an exit (new game, load, respawn, script travel).</item>
/// <item><c>A–Z 0–9</c>: markers. Each belongs to one exit or spot of the location (its <c>at</c>); a marker may cover
/// several tiles, e.g. a whole map edge as one exit.</item>
/// </list>
/// Markers and <c>@</c> stand on the most common walkable terrain around them, which is what shows when a spot is hidden.
/// </summary>
public sealed class LocationMap
{
    public const char startMarker = '@';

    private static readonly Dictionary<char, Terrain> legend = new()
    {
        [' '] = Terrain.Void,
        ['.'] = Terrain.Ground,
        [','] = Terrain.Grass,
        [':'] = Terrain.Path,
        ['*'] = Terrain.Flowers,
        ['_'] = Terrain.Floor,
        ['='] = Terrain.Bridge,
        ['s'] = Terrain.Sand,
        ['#'] = Terrain.Wall,
        ['t'] = Terrain.Tree,
        ['~'] = Terrain.Water,
        ['^'] = Terrain.Rock,
        ['l'] = Terrain.Lava,
        ['|'] = Terrain.Pillar,
        ['%'] = Terrain.Crate,
        ['h'] = Terrain.House,
        ['r'] = Terrain.Roof,
        ['f'] = Terrain.Fence,
    };

    private readonly char[,] cells;
    private readonly Terrain[,] terrain;
    private readonly Dictionary<char, List<GridPoint>> markerTiles = new();

    /// <summary>Rows may differ in length; short rows are padded with void.</summary>
    public LocationMap(IReadOnlyList<string> rows)
    {
        height = rows.Count;
        width = rows.Count == 0 ? 0 : rows.Max(r => r.Length);
        cells = new char[width, height];
        terrain = new Terrain[width, height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                char c = x < rows[y].Length ? rows[y][x] : ' ';
                cells[x, y] = c;
                if (c == startMarker)
                {
                    start ??= new GridPoint(x, y);
                }
                else if (isMarker(c))
                {
                    if (!markerTiles.TryGetValue(c, out List<GridPoint>? tiles))
                    {
                        markerTiles[c] = tiles = new List<GridPoint>();
                    }

                    tiles.Add(new GridPoint(x, y));
                }

                terrain[x, y] = legend.GetValueOrDefault(c, Terrain.Void);
            }
        }

        // Markers and the start stand on whatever walkable terrain is next to them.
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (cells[x, y] == startMarker || isMarker(cells[x, y]))
                {
                    // The most common walkable neighbor (a marker on a road stands on the road, not the verge).
                    terrain[x, y] = new GridPoint(x, y).neighbors()
                        .Select(n => terrainAt(n))
                        .Where(isWalkable)
                        .GroupBy(t => t)
                        .OrderByDescending(g => g.Count())
                        .Select(g => g.Key)
                        .FirstOrDefault(Terrain.Ground);
                }
            }
        }
    }

    public int width { get; }
    public int height { get; }

    /// <summary>The <c>@</c> tile, if the map has one.</summary>
    public GridPoint? start { get; }

    public IReadOnlyCollection<char> markers => markerTiles.Keys;

    public static bool isMarker(char c) => c is >= 'A' and <= 'Z' or >= '0' and <= '9';

    /// <summary>Whether <paramref name="c"/> may appear in a map at all.</summary>
    public static bool isKnown(char c) => c == startMarker || isMarker(c) || legend.ContainsKey(c);

    public static bool isWalkable(Terrain t) => t is Terrain.Ground or Terrain.Grass or Terrain.Path or Terrain.Flowers
        or Terrain.Floor or Terrain.Bridge or Terrain.Sand;

    public bool contains(GridPoint p) => p.x >= 0 && p.y >= 0 && p.x < width && p.y < height;

    /// <summary>The raw character; a space outside the map.</summary>
    public char charAt(GridPoint p) => contains(p) ? cells[p.x, p.y] : ' ';

    /// <summary>The terrain (for markers and <c>@</c>, the terrain they stand on); void outside the map.</summary>
    public Terrain terrainAt(GridPoint p) => contains(p) ? terrain[p.x, p.y] : Terrain.Void;

    /// <summary>The marker on <paramref name="p"/>, or null for plain terrain and <c>@</c>.</summary>
    public char? markerAt(GridPoint p) => isMarker(charAt(p)) ? charAt(p) : null;

    public IReadOnlyList<GridPoint> tilesOf(char marker) =>
        markerTiles.TryGetValue(marker, out List<GridPoint>? tiles) ? tiles : [];

    public IEnumerable<GridPoint> allTiles()
    {
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                yield return new GridPoint(x, y);
            }
        }
    }
}

/// <summary>What a tile means for the party right now, given the story flags.</summary>
public enum TileUse
{
    Blocked,
    Open,

    /// <summary>A visible exit: stepping on it travels.</summary>
    Exit,

    /// <summary>A visible spot: solid; facing it and confirming runs its script.</summary>
    Spot,
}

/// <summary>Walking around a location's map.</summary>
public static class MapRules
{
    /// <summary>Random-battle chance per step = <see cref="LocationDef.encounterRate"/> / this.</summary>
    public const double stepsPerEncounterRoll = 8;

    /// <summary>Steps after arriving or after a battle during which no random battle can start.</summary>
    public const int graceSteps = 4;

    public static LocationMap? mapOf(this GameSession session, LocationDef location) => session.content.mapOf(location.id);

    public static ExitDef? exitAt(this GameSession session, LocationDef location, LocationMap map, GridPoint p) =>
        map.markerAt(p) is char marker ? session.visibleExits(location).FirstOrDefault(e => e.at == marker.ToString()) : null;

    public static SpotDef? spotAt(this GameSession session, LocationDef location, LocationMap map, GridPoint p) =>
        map.markerAt(p) is char marker ? session.visibleSpots(location).FirstOrDefault(s => s.at == marker.ToString()) : null;

    /// <summary>
    /// Visible exits travel and visible spots are solid; a hidden exit blocks (the way is closed) while a hidden spot
    /// is just the ground it stands on. A marker shared by story alternatives resolves in that order.
    /// </summary>
    public static TileUse useOf(this GameSession session, LocationDef location, LocationMap map, GridPoint p)
    {
        if (map.markerAt(p) is char marker)
        {
            if (session.exitAt(location, map, p) is not null)
            {
                return TileUse.Exit;
            }

            if (session.spotAt(location, map, p) is not null)
            {
                return TileUse.Spot;
            }

            if (location.exits.Any(e => e.at == marker.ToString()))
            {
                return TileUse.Blocked;
            }
        }

        return LocationMap.isWalkable(map.terrainAt(p)) ? TileUse.Open : TileUse.Blocked;
    }

    /// <summary>
    /// Where the party stands on arrival: next to the exit leading back to <paramref name="cameFrom"/> when there is
    /// one, otherwise on the map's <c>@</c>.
    /// </summary>
    public static GridPoint entryPoint(LocationDef location, LocationMap map, string? cameFrom)
    {
        ExitDef? back = cameFrom is null ? null : location.exits.FirstOrDefault(e => e.to == cameFrom && e.at is not null);
        if (back is not null && entryBeside(map, back.at![0]) is GridPoint beside)
        {
            return beside;
        }

        return map.start ?? map.allTiles().First(p => map.markerAt(p) is null && LocationMap.isWalkable(map.terrainAt(p)));
    }

    /// <summary>The walkable plain tile next to the middle tile of <paramref name="marker"/>, preferring the map's interior.</summary>
    public static GridPoint? entryBeside(LocationMap map, char marker)
    {
        IReadOnlyList<GridPoint> tiles = map.tilesOf(marker);
        if (tiles.Count == 0)
        {
            return null;
        }

        GridPoint center = new(map.width / 2, map.height / 2);
        IEnumerable<GridPoint> byPreference = tiles
            .Select((tile, index) => (tile, index))
            .OrderBy(t => Math.Abs(t.index - (tiles.Count - 1) / 2.0))
            .SelectMany(t => t.tile.neighbors().OrderBy(n => n.distanceTo(center)));
        foreach (GridPoint candidate in byPreference)
        {
            if (map.markerAt(candidate) is null && LocationMap.isWalkable(map.terrainAt(candidate)))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>Rolls for a random battle after a step; nothing during the first <see cref="graceSteps"/> steps.</summary>
    public static EncounterDef? rollStepEncounter(this GameSession session, LocationDef location, int stepsSinceBattle)
    {
        if (!location.hasEncounters || stepsSinceBattle < graceSteps)
        {
            return null;
        }

        return session.random.NextDouble() < location.encounterRate / stepsPerEncounterRoll ? session.pickEncounter(location) : null;
    }

    /// <summary>
    /// Tiles reachable on foot from <paramref name="from"/>, with every exit and spot treated as visible (the story
    /// opens them; the layout must connect them). Exits are entered but not walked through; spots are not entered.
    /// </summary>
    public static HashSet<GridPoint> reachableFrom(LocationMap map, GridPoint from, Func<char, bool> isExitMarker)
    {
        HashSet<GridPoint> seen = new() { from };
        Queue<GridPoint> queue = new(seen);
        while (queue.TryDequeue(out GridPoint p))
        {
            if (map.markerAt(p) is char m && isExitMarker(m))
            {
                continue; // stepping on an exit leaves the map
            }

            foreach (GridPoint n in p.neighbors())
            {
                bool enterable = map.markerAt(n) is char marker
                    ? isExitMarker(marker)
                    : LocationMap.isWalkable(map.terrainAt(n));
                if (enterable && seen.Add(n))
                {
                    queue.Enqueue(n);
                }
            }
        }

        return seen;
    }
}
