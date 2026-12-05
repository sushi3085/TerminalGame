using TerminalGame.Tui.Rendering;
using TerminalGame.Tui.Text;

namespace TerminalGame.Tui.Widgets;

/// <summary>
/// What one map tile looks like: a glyph (one wide character such as "木", or up to <see cref="TileMap.tileWidth"/>
/// narrow ones such as "^^") and its style. Cells of the tile the glyph does not cover are painted in the same style.
/// </summary>
public readonly record struct Tile(string glyph, Style style)
{
    public static readonly Tile empty = new(" ", Style.plain);
}

/// <summary>
/// A scrolling grid of tiles (overworld, town, dungeon). The widget knows nothing about the game: it asks
/// <see cref="tileAt"/> for each visible tile every frame, so the owner can overlay the player, NPCs and highlights
/// however it likes. A tile is <see cref="tileWidth"/> cells wide (2 by default, which looks roughly square in a
/// terminal and fits CJK glyphs exactly).
/// <para>
/// The camera keeps <see cref="focus"/> centered and stops at the map's edges; a map smaller than the viewport
/// is centered instead. Map coordinates outside <see cref="mapSize"/> are never requested.
/// </para>
/// </summary>
public sealed class TileMap : Widget
{
    public TileMap(Size mapSize, Func<Point, Tile> tileAt)
    {
        this.mapSize = mapSize;
        this.tileAt = tileAt;
        focusable = true;
    }

    /// <summary>Size of the map in tiles.</summary>
    public Size mapSize { get; set; }

    public Func<Point, Tile> tileAt { get; set; }

    /// <summary>The tile the camera follows (usually the player).</summary>
    public Point focus { get; set; }

    /// <summary>Terminal cells per tile horizontally (≥ 1).</summary>
    public int tileWidth { get; set; } = 2;

    /// <summary>Drawn where the viewport is larger than the map.</summary>
    public Style outsideStyle { get; set; }

    protected override Size measureContent(Size available) =>
        new(Math.Min(available.width, mapSize.width * tileWidth), Math.Min(available.height, mapSize.height));

    /// <summary>
    /// Screen position (in cells, relative to the widget) of the map's tile (0, 0) for a viewport of
    /// <paramref name="viewport"/> cells. Negative when the map is scrolled.
    /// </summary>
    public Point originFor(Size viewport)
    {
        int columns = Math.Max(1, viewport.width / Math.Max(1, tileWidth));
        int left = axisOrigin(mapSize.width, columns, focus.x);
        int top = axisOrigin(mapSize.height, viewport.height, focus.y);
        return new Point(left * tileWidth + (viewport.width - columns * tileWidth) / 2, top);
    }

    /// <summary>
    /// In tiles: where map coordinate 0 lands in a viewport <paramref name="visible"/> tiles long. Small maps are
    /// centered; large ones put <paramref name="focus"/> in the middle without showing anything past an edge.
    /// </summary>
    private static int axisOrigin(int mapLength, int visible, int focus)
    {
        if (mapLength <= visible)
        {
            return (visible - mapLength) / 2;
        }

        int first = Math.Clamp(focus - visible / 2, 0, mapLength - visible);
        return -first;
    }

    /// <summary>The map tile under a cell of the widget, or null outside the map.</summary>
    public Point? tileUnder(Point cell, Size viewport)
    {
        Point origin = originFor(viewport);
        int dx = cell.x - origin.x;
        int dy = cell.y - origin.y;
        if (dx < 0 || dy < 0)
        {
            return null;
        }

        Point tile = new(dx / tileWidth, dy);
        return tile.x < mapSize.width && tile.y < mapSize.height ? tile : null;
    }

    public override void render(Canvas canvas)
    {
        Size viewport = canvas.size;
        if (viewport.width <= 0 || viewport.height <= 0)
        {
            return;
        }

        Style baseStyle = effectiveTheme.text;
        canvas.fill(new Rect(0, 0, viewport.width, viewport.height), baseStyle.overlay(outsideStyle));

        Point origin = originFor(viewport);
        int firstColumn = Math.Max(0, (-origin.x + tileWidth - 1) / tileWidth);
        int firstRow = Math.Max(0, -origin.y);
        for (int ty = firstRow; ty < mapSize.height; ty++)
        {
            int y = origin.y + ty;
            if (y >= viewport.height)
            {
                break;
            }

            for (int tx = firstColumn; tx < mapSize.width; tx++)
            {
                int x = origin.x + tx * tileWidth;
                if (x + tileWidth > viewport.width)
                {
                    break;
                }

                drawTile(canvas, x, y, tileAt(new Point(tx, ty)), baseStyle);
            }
        }
    }

    private void drawTile(Canvas canvas, int x, int y, Tile tile, Style baseStyle)
    {
        Style style = baseStyle.overlay(tile.style);
        canvas.fill(new Rect(x, y, tileWidth, 1), style);
        if (tile.glyph.Length == 0)
        {
            return;
        }

        int width = UnicodeWidth.ofString(tile.glyph);
        if (width <= tileWidth)
        {
            canvas.drawText(x, y, tile.glyph, style);
        }
    }
}
