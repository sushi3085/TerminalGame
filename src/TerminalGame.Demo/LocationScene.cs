using TerminalGame.Rpg.Battle;
using TerminalGame.Rpg.Data;
using TerminalGame.Rpg.Script;
using TerminalGame.Rpg.State;
using TerminalGame.Rpg.World;
using TerminalGame.Tui;
using TerminalGame.Tui.Input;
using TerminalGame.Tui.Runtime;
using TerminalGame.Tui.Widgets;

namespace TerminalGame.Demo;

/// <summary>
/// One scene for every place in the world. On arrival it shows the location's art and description; then the party
/// walks around the location's map (arrows move, Enter talks to or examines what is in front, stepping on an exit
/// travels). X / Esc opens the command menu — every spot and exit as a list, plus searching, banter and the party
/// menu — which is also the whole interface of locations without a map. Event scripts are played by answering the
/// <see cref="ScriptRequest"/>s a <see cref="ScriptRunner"/> produces. Moving to another location replaces this scene.
/// </summary>
public sealed class LocationScene : Scene
{
    private readonly Game game;
    private readonly GameSession session;
    private readonly LocationDef location;
    private readonly LocationMap? map;
    private readonly bool rollEncounterOnArrival;
    private readonly string? openingMessage;
    private readonly DialogueBox messages = new();
    private readonly MenuList actions = new();
    private readonly Label partyLine = new();
    private readonly Label goalLine = new();
    private readonly ArtBlock art;
    private readonly TileMap? mapView;
    private readonly TextBlock walkHelp = new();
    private readonly Border actionFrame;
    private readonly List<Action> actionHandlers = new();
    private readonly Dictionary<char, (ExitDef? exit, SpotDef? spot)> visibleMarkers = new();
    private Action? afterMessage;
    private Action? onResumeAction;
    private ScriptRunner? script;
    private Action? afterScript;
    private bool travelPending;
    private GridPoint position;
    private GridPoint facing = new(0, 1);
    private int stepsSinceBattle;
    private double clock;
    private (ExitDef? exit, SpotDef? spot) goal;

    /// <summary>Set by 四處探索 so the menu comes back after the battle; walking battles return to walking.</summary>
    private bool battleFromMenu;

    /// <param name="rollEncounterOnArrival">True when the party travelled here from the menu (a random battle may happen on the way).</param>
    /// <param name="openingMessage">Shown before the description, e.g. after waking up from a defeat.</param>
    /// <param name="cameFrom">The location the party walked in from; it appears beside the exit leading back there.</param>
    public LocationScene(Game game, bool rollEncounterOnArrival = false, string? openingMessage = null, string? cameFrom = null)
    {
        this.game = game;
        session = game.session;
        location = session.currentLocation();
        map = session.mapOf(location);
        this.rollEncounterOnArrival = rollEncounterOnArrival;
        this.openingMessage = openingMessage;

        art = new ArtBlock(string.Join("\n", location.art)) { layoutHeight = Length.fill() };
        StackPanel scenery = new(Orientation.Vertical);
        scenery.add(art);
        if (map is not null)
        {
            position = MapRules.entryPoint(location, map, cameFrom);
            mapView = new TileMap(new Size(map.width, map.height), tileAt) { layoutHeight = Length.fill(), visible = false };
            scenery.add(mapView);
        }

        scenery.add(goalLine);
        scenery.add(partyLine);

        actions.confirmed += i => actionHandlers[i]();
        actions.cancelled += () =>
        {
            if (map is not null)
            {
                startWalking();
            }
        };
        messages.completed += () =>
        {
            Action? next = afterMessage;
            afterMessage = null;
            next?.Invoke();
        };

        walkHelp.visible = false;
        StackPanel actionArea = new(Orientation.Vertical);
        actionArea.add(actions);
        actionArea.add(walkHelp);

        StackPanel bottom = new(Orientation.Horizontal) { layoutHeight = Length.cells(8) };
        actionFrame = new Border(actionArea, "行動") { layoutWidth = Length.cells(26), padding = new Thickness(1, 0, 0, 0) };
        bottom.add(actionFrame);
        bottom.add(messages);

        StackPanel layout = new(Orientation.Vertical);
        layout.add(new Border(scenery, $"[gold]{location.name}[/]") { layoutHeight = Length.fill() });
        layout.add(bottom);
        layout.theme = Palettes.forName(location.palette);
        root = layout;
    }

