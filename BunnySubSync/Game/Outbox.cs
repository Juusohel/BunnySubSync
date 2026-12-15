using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BunnySubSync.Api;
using Dalamud.Plugin.Services;

namespace BunnySubSync.Game;

/// <summary>
/// Drains the journal to the server. Below the seam: consumes
/// journal entries + config mapping only. Cadence: every 60s and immediately
/// on new work; what each answer does to the timing is
/// <see cref="OutboxPolicy"/> (401 → pause until the token changes; "update
/// required" → every 30 min; anything else → backoff 1, 2, 4 … 30 min), and
/// what a 200's rows do is <see cref="OutboxResults"/>. No answer to a whole
/// request changes a row. The stable idempotency key makes every retry safe.
///
/// Mapping gating, adapted to the journal model: voyages whose
/// mapping is *missing* stay Queued with a visible "waiting" reason (mapping
/// usually arrives after the first voyages); voyages whose FC/sub the user
/// explicitly *disabled* go to Skipped quietly.
/// </summary>
public sealed class Outbox : IDisposable
{
    private const int MaxBatch = 50; // server-side MAX_BATCH_SIZE

    private readonly VoyageEvents events;
    private readonly VoyageJournal journal;
    private readonly Configuration configuration;
    private readonly ServerStatus status;
    private readonly GoneSubmarines gone;
    private readonly ConcurrentQueue<string> pendingChat = new();

    private readonly object scheduleLock = new();
    private OutboxSchedule schedule = OutboxSchedule.Start;

    // Bumped on every change of the address or the token: an answer to a push
    // sent before the change says nothing about the new settings.
    private int settingsGeneration;

    private int draining; // 0/1 via Interlocked

    // Set when the plugin unloads. A push still out then changes nothing
    // here any more: after a reload the next copy has already read the
    // journal, and a late save from this one would put an older list over
    // its file. The rows go again from there, and the site answers a voyage
    // it already has as a duplicate.
    private volatile bool disposed;

    public bool Paused
    {
        get
        {
            lock (scheduleLock)
                return schedule.Paused;
        }
    }

    public string? PausedReason { get; private set; }
    public DateTime? LastDrainUtc { get; private set; }
    public string? LastDrainSummary { get; private set; }

    public Outbox(
        VoyageEvents events, VoyageJournal journal, Configuration configuration, ServerStatus status,
        GoneSubmarines gone)
    {
        this.events = events;
        this.journal = journal;
        this.configuration = configuration;
        this.status = status;
        this.gone = gone;

        // The assembler is subscribed before us (Plugin ctor order), so by the
        // time these fire the journal already has the new entry; and even if
        // ordering ever changed, Kick only moves a timestamp — the drain
        // happens on a later framework tick regardless.
        events.Dispatched += OnNewWork;
        events.Completed += OnNewWork;
        Plugin.Framework.Update += OnTick;
    }

    public void Dispose()
    {
        disposed = true;
        Plugin.Framework.Update -= OnTick;
        events.Dispatched -= OnNewWork;
        events.Completed -= OnNewWork;
    }

    private void OnNewWork(SubDispatched _) => Kick();
    private void OnNewWork(VoyageCompleted _) => Kick();

    /// <summary>Ask for a drain soon. Does not bypass a wait the last answer
    /// asked for — new work must not hammer a server that's down or refusing
    /// this version.</summary>
    public void Kick()
    {
        lock (scheduleLock)
            schedule = OutboxPolicy.AfterKick(schedule);
    }

    /// <summary>Status-tab path: the address or the token changed. The pause
    /// and the backoff go; the next push waits until the change has
    /// settled.</summary>
    public void OnConnectionChanged(DateTime nowUtc)
    {
        lock (scheduleLock)
        {
            settingsGeneration++;
            schedule = OutboxPolicy.AfterSettingsChange(nowUtc);
            PausedReason = null;
        }
    }

    /// <summary>Log-tab Retry on a Failed/Skipped entry: re-queue and drain.</summary>
    public void Retry(JournalEntry entry)
    {
        journal.Update(entry, e =>
        {
            if (e.BuiltRow != null)
            {
                e.State = OutboxState.Queued;
                e.FailureMessage = null;
                e.WaitReason = null;
            }
        });
        lock (scheduleLock)
            schedule = OutboxPolicy.AfterRetry(schedule);
    }

    /// <summary>Voyages waiting to be sent: collection rows queued, and
    /// dispatch rows not yet on the site.</summary>
    public int WaitingCount() =>
        journal.Snapshot().Count(e => OutboxResults.SendsCollection(e) || OutboxResults.SendsDispatch(e));

    private void OnTick(IFramework framework)
    {
        // Chat must go out on the framework thread; drains run on the pool.
        while (pendingChat.TryDequeue(out var msg))
            Plugin.ChatGui.Print(msg);
        while (status.TryTakeChat(out var line))
            Plugin.ChatGui.Print(line);

        var now = DateTime.UtcNow;
        string serverUrl, token;
        int generation;
        lock (scheduleLock)
        {
            if (!OutboxPolicy.CanAttempt(schedule, status.SettingsChangedUtc, now))
                return;
            if (Interlocked.CompareExchange(ref draining, 1, 0) != 0)
                return;

            // Until the drain answers, the next tick doesn't start another.
            schedule = OutboxPolicy.BeforePush(schedule, now);

            // The address and the token as they were when the settle check
            // passed: a keystroke after this is a change the next push waits
            // for, never one this push uses.
            serverUrl = configuration.ServerUrl;
            token = configuration.ApiToken;
            generation = settingsGeneration;
        }

        _ = Task.Run(() => DrainAsync(serverUrl, token, generation));
    }

