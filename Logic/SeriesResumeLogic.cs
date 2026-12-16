using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MatchZy
{
    // The match config a series is loaded from again when the server restarts between two of its
    // maps, kept free of CounterStrikeSharp so it can be unit tested (tests/MatchZy.Tests).
    public static class SeriesResumeLogic
    {
        // The config the match was loaded from, changed so that loading it continues the series
        // instead of starting it over: the maps as they were decided (a veto is over, so skip_veto),
        // their sides, and each team's series_score. Everything else (players, cvars, remote log
        // settings, titles) stays as it was. Null when the config cannot carry that: no inline team
        // objects (teams from a file or URL) or no maps.
        public static string? BuildResumeJson(string originalJson, long matchId, IReadOnlyList<string> maplist,
            IReadOnlyList<string> mapSides, int team1SeriesScore, int team2SeriesScore)
        {
            JObject json;
            try
            {
                json = JObject.Parse(originalJson);
            }
            catch (JsonException)
            {
                return null;
            }
            if (json["team1"] is not JObject team1 || json["team2"] is not JObject team2 || maplist.Count == 0)
                return null;

            // A match without an id of its own got one from the database: keep the series on it.
            if (json["matchid"] == null && matchId > 0)
                json["matchid"] = matchId;
            json["skip_veto"] = true;
            json["maplist"] = new JArray(maplist);
            if (mapSides.Count == maplist.Count)
                json["map_sides"] = new JArray(mapSides);
            team1["series_score"] = team1SeriesScore;
            team2["series_score"] = team2SeriesScore;
            return json.ToString(Formatting.None);
        }
    }
}
