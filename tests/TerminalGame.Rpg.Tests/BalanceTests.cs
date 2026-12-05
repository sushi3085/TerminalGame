using TerminalGame.Rpg.Battle;
using TerminalGame.Rpg.Data;
using TerminalGame.Rpg.State;

namespace TerminalGame.Rpg.Tests;

public class AutoPolicyTests
{
    [Fact]
    public void healsTheMostHurtAllyFirst()
    {
        GameSession session = TestContent.session();
        session.party[0].gainExp(100); // learns cure
        BattleEngine engine = new(session, [session.content.enemy("blob")]);
        engine.start();
        session.party[0].hp = 5;

        SkillAction action = Assert.IsType<SkillAction>(new AutoPolicy().decide(engine, session));

        Assert.Equal("cure", action.skill.id);
        Assert.Same(engine.party[0], action.target);
    }

    [Fact]
    public void fallsBackToPotionsWithoutHealingMagic()
    {
        GameSession session = TestContent.session();
        BattleEngine engine = new(session, [session.content.enemy("blob")]);
        engine.start();
        session.party[0].hp = 5;

        ItemAction action = Assert.IsType<ItemAction>(new AutoPolicy().decide(engine, session));

        Assert.Equal("potion", action.item.id);
        Assert.IsType<AttackAction>(new AutoPolicy { useItems = false, spendMp = false }.decide(engine, session));
    }

    [Fact]
    public void usesAreaSkillsOnGroupsAndFinishesOffWeakEnemies()
    {
        GameSession session = TestContent.session();
        session.party[0].gainExp(10_000); // knows quake
        BattleEngine engine = new(session, new[] { "blob", "blob", "blob" }.Select(session.content.enemy));
        engine.start();

        SkillAction area = Assert.IsType<SkillAction>(new AutoPolicy().decide(engine, session));
        Assert.Equal("quake", area.skill.id);

        engine.enemies[0].hp = 0;
        engine.enemies[1].hp = 0;
        engine.enemies[2].hp = 3;
        AttackAction finish = Assert.IsType<AttackAction>(new AutoPolicy { spendMp = false }.decide(engine, session));
        Assert.Same(engine.enemies[2], finish.target);
    }
}

/// <summary>
/// Guards chapter 1's balance against accidental content changes. Thresholds are deliberately loose; the full report
/// is <c>dotnet run --project tools/TerminalGame.Sim</c>.
/// </summary>
public class BalanceTests
{
    private const int runs = 200;

    private static readonly ContentDb content = ContentDb.loadDirectory(Path.Combine(AppContext.BaseDirectory, "content"));

    private static GameSession party(int seed, params (string id, int level, string[] gear)[] members)
    {
        GameSession session = new(content, seed);
        foreach ((string id, int level, string[] gear) in members)
        {
            PartyMember member = session.addMember(id, level);
            foreach (string itemId in gear)
            {
                member.equip(content.item(itemId));
            }

            member.restore();
        }

        session.inventory.add("potion", 5);
        return session;
    }

    private static double winRate(Func<int, GameSession> build, string[] enemies, AutoPolicy policy) =>
        fight(build, enemies, policy).winRate;

    /// <summary>Win rate and the average number of rounds of the won battles.</summary>
    private static (double winRate, double rounds) fight(Func<int, GameSession> build, string[] enemies, AutoPolicy policy)
    {
        int wins = 0;
        int winningRounds = 0;
        for (int seed = 0; seed < runs; seed++)
        {
            GameSession session = build(seed);
            BattleEngine engine = new(session, enemies.Select(content.enemy));
            engine.start();
            while (engine.outcome == BattleOutcome.Ongoing && engine.round < 60)
            {
                engine.execute(engine.currentActor!.side == Side.Party ? policy.decide(engine, session) : engine.decideEnemyAction());
            }

            if (engine.outcome == BattleOutcome.Victory)
            {
                wins++;
                winningRounds += engine.round;
            }
        }

        return (wins / (double)runs, wins == 0 ? 0 : winningRounds / (double)wins);
    }

    /// <summary>M4: boss fights at the expected level should last about 12–15 rounds (they used to run to ~19).</summary>
    private static void assertBossLength(double rounds, string name) =>
        Assert.True(rounds is >= 11 and <= 16, $"{name} lasts {rounds:F1} rounds at the expected level (target 12–15)");

    [Theory]
    [InlineData("woodsEdge")]
    [InlineData("woodsPath")]
    public void soloRandomBattlesAreWinnable(string locationId)
    {
        foreach (EncounterDef encounter in content.location(locationId).encounters)
        {
            double rate = winRate(seed => party(seed, ("hero", 3, ["woodenSword", "clothTunic"])), [.. encounter.enemies], new AutoPolicy { spendMp = false });
            Assert.True(rate >= 0.95, $"{string.Join("+", encounter.enemies)} at {locationId}: {rate:P0}");
        }
    }

