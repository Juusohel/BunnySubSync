using System;
using System.Collections.Generic;
using System.Linq;
using BunnySubSync.Api;

namespace BunnySubSync.Game;

/// <summary>
/// The Mapping tab's automatic link, as a pure function: the site submarine
/// an in-game submarine is linked to without the player choosing it. A link
/// the player chooses from the list never goes through here, so nothing here
/// can block it.
/// </summary>
public static class AutoLink
{
    /// <summary>The one submarine in <paramref name="scope"/> named
    /// <paramref name="name"/>, ignoring case. None when no submarine or more
    /// than one has that name (the player chooses then), or when the one that
    /// has it is a submarine the site called gone this session.</summary>
    /// <param name="gone">Site submarine ids a push was told no longer exist
    /// (<see cref="GoneSubmarines"/>).</param>
    public static int? Pick(IEnumerable<SyncSubmarine> scope, string name, IReadOnlySet<int> gone)
    {
        var matches = scope
                      .Where(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase))
                      .ToList();
        return matches.Count == 1 && !gone.Contains(matches[0].Id) ? matches[0].Id : null;
    }
}

/// <summary>
/// The site submarines a push was told are gone (deleted on the site, or no
/// longer one this account may write to), kept for the session so the
/// Mapping tab doesn't link them again by itself from an inventory that still
/// lists them. A new inventory from the site forgets every id remembered
/// before it was asked for: it no longer lists that submarine, or the site
/// has it again. Never saved. The drain's thread, the window's draw and the
/// inventory refresh all use it, so every member takes the lock.
/// </summary>
public sealed class GoneSubmarines
{
    private readonly object gate = new();
    private readonly Dictionary<int, long> remembered = new();
    private long sequence;

    /// <summary>Remembers a site submarine the site called gone.</summary>
    public void Remember(int submarineId)
    {
        lock (gate)
            remembered[submarineId] = ++sequence;
    }

    /// <summary>The ids remembered now, as a copy.</summary>
    public IReadOnlySet<int> Ids()
    {
        lock (gate)
            return remembered.Keys.ToHashSet();
    }

    /// <summary>Taken just before an inventory is asked for, and handed to
    /// <see cref="ForgetUpTo"/> once it has arrived.</summary>
    public long Mark()
    {
        lock (gate)
            return sequence;
    }

    /// <summary>A new inventory arrived: forgets every id remembered before
    /// it was asked for (<paramref name="mark"/>). An id the site called gone
    /// while that request was out is kept, since the answer may still list
    /// the submarine.</summary>
    public void ForgetUpTo(long mark)
    {
        lock (gate)
        {
            foreach (var id in remembered.Where(kv => kv.Value <= mark).Select(kv => kv.Key).ToList())
                remembered.Remove(id);
        }
    }
}
