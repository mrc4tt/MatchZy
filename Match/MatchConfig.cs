using System.Text.Json.Serialization;
using Newtonsoft.Json.Linq;

namespace MatchZy
{
    public class MatchConfig
    {
        // Called on the game thread before handing backup data to a worker. Copy every
        // mutable member so later veto/config edits cannot change an in-flight backup.
        internal MatchConfig SnapshotForBackup()
        {
            var copy = (MatchConfig)MemberwiseClone();
            copy.Maplist = new(Maplist);
            copy.MapsPool = new(MapsPool);
            copy.MapsLeftInVetoPool = new(MapsLeftInVetoPool);
            copy.MapBanOrder = new(MapBanOrder);
            copy.MapSides = new(MapSides);
            copy.ChangedCvars = new(ChangedCvars, ChangedCvars.Comparer);
            copy.OriginalCvars = new(OriginalCvars, OriginalCvars.Comparer);
            copy.Spectators = Spectators.DeepClone();
            return copy;
        }

        [JsonPropertyName("maplist")]
        public List<string> Maplist { get; set; } = new List<string>();

        [JsonPropertyName("maps_pool")]
        public List<string> MapsPool { get; set; } = new List<string>();

        [JsonPropertyName("maps_left_in_veto_pool")]
        public List<string> MapsLeftInVetoPool { get; set; } = new List<string>();

        [JsonPropertyName("map_ban_order")]
        public List<string> MapBanOrder { get; set; } = new List<string>();

        [JsonPropertyName("skip_veto")]
        // Get5 default: a map pool larger than num_maps is vetoed unless skip_veto is set.
        // (A pool of exactly num_maps maps always skips the veto.)
        public bool SkipVeto { get; set; } = false;

        // "match_title": shown in the spectator HUD (mp_teammatchstat_txt). Empty = none.
        public string MatchTitle { get; set; } = "";

        [JsonPropertyName("match_id")]
        public long MatchId { get; set; }

        [JsonPropertyName("num_maps")]
        public int NumMaps { get; set; } = 1;

        [JsonPropertyName("players_per_team")]
        public int PlayersPerTeam { get; set; } = 5;

        // False when the match config left players_per_team out. A team without a listed roster
        // (.matchsetup, "players": "any") then readies up at the size of the teams on the server.
        [JsonIgnore]
        public bool PlayersPerTeamSet { get; set; } = false;

        [JsonPropertyName("min_players_to_ready")]
        public int MinPlayersToReady { get; set; } = 12;

        // False when the match config left min_players_to_ready out: then .forceready needs one
        // player (Get5's default) and join ready mode waits for players_per_team.
        [JsonIgnore]
        public bool MinPlayersToReadySet { get; set; } = false;

        [JsonPropertyName("min_spectators_to_ready")]
        public int MinSpectatorsToReady { get; set; } = 0;

        [JsonPropertyName("current_map_number")]
        public int CurrentMapNumber { get; set; } = 0;

        [JsonPropertyName("map_sides")]
        public List<string> MapSides { get; set; } = new List<string>();

        [JsonPropertyName("series_can_clinch")]
        public bool SeriesCanClinch { get; set; } = true;

        [JsonPropertyName("scrim")]
        public bool Scrim { get; set; } = false;

        [JsonPropertyName("get5_side_selection_time")]
        public int sideselectiontime { get; set; } = 10;

        [JsonPropertyName("wingman")]
        public bool Wingman { get; set; } = false;

        // "competitive", "wingman", "rush" or "1v1". Empty: not set by the match config, then
        // "wingman" decides (see MatchGameMode).
        [JsonPropertyName("game_mode")]
        public string GameMode { get; set; } = "";

        [JsonPropertyName("match_side_type")]
        public string MatchSideType { get; set; } = "standard";

        [JsonPropertyName("changed_cvars")]
        public Dictionary<string, string> ChangedCvars { get; set; } = new();

        [JsonPropertyName("original_cvars")]
        public Dictionary<string, string> OriginalCvars { get; set; } = new();

        [JsonPropertyName("spectators")]
        public JToken Spectators { get; set; } = new JObject();

        [JsonPropertyName("remote_log_url")]
        public string RemoteLogURL { get; set; } = "";

        [JsonPropertyName("remote_log_header_key")]
        public string RemoteLogHeaderKey { get; set; } = "";

        [JsonPropertyName("remote_log_header_value")]
        public string RemoteLogHeaderValue { get; set; } = "";

        [JsonPropertyName("remote_log_auth_key")]
        public string RemoteLogAuthKey { get; set; } = "";

        [JsonPropertyName("remote_log_auth_value")]
        public string RemoteLogAuthValue { get; set; } = "";
    }
}
