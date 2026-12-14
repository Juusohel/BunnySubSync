using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace BunnySubSync.Api;

// DTOs mirror the server's wire contract exactly — field names/shapes are
// not ours to "improve".

public sealed class SyncResponse
{
    [JsonPropertyName("server_time")] public DateTimeOffset ServerTime { get; set; }
    [JsonPropertyName("user")] public SyncUser User { get; set; } = new();
    [JsonPropertyName("multi_fc_mode")] public bool MultiFcMode { get; set; }
    [JsonPropertyName("free_companies")] public List<SyncFreeCompany> FreeCompanies { get; set; } = new();
    [JsonPropertyName("submarines")] public List<SyncSubmarine> Submarines { get; set; } = new();
    [JsonPropertyName("salvage_items")] public List<SyncSalvageItem> SalvageItems { get; set; } = new();
}

public sealed class SyncUser
{
    [JsonPropertyName("pid")] public string Pid { get; set; } = string.Empty;
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
}

public sealed class SyncFreeCompany
{
    [JsonPropertyName("id")] public int Id { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("world")] public string? World { get; set; }
    [JsonPropertyName("is_primary")] public bool IsPrimary { get; set; }

    // True when the key-holder is an accepted member of this FC (owned by
    // another user); own FCs are false.
    [JsonPropertyName("shared")] public bool Shared { get; set; }

    // True when the membership is view-only: listed for the stats tab but
    // never a mapping/push target (the server rejects such pushes anyway).
    [JsonPropertyName("read_only")] public bool ReadOnly { get; set; }

    // The FC owner's name on shared FCs, so two identically-named shared FCs
    // are distinguishable in the mapping dropdown; null for own FCs.
    [JsonPropertyName("owner_name")] public string? OwnerName { get; set; }
}

public sealed class SyncSubmarine
{
    [JsonPropertyName("id")] public int Id { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("free_company_id")] public int? FreeCompanyId { get; set; }
    [JsonPropertyName("rank")] public int? Rank { get; set; }
    [JsonPropertyName("hull_type")] public string? HullType { get; set; }

    // Mirror the sub's FC flags: a shared sub belongs to the FC owner but a
    // writer member may push into it; read_only mirrors a viewer membership.
    [JsonPropertyName("shared")] public bool Shared { get; set; }
    [JsonPropertyName("read_only")] public bool ReadOnly { get; set; }
}

public sealed class SyncSalvageItem
{
    [JsonPropertyName("id")] public int Id { get; set; }
    [JsonPropertyName("ffxiv_item_id")] public uint? FfxivItemId { get; set; }
    [JsonPropertyName("item_name")] public string ItemName { get; set; } = string.Empty;
    [JsonPropertyName("vendor_gil_value")] public int VendorGilValue { get; set; }
}

public sealed class PushRow
{
    [JsonPropertyName("external_voyage_id")] public string ExternalVoyageId { get; set; } = string.Empty;
    [JsonPropertyName("submarine_id")] public int SubmarineId { get; set; }
    [JsonPropertyName("client_submarine_name")] public string? ClientSubmarineName { get; set; }
    [JsonPropertyName("route")] public string Route { get; set; } = string.Empty;
    [JsonPropertyName("route_duration_minutes")] public int RouteDurationMinutes { get; set; }
    [JsonPropertyName("deployed_at")] public DateTimeOffset DeployedAt { get; set; }
    // Set on Estimate & queue rows: deployed_at is back-computed from the
    // collection, so the server keeps an existing row's stored dispatch time
    // (real dispatch push from another computer, or a manual entry) over it.
    [JsonPropertyName("deployed_at_estimated")] public bool DeployedAtEstimated { get; set; }
    [JsonPropertyName("collected_at")] public DateTimeOffset? CollectedAt { get; set; }
    [JsonPropertyName("ceruleum_tanks")] public int CeruleumTanks { get; set; }
    [JsonPropertyName("notes")] public string? Notes { get; set; }
    [JsonPropertyName("loot")] public List<PushLoot> Loot { get; set; } = new();

    // The sub's build when it was dispatched; null when the plugin didn't see
    // it. The site keeps the first build it gets for a voyage.
    [JsonPropertyName("build")] public PushBuild? Build { get; set; }

    // The voyage's raw SubmarineExploration row ids, in visit order. Route
    // letters are relative to each map's start, so the same letters name
    // different sectors on different maps; these ids don't.
    [JsonPropertyName("sector_ids")] public uint[]? SectorIds { get; set; }