    /// <summary>Appended to the exit or spot the current objective points to.</summary>
    public const string goalMark = " [gold]★[/]";

    public LocationDef place => location;

    /// <summary>Where the party leader stands on the map.</summary>
    public GridPoint partyPosition => position;

    /// <summary>True while the party walks the map (arrows move); false in the command menu, messages and scripts.</summary>
    public bool isWalking => mapView is not null && ReferenceEquals(focusedWidget, mapView) && !hasModal;

    public override void onEnter()
    {
        refreshStatus();
        Action arrive = () => runArrival();
        Action describe = location.description.Length > 0 ? () => say(location.description, null, arrive) : arrive;
        if (openingMessage is not null)
        {
            say(openingMessage, null, describe);
        }
        else
        {
            describe();
        }
    }

    public override void onResume()
    {
        if (session.locationId != location.id)
        {
            // Moved from the party menu (歸途之羽).
            application!.replaceScene(new LocationScene(game, openingMessage: $"（羽毛化作一道光，把隊伍帶回了{session.currentLocation().name}。）"), Transition.fade());
            return;
        }

        refreshStatus();
        Action? next = onResumeAction;
        onResumeAction = null;
        (next ?? idle)();
    }

    public override void onUpdate(double deltaSeconds)
    {
        session.playSeconds += deltaSeconds;
        clock += deltaSeconds;
    }

    public override void onKey(KeyEvent keyEvent)
    {
        if (hasModal || script is not null)
        {
            return;
        }

        bool inMenu = ReferenceEquals(focusedWidget, actions);
        if (keyEvent.action == GameAction.Menu && (inMenu || isWalking))
        {
            openPartyMenu();
            return;
        }

        if (!isWalking)
        {
            return;
        }

        switch (keyEvent.action)
        {
            case GameAction.Up:
                step(0, -1);
                break;
            case GameAction.Down:
                step(0, 1);
                break;
            case GameAction.Left:
                step(-1, 0);
                break;
            case GameAction.Right:
                step(1, 0);
                break;
            case GameAction.Confirm:
                examine();
                break;
            case GameAction.Cancel:
                showActions();
                break;
        }
    }

    private void refreshStatus()
    {
        string members = string.Join("  ", session.party.Select(m =>
            m.isAlive ? $"[gold]{m.name}[/] {m.hp}/{m.stats.maxHp}" : $"[dim]{m.name} 倒下[/]"));
        partyLine.setText($"{members}   [gold]{session.gold}[/] G");
        string? objective = session.currentObjective();
        goalLine.setText(objective is null ? "" : $"[dim]目標[/] {objective}");
        goal = session.guidance(location);
        visibleMarkers.Clear();
        // Story alternatives may share a marker: a visible exit beats a visible spot (see MapRules.useOf).
        foreach (SpotDef spot in session.visibleSpots(location).Where(s => s.at is not null))
        {
            visibleMarkers.TryAdd(spot.at![0], (null, spot));
        }

        foreach (ExitDef exit in session.visibleExits(location).Where(e => e.at is not null))
        {
            visibleMarkers[exit.at![0]] = (exit, null);
        }
    }

    private void say(string markup, string? speaker, Action then)
    {
        afterMessage = then;
        setFocus(messages);
        messages.show(markup, speaker);
    }

    private void runArrival()
    {
        string? trigger = session.arrivalScript(location);
        if (trigger is not null)
        {
            runScript(trigger, idle);
            return;
        }

        if (rollEncounterOnArrival && session.rollEncounter(location) is EncounterDef encounter)
        {
            startBattle(encounter.enemies, canEscape: true, _ => afterRandomBattle());
            return;
        }

        idle();
    }

    /// <summary>Hands control back to the player: walking when the location has a map, otherwise the command menu.</summary>
    private void idle()
    {
        if (map is not null)
        {
            startWalking();
        }
        else
        {
            showActions();
        }
    }

    // ── Walking ──────────────────────────────────────────────────────────────────────────────

