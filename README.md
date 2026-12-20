# Bunny Sub Sync

Dalamud plugin that pushes your FFXIV submarine voyages to
[Bunny Sub Tracker](https://subs.bnuuy.gg) automatically — dispatches show up
as "at sea", collections land with full loot, and manual entries you made on
the website get completed in place.

## Install

1. Dalamud Settings (`/xlsettings`) → **Experimental** → *Custom Plugin
   Repositories* → add this address and save:
   `https://raw.githubusercontent.com/Juusohel/BunnySubSync/main/repo.json`
2. `/xlplugins` → search **Bunny Sub Sync** → install.

## Getting started (website side, one time)

The plugin pushes voyages into your existing account — it can't create
submarines for you, so set the website up first:

1. Create an account at [subs.bnuuy.gg](https://subs.bnuuy.gg), **click the
   link in the verification email**, then log in. (No email? Check spam, or
   try to log in and press *Resend verification email*.)
2. **Create your submarines**: Fleet → *Add Submarine*, one per in-game sub,
   named **exactly as in game** — same-named subs pair automatically in the
   plugin's Mapping tab. With your first submarine the site also asks what
   your Free Company is called. (You can also do this during mapping: the
   *copy name* button gives you the exact in-game name to paste into the
   website.)
3. **Running subs in more than one FC?** After your first submarine, turn on
   Multi-FC Mode under Settings → Free Companies, add each other FC there,
   pick it in the Free Company selector, then add its submarines. With a
   single FC, skip this step.

Once paired (next section), voyages land under Voyages exactly like
manual entries — dispatches as "at sea", collections with loot and timings.

## Pairing (one time)

1. Log into [subs.bnuuy.gg](https://subs.bnuuy.gg) → **Settings →
   Integrations** → *In-game plugin* → *Reveal* (the site may ask for your
   password, or for a code if you've turned on two-factor sign-in), then
   *Copy* your plugin token. Changing or resetting your
   password on the website replaces this token and unpairs the plugin; pair
   again with the new one.
2. In game: `/bunnysync` → **Status** tab → paste the token → *Test
   connection*. You should see "Linked as <you>".
3. Visit your workshop once so the plugin sees your submarines, then open the
   **Mapping** tab. Under your Free Company, first tick **Enabled (push this
   FC's voyages)**, then press *Refresh from server*, pick your Free Company
   in the *Platform FC* dropdown (it may already be picked), and check each
   sub linked to its website counterpart (same-named subs link
   automatically; the *copy name* button helps you create missing ones on
   the website). Enabled comes first because once a Platform FC is picked,
   any collected voyage the plugin is holding for a Free Company that isn't
   ticked Enabled is set aside as "skipped" (see *If something isn't
   working*).

That's it. Voyages push automatically from then on — the **Log** tab shows
what went out. Tokens can be revoked/regenerated on the website at any time.
Changing or resetting your website password replaces the token as well, so
the plugin stops pushing until you paste the new one on the Status tab.

The full guide, with the Discord bot's setup, is at
[subs.bnuuy.gg/help](https://subs.bnuuy.gg/help).

## Shared Free Companies

If someone shares their FC with you on the website (Settings → Free Companies
→ that FC's Members card),
it appears in the **Mapping** tab under a **"Shared with me"** divider, labeled
with the owner's name — two identically-named FCs are otherwise
indistinguishable in the dropdown. Pick it as your Platform FC to contribute
your voyages to the shared record: pushes land in the owner's FC and dedupe
against other members' pushes automatically (each voyage carries an id built
from the game's number for the Free Company, the submarine's registration
time and the dispatch time; the site matches on it, or else on submarine and
time, so the same voyage from two members lands once).

- **View-only** memberships are listed but greyed out as *view only* — you can
  see their numbers in the Stats tab but never push into them.
- **Different people (or PCs) dispatching and collecting works.** If someone
  else dispatched a voyage — or you dispatched it on another computer — the
  collecting plugin won't have seen the dispatch; it back-computes the launch
  time from the voyage's actual in-game schedule and pushes automatically,
  and the server matches it to the dispatcher's "at sea" entry and completes
  it in place with the dispatcher's original times kept. When the site has no
  entry from the dispatcher to complete, the voyage is created from the
  collection alone and tagged `[EST]` in its notes.

  The site and the Discord bot show who sent each voyage and who collected
  it. The collector is whoever's game collected it. "Sent by" names the
  first member whose plugin saw the submarine leave, as long as that was
  within a few minutes of the send; a voyage first seen later (say, by
  someone who walks into the workshop an hour after it left) is left with
  no sender rather than a wrong one.
- **Voyages sent out while you were away from the workshop** are only seen
  when you come back, so the plugin doesn't use the moment it saw them as the
  launch time. It works the launch time out from the voyage's schedule
  instead, the same way; if that is the first the site hears of the voyage,
  the voyage is tagged `[EST]`.
- **Already built your own FC?** If an in-game sub is already linked to a sub in
  one of *your own* FCs while a shared FC offers a same-named sub, the row shows
  a `(shared?)` hint. Switch the Platform FC dropdown to the shared FC to
  re-point the mapping; your own FC keeps its history (it just stops receiving
  new pushes). Nothing is moved automatically. To consolidate old history, the
  FC owner can import your CSV export on the website.

## Stats

The **Stats** tab shows your website aggregates in game — totals, per-submarine,
and per-route gil (completed voyages only, all computed server-side). Pick a
scope (your default data, or a specific FC, including shared ones) and **Load
stats**. It's read-only and never changes anything.

## Backfill (optional)

If you've been running **SubmarineTracker**, the **Backfill** tab can export
its voyage history as a CSV for the website's importer (Analytics → Import) —
map your FC
first, scan, export, then upload it on the website under **Analytics →
Import** with **"This is a backfill (estimated timestamps)"** ticked. Dispatch
times in the export are estimates (the history only stores returns). Item
names in the file are in English, whatever your client's language.

## If something isn't working

- **"Server rejected the plugin token — pushes paused"**: the token was
  regenerated on the website, or your website password was changed or reset
  (that replaces the token too). On Settings → Integrations press *Reveal*,
  then *Copy*, and paste it on the Status tab.
- **A submarine shows "— not linked —"**: the website has no submarine with
  exactly that name in the Free Company you picked. Use *copy name*, add it on
  the Fleet page, then *Refresh from server*.
- **A voyage shows "skipped" in the Log tab** (with "FC disabled in mapping —
  not pushed" or "submarine disabled in mapping — not pushed"): the plugin
  came to send it while its Free Company or its submarine wasn't ticked
  *Enabled* on the Mapping tab. A skipped voyage is never sent by itself,
  which is how you keep a submarine's voyages off the site: untick the box at
  the start of its row on the Mapping tab. To send one after all, tick its
  Free Company's **Enabled** and its submarine's box, then press *Retry* on
  its row in the Log tab.
- **Voyages stop after a game patch**: check `/xlplugins` for an update.
- **The plugin says it needs an update** ("Update needed" on the Status tab,
  or a chat line saying the plugin is too old for the site): the site no
  longer accepts this version. Update it in `/xlplugins`. Nothing is lost:
  the voyages it recorded wait in its journal and are sent after the update.
  A muted "A newer version of the plugin is available" line only recommends
  an update; syncing goes on.
- **"Can't reach the site", "That address doesn't answer like the site" or
  "The site refused this account"** on the Status tab: the line says what the
  site (or something in front of it) answered, and "Can't reach the site"
  also says when the plugin tries again. Check the Server URL (it should be
  `https://subs.bnuuy.gg`).
  Voyages are kept and sent once the site answers. After you change the
  Server URL or the token, the plugin waits a few seconds before it tries
  again, so a half-typed address is never used.

There is more, including the Discord bot, at
[subs.bnuuy.gg/help](https://subs.bnuuy.gg/help#troubleshooting). Still stuck?
Write to support@bnuuy.gg.

## Notes

- The plugin token is stored in plain text in the plugin config (standard for
  Dalamud plugins). Whoever has it can read your submarine data and the Free
  Companies shared with you, and send voyages to your account and to shared
  Free Companies you have full access to, so keep it to yourself. It is
  revocable from the website. Changing or resetting your website password
  replaces it, which unpairs the plugin until you paste the new token.
- On the website, revealing or regenerating the plugin token (*Copy* needs it
  revealed first) asks for your password, or for a code from your
  authenticator app if you've turned on two-factor sign-in, and so does
  getting a link code for the Discord bot. Once you've confirmed, that browser
  tab doesn't ask again for up to 10 minutes.
- After major game patches the plugin may need a rebuild against updated
  Dalamud/ClientStructs — if voyages stop being captured after a patch, check
  for a plugin update first.
- Once per game version the plugin offers the site's route planner the game's
  submarine sheets (sectors, parts, ranks — static game data, nothing about
  you or your subs). The server only keeps uploads from admin accounts, so
  for everyone else this is a single refused request per game patch.
- For linked submarines the plugin also sends each sub's rank and parts
  (whenever they change, and with each voyage) and the sector ids each voyage
  visits; for linked FCs, which sectors the workshop has unlocked and
  explored. The site shows the build, keeps rank and build in step with the
  game, and uses the sectors for the route planner.
- With each collected voyage it also sends the result window sector by
  sector: what each sector returned, the EXP it gave, any sector it unlocked,
  and the game's surveillance, retrieval and favor outcome lines, plus the
  rest of each sector's result entry as the game reports it (such as the
  sector's rating). The loot totals are unchanged; the per-sector detail is
  kept for future loot statistics.
- Every request carries the plugin's version number. The site keeps the
  version that last connected with your token, and when; its admin page
  shows only how many accounts use each version. The site uses it to tell
  an old copy that an update is recommended or needed.
- The plugin never sends your character's name, your chat or anything else
  about your character. What the website keeps, and how to download or delete
  it, is on its privacy page: https://subs.bnuuy.gg/privacy

## Building from source

Requires a machine with XIVLauncher/Dalamud installed (or `DALAMUD_HOME`
pointing at the dev libs):

```
dotnet build
```

Dev-load the output directory via Dalamud Settings → Experimental → Dev
Plugin Locations. The server side lives in the
[bunny_sub_tracker](https://github.com/Juusohel/bunny_sub_tracker) repo (private).

## Releasing

Set the new version in `BunnySubSync.csproj`'s `<Version>` and push that to
`main`. Tag the commit `v*` and push the tag — CI builds Release and attaches
`latest.zip` to a GitHub Release. Then set `AssemblyVersion` in `repo.json`
on `main` to the same version; Dalamud offers users the update from the raw
`repo.json` URL.

MIT licensed. Game-interop techniques and the submarine part → item table
adapted from [SubmarineTracker](https://github.com/Infiziert90/SubmarineTracker)
(MIT).
