using TerminalGame.Rpg.Data;
using TerminalGame.Rpg.State;
using TerminalGame.Rpg.World;

namespace TerminalGame.Rpg.Tests;

/// <summary>Walkable location maps: parsing, what each tile means, where the party appears, and validation.</summary>
public class MapTests
{
    // Town: elder (E) in the middle, woods to the west (W, the whole left edge), the cave door (C) closed until caveOpen,
    // the shop (S) only after meeting the elder.
    private const string locations = """
        [
          { "id": "town", "name": "Town", "kind": "Town",
            "map": [
              "#######",
              "W..E..#",
              "W.@...C",
              "W..S..#",
              "#######"
            ],
            "exits": [ { "to": "woods", "at": "W" }, { "to": "cave", "label": "Into the cave", "if": "flag:caveOpen", "at": "C" } ],
            "spots": [ { "label": "Elder", "script": "elder", "at": "E", "glyph": "人" }, { "label": "Shop", "script": "openShop", "if": "flag:metElder", "at": "S" } ],
            "onEnter": [ { "if": "flag:metElder == 0", "script": "elder" } ] },
          { "id": "woods", "name": "Woods", "encounterRate": 0.5,
            "map": [ "tttt", "T.@.", "tttt" ],
            "exits": [ { "to": "town", "at": "T" } ],
            "encounters": [ { "enemies": [ "blob" ], "weight": 3 }, { "enemies": [ "blob", "wisp" ], "weight": 1 } ] },
          { "id": "cave", "name": "Cave", "kind": "Dungeon", "exits": [ { "to": "town" } ] }
        ]
        """;

    private static GameSession session(string locationsJson = locations)
    {
        Dictionary<string, string> files = TestContent.files();
        files[ContentDb.locationsFile] = locationsJson;
        return GameSession.newGame(ContentDb.parse(files), 1);
    }

    private static List<string> errorsFor(string locationsJson)
    {
        Dictionary<string, string> files = TestContent.files();
        files[ContentDb.locationsFile] = locationsJson;
        return Assert.Throws<ContentException>(() => ContentDb.parse(files)).errors.ToList();
    }

    [Fact]
    public void parsesTerrainMarkersAndTheStart()
    {
        LocationMap map = session().content.mapOf("town")!;

        Assert.Equal(7, map.width);
        Assert.Equal(5, map.height);
        Assert.Equal(new GridPoint(2, 2), map.start);
        Assert.Equal(Terrain.Wall, map.terrainAt(new GridPoint(0, 0)));
        Assert.Equal(Terrain.Ground, map.terrainAt(new GridPoint(2, 2))); // '@' stands on its neighbors' ground
        Assert.Equal(Terrain.Void, map.terrainAt(new GridPoint(-1, 0)));
        Assert.Equal(3, map.tilesOf('W').Count);
        Assert.Equal('E', map.markerAt(new GridPoint(3, 1)));
        Assert.Null(map.markerAt(new GridPoint(2, 2)));
        Assert.Null(session().content.mapOf("cave")); // menu-only locations have no map
    }

    [Fact]
    public void tilesFollowTheStoryFlags()
    {
        GameSession s = session();
        LocationDef town = s.currentLocation();
        LocationMap map = s.mapOf(town)!;
        GridPoint cave = new(6, 2);
        GridPoint shop = new(3, 3);

        Assert.Equal(TileUse.Exit, s.useOf(town, map, new GridPoint(0, 1)));
        Assert.Equal(TileUse.Spot, s.useOf(town, map, new GridPoint(3, 1)));
        Assert.Equal(TileUse.Blocked, s.useOf(town, map, cave)); // closed exits block
        Assert.Equal(TileUse.Open, s.useOf(town, map, shop)); // hidden spots are just ground
        Assert.Equal(TileUse.Blocked, s.useOf(town, map, new GridPoint(0, 0)));

        s.flags["caveOpen"] = 1;
        s.flags["metElder"] = 1;

        Assert.Equal(TileUse.Exit, s.useOf(town, map, cave));
        Assert.Equal("cave", s.exitAt(town, map, cave)?.to);
        Assert.Equal(TileUse.Spot, s.useOf(town, map, shop));
        Assert.Equal("Shop", s.spotAt(town, map, shop)?.label);
    }