    [Fact]
    public void rinsRescueIsSafeAtTheExpectedLevel()
    {
        double rate = winRate(
            seed => party(seed, ("hero", 4, ["woodenSword", "clothTunic"]), ("rin", 4, ["huntersBow", "clothTunic"])),
            ["wolf", "wolf"],
            new AutoPolicy());

        Assert.True(rate >= 0.95, $"rescue: {rate:P0}");
    }

    [Fact]
    public void forestLordIsBeatableButNotFreeWhenUnderLevelled()
    {
        (string, int, string[])[] at(int level) =>
            [("hero", level, ["bronzeSword", "leatherArmor"]), ("rin", level, ["longBow", "clothTunic", "leatherCap"])];
        string[] battle = ["venomShroom", "forestLord", "venomShroom"];

        (double expected, double rounds) = fight(seed => party(seed, at(7)), battle, new AutoPolicy());
        double low = winRate(seed => party(seed, at(5)), battle, new AutoPolicy());

        Assert.True(expected >= 0.8, $"boss at Lv7: {expected:P0}");
        Assert.True(low <= 0.6, $"boss at Lv5 should be a real risk: {low:P0}");
        assertBossLength(rounds, "forest lord");
    }

    [Fact]
    public void deepSerpentIsBeatableButNotFreeWhenUnderLevelled()
    {
        (string, int, string[])[] at(int level) =>
        [
            ("hero", level, ["corsairSaber", "chainMail", "ironHelm", "pearlAmulet"]),
            ("rin", level, ["compositeBow", "rangerVest", "ironHelm"]),
            ("bal", level, ["ironAxe", "chainMail", "leatherCap", "shellShield"]),
        ];
        string[] battle = ["bloodLeech", "deepSerpent", "bloodLeech"];
        GameSession stocked(int seed, int level)
        {
            GameSession session = party(seed, at(level));
            session.inventory.add("hiPotion", 3);
            session.inventory.add("ether", 2);
            session.inventory.add("phoenixDown", 2);
            return session;
        }

        (double expected, double rounds) = fight(seed => stocked(seed, 12), battle, new AutoPolicy());
        double low = winRate(seed => stocked(seed, 10), battle, new AutoPolicy());

        Assert.True(expected >= 0.75, $"serpent at Lv12: {expected:P0}");
        Assert.True(low <= 0.6, $"serpent at Lv10 should be a real risk: {low:P0}");
        assertBossLength(rounds, "serpent");
    }

    [Fact]
    public void ruinGuardianIsBeatableButNotFreeWhenUnderLevelled()
    {
        (string, int, string[])[] at(int level) =>
        [
            ("hero", level, ["sunBlade", "steelPlate", "sandTurban", "pearlAmulet"]),
            ("rin", level, ["hornBow", "desertCloak", "sandTurban", "acornCharm"]),
            ("bal", level, ["warHammer", "steelPlate", "ironHelm", "guardianShield"]),
            ("xue", level, ["crystalStaff", "priestRobe", "sandTurban", "frostRing"]),
        ];
        string[] battle = ["fireSpirit", "ruinGuardian", "fireSpirit"];
        GameSession stocked(int seed, int level)
        {
            GameSession session = party(seed, at(level));
            session.inventory.add("hiPotion", 5);
            session.inventory.add("hiEther", 2);
            session.inventory.add("phoenixDown", 3);
            return session;
        }

        (double expected, double rounds) = fight(seed => stocked(seed, 16), battle, new AutoPolicy());
        double low = winRate(seed => stocked(seed, 14), battle, new AutoPolicy());

        Assert.True(expected >= 0.75, $"guardian at Lv16: {expected:P0}");
        Assert.True(low <= 0.6, $"guardian at Lv14 should be a real risk: {low:P0}");
        assertBossLength(rounds, "guardian");
    }

    [Fact]
    public void demonKingTakesBothPhasesAndRewardsTheExpectedLevel()
    {
        (string, int, string[])[] at(int level) =>
        [
            ("hero", level, ["holySword", "mithrilMail", "mithrilHelm", "angelRing"]),
            ("rin", level, ["galeBow", "mysticRobe", "sandTurban", "acornCharm"]),
            ("bal", level, ["titanAxe", "mithrilMail", "ironHelm", "dragonShield"]),
            ("xue", level, ["sageStaff", "mysticRobe", "sandTurban", "frostRing"]),
        ];
        string[] battle = ["shadowKnight", "demonKing", "shadowKnight"];
        GameSession stocked(int seed, int level)
        {
            GameSession session = party(seed, at(level));
            session.inventory.add("hiPotion", 6);
            session.inventory.add("hiEther", 3);
            session.inventory.add("phoenixDown", 4);
            session.inventory.add("elixir", 2);
            return session;
        }

        (double expected, double rounds) = fight(seed => stocked(seed, 19), battle, new AutoPolicy());
        double low = winRate(seed => stocked(seed, 17), battle, new AutoPolicy());

        Assert.True(expected >= 0.7, $"demon king at Lv19: {expected:P0}");
        Assert.True(low <= 0.5, $"demon king at Lv17 should be a real risk: {low:P0}");
        assertBossLength(rounds, "demon king");
    }
}
