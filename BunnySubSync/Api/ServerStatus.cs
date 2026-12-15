using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace BunnySubSync.Api;

/// <summary>Which call an answer came from. The voyage push and the
/// inventory refresh (/sync, from Test connection and the Mapping tab) report
/// every outcome; the others report only "update required" and the two
/// signals, and word everything else in their own place: a 403 is an ordinary
/// answer for the game-data upload (non-admin accounts) and for stats (an FC
/// the account can't see).</summary>
public enum ApiCaller
{
    Push,
    Sync,
    GameData,
    Stats,
    Build,
}

/// <summary>The refusal line on the Status tab.</summary>
public enum RefusalKind
{
    UpdateRequired,
    Refused,
    SlowDown,
    Unreadable,
    CantReach,
    NotTheSite,
}

/// <summary>A refusal line: what was refused, and when the push tries again
/// (null when the answer came from a call that isn't retried).</summary>
public sealed record RefusalLine(RefusalKind Kind, int? Status, string? Text, string? MinVersion, DateTime? RetryAtUtc);

/// <summary>What the Status tab shows, read at once.</summary>
public sealed record StatusView(RefusalLine? Refusal, bool UpdateAvailable, string? UpdateVersion, string? Notice);

/// <summary>
/// What the site last said, shared by every caller and read by the Status
/// tab. Chat lines are queued here and printed on the framework thread by the
/// outbox's tick. Thread-safe: calls report from the thread pool.
///
/// A refusal line goes when the push or /sync next answers Ok, or when the
/// token or the address changes. The update line and the notice come from
/// whichever call saw them, on any answer; they go only when an Ok answer
/// comes without that header, or when the address changes, so an error page
/// from something in front of the site (which carries neither) never clears
/// them.
/// </summary>
public sealed class ServerStatus
{
    /// <summary>"Can't reach the site" shows from this many failures in a
    /// row.</summary>
    public const int CantReachAfter = 3;

    /// <summary>After the address or the token changes, nothing is sent for
    /// this long, so a half-typed address is never tried.</summary>
    public const int SettleSeconds = 5;

    public const string UpdateRequiredChat =
        "[BunnySubSync] This version of the plugin is too old for the site. Update it in /xlplugins. Your voyages are saved and will be sent after the update.";

    public const string UpdateAvailableChat =
        "[BunnySubSync] A newer version of the plugin is available. Update it in /xlplugins when you can.";

    private readonly object sync = new();
    private readonly ConcurrentQueue<string> chat = new();
    private readonly HashSet<string> noticesSaid = [];

    private RefusalLine? refusal;
    private int failuresInARow;
    private bool updateAvailable;
    private string? updateVersion;
    private string? notice;
    private bool updateRequiredSaid;
    private bool updateAvailableSaid;
    private DateTime settingsChangedUtc = DateTime.MinValue;

    /// <summary>When the address or the token last changed.</summary>
    public DateTime SettingsChangedUtc
    {
        get
        {
            lock (sync)
                return settingsChangedUtc;
        }
    }

    /// <summary>Whether a request may go out now: the last change of the
    /// address or the token was at least <see cref="SettleSeconds"/>
    /// ago.</summary>
    public bool Settled(DateTime nowUtc) => nowUtc >= SettingsChangedUtc.AddSeconds(SettleSeconds);

    /// <summary>Records what an answer said.</summary>
    /// <param name="retryAtUtc">When the caller tries again, for the refusal
    /// line; null when it doesn't on its own.</param>
    public void Report(ApiResult result, ApiCaller caller, DateTime? retryAtUtc = null)
    {
        lock (sync)
        {
            if (result.UpdateAvailable)
            {
                updateAvailable = true;
                updateVersion = result.UpdateVersion;
                if (!updateAvailableSaid)
                {
                    updateAvailableSaid = true;
                    chat.Enqueue(UpdateAvailableChat);
                }
            }
            else if (result.IsOk)
            {
                updateAvailable = false;
                updateVersion = null;
            }

            if (result.Notice is { } text)
            {
                notice = text;
                if (noticesSaid.Add(text))
                    chat.Enqueue($"[BunnySubSync] Message from the site: {text}");
            }
            else if (result.IsOk)
            {
                notice = null;
            }

            if (result.Outcome == ApiOutcome.UpdateRequired)
            {
                refusal = new RefusalLine(RefusalKind.UpdateRequired, result.Status, null, result.MinVersion, retryAtUtc);
                if (!updateRequiredSaid)
                {
                    updateRequiredSaid = true;
                    chat.Enqueue(UpdateRequiredChat);
                }
            }

            if (caller is not (ApiCaller.Push or ApiCaller.Sync))
                return;

            if (result.Outcome is ApiOutcome.ServerError or ApiOutcome.Unreachable)
            {
                failuresInARow++;
                if (failuresInARow >= CantReachAfter)
                    refusal = new RefusalLine(RefusalKind.CantReach, result.Status, null, null, retryAtUtc);
                return;
            }

            failuresInARow = 0;
            refusal = result.Outcome switch
            {
                // The token's own line is the outbox's pause; Test connection
                // words it in its place.
                ApiOutcome.Ok or ApiOutcome.TokenRejected => null,
                ApiOutcome.UpdateRequired => refusal,
                ApiOutcome.Refused => new RefusalLine(RefusalKind.Refused, result.Status, result.Message, null, retryAtUtc),
                ApiOutcome.SlowDown => new RefusalLine(RefusalKind.SlowDown, result.Status, null, null, retryAtUtc),
                ApiOutcome.Unreadable => new RefusalLine(RefusalKind.Unreadable, result.Status, null, null, retryAtUtc),
                ApiOutcome.NotTheSite => new RefusalLine(RefusalKind.NotTheSite, result.Status, null, null, retryAtUtc),
                _ => refusal,
            };
        }
    }

