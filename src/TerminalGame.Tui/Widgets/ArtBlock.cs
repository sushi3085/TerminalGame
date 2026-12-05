using TerminalGame.Tui.Rendering;
using TerminalGame.Tui.Text;

namespace TerminalGame.Tui.Widgets;

/// <summary>Static multi-line art (ASCII/Unicode sprites, logos, portraits) aligned inside its bounds.</summary>
public sealed class ArtBlock : Widget
{
    private StyledLine[] lines = Array.Empty<StyledLine>();

    public ArtBlock(string markup = "")
    {
        setArt(markup);
    }

    public HorizontalAlignment horizontalAlignment { get; set; } = HorizontalAlignment.Center;

    public VerticalAlignment verticalAlignment { get; set; } = VerticalAlignment.Center;

    public Style style { get; set; }

    /// <summary>
    /// When set, every non-blank glyph is drawn in this color instead of its own (a hit flash, a heal glow, a
    /// fade-out). <see cref="Color.transparent"/> (the default) keeps the art's colors.
    /// </summary>
    public Color tint { get; set; } = Color.transparent;

    /// <summary>Shifts the art by this many cells from its aligned position (a shake when something is hit).</summary>
    public Point offset { get; set; }

    /// <summary>Replaces the art. Each line is trimmed of trailing spaces only; markup colors are honored.</summary>
    public void setArt(string markup)
    {
        StyledText parsed = Markup.parse(markup);
        List<StyledLine> built = new();
        List<StyledGlyph> current = new();
        foreach (StyledGlyph glyph in parsed.glyphs)
        {
            if (glyph.isNewline)
            {
                built.Add(new StyledLine(current.ToArray()));
                current.Clear();
            }
            else
            {
                current.Add(glyph);
            }
        }

        if (current.Count > 0)
        {
            built.Add(new StyledLine(current.ToArray()));
        }

        lines = built.ToArray();
    }

    protected override Size measureContent(Size available) =>
        new(lines.Length == 0 ? 0 : lines.Max(l => l.width), lines.Length);

    public override void render(Canvas canvas)
    {
        int artWidth = lines.Length == 0 ? 0 : lines.Max(l => l.width);
        int top = verticalAlignment switch
        {
            VerticalAlignment.Center => (canvas.size.height - lines.Length) / 2,
            VerticalAlignment.Bottom => canvas.size.height - lines.Length,
            _ => 0,
        };

        int left = horizontalAlignment switch
        {
            HorizontalAlignment.Center => (canvas.size.width - artWidth) / 2,
            HorizontalAlignment.Right => canvas.size.width - artWidth,
            _ => 0,
        };

        left += offset.x;
        top += offset.y;
        Style baseStyle = effectiveTheme.text.overlay(style);
        for (int row = 0; row < lines.Length; row++)
        {
            if (tint.isTransparent)
            {
                canvas.drawLine(left, top + row, lines[row], baseStyle);
                continue;
            }

            int x = left;
            foreach (StyledGlyph glyph in lines[row].glyphs)
            {
                Style glyphStyle = baseStyle.overlay(glyph.style);
                canvas.putGlyph(x, top + row, glyph.text, glyph.width, glyph.isSpace ? glyphStyle : glyphStyle with { foreground = tint });
                x += glyph.width;
            }
        }
    }
}
