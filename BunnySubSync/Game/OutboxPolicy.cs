using System;
using System.Collections.Generic;
using BunnySubSync.Api;

namespace BunnySubSync.Game;

/// <summary>The outbox's timing: failures in a row, the token pause, when the
/// next push may go, and whether new work may bring it forward.</summary>
/// <param name="HoldingBack">The last answer asked the outbox to wait (a
/// failure, a refusal, "update required"): new work doesn't bring the next try
/// forward.</param>
/// <param name="Kicked">New work arrived while a push was out: once it
/// answers Ok, the next push goes at once.</param>
public sealed record OutboxSchedule(
    int ConsecutiveFailures, bool Paused, DateTime NextAttemptUtc, bool HoldingBack, bool Kicked = false)
{
    public static readonly OutboxSchedule Start = new(0, false, DateTime.MinValue, false);
}

/// <summary>
/// The outbox's decisions, as pure functions: no game, no clock of their own.
///
/// <list type="table">
/// <item>Ok: rows applied one by one; next push in 60 s.</item>
/// <item>TokenRejected: paused until the token changes.</item>
/// <item>UpdateRequired: every 30 minutes (it heals by itself if the site
/// lowers its minimum).</item>
/// <item>SlowDown: <c>Retry-After</c> when given (1 to 30 minutes), else the
/// backoff.</item>
/// <item>Refused, Unreadable, ServerError, Unreachable, NotTheSite: the
/// backoff, 1, 2, 4 … 30 minutes.</item>
/// </list>
///
/// No answer to a whole request changes a row: only a row's own result in an
/// Ok answer does (<see cref="OutboxResults"/>).
/// </summary>
public static class OutboxPolicy
{
    public const int NormalCadenceSeconds = 60;
    public const int BackoffCapMinutes = 30;
    public const int UpdateRequiredRetryMinutes = 30;
    public const int SlowDownMinSeconds = 60;

    public static OutboxSchedule AfterPush(OutboxSchedule current, ApiResult result, DateTime nowUtc) =>
        result.Outcome switch
        {
            ApiOutcome.Ok => current with
            {
                ConsecutiveFailures = 0,
                NextAttemptUtc = current.Kicked ? DateTime.MinValue : nowUtc.AddSeconds(NormalCadenceSeconds),
                HoldingBack = false,
                Kicked = false,
            },
            ApiOutcome.TokenRejected => current with { Paused = true, HoldingBack = true, Kicked = false },
            ApiOutcome.UpdateRequired => current with
            {
                ConsecutiveFailures = 0,
                NextAttemptUtc = nowUtc.AddMinutes(UpdateRequiredRetryMinutes),
                HoldingBack = true,
                Kicked = false,
            },
            ApiOutcome.SlowDown when result.RetryAfterSeconds is { } seconds => current with
            {
                ConsecutiveFailures = current.ConsecutiveFailures + 1,
                NextAttemptUtc = nowUtc.AddSeconds(Math.Clamp(seconds, SlowDownMinSeconds, BackoffCapMinutes * 60)),
                HoldingBack = true,
                Kicked = false,
            },
            _ => Backoff(current, nowUtc),
        };

    /// <summary>1, 2, 4 … 30 minutes.</summary>
    public static OutboxSchedule Backoff(OutboxSchedule current, DateTime nowUtc)
    {
        var failures = current.ConsecutiveFailures + 1;
        var minutes = Math.Min(1 << Math.Min(failures - 1, 10), BackoffCapMinutes);
        return current with
        {
            ConsecutiveFailures = failures,
            NextAttemptUtc = nowUtc.AddMinutes(minutes),
            HoldingBack = true,
            Kicked = false,
        };
    }

    /// <summary>A push goes out now: the next one waits for the cadence
    /// unless new work arrives meanwhile.</summary>
    public static OutboxSchedule BeforePush(OutboxSchedule current, DateTime nowUtc) =>
        current with { NextAttemptUtc = nowUtc.AddSeconds(NormalCadenceSeconds), Kicked = false };

