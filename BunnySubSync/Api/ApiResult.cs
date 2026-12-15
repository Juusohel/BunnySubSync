using System;
using System.Linq;
using System.Text;

namespace BunnySubSync.Api;

/// <summary>What an answer from the site means, decided by its status alone:
/// error pages from a proxy in front of the site are HTML, so the body is only
/// ever shown, never trusted to decide.</summary>
public enum ApiOutcome
{
    /// <summary>2xx with the JSON the call expects.</summary>
    Ok,

    /// <summary>2xx with anything else, a 404, or a redirect that wasn't
    /// followed: the address doesn't answer like the site.</summary>
    NotTheSite,

    /// <summary>401: the token is dead.</summary>
    TokenRejected,

    /// <summary>426: this version of the plugin is too old for the site.</summary>
    UpdateRequired,

    /// <summary>403, and any other 4xx not named here.</summary>
    Refused,

    /// <summary>429.</summary>
    SlowDown,

    /// <summary>400, 413, 415, 422: the site couldn't read what was sent.</summary>
    Unreadable,

    /// <summary>5xx.</summary>
    ServerError,

    /// <summary>No answer: DNS, connection, TLS, a timeout.</summary>
    Unreachable,
}

/// <summary>One call's result. Nothing about a status ever throws: every
/// answer, and no answer at all, comes back as one of these.</summary>
public class ApiResult
{
    /// <summary>The longest text from the site the plugin shows.</summary>
    public const int MaxTextLength = 200;

    /// <summary>The longest version text the plugin shows.</summary>
    public const int MaxVersionLength = 20;

    public ApiOutcome Outcome { get; init; }

    /// <summary>The HTTP status; null when nothing answered.</summary>
    public int? Status { get; init; }

    /// <summary>The body's <c>error</c> code (JSON bodies only).</summary>
    public string? ErrorCode { get; init; }

    /// <summary>The body's <c>message</c>, else its <c>description</c>, made
    /// fit to show: JSON bodies only, one line, at most
    /// <see cref="MaxTextLength"/> characters.</summary>
    public string? Message { get; init; }

    /// <summary>The <c>min_version</c> a 426 names, when it is digits and
    /// dots.</summary>
    public string? MinVersion { get; init; }

    /// <summary><c>Retry-After</c>, in seconds, when the answer had one.</summary>
    public int? RetryAfterSeconds { get; init; }

    /// <summary>The answer carried <c>X-Plugin-Update</c>: a newer version is
    /// recommended.</summary>
    public bool UpdateAvailable { get; init; }

    /// <summary><c>X-Plugin-Update</c>'s value, only when it is digits and
    /// dots.</summary>
    public string? UpdateVersion { get; init; }

    /// <summary><c>X-Plugin-Notice</c>, made fit to show; null without
    /// one.</summary>
    public string? Notice { get; init; }

    public bool IsOk => Outcome == ApiOutcome.Ok;

    /// <summary>The outcome of an answer with this status, before its body is
    /// looked at (a 2xx is only Ok if its body is the JSON the call
    /// expects).</summary>
    public static ApiOutcome OutcomeOf(int status) => status switch
    {
        >= 200 and < 300 => ApiOutcome.Ok,
        401 => ApiOutcome.TokenRejected,
        404 => ApiOutcome.NotTheSite,
        426 => ApiOutcome.UpdateRequired,
        429 => ApiOutcome.SlowDown,
        400 or 413 or 415 or 422 => ApiOutcome.Unreadable,
        >= 400 and < 500 => ApiOutcome.Refused,
        >= 500 and < 600 => ApiOutcome.ServerError,
        _ => ApiOutcome.NotTheSite,
    };

    /// <summary>Text from the site, made fit to show: control characters
    /// become spaces, runs of spaces one, at most <paramref name="max"/>
    /// characters. Null when nothing is left.</summary>
    public static string? CleanText(string? text, int max = MaxTextLength)
    {
        if (string.IsNullOrEmpty(text))
            return null;

        var builder = new StringBuilder(Math.Min(text.Length, max + 1));
        var lastWasSpace = true;
        foreach (var c in text)
        {
            if (builder.Length >= max)
                break;
            if (char.IsControl(c) || char.IsWhiteSpace(c))
            {
                if (!lastWasSpace)
                    builder.Append(' ');
                lastWasSpace = true;
                continue;
            }

            builder.Append(c);
            lastWasSpace = false;
        }

        var cleaned = builder.ToString().Trim();
        return cleaned.Length == 0 ? null : cleaned;
    }

    /// <summary>A version from the site, only when it is digits and dots, at
    /// most <see cref="MaxVersionLength"/> characters.</summary>
    public static string? CleanVersion(string? text)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxVersionLength)
            return null;
        return trimmed.All(c => c is '.' or (>= '0' and <= '9')) && trimmed.Any(char.IsAsciiDigit)
                   ? trimmed
                   : null;
    }
}

/// <summary>A call's result with the answer the call expects, on Ok.</summary>
public sealed class ApiResult<T> : ApiResult where T : class
{
    /// <summary>Set only when <see cref="ApiResult.Outcome"/> is Ok.</summary>
    public T? Value { get; init; }
}