    // Collection rows only: the result per sector, in visit order. `loot`
    // above is the same items summed per voyage; this keeps which sector gave
    // what and the game's verdict lines. Null when it wasn't captured.
    [JsonPropertyName("sector_results")] public List<PushSectorResult>? SectorResults { get; set; }
}

public sealed class PushSectorResult
{
    [JsonPropertyName("sector_id")] public uint SectorId { get; set; }
    // 0 = this sector unlocked nothing.
    [JsonPropertyName("unlocked_sector_id")] public uint UnlockedSectorId { get; set; }
    [JsonPropertyName("favor_line")] public uint FavorLine { get; set; }
    [JsonPropertyName("exp_gained")] public uint ExpGained { get; set; }
    [JsonPropertyName("primary")] public PushSectorItem Primary { get; set; } = new();
    [JsonPropertyName("additional")] public PushSectorItem? Additional { get; set; }
    // The rest of the game's entry, unchanged. Null when it wasn't read.
    [JsonPropertyName("raw")] public PushSectorRaw? Raw { get; set; }
}

public sealed class PushSectorRaw
{
    [JsonPropertyName("point_rating")] public uint PointRating { get; set; }
    [JsonPropertyName("first_exploration")] public bool FirstExploration { get; set; }
    [JsonPropertyName("additional_submarine_unlocked")] public bool AdditionalSubmarineUnlocked { get; set; }
    [JsonPropertyName("double_dip")] public bool DoubleDip { get; set; }
    [JsonPropertyName("discovered_line_primary")] public uint DiscoveredLinePrimary { get; set; }
    [JsonPropertyName("discovered_line_additional")] public uint DiscoveredLineAdditional { get; set; }
    [JsonPropertyName("survey_line_additional")] public uint SurveyLineAdditional { get; set; }
    [JsonPropertyName("yield_line_additional")] public uint YieldLineAdditional { get; set; }
}

public sealed class PushSectorItem
{
    [JsonPropertyName("item_id")] public uint ItemId { get; set; }
    [JsonPropertyName("quantity")] public int Quantity { get; set; }
    [JsonPropertyName("hq")] public bool Hq { get; set; }
    [JsonPropertyName("survey_line")] public uint SurveyLine { get; set; }
    [JsonPropertyName("yield_line")] public uint YieldLine { get; set; }
}

// Rank plus the four raw SubmarinePart row ids.
public sealed class PushBuild
{
    [JsonPropertyName("rank")] public ushort Rank { get; set; }
    [JsonPropertyName("hull_part_id")] public ushort HullPartId { get; set; }
    [JsonPropertyName("stern_part_id")] public ushort SternPartId { get; set; }
    [JsonPropertyName("bow_part_id")] public ushort BowPartId { get; set; }
    [JsonPropertyName("bridge_part_id")] public ushort BridgePartId { get; set; }
}

public sealed class PushLoot
{
    [JsonPropertyName("ffxiv_item_id")] public uint? FfxivItemId { get; set; }
    [JsonPropertyName("item_name")] public string? ItemName { get; set; }
    [JsonPropertyName("quantity")] public int Quantity { get; set; }
    [JsonPropertyName("hq")] public bool Hq { get; set; }
}

internal sealed class PushRequest
{
    [JsonPropertyName("deployments")] public List<PushRow> Deployments { get; set; } = new();
}

public sealed class PushResponse
{
    [JsonPropertyName("total")] public int Total { get; set; }
    [JsonPropertyName("created")] public int Created { get; set; }
    [JsonPropertyName("completed")] public int Completed { get; set; }
    [JsonPropertyName("enriched")] public int Enriched { get; set; }
    [JsonPropertyName("duplicates")] public int Duplicates { get; set; }
    [JsonPropertyName("errors")] public int Errors { get; set; }
    [JsonPropertyName("results")] public List<PushRowResult> Results { get; set; } = new();
}

public sealed class PushRowResult
{
    [JsonPropertyName("external_voyage_id")] public string ExternalVoyageId { get; set; } = string.Empty;
    [JsonPropertyName("status")] public string Status { get; set; } = string.Empty;
    [JsonPropertyName("deployment_id")] public int? DeploymentId { get; set; }
    [JsonPropertyName("unmatched_items")] public List<string> UnmatchedItems { get; set; } = new();
    [JsonPropertyName("message")] public string? Message { get; set; }