    /// <summary>New work: push soon, unless the last answer asked to
    /// wait.</summary>
    public static OutboxSchedule AfterKick(OutboxSchedule current) =>
        current.HoldingBack ? current : current with { NextAttemptUtc = DateTime.MinValue, Kicked = true };

    /// <summary>The Log tab's Retry: try now. It doesn't lift the token
    /// pause.</summary>
    public static OutboxSchedule AfterRetry(OutboxSchedule current) =>
        current with { ConsecutiveFailures = 0, NextAttemptUtc = DateTime.MinValue, HoldingBack = false };

    /// <summary>The address or the token changed: the pause and the backoff
    /// go, and the next push waits until the change has settled.</summary>
    public static OutboxSchedule AfterSettingsChange(DateTime changedUtc) =>
        new(0, false, changedUtc.AddSeconds(ServerStatus.SettleSeconds), false);

    /// <summary>Whether a push may go now.</summary>
    public static bool CanAttempt(OutboxSchedule current, DateTime settingsChangedUtc, DateTime nowUtc) =>
        !current.Paused
        && nowUtc >= current.NextAttemptUtc
        && nowUtc >= settingsChangedUtc.AddSeconds(ServerStatus.SettleSeconds);
}

/// <summary>One row of a push: its journal entry, and whether it is the
/// dispatch stage.</summary>
public sealed record OutboxWorkItem(JournalEntry Entry, PushRow Row, bool IsDispatchRow);

/// <summary>
/// Which journal entries go out, and what a 200's rows do to them. Pure
/// apart from the journal's own save, the link-clearing and chat callbacks,
/// and the log.
/// </summary>
public static class OutboxResults
{
    /// <summary>After this many refusals of a dispatch row by the site, it is
    /// no longer sent. The entry stays at sea, so its collection still joins
    /// it.</summary>
    public const int DispatchRefusalLimit = 3;

    public const string SubmarineNotFoundCode = "submarine_not_found";

    /// <summary>An entry whose dispatch row goes out.</summary>
    public static bool SendsDispatch(JournalEntry entry) =>
        entry.State == OutboxState.PendingCollection
        && entry.DispatchRow != null
        && !entry.DispatchPushed
        && entry.DispatchRefusals < DispatchRefusalLimit;

    /// <summary>An entry whose collection row goes out.</summary>
    public static bool SendsCollection(JournalEntry entry) =>
        entry.State == OutboxState.Queued && entry.BuiltRow != null;

    /// <summary>The site says the row's submarine isn't one this account may
    /// write (it was deleted, or the link is wrong). Read from the row's code;
    /// only a row with no code at all (an older site) is read from its
    /// words.</summary>
    public static bool SubmarineGone(PushRowResult result) =>
        result.Status == "error"
        && (result.Code == SubmarineNotFoundCode
            || (result.Code == null
                && result.Message is { } message
                && message.Contains("not found", StringComparison.OrdinalIgnoreCase)));

    /// <summary>Applies a push's answer to the journal, and returns whether
    /// it did. **No answer to a whole request changes a row**: a refusal, an
    /// error, "update required" or no answer at all leaves every entry as it
    /// was, so an outage or a refusal can't strand the journal. Only a row's
    /// own result in an Ok answer does.</summary>
    public static bool ApplyAnswer(
        VoyageJournal journal, IReadOnlyList<OutboxWorkItem> work, ApiResult<PushResponse> result,
        bool chatNotifications, Action<OutboxWorkItem> markLinkStale, Action<string> chat)
    {
        if (result is not { IsOk: true, Value: { } response })
            return false;

        Apply(journal, work, response, chatNotifications, markLinkStale, chat);
        return true;
    }

