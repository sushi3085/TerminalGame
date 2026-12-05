namespace TerminalGame.Tui.Runtime;

/// <summary>
/// One-shot timers driven by the frame clock (each <see cref="Scene"/> has one, ticked before its widgets), for
/// short effects such as a hit flash: <c>timers.after(0.1, () => art.tint = Color.transparent)</c>. Timers run in
/// game time, so a paused scene's timers wait, and tests that step the application with a fixed delta see the
/// same sequence every run.
/// </summary>
public sealed class Timers
{
    private sealed class Entry(double remaining, Action action)
    {
        public double remaining { get; set; } = remaining;
        public Action action { get; } = action;
    }

    private readonly List<Entry> entries = new();

    /// <summary>Timers that have not fired yet.</summary>
    public int pending => entries.Count;

    /// <summary>Runs <paramref name="action"/> once, <paramref name="seconds"/> from now (on the first update for ≤ 0).</summary>
    public void after(double seconds, Action action) => entries.Add(new Entry(seconds, action));

    /// <summary>Runs each step at its delay from now: <c>sequence((0, flashOn), (0.1, flashOff), (0.2, flashOn))</c>.</summary>
    public void sequence(params (double at, Action action)[] steps)
    {
        foreach ((double at, Action action) in steps)
        {
            after(at, action);
        }
    }

    public void cancelAll() => entries.Clear();

    /// <summary>Advances every timer; due ones fire in the order they are due. Timers added by a callback wait for the next update.</summary>
    public void update(double deltaSeconds)
    {
        if (entries.Count == 0)
        {
            return;
        }

        Entry[] current = entries.ToArray();
        foreach (Entry entry in current)
        {
            entry.remaining -= deltaSeconds;
        }

        foreach (Entry due in current.Where(e => e.remaining <= 0).OrderBy(e => e.remaining))
        {
            entries.Remove(due);
            due.action();
        }
    }
}