    // On an "error" row: "submarine_not_found" (the submarine isn't one this
    // account may write; its link is cleared), "unreadable_row" (the site
    // couldn't read the row) or "refused". Null from an older site.
    [JsonPropertyName("code")] public string? Code { get; set; }
}

// Response of GET /api/plugin/v1/stats — the in-game overlay aggregate.
// Completed voyages only; every gil value is computed server-side. All rates
// use the planned route duration.
public sealed class StatsResponse
{
    [JsonPropertyName("generated_at")] public DateTimeOffset GeneratedAt { get; set; }
    [JsonPropertyName("scope")] public StatsScope Scope { get; set; } = new();
    [JsonPropertyName("totals")] public StatsTotals Totals { get; set; } = new();
    [JsonPropertyName("per_submarine")] public List<StatsSubmarine> PerSubmarine { get; set; } = new();
    [JsonPropertyName("per_route")] public List<StatsRoute> PerRoute { get; set; } = new();
}

public sealed class StatsScope
{
    // Echoes the request; null = the key-holder's own default scope.
    [JsonPropertyName("free_company_id")] public int? FreeCompanyId { get; set; }
}

public sealed class StatsTotals
{
    [JsonPropertyName("voyages")] public long Voyages { get; set; }
    [JsonPropertyName("gil")] public long Gil { get; set; }
    [JsonPropertyName("voyages_7d")] public long Voyages7d { get; set; }
    [JsonPropertyName("gil_7d")] public long Gil7d { get; set; }
}

public sealed class StatsSubmarine
{
    [JsonPropertyName("id")] public int Id { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("voyages")] public long Voyages { get; set; }
    [JsonPropertyName("total_gil")] public long TotalGil { get; set; }
    [JsonPropertyName("gil_per_route_hour")] public double GilPerRouteHour { get; set; }
}

public sealed class StatsRoute
{
    [JsonPropertyName("route")] public string Route { get; set; } = string.Empty;
    [JsonPropertyName("voyages")] public long Voyages { get; set; }
    [JsonPropertyName("avg_gil")] public double AvgGil { get; set; }
    [JsonPropertyName("gil_per_route_hour")] public double GilPerRouteHour { get; set; }
}

// Body of POST /api/plugin/v1/gamedata — the three submarine sheets,
// dumped once per game version and read in English whatever the client
// language. The field set is everything SubmarineTracker's formulas read; the
// server's route planner ports those formulas, so a field dropped here breaks
// it silently. Integer widths are the sheets' own.
public sealed class GameDataUpload
{
    [JsonPropertyName("game_version")] public string GameVersion { get; set; } = string.Empty;
    [JsonPropertyName("exploration")] public List<GameDataSector> Exploration { get; set; } = new();
    [JsonPropertyName("parts")] public List<GameDataPart> Parts { get; set; } = new();
    [JsonPropertyName("ranks")] public List<GameDataRank> Ranks { get; set; } = new();
}

public sealed class GameDataSector
{
    [JsonPropertyName("sector_id")] public ushort SectorId { get; set; }
    [JsonPropertyName("map_id")] public ushort MapId { get; set; }
    [JsonPropertyName("map_name")] public string MapName { get; set; } = string.Empty;
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    // Route letter relative to the map's start (as in pushed route strings);
    // null on the map's starting point, which has no letter.
    [JsonPropertyName("letter")] public string? Letter { get; set; }
    [JsonPropertyName("starting_point")] public bool StartingPoint { get; set; }
    [JsonPropertyName("rank_required")] public byte RankRequired { get; set; }
    [JsonPropertyName("exp_reward")] public uint ExpReward { get; set; }
    [JsonPropertyName("x")] public short X { get; set; }
    [JsonPropertyName("y")] public short Y { get; set; }
    [JsonPropertyName("z")] public short Z { get; set; }
    [JsonPropertyName("survey_distance")] public byte SurveyDistance { get; set; }
    [JsonPropertyName("survey_duration_min")] public ushort SurveyDurationMin { get; set; }
    [JsonPropertyName("ceruleum_tank_req")] public byte CeruleumTankReq { get; set; }
}