    private void startWalking()
    {
        refreshStatus();
        art.visible = false;
        mapView!.visible = true;
        actions.visible = false;
        walkHelp.visible = true;
        actionFrame.setTitle("移動");
        updateWalkHelp();
        setFocus(mapView);
    }

    private void step(int dx, int dy)
    {
        facing = new GridPoint(dx, dy);
        GridPoint target = position.offset(dx, dy);
        switch (useOf(target))
        {
            case TileUse.Open:
                position = target;
                stepsSinceBattle++;
                if (session.rollStepEncounter(location, stepsSinceBattle) is EncounterDef encounter)
                {
                    stepsSinceBattle = 0;
                    startBattle(encounter.enemies, canEscape: true, _ => afterRandomBattle());
                    return;
                }

                break;
            case TileUse.Exit:
                travel(visibleMarkers[map!.charAt(target)].exit!, walked: true);
                return;
        }

        updateWalkHelp();
    }

    /// <summary>Enter while walking: run the script of the spot in front of the party.</summary>
    private void examine()
    {
        if (spotInFront() is SpotDef spot)
        {
            runScript(spot.script, startWalking);
        }
    }

    private SpotDef? spotInFront() =>
        map!.markerAt(position.offset(facing.x, facing.y)) is char m && visibleMarkers.TryGetValue(m, out var found) ? found.spot : null;

    private TileUse useOf(GridPoint p)
    {
        if (map!.markerAt(p) is char m)
        {
            if (visibleMarkers.TryGetValue(m, out var found))
            {
                return found.exit is not null ? TileUse.Exit : TileUse.Spot;
            }

            if (location.exits.Any(e => e.at == m.ToString()))
            {
                return TileUse.Blocked; // the way is closed for now
            }
        }

        return LocationMap.isWalkable(map.terrainAt(p)) ? TileUse.Open : TileUse.Blocked;
    }

    /// <summary>The help panel: controls, then what is right next to the party (the spot in front first).</summary>
    private void updateWalkHelp()
    {
        List<string> lines = new() { "[dim]方向鍵[/] 移動 [dim]Enter[/] 調查", "[dim]X[/] 指令   [dim]Tab[/] 隊伍" };
        SpotDef? inFront = spotInFront();
        if (inFront is not null)
        {
            lines.Add($"[gold]▶[/] {inFront.label}{(ReferenceEquals(inFront, goal.spot) ? goalMark : "")}");
        }

        IEnumerable<(int distance, string text)> nearby = visibleMarkers.Values
            .Select(v => (v, distance: map!.tilesOf(v.exit?.at?[0] ?? v.spot!.at![0]).Min(t => t.distanceTo(position))))
            .Where(x => x.distance <= 2 && !ReferenceEquals(x.v.spot, inFront))
            .OrderBy(x => x.distance)
            .Select(x => (x.distance, x.v.exit is ExitDef e
                ? $"[cyan]→ {session.exitLabel(e)}[/]{(ReferenceEquals(e, goal.exit) ? goalMark : "")}"
                : $"[dim]·[/] {x.v.spot!.label}{(ReferenceEquals(x.v.spot, goal.spot) ? goalMark : "")}"));
        lines.AddRange(nearby.Take(6 - lines.Count).Select(n => n.text));
        walkHelp.setText(string.Join("\n", lines));
        mapView!.focus = new Point(position.x, position.y);
    }

    /// <summary>What the map shows at <paramref name="p"/>: the party, a spot, an exit, or the terrain.</summary>
    private Tile tileAt(Point p)
    {
        GridPoint at = new(p.x, p.y);
        Terrain terrain = map!.terrainAt(at);
        Color ground = MapTiles.groundColor(terrain, location.palette);
        bool pulse = (int)(clock * 2) % 2 == 0;
        if (at == position)
        {
            return MapTiles.sprite("＠", Color.gold, ground);
        }

        if (map.markerAt(at) is char m)
        {
            if (visibleMarkers.TryGetValue(m, out var found))
            {
                bool isGoal = (found.exit is not null && ReferenceEquals(found.exit, goal.exit)) || (found.spot is not null && ReferenceEquals(found.spot, goal.spot));
                Color background = isGoal && pulse ? Color.rgb(150, 110, 20) : ground;
                if (found.exit is ExitDef exit)
                {
                    string glyph = exit.glyph.Length > 0 ? exit.glyph : MapTiles.exitGlyph(at, map.width, map.height);
                    return MapTiles.sprite(glyph, isGoal ? Color.gold : Color.cyan, background);
                }

                string spotGlyph = found.spot!.glyph.Length > 0 ? found.spot.glyph : "？";
                return MapTiles.sprite(spotGlyph, isGoal ? Color.gold : Color.white, background);
            }

            if (location.exits.Any(e => e.at == m.ToString()))
            {
                return MapTiles.sprite("╳╳", Color.rgb(150, 90, 90), ground, bold: false); // closed for now
            }
        }

        return MapTiles.terrain(terrain, at, location.palette, (int)(clock * 3));
    }

