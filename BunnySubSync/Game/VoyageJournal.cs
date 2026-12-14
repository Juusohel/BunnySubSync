using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using BunnySubSync.Api;

namespace BunnySubSync.Game;

public enum OutboxState
{
    /// <summary>Dispatch observed; waiting for the voyage result.</summary>
    PendingCollection,

    /// <summary>Voyage assembled into a PushRow; ready for the outbox worker.</summary>
    Queued,

    /// <summary>Pushed to the server.</summary>
    Sent,

    /// <summary>Needs attention — see FailureMessage (e.g. "missed dispatch").</summary>
    Failed,

    /// <summary>Deliberately not pushed (FC/sub disabled in the mapping) —
    /// terminal and quiet; Retry re-queues if re-enabled.</summary>
    Skipped,
}

/// <summary>
/// One voyage, from observed dispatch to pushed result. Serialized to
/// voyages.json — keep changes backward-compatible (unknown fields are
/// ignored on load, missing ones get defaults).
/// </summary>
public sealed class JournalEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public ulong FcId { get; set; }
    public uint SubRegisterTime { get; set; }
    public string SubName { get; set; } = string.Empty;
    public DateTime DispatchedUtc { get; set; }

    /// <summary>DispatchedUtc was computed back from the scheduled return
    /// rather than observed: the dispatch was missed, or seen too late to
    /// time it. Rows built from this entry say so (deployed_at_estimated).</summary>
    public bool DeployedAtEstimated { get; set; }

    public uint ScheduledReturnUnix { get; set; }
    public uint[] Sectors { get; set; } = [];

    /// <summary>The sub's build when this voyage was dispatched, so the
    /// collection row carries it even if the dispatch row was never sent. Null
    /// when unknown: a missed dispatch never seen under way, or an entry
    /// recorded by a version that didn't keep it.</summary>
    public SubBuild? Build { get; set; }

    public OutboxState State { get; set; }
    public string? FailureMessage { get; set; }
    public PushRow? BuiltRow { get; set; }
    public DateTime? CollectedUtc { get; set; }

    /// <summary>Loot captured for a journal-missed voyage, kept so the explicit
    /// "Estimate &amp; queue" action can still build the full row later.</summary>
    public List<LootLine>? PendingLoot { get; set; }

    /// <summary>The voyage result per sector, raw, as the game reported it at
    /// collection, so a row built later still carries it. Null before
    /// collection, and on entries recorded by a version that didn't keep
    /// it.</summary>
    public List<SectorResult>? SectorResults { get; set; }

    public bool Simulated { get; set; }

    // --- Outbox fields ------------------------------------------------------

    /// <summary>Dispatch stage: the incomplete (collected_at = null) row pushed at
    /// dispatch time. Shares the collection row's external_voyage_id.</summary>
    public PushRow? DispatchRow { get; set; }

    /// <summary>Whether the dispatch row reached the server. If it never does,
    /// the collection push alone creates the full row — no coupling.</summary>
    public bool DispatchPushed { get; set; }

    /// <summary>How many times the site refused the dispatch row. At three it
    /// is no longer sent; the entry stays at sea, so the collection still
    /// joins it and goes out as usual. Additive: older versions ignore
    /// it.</summary>
    public int DispatchRefusals { get; set; }

    /// <summary>Server verdict for the collection push: created | completed |
    /// enriched | duplicate.</summary>
    public string? PushStatus { get; set; }

    /// <summary>Loot names the server couldn't match to its catalog.</summary>
    public List<string>? UnmatchedItems { get; set; }

    /// <summary>Why the outbox is currently not pushing this entry (e.g.
    /// waiting for mapping) — informational, shown in the Log tab.</summary>
    public string? WaitReason { get; set; }
}

/// <summary>
/// Persisted voyage journal. Two invariants (bugs waiting to happen
/// otherwise):
/// 1. This is an append-style list of voyages, never a per-sub slot — a
///    collect-then-redispatch produces a second entry, it never overwrites
///    the first before the outbox drains it.
/// 2. The journal itself records only what it's told; the baseline-is-not-a-
///    dispatch rule lives in the producer (SubSnapshotService).
/// Thread-safe: the result hook fires on the network thread while ImGui reads
/// on the main thread.
/// </summary>
public sealed class VoyageJournal
{
    private const int MaxEntries = 300; // prune oldest Sent entries past this

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly object sync = new();
    private readonly string path;
    private readonly List<JournalEntry> entries = [];

