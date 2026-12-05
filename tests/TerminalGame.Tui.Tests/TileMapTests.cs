using TerminalGame.Tui.Widgets;

namespace TerminalGame.Tui.Tests;

public class TileMapTests
{
    /// <summary>Tiles show their own coordinates: column as a letter, row as a digit ("a0", "b0"…).</summary>
    private static TileMap numbered(int width, int height) =>
        new(new Size(width, height), p => new Tile($"{(char)('a' + p.x)}{p.y}", Style.plain));

    [Fact]
    public void smallMapsAreCentered()
    {
        TileMap map = numbered(2, 1);

        string[] rows = TestHelpers.renderRows(map, 8, 3);

        Assert.Equal("        ", rows[0]);
        Assert.Equal("  a0b0  ", rows[1]);
        Assert.Equal(new Point(2, 1), map.originFor(new Size(8, 3)));
    }

    [Fact]
    public void cameraFollowsTheFocusAndStopsAtTheEdges()
    {
        TileMap map = numbered(10, 1);

        map.focus = new Point(0, 0);
        Assert.Equal("a0b0c0", TestHelpers.renderRows(map, 6, 1)[0]);

        map.focus = new Point(5, 0);
        Assert.Equal("e0f0g0", TestHelpers.renderRows(map, 6, 1)[0]); // focus in the middle column

        map.focus = new Point(9, 0);
        Assert.Equal("h0i0j0", TestHelpers.renderRows(map, 6, 1)[0]); // never past the right edge
    }

    [Fact]
    public void verticalScrollingWorksTheSameWay()
    {
        TileMap map = numbered(1, 10);
        map.focus = new Point(0, 8);

        string[] rows = TestHelpers.renderRows(map, 2, 3);

        Assert.Equal(new[] { "a7", "a8", "a9" }, rows);
    }

    [Fact]
    public void wideGlyphsFillATileAndNarrowOnesArePadded()
    {
        TileMap map = new(new Size(3, 1), p => new Tile(p.x switch { 0 => "木", 1 => "^", _ => "" }, Style.plain));

        Assert.Equal("木^   ", TestHelpers.renderRows(map, 6, 1)[0]);
    }

    [Fact]
    public void tileUnderMapsCellsBackToTiles()
    {
        TileMap map = numbered(10, 10);
        map.focus = new Point(9, 9);
        Size viewport = new(6, 3);

        Assert.Equal(new Point(7, 7), map.tileUnder(new Point(0, 0), viewport));
        Assert.Equal(new Point(9, 9), map.tileUnder(new Point(5, 2), viewport));
        Assert.Null(numbered(1, 1).tileUnder(new Point(0, 0), viewport)); // centered: the corner is outside the map
    }
}