    // ── Command menu ─────────────────────────────────────────────────────────────────────────

    private void showActions()
    {
        refreshStatus();
        art.visible = true;
        mapView?.visible = false;
        actions.visible = true;
        walkHelp.visible = false;
        actionFrame.setTitle(map is null ? "行動" : "指令 [dim]Esc返回[/]");

        List<(MenuItem item, Action handler)> entries = new();
        foreach (SpotDef spot in session.visibleSpots(location))
        {
            entries.Add((MenuItem.of(spot.label + (ReferenceEquals(spot, goal.spot) ? goalMark : "")), () => runScript(spot.script, showActions)));
        }

        foreach (ExitDef exit in session.visibleExits(location))
        {
            entries.Add((MenuItem.of($"[cyan]{session.exitLabel(exit)}[/]" + (ReferenceEquals(exit, goal.exit) ? goalMark : "")), () => travel(exit, walked: false)));
        }

        if (location.hasEncounters)
        {
            entries.Add((MenuItem.of("四處探索 [dim](戰鬥)[/]"), explore));
        }

        if (session.availableBanters(location).Count > 0)
        {
            string mark = session.hasNewBanter(location) ? " [gold]![/]" : "";
            entries.Add((MenuItem.of("隊伍閒聊" + mark), banter));
        }

        entries.Add((MenuItem.of("隊伍選單"), openPartyMenu));

        int keep = actions.selectedIndex;
        actionHandlers.Clear();
        actionHandlers.AddRange(entries.Select(e => e.handler));
        actions.setItems(entries.Select(e => e.item));
        actions.select(Math.Min(keep, entries.Count - 1));
        setFocus(actions);
    }

    /// <param name="walked">True when the party stepped onto the exit (random battles already happen step by step).</param>
    private void travel(ExitDef exit, bool walked)
    {
        string from = location.id;
        session.travel(exit);
        application!.replaceScene(new LocationScene(game, rollEncounterOnArrival: !walked, cameFrom: from), Transition.fade(0.3));
    }

    private void explore()
    {
        battleFromMenu = true;
        say("你在附近四處探索……", null, () =>
        {
            EncounterDef encounter = session.rollEncounter(location, forced: true)!;
            startBattle(encounter.enemies, canEscape: true, _ => afterRandomBattle());
        });
    }

    /// <summary>Clears the stale "searching…" line so the window does not suggest the search is still going on.</summary>
    private void afterRandomBattle()
    {
        messages.show("");
        stepsSinceBattle = 0;
        if (battleFromMenu)
        {
            battleFromMenu = false;
            showActions();
        }
        else
        {
            idle();
        }
    }

    private void banter()
    {
        BanterDef? chosen = session.takeBanter(location);
        if (chosen is null)
        {
            showActions();
            return;
        }

        runScript(chosen.script, showActions);
    }

    private void openPartyMenu()
    {
        onResumeAction = ReferenceEquals(focusedWidget, actions) || map is null ? showActions : startWalking;
        application!.pushScene(new PartyMenuScene(game));
    }

    // ── Battles ──────────────────────────────────────────────────────────────────────────────

    /// <summary>Pushes a battle. <paramref name="after"/> runs on victory or escape; a defeat sends the party to the respawn point.</summary>
    private void startBattle(IReadOnlyList<string> enemyIds, bool canEscape, Action<BattleOutcome> after)
    {
        BattleScene battle = new(game, enemyIds, canEscape, location.palette);
        battle.finished += outcome => onResumeAction = outcome == BattleOutcome.Defeat ? onDefeat : () => after(outcome);
        application!.pushScene(battle, Transition.stripes());
    }