public sealed class GameDataPart
{
    [JsonPropertyName("part_id")] public ushort PartId { get; set; }
    // The part's item name; null for a part id the exporter has no item for.
    [JsonPropertyName("name")] public string? Name { get; set; }
    // Raw sheet values. Slot: 0 hull, 1 stern, 2 bow, 3 bridge.
    [JsonPropertyName("slot")] public byte Slot { get; set; }
    [JsonPropertyName("class")] public ushort Class { get; set; }
    [JsonPropertyName("rank")] public byte Rank { get; set; }
    [JsonPropertyName("components")] public byte Components { get; set; }
    [JsonPropertyName("repair_materials")] public byte RepairMaterials { get; set; }
    [JsonPropertyName("surveillance")] public short Surveillance { get; set; }
    [JsonPropertyName("retrieval")] public short Retrieval { get; set; }
    [JsonPropertyName("speed")] public short Speed { get; set; }
    [JsonPropertyName("range")] public short Range { get; set; }
    [JsonPropertyName("favor")] public short Favor { get; set; }
}

public sealed class GameDataRank
{
    [JsonPropertyName("rank")] public ushort Rank { get; set; }
    [JsonPropertyName("exp_to_next")] public uint ExpToNext { get; set; }
    [JsonPropertyName("capacity")] public ushort Capacity { get; set; }
    [JsonPropertyName("surveillance_bonus")] public byte SurveillanceBonus { get; set; }
    [JsonPropertyName("retrieval_bonus")] public byte RetrievalBonus { get; set; }
    [JsonPropertyName("speed_bonus")] public byte SpeedBonus { get; set; }
    [JsonPropertyName("range_bonus")] public byte RangeBonus { get; set; }
    [JsonPropertyName("favor_bonus")] public byte FavorBonus { get; set; }
}

// 200 body: "created" (a new version, stored: it may wait for an admin on the
// site before it becomes current) or "unchanged" (already stored with the
// same numbers). The plugin treats both as done. 403/409 bodies carry error +
// message instead.
public sealed class GameDataUploadResponse
{
    [JsonPropertyName("status")] public string? Status { get; set; }
    [JsonPropertyName("game_version")] public string? GameVersion { get; set; }
    [JsonPropertyName("error")] public string? Error { get; set; }
    [JsonPropertyName("message")] public string? Message { get; set; }
}

// Body of POST /api/plugin/v1/build: the current build of linked subs whose
// rank or parts changed, and/or the workshop's sector unlocks, as read at
// observed_at. The site keeps a sub's most recently observed build, so a late
// retry can't overwrite a newer one; unlocks only ever add up.
public sealed class BuildPushRequest
{
    [JsonPropertyName("observed_at")] public DateTimeOffset ObservedAt { get; set; }
    [JsonPropertyName("submarines")] public List<BuildPushSubmarine> Submarines { get; set; } = new();
    [JsonPropertyName("unlocks")] public BuildPushUnlocks? Unlocks { get; set; }
}

public sealed class BuildPushSubmarine
{
    [JsonPropertyName("submarine_id")] public int SubmarineId { get; set; }
    [JsonPropertyName("rank")] public ushort Rank { get; set; }
    [JsonPropertyName("hull_part_id")] public ushort HullPartId { get; set; }
    [JsonPropertyName("stern_part_id")] public ushort SternPartId { get; set; }
    [JsonPropertyName("bow_part_id")] public ushort BowPartId { get; set; }
    [JsonPropertyName("bridge_part_id")] public ushort BridgePartId { get; set; }
}

// Sectors are SubmarineExploration row ids; the unlocked set is never empty.
public sealed class BuildPushUnlocks
{
    [JsonPropertyName("free_company_id")] public int FreeCompanyId { get; set; }
    [JsonPropertyName("unlocked_sector_ids")] public uint[] UnlockedSectorIds { get; set; } = [];
    [JsonPropertyName("explored_sector_ids")] public uint[] ExploredSectorIds { get; set; } = [];
}

// 200 body. Sub status: "updated" | "stale" (the site already has a newer
// build) | "not_found" (no such sub, or not one this account may write).
// Unlocks status: "updated" | "unchanged" | "not_found".
public sealed class BuildPushResponse
{
    [JsonPropertyName("submarines")] public List<BuildPushSubmarineResult>? Submarines { get; set; }
    [JsonPropertyName("unlocks")] public BuildPushUnlocksResult? Unlocks { get; set; }
}

public sealed class BuildPushSubmarineResult
{
    [JsonPropertyName("submarine_id")] public int SubmarineId { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = string.Empty;
}

public sealed class BuildPushUnlocksResult
{
    [JsonPropertyName("status")] public string Status { get; set; } = string.Empty;
}
