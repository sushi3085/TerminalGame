using TerminalGame.Rpg.Battle;
using TerminalGame.Rpg.Data;
using TerminalGame.Rpg.Script;
using TerminalGame.Rpg.State;

namespace TerminalGame.Rpg.World;

/// <summary>What the party can do at a location, given the current story state.</summary>
public static class WorldRules
{
    public static LocationDef currentLocation(this GameSession session) =>
        session.content.location(session.locationId ?? throw new InvalidOperationException("the party is nowhere"));

    public static IReadOnlyList<ExitDef> visibleExits(this GameSession session, LocationDef location) =>
        location.exits.Where(e => Condition.check(e.@if, session)).ToList();

    public static IReadOnlyList<SpotDef> visibleSpots(this GameSession session, LocationDef location) =>
        location.spots.Where(s => Condition.check(s.@if, session)).ToList();

    public static string exitLabel(this GameSession session, ExitDef exit) =>
        exit.label.Length > 0 ? exit.label : "前往" + session.content.location(exit.to).name;

    /// <summary>The script to run on arrival, if any trigger matches.</summary>
    public static string? arrivalScript(this GameSession session, LocationDef location) =>
        location.onEnter.FirstOrDefault(t => Condition.check(t.@if, session))?.script;

    /// <summary>Moves the party along <paramref name="exit"/> and returns the new location.</summary>
    public static LocationDef travel(this GameSession session, ExitDef exit)
    {
        session.locationId = exit.to;
        return session.content.location(exit.to);
    }

    /// <summary>
    /// The exit to take from <paramref name="from"/> to get closer to <paramref name="goalId"/>: the first step of a
    /// shortest route (breadth-first search over the exits the party can see right now). Null when already there or
    /// when no visible route exists (the way is still closed by the story).
    /// </summary>
    public static ExitDef? nextExitToward(this GameSession session, LocationDef from, string goalId)
    {
        if (from.id == goalId)
        {
            return null;
        }

        Dictionary<string, ExitDef> firstStep = new();
        Queue<LocationDef> queue = new();
        HashSet<string> seen = new() { from.id };
        queue.Enqueue(from);
        while (queue.Count > 0)
        {
            LocationDef here = queue.Dequeue();
            foreach (ExitDef exit in session.visibleExits(here))
            {
                if (!seen.Add(exit.to))
                {
                    continue;
                }

                ExitDef step = ReferenceEquals(here, from) ? exit : firstStep[here.id];
                if (exit.to == goalId)
                {
                    return step;
                }

                firstStep[exit.to] = step;
                queue.Enqueue(session.content.location(exit.to));
            }
        }

        return null;
    }

    /// <summary>Where the current objective points from here: the exit to take, or (at the goal) the spot to visit.</summary>
    public static (ExitDef? exit, SpotDef? spot) guidance(this GameSession session, LocationDef here)
    {
        if (session.currentObjectiveEntry() is not { goal: string goal } objective)
        {
            return (null, null);
        }

        if (goal != here.id)
        {
            return (session.nextExitToward(here, goal), null);
        }

        SpotDef? spot = objective.goalSpot is null ? null : session.visibleSpots(here).FirstOrDefault(s => s.script == objective.goalSpot);
        return (null, spot);
    }

    /// <summary>Rolls for a random battle; <paramref name="forced"/> skips the encounter-rate check (searching the area).</summary>
    public static EncounterDef? rollEncounter(this GameSession session, LocationDef location, bool forced = false)
    {
        if (!location.hasEncounters || (!forced && session.random.NextDouble() >= location.encounterRate))
        {
            return null;
        }

        return session.pickEncounter(location);
    }

    /// <summary>One of the location's encounters, by weight.</summary>
    public static EncounterDef pickEncounter(this GameSession session, LocationDef location)
    {
        int roll = session.random.Next(location.encounters.Sum(e => e.weight));
        foreach (EncounterDef encounter in location.encounters)
        {
            if (roll < encounter.weight)
            {
                return encounter;
            }

            roll -= encounter.weight;
        }

        return location.encounters[^1];
    }
}

/// <summary>Buying and selling. Items sell for half their price; key items cannot be sold.</summary>
public static class ShopRules
{
    public static int sellPrice(ItemDef item) => item.price / 2;

    public static bool canSell(ItemDef item) => item.kind != ItemKind.Key && item.price > 0;

    /// <summary>How many of <paramref name="item"/> the party can buy right now (gold and stack limit).</summary>
    public static int maxAffordable(GameSession session, ItemDef item) =>
        item.price <= 0 ? 0 : Math.Min(session.gold / item.price, Inventory.maxStack - session.inventory.count(item.id));