    [Fact]
    public void thePartyArrivesBesideTheExitItCameThrough()
    {
        GameSession s = session();
        LocationDef town = s.content.location("town");
        LocationMap map = s.mapOf(town)!;

        Assert.Equal(new GridPoint(1, 2), MapRules.entryPoint(town, map, "woods")); // beside the middle 'W'
        Assert.Equal(new GridPoint(5, 2), MapRules.entryPoint(town, map, "cave"));
        Assert.Equal(map.start, MapRules.entryPoint(town, map, null));
        Assert.Equal(map.start, MapRules.entryPoint(town, map, "nowhere"));
    }

    [Fact]
    public void stepEncountersWaitForTheGracePeriodAndNeverHappenInTown()
    {
        GameSession s = session();
        LocationDef woods = s.content.location("woods");

        Assert.Null(s.rollStepEncounter(s.content.location("town"), 1000));
        for (int i = 0; i < 200; i++)
        {
            Assert.Null(s.rollStepEncounter(woods, MapRules.graceSteps - 1));
        }

        int battles = Enumerable.Range(0, 4000).Count(_ => s.rollStepEncounter(woods, MapRules.graceSteps) is not null);
        double expected = 4000 * woods.encounterRate / MapRules.stepsPerEncounterRoll;
        Assert.InRange(battles, expected * 0.8, expected * 1.2);
    }

    [Fact]
    public void brokenMapsAreReported()
    {
        List<string> errors = errorsFor("""
            [
              { "id": "town", "name": "Town",
                "map": [ "#####", "#.X?#", "#.E.#", "##Q##", "#...#" ],
                "exits": [ { "to": "woods", "at": "W" }, { "to": "cave" } ],
                "spots": [ { "label": "Elder", "script": "elder", "at": "E" }, { "label": "Two", "script": "elder", "at": "E" } ] },
              { "id": "woods", "name": "Woods", "exits": [ { "to": "town", "at": "T" } ] },
              { "id": "cave", "name": "Cave", "map": [ "@.", "#Z" ], "exits": [ { "to": "town", "at": "Z" } ] }
            ]
            """);

        Assert.Contains(errors, e => e.Contains("location 'town': unknown map character '?'"));
        Assert.Contains(errors, e => e.Contains("location 'town': the map needs exactly one '@'"));
        Assert.Contains(errors, e => e.Contains("location 'town': exit to 'cave' has no 'at'"));
        Assert.Contains(errors, e => e.Contains("location 'town': exit to 'woods': marker 'W' is not on the map"));
        Assert.Contains(errors, e => e.Contains("marker 'E' is used by spot 'Elder' and spot 'Two'"));
        Assert.Contains(errors, e => e.Contains("map marker 'X' belongs to no exit or spot"));
        Assert.Contains(errors, e => e.Contains("location 'woods': 'at' needs a map"));
        Assert.DoesNotContain(errors, e => e.Contains("location 'cave'"));
    }

    [Fact]
    public void everythingOnAMapMustBeReachableOnFoot()
    {
        List<string> errors = errorsFor("""
            [
              { "id": "town", "name": "Town",
                "map": [ "#####", "#@#E#", "##W##" ],
                "exits": [ { "to": "woods", "at": "W" } ],
                "spots": [ { "label": "Elder", "script": "elder", "at": "E" } ] },
              { "id": "woods", "name": "Woods", "exits": [ { "to": "town" } ] }
            ]
            """);

        Assert.Contains(errors, e => e.Contains("spot 'Elder' cannot be reached on foot"));
        Assert.Contains(errors, e => e.Contains("exit to 'woods' cannot be reached on foot"));
    }
}