    private async Task DrainAsync(string serverUrl, string token, int generation)
    {
        try
        {
            if (disposed)
                return;

            var work = CollectWork();
            if (work.Count == 0)
                return;

            List<PushRow> rows = [.. work.Select(w => w.Row)];
            ApiResult<PushResponse> result;
            using (var client = new ApiClient(serverUrl, token))
                result = await client.PushAsync(rows).ConfigureAwait(false);

            // Unloaded while the push was out: its answer is left alone.
            if (disposed)
                return;

            var now = DateTime.UtcNow;
            DateTime retryAt;
            bool settingsChanged;
            lock (scheduleLock)
            {
                // The settings changed while this push was out: its answer is
                // about the old address or token, so it neither pauses nor
                // delays the next push.
                settingsChanged = generation != settingsGeneration;
                if (!settingsChanged)
                {
                    schedule = OutboxPolicy.AfterPush(schedule, result, now);
                    if (result.Outcome == ApiOutcome.TokenRejected)
                        PausedReason = "token rejected — re-pair from the Status tab";
                }

                retryAt = schedule.NextAttemptUtc;
            }

            if (settingsChanged)
            {
                // Rows the site accepted still count.
                OutboxResults.ApplyAnswer(journal, work, result, configuration.ChatNotifications, MarkLinkStale, pendingChat.Enqueue);
                return;
            }

            status.Report(result, ApiCaller.Push, retryAt);

            if (result.Outcome == ApiOutcome.TokenRejected)
            {
                pendingChat.Enqueue("[BunnySubSync] Server rejected the plugin token — pushes paused. Re-pair from the Status tab.");
                Plugin.Log.Warning("Outbox paused: 401 from server");
                return;
            }

            if (!OutboxResults.ApplyAnswer(journal, work, result, configuration.ChatNotifications, MarkLinkStale, pendingChat.Enqueue)
                || result.Value is not { } response)
            {
                Plugin.Log.Warning(
                    $"Outbox push not accepted: {result.Outcome} (HTTP {result.Status?.ToString() ?? "none"}) — next try {retryAt:HH:mm:ss} UTC");
                return;
            }

            LastDrainUtc = now;
            LastDrainSummary =
                $"{response.Created} created, {response.Completed} completed, {response.Enriched} enriched, "
                + $"{response.Duplicates} duplicate, {response.Errors} error(s)";
            Plugin.Log.Information($"Outbox drained {rows.Count} row(s): {LastDrainSummary}");
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Unexpected outbox error");
        }
        finally
        {
            Interlocked.Exchange(ref draining, 0);
        }
    }

    private List<OutboxWorkItem> CollectWork()
    {
        var work = new List<OutboxWorkItem>();

        foreach (var entry in journal.Snapshot())
        {
            if (work.Count >= MaxBatch)
                break;

            var isDispatchRow = OutboxResults.SendsDispatch(entry);
            var isCollectionRow = OutboxResults.SendsCollection(entry);
            if (!isDispatchRow && !isCollectionRow)
                continue;

            var row = isDispatchRow ? entry.DispatchRow! : entry.BuiltRow!;

            switch (Resolve(entry, out var submarineId, out var reason))
            {
                case Resolution.Ready:
                    journal.Update(entry, e => e.WaitReason = null);
                    row.SubmarineId = submarineId;
                    work.Add(new OutboxWorkItem(entry, row, isDispatchRow));
                    break;

                case Resolution.Waiting:
                    // Not mapped *yet* — mapping usually happens after the
                    // first voyages. Stays queued, visibly.
                    journal.Update(entry, e => e.WaitReason = reason);
                    break;

                case Resolution.Disabled:
                    // Explicitly disabled by the user — stays quiet.
                    if (isCollectionRow)
                    {
                        journal.Update(entry, e =>
                        {
                            e.State = OutboxState.Skipped;
                            e.FailureMessage = reason;
                        });
                    }
                    break;
            }
        }

        return work;
    }

    private enum Resolution { Ready, Waiting, Disabled }

    private Resolution Resolve(JournalEntry entry, out int submarineId, out string? reason)
    {
        submarineId = 0;

        if (!configuration.FcMappings.TryGetValue(entry.FcId, out var mapping)
            || mapping.PlatformFcId == null)
        {
            reason = "waiting: FC not mapped (Mapping tab)";
            return Resolution.Waiting;
        }

        if (!mapping.Enabled)
        {
            reason = "FC disabled in mapping — not pushed";
            return Resolution.Disabled;
        }

        if (!mapping.Subs.TryGetValue(entry.SubRegisterTime, out var link)
            || link.PlatformSubmarineId == null)
        {
            reason = "waiting: submarine not linked (Mapping tab)";
            return Resolution.Waiting;
        }

        if (!link.Enabled)
        {
            reason = "submarine disabled in mapping — not pushed";
            return Resolution.Disabled;
        }

        submarineId = link.PlatformSubmarineId.Value;
        reason = null;
        return Resolution.Ready;
    }

    private void MarkLinkStale(OutboxWorkItem item)
    {
        // The id the row went with, which is the one the site called gone.
        // The Mapping tab's automatic link skips it until the next inventory
        // from the site, which may still list it now; a link the player
        // chooses by hand still goes.
        gone.Remember(item.Row.SubmarineId);

        var entry = item.Entry;
        if (!configuration.FcMappings.TryGetValue(entry.FcId, out var mapping)
            || !mapping.Subs.TryGetValue(entry.SubRegisterTime, out var link))
            return;

        // Staleness recovery: unlink, surface on the Mapping tab —
        // nothing is retried blindly.
        link.PlatformSubmarineId = null;
        configuration.Save();
        Plugin.Log.Warning(
            $"Platform submarine for '{entry.SubName}' no longer exists — link cleared, re-link on the Mapping tab");
    }
}
