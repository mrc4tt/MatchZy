using MatchZy;
using Newtonsoft.Json.Linq;

namespace MatchZy.Tests;

public class SeriesResumeLogicTests
{
    private const string Config = """
        {"num_maps":3,"skip_veto":false,"maplist":["de_mirage","de_inferno","de_nuke","de_anubis","de_dust2"],
         "veto_mode":["team1_ban","team2_ban"],"cvars":{"mp_overtime_enable":"0"},
         "team1":{"name":"A","players":{"76561198000000001":"a"}},
         "team2":{"name":"B","players":{"76561198000000002":"b"}}}
        """;

    [Fact]
    public void CarriesTheDecidedMapsSidesAndScore()
    {
        string? resume = SeriesResumeLogic.BuildResumeJson(Config, 42,
            new[] { "de_nuke", "de_mirage", "de_dust2" }, new[] { "team1_ct", "team2_ct", "knife" }, 1, 0);
        Assert.NotNull(resume);
        var json = JObject.Parse(resume!);
        Assert.True((bool)json["skip_veto"]!);
        Assert.Equal(new[] { "de_nuke", "de_mirage", "de_dust2" }, json["maplist"]!.ToObject<string[]>());
        Assert.Equal(new[] { "team1_ct", "team2_ct", "knife" }, json["map_sides"]!.ToObject<string[]>());
        Assert.Equal(1, (int)json["team1"]!["series_score"]!);
        Assert.Equal(0, (int)json["team2"]!["series_score"]!);
        Assert.Equal(42, (long)json["matchid"]!);
        // The rest of the config is untouched.
        Assert.Equal(3, (int)json["num_maps"]!);
        Assert.Equal("0", (string)json["cvars"]!["mp_overtime_enable"]!);
        Assert.Equal("a", (string)json["team1"]!["players"]!["76561198000000001"]!);
    }

    [Fact]
    public void KeepsTheConfigsOwnMatchIdAndSidesWhenTheSidesAreNotComplete()
    {
        string config = """{"matchid":"7","map_sides":["knife"],"team1":{"name":"A"},"team2":{"name":"B"},"maplist":["de_mirage"]}""";
        string? resume = SeriesResumeLogic.BuildResumeJson(config, 42, new[] { "de_mirage", "de_nuke" }, new[] { "team1_ct" }, 0, 1);
        var json = JObject.Parse(resume!);
        Assert.Equal("7", (string)json["matchid"]!);
        Assert.Equal(new[] { "knife" }, json["map_sides"]!.ToObject<string[]>());
        Assert.Equal(1, (int)json["team2"]!["series_score"]!);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"team1":"teams/a.json","team2":{"name":"B"},"maplist":["de_mirage"]}""")]
    [InlineData("""{"team1":{"name":"A"},"maplist":["de_mirage"]}""")]
    public void NullWhenTheConfigCannotCarryTheSeries(string config)
        => Assert.Null(SeriesResumeLogic.BuildResumeJson(config, 1, new[] { "de_mirage" }, new string[0], 1, 0));

    [Fact]
    public void NullWithoutMaps()
        => Assert.Null(SeriesResumeLogic.BuildResumeJson(Config, 1, new string[0], new string[0], 1, 0));
}
