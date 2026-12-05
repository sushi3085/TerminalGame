using TerminalGame.Tui.Rendering;

namespace TerminalGame.Tui.Runtime;

public enum TransitionKind
{
    /// <summary>The old screen darkens to black, then the new one brightens from black.</summary>
    Fade,

    /// <summary>The new screen sweeps in from the left.</summary>
    Wipe,

    /// <summary>Alternate rows sweep in from opposite sides (the classic "a battle starts" effect).</summary>
    Stripes,
}

/// <summary>
/// A short effect played by <see cref="Application"/> when it changes scenes, mixing a snapshot of the last frame
/// with the new scene's live frame. Keys pressed during a transition are dropped.
/// <code>app.replaceScene(next, Transition.fade());</code>
/// </summary>
public sealed record Transition(TransitionKind kind, double seconds)
{
    public static Transition fade(double seconds = 0.4) => new(TransitionKind.Fade, seconds);

    public static Transition wipe(double seconds = 0.35) => new(TransitionKind.Wipe, seconds);

    public static Transition stripes(double seconds = 0.45) => new(TransitionKind.Stripes, seconds);

    /// <summary>
    /// Overwrites <paramref name="next"/> (the new scene, already rendered) with the mix at <paramref name="progress"/>
    /// (0 = all <paramref name="previous"/>, 1 = all next). Wide glyphs are never split between the two screens.
    /// </summary>
    public void compose(ScreenBuffer previous, ScreenBuffer next, double progress)
    {
        progress = Math.Clamp(progress, 0, 1);
        int width = next.width;
        int height = next.height;
        if (previous.width != width || previous.height != height)
        {
            return;
        }

        ScreenBuffer live = next.copy();
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width;)
            {
                (ScreenBuffer source, double brightness) = pick(x, y, width, progress, previous, live);
                Cell cell = source.get(x, y);
                if (cell.isContinuation)
                {
                    // The wide glyph it belonged to came from the other screen.
                    next.setRaw(x, y, Cell.blank(dim(cell.style, brightness)));
                    x++;
                    continue;
                }

                next.setRaw(x, y, cell with { style = dim(cell.style, brightness) });
                bool wide = x + 1 < width && source.get(x + 1, y).isContinuation;
                if (wide)
                {
                    next.setRaw(x + 1, y, source.get(x + 1, y) with { style = dim(source.get(x + 1, y).style, brightness) });
                }

                x += wide ? 2 : 1;
            }
        }
    }

    private (ScreenBuffer source, double brightness) pick(int x, int y, int width, double progress, ScreenBuffer previous, ScreenBuffer next)
    {
        switch (kind)
        {
            case TransitionKind.Fade:
                return progress < 0.5 ? (previous, 1 - progress * 2) : (next, progress * 2 - 1);
            case TransitionKind.Wipe:
                return (x < progress * width ? next : previous, 1);
            default:
                bool fromLeft = y % 2 == 0;
                bool revealed = fromLeft ? x < progress * width : x >= (1 - progress) * width;
                return (revealed ? next : previous, 1);
        }
    }

    private static Style dim(Style style, double brightness) =>
        brightness >= 1 ? style : style with { foreground = dim(style.foreground, brightness), background = dim(style.background, brightness) };

    private static Color dim(Color color, double brightness) => color.isRgb
        ? Color.black.lerp(color, brightness)
        : brightness < 0.5 ? Color.black : color;
}