    private void onDefeat()
    {
        int lost = session.applyDefeat();
        string where = session.currentLocation().name;
        string message = $"……醒來時，你已經回到了{where}。" + (lost > 0 ? $"\n[dim](失去了 {lost} G)[/]" : "");
        application!.replaceScene(new LocationScene(game, openingMessage: message), Transition.fade());
    }

    // ── Scripts ──────────────────────────────────────────────────────────────────────────────

    private void runScript(string scriptId, Action then)
    {
        script = ScriptRunner.forScript(session, scriptId);
        afterScript = then;
        handle(script.start());
    }

    private void continueScript() => handle(script!.next());

    private void handle(ScriptRequest? request)
    {
        refreshStatus();
        switch (request)
        {
            case null:
                script = null;
                if (travelPending)
                {
                    travelPending = false;
                    application!.replaceScene(new LocationScene(game), Transition.fade());
                    return;
                }

                afterScript?.Invoke();
                break;
            case SayRequest s:
                say(s.text, s.speaker, continueScript);
                break;
            case ChoiceRequest c:
                // Cancelling picks the last option, which by convention is the "no / leave" answer.
                Ui.showPicker(this, "選擇", c.labels.Select(l => MenuItem.of(l)), i => handle(script!.choose(i)),
                    () => handle(script!.choose(c.labels.Count - 1)), width: 28, HorizontalAlignment.Right, VerticalAlignment.Bottom);
                break;
            case ItemGainedRequest g:
                say($"獲得了[green]{g.item.name}[/]{(g.count > 1 ? $" x{g.count}" : "")}！", null, continueScript);
                break;
            case ItemLostRequest l:
                say($"交出了[green]{l.item.name}[/]{(l.count > 1 ? $" x{l.count}" : "")}。", null, continueScript);
                break;
            case GoldChangedRequest { amount: >= 0 } g:
                say($"獲得了 [gold]{g.amount}[/] G！", null, continueScript);
                break;
            case GoldChangedRequest g:
                say($"付出了 [gold]{-g.amount}[/] G。", null, continueScript);
                break;
            case MemberJoinedRequest j:
                say($"[gold b]{j.member.name}[/]加入了隊伍！", null, continueScript);
                break;
            case BattleRequest b:
                startBattle(b.enemyIds, b.canEscape, outcome => handle(script!.battleFinished(outcome)));
                break;
            case ShopRequest s:
                onResumeAction = continueScript;
                application!.pushScene(new ShopScene(game, s.shop));
                break;
            case InnRequest i:
                stayAtInn(i.price, continueScript);
                break;
            case TravelRequest:
                travelPending = true;
                continueScript();
                break;
            default:
                throw new InvalidOperationException($"unhandled script request {request.GetType().Name}");
        }
    }

    /// <summary>A paid inn, or with <paramref name="price"/> 0 a free rest point (no innkeeper lines).</summary>
    private void stayAtInn(int price, Action then)
    {
        const string keeper = "[cyan]旅館老闆[/]";
        bool free = price == 0;
        Action ask = () => Ui.confirm(this, free ? "在這裡休息？" : $"住宿 {price} G？", yes =>
        {
            if (!yes)
            {
                if (free)
                {
                    then();
                }
                else
                {
                    say("隨時歡迎再來。", keeper, then);
                }

                return;
            }

            if (session.gold < price)
            {
                say("……金幣好像不太夠呢。", keeper, then);
                return;
            }

            session.gold -= price;
            session.restoreParty();
            session.respawnLocationId = location.id;
            refreshStatus();
            say(free ? "（休息了一會兒，HP 與 MP 全部恢復了。）" : "（好好地睡了一晚，HP 與 MP 全部恢復了。）", null, () => Ui.confirm(this, "要記錄冒險嗎？", save =>
            {
                if (!save)
                {
                    then();
                    return;
                }

                try
                {
                    game.save();
                    say("冒險已經記錄下來了。", null, then);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    say($"[red]無法存檔：{ex.Message}[/]", null, then);
                }
            }));
        });

        if (free)
        {
            ask();
        }
        else
        {
            say($"歡迎光臨！住一晚 [gold]{price}[/] G，要休息嗎？", keeper, ask);
        }
    }
}