    /// <summary>Applies the rows of a 200 to their entries. A row the answer
    /// doesn't mention, or answers with no status, is left as it was and goes
    /// again on the next push. Each row takes one result at most: the site
    /// answers the rows in the order they were sent, so two rows with the
    /// same voyage id are told apart by that order.</summary>
    /// <param name="markLinkStale">The site called the row's submarine gone:
    /// clears the entry's submarine link.</param>
    /// <param name="chat">Queues a chat line.</param>
    public static void Apply(
        VoyageJournal journal, IReadOnlyList<OutboxWorkItem> work, PushResponse response, bool chatNotifications,
        Action<OutboxWorkItem> markLinkStale, Action<string> chat)
    {
        var byId = new Dictionary<string, Queue<OutboxWorkItem>>();
        foreach (var sent in work)
        {
            if (!byId.TryGetValue(sent.Row.ExternalVoyageId, out var sameId))
                byId[sent.Row.ExternalVoyageId] = sameId = new Queue<OutboxWorkItem>();
            sameId.Enqueue(sent);
        }

        foreach (var result in response.Results)
        {
            // A second result for an id is the second row's, never the first
            // row's again: a refused row is not marked sent by the result of
            // another row that shares its id.
            if (!byId.TryGetValue(result.ExternalVoyageId, out var waiting) || !waiting.TryDequeue(out var item))
            {
                Plugin.Log.Warning($"Push result for unknown external id {result.ExternalVoyageId}");
                continue;
            }

            // The site names every row's outcome. A row with no status says
            // nothing about the voyage, so it is never taken as sent.
            if (string.IsNullOrWhiteSpace(result.Status))
            {
                Plugin.Log.Warning($"Push result for '{result.ExternalVoyageId}' has no status; left as it was");
                continue;
            }

            var entry = item.Entry;
            var isError = result.Status == "error";
            var reason = ApiResult.CleanText(result.Message) ?? "no reason given";
            var gone = SubmarineGone(result);

            if (gone)
                markLinkStale(item);

            if (item.IsDispatchRow)
            {
                if (!isError)
                {
                    // 'duplicate' = the server already has this voyage — as
                    // pushed as it needs to be.
                    journal.Update(entry, e =>
                    {
                        e.DispatchPushed = true;
                        e.WaitReason = null;
                    });
                    Plugin.Log.Information($"Dispatch push OK for '{entry.SubName}' ({result.Status})");
                    continue;
                }

                // "This submarine is gone" counts no refusal: the cleared
                // link holds the row until the submarine is linked again.
                var refusals = gone ? entry.DispatchRefusals : entry.DispatchRefusals + 1;
                var stopped = refusals >= DispatchRefusalLimit;
                journal.Update(entry, e =>
                {
                    e.DispatchPushed = false;
                    e.DispatchRefusals = refusals;
                    e.WaitReason = stopped
                                       ? $"dispatch not sent: the site refused it {refusals} times ({reason}); the voyage is sent when you collect it"
                                       : $"dispatch push error: {reason}";
                });
                if (stopped && !gone && refusals == DispatchRefusalLimit)
                    chat($"[BunnySubSync] The site refused the dispatch of '{entry.SubName}': {reason.TrimEnd('.')}. The voyage will still be sent when you collect it.");
                continue;
            }

            if (isError)
            {
                journal.Update(entry, e =>
                {
                    e.State = OutboxState.Failed;
                    e.FailureMessage = $"server error: {reason}";
                });
                chat($"[BunnySubSync] Push failed for '{entry.SubName}': {reason}");
                continue;
            }

            journal.Update(entry, e =>
            {
                e.State = OutboxState.Sent;
                e.PushStatus = result.Status;
                e.FailureMessage = null;
                e.WaitReason = null;
                e.UnmatchedItems = result.UnmatchedItems.Count > 0 ? result.UnmatchedItems : null;
            });

            // Success chatter respects the toggle; warnings and failures
            // always print (they need action).
            if (chatNotifications)
            {
                // 'enriched' is worth calling out — it means a manual web
                // entry was completed in place by this push.
                var suffix = result.Status == "enriched" ? " — enriched an existing manual entry" : "";
                chat($"[BunnySubSync] Voyage pushed: '{entry.SubName}' ({result.Status}){suffix}");
            }

            if (entry.UnmatchedItems is { Count: > 0 } unmatched)
                chat($"[BunnySubSync] ⚠ Unmatched loot (not counted by the site): {string.Join(", ", unmatched)}");
        }
    }
}