    /// <summary>The address changed: everything the old address said
    /// goes.</summary>
    public void OnAddressChanged(DateTime nowUtc)
    {
        lock (sync)
        {
            refusal = null;
            failuresInARow = 0;
            updateAvailable = false;
            updateVersion = null;
            notice = null;
            settingsChangedUtc = nowUtc;
        }
    }

    /// <summary>The token changed: the refusal line goes.</summary>
    public void OnTokenChanged(DateTime nowUtc)
    {
        lock (sync)
        {
            refusal = null;
            failuresInARow = 0;
            settingsChangedUtc = nowUtc;
        }
    }

    public StatusView View()
    {
        lock (sync)
            return new StatusView(refusal, updateAvailable, updateVersion, notice);
    }

    /// <summary>The next chat line to print, on the framework thread.</summary>
    public bool TryTakeChat(out string line) => chat.TryDequeue(out line!);

    /// <summary>The Status tab's red or muted line for a refusal.</summary>
    /// <param name="waiting">Voyages waiting to be sent, for the "update
    /// needed" line.</param>
    public static string Describe(RefusalLine line, int waiting, DateTime nowUtc)
    {
        var retry = line.RetryAtUtc is { } at && at > nowUtc
                        ? $" Trying again in {Math.Max(1, (int)Math.Ceiling((at - nowUtc).TotalMinutes))} min."
                        : "";
        return line.Kind switch
        {
            RefusalKind.UpdateRequired =>
                "Update needed. The site no longer accepts this version of the plugin"
                + (line.MinVersion is { } min ? $" (it needs {min} or newer)" : "")
                + ". Update it in /xlplugins. Nothing is lost: "
                + (waiting == 1 ? "1 voyage is" : $"{waiting} voyages are")
                + " waiting and will be sent after the update.",
            RefusalKind.Refused => line.Text is { } text
                                       ? $"The site refused this account: {text}"
                                       : $"The site refused this account (HTTP {line.Status})",
            RefusalKind.SlowDown => "The site asked the plugin to slow down." + retry,
            RefusalKind.Unreadable =>
                $"The site couldn't read what the plugin sent (HTTP {line.Status}). Check /xlplugins for an update." + retry,
            RefusalKind.CantReach =>
                $"Can't reach the site ({(line.Status is { } status ? $"HTTP {status}" : "no connection")})." + retry
                + " Your voyages are saved.",
            _ => "That address doesn't answer like the site. Check the Server URL.",
        };
    }

    /// <summary>A call's own wording of an answer that isn't Ok (Test
    /// connection, the stats tab, the Mapping refresh, the game-data
    /// section).</summary>
    public static string Describe(ApiResult result) => result.Outcome switch
    {
        ApiOutcome.TokenRejected => "Token rejected by the server. Check the token and try again.",
        ApiOutcome.UpdateRequired =>
            "Update needed. The site no longer accepts this version of the plugin"
            + (result.MinVersion is { } min ? $" (it needs {min} or newer)" : "")
            + ". Update it in /xlplugins.",
        ApiOutcome.Refused => result.Message is { } text
                                  ? $"The site refused this: {text}"
                                  : $"The site refused this (HTTP {result.Status}).",
        ApiOutcome.SlowDown => "The site asked the plugin to slow down. Try again in a few minutes.",
        ApiOutcome.Unreadable =>
            $"The site couldn't read what the plugin sent (HTTP {result.Status}). Check /xlplugins for an update.",
        ApiOutcome.ServerError => $"Can't reach the site (HTTP {result.Status}). Try again later.",
        ApiOutcome.Unreachable => "Can't reach the site (no connection). Check the Server URL, or try again later.",
        ApiOutcome.NotTheSite => "That address doesn't answer like the site. Check the Server URL.",
        _ => "Done.",
    };
}