    public VoyageJournal(string configDirectory)
    {
        path = Path.Combine(configDirectory, "voyages.json");
        Load();
    }

    /// <param name="estimatedDispatchUtc">The dispatch time to record instead
    /// of the observed one, for a dispatch seen too late to time it.</param>
    public JournalEntry AppendDispatch(SubDispatched ev, DateTime? estimatedDispatchUtc = null)
    {
        var entry = new JournalEntry
        {
            FcId = ev.FcId,
            SubRegisterTime = ev.SubRegisterTime,
            SubName = ev.SubName,
            DispatchedUtc = estimatedDispatchUtc ?? ev.DispatchedUtc,
            DeployedAtEstimated = estimatedDispatchUtc != null,
            ScheduledReturnUnix = ev.ScheduledReturnUnix,
            Sectors = ev.Sectors,
            Build = ev.Build,
            State = OutboxState.PendingCollection,
            Simulated = ev.Simulated,
        };

        lock (sync)
        {
            entries.Add(entry);
            SaveLocked();
        }

        return entry;
    }

    public JournalEntry AppendMissedDispatch(
        VoyageCompleted ev, uint lastKnownReturnUnix, SubBuild? lastKnownBuild, string subName)
    {
        var entry = new JournalEntry
        {
            FcId = ev.FcId,
            SubRegisterTime = ev.SubRegisterTime,
            SubName = subName,
            ScheduledReturnUnix = lastKnownReturnUnix,
            Sectors = ev.Sectors,
            Build = lastKnownBuild,
            State = OutboxState.Failed,
            FailureMessage = "missed dispatch — push manually",
            CollectedUtc = ev.CollectedUtc,
            PendingLoot = ev.Loot,
            SectorResults = ev.SectorResults,
            Simulated = ev.Simulated,
        };

        lock (sync)
        {
            entries.Add(entry);
            SaveLocked();
        }

        return entry;
    }

    /// <summary>Newest entry still waiting for this sub's voyage result, if any.</summary>
    public JournalEntry? FindPendingCollection(ulong fcId, uint subRegisterTime)
    {
        lock (sync)
        {
            return entries.LastOrDefault(e =>
                e.State == OutboxState.PendingCollection
                && e.FcId == fcId
                && e.SubRegisterTime == subRegisterTime);
        }
    }

    /// <summary>Mutate an entry under the journal lock, then persist.</summary>
    public void Update(JournalEntry entry, Action<JournalEntry> mutate)
    {
        lock (sync)
        {
            mutate(entry);
            SaveLocked();
        }
    }

    /// <summary>Snapshot in insertion order (outbox drain).</summary>
    public List<JournalEntry> Snapshot()
    {
        lock (sync)
        {
            return [.. entries];
        }
    }

    /// <summary>Snapshot for UI display, newest first.</summary>
    public List<JournalEntry> SnapshotNewestFirst()
    {
        lock (sync)
        {
            return entries.AsEnumerable().Reverse().ToList();
        }
    }

    public int CountInState(OutboxState state)
    {
        lock (sync)
        {
            return entries.Count(e => e.State == state);
        }
    }

    /// <summary>Dev-mode housekeeping: drop all simulated entries.</summary>
    public int RemoveSimulated()
    {
        lock (sync)
        {
            var removed = entries.RemoveAll(e => e.Simulated);
            if (removed > 0)
                SaveLocked();
            return removed;
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(path))
                return;

            var loaded = JsonSerializer.Deserialize<List<JournalEntry>>(File.ReadAllText(path), JsonOptions);
            if (loaded != null)
                entries.AddRange(loaded);

            Plugin.Log.Information($"Voyage journal loaded: {entries.Count} entries");
        }
        catch (Exception ex)
        {
            // A corrupt journal must not brick the plugin: keep the bad file
            // aside for inspection and start fresh.
            Plugin.Log.Error(ex, "Voyage journal is unreadable — backing it up and starting fresh");
            try
            {
                File.Move(path, path + ".corrupt", overwrite: true);
            }
            catch (Exception moveEx)
            {
                Plugin.Log.Error(moveEx, "Could not back up the corrupt journal");
            }
        }
    }

    private void SaveLocked()
    {
        try
        {
            if (entries.Count > MaxEntries)
            {
                var excess = entries.Count - MaxEntries;
                // Only prune entries that need no further action.
                entries.RemoveAll(e => e.State == OutboxState.Sent && excess-- > 0);
            }

            // Atomic-ish: never leave a half-written journal behind.
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(entries, JsonOptions));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Failed to save the voyage journal");
        }
    }
}
