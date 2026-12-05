using TerminalGame.Tui.Backends;
using TerminalGame.Tui.Input;
using TerminalGame.Tui.Rendering;
using TerminalGame.Tui.Runtime;
using TerminalGame.Tui.Widgets;

namespace TerminalGame.Tui.Tests;

public class TimersTests
{
    [Fact]
    public void timersFireOnceInDueOrder()
    {
        Timers timers = new();
        List<string> fired = new();
        timers.after(0.3, () => fired.Add("late"));
        timers.after(0.1, () => fired.Add("early"));
        timers.sequence((0.2, () => fired.Add("middle")));

        timers.update(0.15);
        Assert.Equal(new[] { "early" }, fired);

        timers.update(0.5);
        Assert.Equal(new[] { "early", "middle", "late" }, fired);
        Assert.Equal(0, timers.pending);

        timers.update(1);
        Assert.Equal(3, fired.Count);
    }

    [Fact]
    public void timersAddedByACallbackWaitForTheNextUpdate()
    {
        Timers timers = new();
        int count = 0;
        void again()
        {
            count++;
            timers.after(0, again);
        }

        timers.after(0, again);
        timers.update(0.1);
        Assert.Equal(1, count);
        timers.update(0.1);
        Assert.Equal(2, count);
        timers.cancelAll();
        timers.update(0.1);
        Assert.Equal(2, count);
    }
}

public class TransitionTests
{
    private sealed class TextScene : Scene
    {
        public TextScene(string text) => root = new Label(text);

        public List<KeyEvent> keys { get; } = new();

        public override void onKey(KeyEvent keyEvent) => keys.Add(keyEvent);
    }

    [Fact]
    public void aWipeRevealsTheNewSceneFromTheLeftAndDropsKeysMeanwhile()
    {
        HeadlessBackend backend = new(4, 1);
        Application app = new(backend);
        app.pushScene(new TextScene("AAAA"));
        app.step(0);
        TextScene next = new("BBBB");

        app.replaceScene(next, Transition.wipe(1.0));
        backend.queueKeys(Key.Enter);
        app.step(0.5);

        Assert.True(app.isTransitioning);
        Assert.Equal("BBAA", backend.screen.buffer.rowToString(0));
        Assert.Empty(next.keys);

        app.step(0.6);
        Assert.False(app.isTransitioning);
        Assert.Equal("BBBB", backend.screen.buffer.rowToString(0));

        backend.queueKeys(Key.Enter);
        app.step(0);
        Assert.Single(next.keys);
    }

    [Fact]
    public void stripesComeInFromBothSides()
    {
        ScreenBuffer before = filled(4, 2, "a");
        ScreenBuffer after = filled(4, 2, "b");

        Transition.stripes().compose(before, after, 0.5);

        Assert.Equal("bbaa", after.rowToString(0));
        Assert.Equal("aabb", after.rowToString(1));
    }

    [Fact]
    public void aFadeDarkensTheOldScreenThenBrightensTheNewOne()
    {
        Style lit = Style.of(Color.rgb(200, 100, 50), Color.rgb(100, 100, 100));
        ScreenBuffer before = filled(2, 1, "a", lit);

        ScreenBuffer early = filled(2, 1, "b", lit);
        Transition.fade().compose(before, early, 0.25);
        Assert.Equal("aa", early.rowToString(0));
        Assert.Equal(Color.rgb(50, 50, 50), early.get(0, 0).style.background);

        ScreenBuffer done = filled(2, 1, "b", lit);
        Transition.fade().compose(before, done, 1.0);
        Assert.Equal("bb", done.rowToString(0));
        Assert.Equal(lit.background, done.get(0, 0).style.background);
    }

    [Fact]
    public void wideGlyphsAreNeverSplitBetweenTheScreens()
    {
        ScreenBuffer before = new(4, 1);
        before.put(0, 0, "木", 2, Style.plain);
        before.put(2, 0, "木", 2, Style.plain);
        ScreenBuffer after = new(4, 1);
        after.put(0, 0, "x", 1, Style.plain);
        after.put(1, 0, "林", 2, Style.plain);
        after.put(3, 0, "y", 1, Style.plain);

        Transition.wipe().compose(before, after, 0.5); // columns 0–1 new, 2–3 old

        // 林 (1–2) starts on the new side, so it is kept whole; the old 木 (2–3) loses its left half and is blanked.
        Assert.Equal("x林 ", after.rowToString(0));
        for (int x = 0; x < 4; x++)
        {
            Cell cell = after.get(x, 0);
            Assert.True(!cell.isContinuation || (x > 0 && widthOf(after.get(x - 1, 0)) == 2), $"orphaned continuation at {x}");
        }
    }

    private static int widthOf(Cell cell) => Text.UnicodeWidth.ofString(cell.glyph);

    private static ScreenBuffer filled(int width, int height, string glyph, Style style = default)
    {
        ScreenBuffer buffer = new(width, height);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                buffer.put(x, y, glyph, 1, style);
            }
        }

        return buffer;
    }
}