    public static bool buy(GameSession session, ItemDef item, int count = 1)
    {
        if (count <= 0 || count > maxAffordable(session, item))
        {
            return false;
        }

        session.gold -= item.price * count;
        session.inventory.add(item.id, count);
        return true;
    }

    public static bool sell(GameSession session, ItemDef item, int count = 1)
    {
        if (!canSell(item) || !session.inventory.remove(item.id, count))
        {
            return false;
        }

        session.gold += sellPrice(item) * count;
        return true;
    }
}

/// <summary>Using healing items and skills from the party menu, outside battle.</summary>
public static class FieldRules
{
    public static bool isFieldEffect(EffectDef? effect) =>
        effect?.kind is EffectKind.Heal or EffectKind.RestoreMp or EffectKind.Revive or EffectKind.Return;

    public static bool usableInField(ItemDef item) => item.kind == ItemKind.Consumable && isFieldEffect(item.effect);

    public static bool usableInField(SkillDef skill) => isFieldEffect(skill.effect);

    /// <summary>Where a <see cref="EffectKind.Return"/> item would take the party right now, or null if it would not work here.</summary>
    public static LocationDef? returnDestination(GameSession session)
    {
        LocationDef here = session.currentLocation();
        if (here.kind == LocationKind.Town || session.respawnLocationId is not string target || target == here.id)
        {
            return null;
        }

        return session.content.location(target);
    }

    /// <summary>Consumes one <see cref="EffectKind.Return"/> item and moves the party to where it last rested.</summary>
    public static LocationDef useReturnItem(GameSession session, ItemDef item)
    {
        if (item.effect?.kind != EffectKind.Return || returnDestination(session) is not LocationDef destination || !session.inventory.remove(item.id))
        {
            throw new InvalidOperationException($"cannot use {item.id} here");
        }

        session.locationId = destination.id;
        return destination;
    }

    /// <summary>Whether <paramref name="target"/> would gain anything (fallen members can only be revived).</summary>
    public static bool wouldHelp(EffectDef effect, PartyMember target) => effect.kind switch
    {
        EffectKind.Revive => !target.isAlive,
        EffectKind.Heal => target.isAlive && target.hp < target.stats.maxHp,
        EffectKind.RestoreMp => target.isAlive && target.mp < target.stats.maxMp,
        _ => false,
    };

    /// <summary>Consumes one <paramref name="item"/> on <paramref name="target"/> (or the whole party for All* items).</summary>
    public static IReadOnlyList<(PartyMember member, int amount)> useItem(GameSession session, ItemDef item, PartyMember target)
    {
        if (!usableInField(item) || item.effect!.kind == EffectKind.Return || !session.inventory.remove(item.id))
        {
            throw new InvalidOperationException($"cannot use {item.id} here");
        }

        // Items have no user; their heal does not scale with anyone's magic.
        return apply(session, default, item.effect!, targetsFor(session, item.target, target));
    }

    public static IReadOnlyList<(PartyMember member, int amount)> castSkill(GameSession session, PartyMember caster, SkillDef skill, PartyMember target)
    {
        if (!usableInField(skill) || !caster.isAlive || !caster.skills.Contains(skill) || caster.mp < skill.mpCost)
        {
            throw new InvalidOperationException($"{caster.name} cannot cast {skill.id} now");
        }

        caster.mp -= skill.mpCost;
        return apply(session, caster.stats, skill.effect, targetsFor(session, skill.target, skill.target == TargetKind.Self ? caster : target));
    }

    private static IEnumerable<PartyMember> targetsFor(GameSession session, TargetKind kind, PartyMember chosen) =>
        kind == TargetKind.AllAllies ? session.party : [chosen];

    /// <summary>Amounts are HP restored (Heal, Revive) or MP restored.</summary>
    private static IReadOnlyList<(PartyMember member, int amount)> apply(GameSession session, StatBlock user, EffectDef effect, IEnumerable<PartyMember> targets)
    {
        List<(PartyMember, int)> results = new();
        foreach (PartyMember member in targets.Where(m => m.isAlive != (effect.kind == EffectKind.Revive)))
        {
            if (effect.kind == EffectKind.Revive)
            {
                member.hp = Math.Max(1, member.stats.maxHp * effect.power / 100);
                results.Add((member, member.hp));
            }
            else if (effect.kind == EffectKind.Heal)
            {
                int before = member.hp;
                member.hp += DamageFormula.rollHeal(user, effect, session.random);
                results.Add((member, member.hp - before));
            }
            else
            {
                int before = member.mp;
                member.mp += effect.power;
                results.Add((member, member.mp - before));
            }
        }

        return results;
    }
}
