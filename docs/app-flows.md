# FaceVault — feature & flow reference

What the app does, screen by screen, as step-by-step scenarios. For build/architecture details see
`README.md`; for a QA checklist see `manual-test-scenarios.md`. This doc describes behaviour as of
the current codebase — if you change a flow, update the matching section here.

**The one rule behind everything:** nothing leaves the device, and nothing is decided for the user
without a way back. Automatic matching only ever *suggests*; accepting, naming, merging, splitting
and rejecting are all user actions, and almost all of them can be undone.

---

## 1. Tabs and how they connect

```
Home ─┬─ scan pill ──► Scan
      ├─ number tiles ──► Photos / People
      ├─ Needs you ──► Name people / Confirm matches / Not grouped yet / Review merges / People (duplicate check)
      ├─ Favourites (starred people) ──► Person page      ＋ Add / ☆ on the person page or ⋯ on People
      ├─ Most photographed ──► Person page
      └─ Recent photos ──► Tag faces        (the app opens here)

Photos ─┬─ pick/open a photo ──► Tag faces ──► Deep match (optional, per face)
        └─ Browse by: All | Date (year → month → day)

People ─┬─ open a person ──► Person page ──┬─ Find & confirm all their faces ──► Person workspace (matches)
        │                                   ├─ Is this them? (inline review)         ├─ To confirm / Possible / Confirmed / Not them
        │                                   └─ Stop tracking / Remove                └─ Add faces by hand ──► Not grouped yet (pick mode)
        ├─ Merge (multi-select) ──► undo banner
        ├─ Review merges ──► guided pairwise merge flow
        ├─ Stopped tracking ──► list with "Track again"
        └─ faces not grouped ──► Not grouped yet (browse mode)

Scan ─┬─ Scan for new photos (incremental, pausable, resumable)
      ├─ Choose folders (what to scan)
      └─ Next steps: Name people / Confirm matches / Review matches / View ungrouped

Settings ─ theme, tile size, scan mode, matching strictness, storage, rebuild/delete
```

---

### Home (dashboard)

The first tab. Read-only summary and shortcuts: it never starts a scan or a duplicate search by itself.
Numbers and sections load top-down (placeholders first); leaving the page cancels loading.
Favourites are people flagged with a star (`IsFavorite`, schema v5): shown on Home, listed first on People,
hidden while a person is removed or no longer tracked. The Core side is `DashboardService`; the screen is
`HomeViewModel`/`HomePage`. Manual checks: scenario 24 in `manual-test-scenarios.md`.

---

## 2. Scan

**Purpose:** find faces in the photo library and match/group them, without blocking the rest of
the app and without losing progress if interrupted.

### 2.1 Business scenario: first scan of a library

1. User opens **Scan** and taps **Scan for new photos** (becomes **Start** the very first time).
2. The app reconciles the device library with its database (`SyncLibraryAsync`): new photos are
   added as "pending", changed photos (different size/modified time) are marked "stale" and
   rescanned, and photos no longer on the device are removed (unless a folder filter is active, or
   the photo was added via the picker — those are never "gone" just because they're outside the
   current scope).
3. Photos are processed in batches (`BatchSize = 100`) through a bounded three-stage pipeline:
   **reader** (opens the image at up to 1600px long edge) → **detector/processor** (face
   detection → alignment → embedding) → **writer** (saves faces, thumbnails, marks the photo
   scanned). Every single photo commits to the database as soon as it's processed — if the app is
   killed mid-scan, it resumes from the next unprocessed photo, not from the start.
4. After each face-detected photo, any faces that strongly match an already-named person are
   attached automatically (unconfirmed, "automatic" state).
5. After each batch, every unassigned face is clustered (DBSCAN) into new, unnamed people, or
   folded into an existing person it strongly matches.
6. The ring/progress UI updates live: photos processed, faces found, people discovered, speed.
7. When the batch runs out, a summary card appears ("Scan complete · N photos checked"), plus any
   failures with a **Try the failed photos again** button, and a **Next steps** card offering
   whichever of these actually has something to do: **Name people**, **Confirm matches**,
   **Review matches**, **View ungrouped**.

**Pause / Resume / Cancel:** Pause sets a gate that the pipeline's three stages all wait on before
each unit of work — nothing new starts, nothing is left half-written. Resume releases the gate.
Cancel signals the whole run to stop; whatever already committed stays committed.

**Scan modes** (Settings): Balanced (3-deep pipeline), Fast (8-deep, more memory/CPU), Battery
Saver (1-deep, gentlest). They only change how much work is in flight at once, not the quality of
detection/matching.

**What to scan:** the folder picker (Windows/Android — platforms with a folder concept) lets the
user untick folders; "all ticked" is stored as "no restriction" so new folders are included
automatically. Choosing fewer folders means the rest of the library is simply never enumerated —
nothing is deleted.

---

## 3. Photos

**Purpose:** browse everything that's been scanned, by the usual flat "newest first" list, or by
date.

### 3.1 Business scenario: browse and tag a photo

1. User opens **Photos**. A compact toolbar shows the title with a stats line ("89 faces · 16 photos
   · 0 named"), **＋ Choose a photo**, the Browse chips and the tag filter, with the grid right below.
2. **Choose a photo** uses the system picker; whatever is picked is imported (kept in private
   storage, since it may not be a library asset) and opened directly.
3. Tapping any tile opens **Tag faces** for that photo (detail below).
4. A three-way filter — **All / Needs tagging / Tagged** — narrows the grid to photos still
   needing a name, or ones where every detected face is already confirmed.

### 3.2 Business scenario: browse by date

Two display modes, chosen in **Settings → Browsing photos → Date view style** (continuous scroll
is the default):

- **Continuous scroll** (default): one scrolling grid with section labels ("March 2, 2026" or
  "March 2026", depending on **Group headers** in Settings: by day or by month) — no separate
  screens to tap into, the way most gallery apps show dates.
- **Years/months/days** (the original drill-down): tap **Date** → a list of years with photos,
  newest first → tap a year → months → tap a month → days → tap a day → the normal photo grid for
  just that day. **‹ Back** steps up one level at a time.

Both are computed client-side from each photo's date (`PhotoDateTree` in Core) — no extra scan or
schema change needed either way.

### 3.3 Business scenario: browse by folder

1. A **Folders** chip appears next to All/Date only when the library actually has more than one
   folder/album.
2. Tapping it shows every folder as a card with a cover photo (preferring one with faces), its name
   and photo count; tapping a card shows just its photos (the normal grid). **‹ Folders** returns.
3. **⋯ → Hide from this list** on a folder card keeps it out of this list from then on (a **Hidden
   folders (N)** button reveals them again) — a display filter only, kept entirely separate from
   Settings → Scan → Choose folders (which controls what gets *scanned*), specifically so browsing
   never risks racing an in-progress scan.
4. **Deliberate scope limit:** this is folder-list-then-photos (one level), not a single continuous
   scroll spanning every folder's photos with sticky folder headers. iOS albums can overlap (one
   photo in several albums, with no cheap way to get "this photo's folder" for every photo in one
   pass) in a way Android's single-bucket-per-photo model doesn't, so a true cross-folder
   continuous view would need a schema change and a per-platform backfill that wasn't attempted
   here, in favour of something that works safely on every platform now.

### 3.4 Business rule: tile size

Settings → Appearance → **Face & people tile size** (Small / Medium / Large / X-Large) scales how
many columns every face/people grid shows (Photos, People, Person, matches, unsorted faces) — more
columns = smaller tiles. Takes effect immediately, even on a page that's already open.

---

## 4. Tag faces (one photo)

**Purpose:** the fastest way to put a name to every face in a single photo — the entry point most
people will use the first time, before ever running a scan.

### 4.1 Business scenario: naming a group photo

1. Opened from Photos (tap a tile), from a person's photo grid, or via the picker.
2. Faces are detected (or re-detected, see **Look closer** below) and drawn as numbered boxes over
   the photo. The first face still needing attention is selected automatically.
3. Typing a name shows **suggestions**: people already named, narrowed as you type, excluding
   anyone already confirmed on a *different* face in this same photo (one person only appears once
   per photo) and an exact match of what's already typed.
4. Tapping a suggestion, or typing a new name and tapping **Save & next**, tags the face and
   immediately jumps to the next face that still needs attention — a group shot becomes a quick
   run of taps.
5. If the tagged face was a **suggested match** (the matcher already guessed this name, shown as
   "Suggested match — tap to confirm"), saving the same name just confirms it; typing a different
   name overrides the suggestion.
6. Each save may show **"N more faces look like X · Review"** — opens **Deep match** preselected
   on that person, to sweep up other faces of them in one go.
7. The **✕** on a face tile clears its name (the face itself is never deleted) — for when a name
   was given to the wrong face.
8. Once every face has been confirmed, the editor is replaced by a calm "All faces named ✓" card;
   tapping any face tile still re-opens the editor for it.

**Look closer:** re-runs detection at full detail (overlapping tiles) to catch faces the first pass
missed (small/distant faces in a crowd); names already given are kept.

**Find them in my library:** after naming at least one face, searches already-scanned photos for
more matches of the people just named, then jumps to Scan (since finding the rest of the library
needs a scan).

**Hide faces already named:** a switch on the face strip to focus on what's left, while the
currently-selected face always stays visible even if it's done.

---

## 5. Deep match ("who is this?" for one face)

**Purpose:** a focused, single-face version of matching — reached from Tag faces (**Deep match**
button) or from a "N more faces look like X" banner.

### 5.1 Business scenario

1. The app ranks every named person against this one face and lists **candidates** with a percent.
   If arrived via "more like X", X is pre-inserted at 100% even if the model has little else of
   them yet.
2. The best candidate (≥ 50%) is pre-selected automatically; otherwise the user picks a candidate
   or types a brand-new name.
3. **From your list**: faces already grouped with the selected person/face — strong ones (≥ 80%)
   pre-ticked.
4. **Scan the unmarked faces for more** (on demand, since it's a full sweep): searches every face
   with no name yet for more look-alikes of this person, reporting progress.
5. **Confirm**: tags this face with the chosen/typed name, plus every ticked face from either list,
   in one step, then returns to where you came from.

**Business rule:** a face detected twice in copies of the exact same picture is never offered as a
look-alike of itself (`IsSamePicture`).

---

## 6. People

**Purpose:** the roster — every person the app knows about, named or not, with tools to fix
mistakes in bulk.

### 6.1 Business scenario: everyday browsing

1. A header row holds the title and every page action (Merge history, Stopped tracking, Recently
   removed, **Select**). Below it, a one-line stats strip: avatars, people / named / to name / faces
   not grouped.
2. Slim **Next steps** banners (hidden while selecting) offer whichever applies: **Name** people,
   **Confirm** matches, **Review** merge suggestions — the app checks for duplicate people
   automatically in the background and reports "Found N possible matches" when it finds some.
3. Opening a person goes to the **Person page** (section 7).

### 6.2 Business scenario: merge two (or more) people by hand

1. Tap **Merge**, tick two or more people.
2. Tap **Merge**, confirm the dialog. The named one (or the first ticked) survives as the target;
   the rest are absorbed into it and deleted.
3. An undo banner appears ("Merged N people into "X"") with **Undo** / **Done**.
4. **Business rules:**
   - If the target wasn't named and an absorbed person was, the target borrows that name.
   - A face the target already has **confirmed** always wins; the absorbed person's version of
     that face is discarded (not moved).
   - A face the target had **unconfirmed** gets overwritten by the absorbed person's version.
   - Undo reverses all of the above exactly: restores the absorbed person(s) with their original
     links, and restores whatever the target had before (including its name).

### 6.3 Business scenario: stop tracking someone (reversible, stays active)

1. From the Person page, or via multi-select on People → **Stop tracking**.
2. The person disappears from People, merge suggestions, and naming — but their existing face
   links stay, so a new photo of them is filed under them quietly instead of surfacing as a new
   unknown person.
3. **Stopped tracking (N)** on People opens the hidden list; **Track again** brings them straight
   back.

### 6.4 Business scenario: removing a person (reversible trash, not instant deletion)

1. **Remove this person** (Person page footer), or **Remove** from the long-press sheet (6.6).
2. The person disappears from People — but it's a trash, not an immediate hard delete: their links
   are left exactly as they are (so a restore is perfect) and they're treated as ignored meanwhile,
   so none of their faces leak into matches/merge-suggestions/quick-confirm while removed.
3. **Recently removed (N)** on People lists them with how long ago they were removed and how many
   days are left (30 by default) before they're purged for good; **Restore** brings them back
   exactly; **Remove for good** deletes immediately instead of waiting out the retention window.
4. Past the retention window, they're purged automatically and unrecoverably the next time People
   loads. Original photos are never touched by any of this.

### 6.5 Business scenario: quick per-person actions (long-press)

1. Long-press (tap and hold) a person's card on People, outside of merge mode, for a sheet: **Merge
   with…**, **Stop tracking**, **Remove**, **Cancel** — the same outcomes as 6.2/6.3/6.4 without
   entering multi-select mode first.
2. **Merge with…** opens a picker of the other people; if neither side is named, it stops and asks
   you to name one first (merging two unnamed people is never automatic); otherwise the named one
   survives, with the usual confirm dialog and Undo banner.

### 6.6 Business scenario: merge history (view-only audit trail)

1. **Merge history** on People lists every merge made ("X → Y", face count, date/time), newest
   first, with names captured as a snapshot at merge time — renaming the survivor afterwards
   doesn't rewrite the history entry.
2. This is a record, not a second undo mechanism: reverse a specific merge from its own Undo
   banner right after it happens, or fix an individual face later from that person's Confirmed tab
   (section 8.3).

### 6.7 Business scenario: guided duplicate review ("Review merges")

1. People checks for likely-duplicate pairs in the background (`MergeSuggestionService`) and shows
   a banner once it finds some.
2. A pair is only ever suggested when: they've never appeared together in a photo (can't be the
   same person twice in one picture), they aren't *both* already named (two named people merging is
   always the user's call, never automatic), and the user hasn't previously said "different
   people" for that exact pair.
3. **Review merges** walks through suggestions one at a time ("2 of 5"), strongest first, each
   tagged **Possibly** / **Likely** / **Very likely** the same (score thresholds 0.42 / 0.48 /
   0.55 cosine).
4. Per pair: **Same person — merge** (merges, offering a name box if neither side is named yet),
   **Different people** (dismissed — this exact pair is never suggested again), or **Skip for now**
   (not dismissed — may reappear next time).
5. Merging mid-review updates every other still-pending suggestion that mentioned the absorbed
   person to point at the survivor instead, and drops any pair that collapsed into one person or
   became a duplicate of one already seen.
6. Each merge during this flow gets its own Undo banner too (reverses just that pair, independent
   of ones already confirmed in the same session). Ends with a summary: merged / kept separate /
   skipped.

---

## 7. Person page

**Purpose:** one person's hub — name them, spot-check faces, see every photo, open the full
matches workspace, or remove/stop-tracking.

### 7.1 Business scenario

1. Hero: avatar, name entry + **Save**, photo/face counts.
2. **Is this them?** (only shown when there's something worth checking): up to 10 of this person's
   *unconfirmed* faces, ordered least-similar-to-the-rest first — i.e. exactly the ones most likely
   to be a mistake. **✓** confirms a face in place; **✕** ("not this person") unlinks it (it
   becomes available again for clustering/manual re-assignment, not deleted).
3. **Find & confirm all their faces (N waiting)** opens the full matches workspace (section 8) —
   works whether or not the person has a name yet.
4. The photo grid below is the usual "every photo this person appears in", each tile badged with
   their face in that photo; tapping opens the photo read-only.
5. **Stop tracking this person** / **Remove this person** at the bottom (section 6.3).

---

## 8. Person workspace / matches ("Find & confirm all their faces")

**Purpose:** manage *everything* that could be this person, across every group, in bulk — the
main defence against the "accept 300 individual popups" problem, and the main place to fix mistakes
after the fact (merges included).

### 8.1 Tabs

| Tab | What it shows | Actions |
|---|---|---|
| **To confirm** | Matches at or above the chosen level (80/85/90%), from any group, at most one face per photo | **Accept all N**, or tick individual faces for **It's X (N)** / **Not this person** |
| **Possible** | Weaker matches (below the chosen level, down to 50%) | Tick (no accept-all — too uncertain to bulk-accept); **Select N%+** / **Select all** / **Clear**; **It's X (N)** / **Not this person** |
| **Confirmed** | Every face already confirmed as this person | Tick; **Move to another person…** or **Remove** |
| **Not them** | Every face ever rejected for this person | Tick; **Put back** |

A level selector (80/85/90%) controls the "To confirm" vs "Possible" split. Rescans bring newly
found matches straight back to this same screen.

### 8.2 Business scenario: bulk-accept a scan's worth of matches

1. Open the workspace, land on **To confirm**.
2. Tap **Accept all N** (or tick a subset and tap **It's X (N)**).
3. All ticked/strong matches move into this person as confirmed, in one transaction; any source
   group left empty and unnamed is quietly deleted (a named group is kept even if emptied).
4. An undo banner appears, plus — if there's more than one plausible main picture among the newly
   confirmed faces — a **choose their main picture** strip; **Keep current picture** declines it.
5. **Undo** reverses the whole batch exactly, including restoring any deleted empty groups.

### 8.3 Business scenario: fix a face wrongly grouped in here (any time, not just right after a merge)

This is the general "unmerge/unlink" tool, reachable whether the face is still unconfirmed (just
offered) or already confirmed (sitting here from an old merge or a wrong tap days ago):

- **Still on To confirm/Possible:** tick it, tap **Not this person**. Goes to **Not them**;
  **Put back** if it was a mistake.
- **Already on Confirmed:** tick it, then either:
  - **Remove** — unlinks it with no destination (same mechanics as "Not this person"); reversible
    via the undo banner or later from **Not them**.
  - **Move to another person…** — choose **A new person** (optionally named right away) or **An
    existing person…** (a list of people you've already named). Moves just the ticked face(s).
    If the target already confirms that exact face, the target's version wins and nothing moves;
    if the target has an unconfirmed link to it, the moved version overwrites it (and undo restores
    the original). If moving a person's very last face leaves them empty and unnamed, that
    now-empty person is deleted too — and undo brings it, and the face, straight back.

### 8.4 Business scenario: a face the matcher can't link at all (e.g. upside-down photo)

1. **Add faces by hand…** opens **Not grouped yet** in pick mode for this person.
2. Tick the face(s), **Add N to X** — confirms them onto this person directly, with its own undo
   banner.

### 8.5 Business rule: match percentages are a display scale, not a probability

`MatchScale` maps the model's own calibration points (0.42 cosine → "possible", 0.55 → "strong")
onto 50%/80% so the numbers feel intuitive. A face is never compared against its own embedding —
a person's own *unconfirmed* faces are valid prototypes and valid candidates at the same time
(so "tick them all" works), but self-comparison is explicitly excluded; otherwise an unrelated
face wrongly sitting in someone's group would always "match" itself at a meaningless 100%.

---

## 9. Not grouped yet

**Purpose:** faces seen once with nobody similar enough to cluster with (DBSCAN noise) — not
"people" yet, just faces.

### 9.1 Standalone (opened from People → "faces not grouped")

Tapping a face opens its photo (Tag faces) with that face selected, ready to name.

### 9.2 Pick mode (opened via "Add faces by hand…" from a person's workspace)

Faces become tick targets instead; **↗** still opens the photo to check context. **Add N to X**
confirms the ticked faces onto that person (section 8.4), with undo.

---

## 10. Name people (guided "who is this?")

**Purpose:** work through everyone who needs a name, one at a time, fastest-win-first.

### 10.1 Business scenario

1. Queue order: unnamed people with faces, **most photos first** (biggest/most obvious groups get
   named first), then individual ungrouped faces (capped at 60 per pass).
2. Each step shows "N of total", a progress bar, the face/person's samples, and a name box with
   **type-ahead suggestions** from names already used.
3. Typing an existing name **merges** into that person instead of creating a duplicate (counted
   separately in the summary as "joined", not "named").
4. **Skip** leaves it for another pass without naming it.
5. After naming, may offer **"N more faces look like X · Review"** → Deep match preselected.
6. **See photo** opens context (the face's photo, or the person's best photo) without leaving the
   queue.
7. Ends with a summary: named / joined to existing people / skipped.

---

## 11. Confirm matches ("quick confirm")

**Purpose:** a screenful of "yes, that's obviously them" cleanup, grouped by person.

### 11.1 Business scenario

1. Lists every automatic match to a **named** person that isn't confirmed yet, grouped by person,
   strongest group first; within a group, strong (≥ 80%) faces are pre-ticked.
2. **Select all / Select none** per group.
3. **Confirm N faces** tags every ticked face across every group in one pass; whatever was left
   unticked stays for later (nothing is lost or auto-rejected).
4. **Business rule:** a face that's a duplicate detection of an *already-confirmed* face in the
   same spot of a copy of the same picture is confirmed quietly on load, without asking — it isn't
   a new decision.

---

## 12. Settings

| Setting | Effect |
|---|---|
| **Theme** | Dark / Light — applied immediately app-wide. |
| **Face & people tile size** | Small/Medium/Large/X-Large — scales every face/people grid's column count live. |
| **Scan mode** | Balanced / Fast / Battery Saver — pipeline depth only (section 2). |
| **Date view style** | Continuous scroll (default) or Years/months/days — how Photos' Date browse mode looks (section 3.2). |
| **Group headers** | By day (default) or by month — section label granularity for the continuous date view. |
| **Matching strictness** | Two sliders: strong-match threshold and clustering threshold (raw cosine, advanced/rarely needed). |
| **Storage used by FaceVault** | Database, face-thumbnail cache, photo-preview cache, and picked-photo copies, each sized separately, plus a total. Shows the "picked" row only once something's been imported via the system picker. |
| **Rebuild face index** | Marks every photo stale and re-scans the library from scratch (names are kept where the same groups survive). |
| **Delete all face recognition data** | Wipes embeddings, names, groups and cached thumbnails — never touches the original photos. |

**Privacy, concretely:** library photos only ever store an id, size and dates — never the image.
The app keeps small face crops (160px) and photo preview thumbnails (360px) for its own UI, plus
whatever you explicitly imported via the system picker (which *is* a full copy, since it may not
be a library asset — shown separately in storage).

---

## 13. Cross-cutting rules worth knowing once

- **A person appears once per photo.** Confirming them on one face in a photo blocks every other
  face in that same photo from being offered as them too.
- **Rejection ("Not this person") is remembered per person, not global.** A face rejected for Ann
  can still be offered to Bob.
- **An empty, unnamed group is deleted automatically** whenever its last face is confirmed/moved
  elsewhere; a *named* group is always kept, even with zero faces, since a name is deliberate user
  data.
- **Undo is a snapshot, not a toggle.** Accept, reject, merge, split and add-by-hand all capture
  exactly what existed before, so Undo restores it precisely (including resurrecting a deleted
  empty group) rather than just reversing the last SQL statement.
- **Nothing here needs a name first.** The "name them first" gate that used to block the matches
  workspace for unnamed people was removed — it was blocking the only path to unmerge/unlink an
  unnamed group.
- **Wide screens get their own layouts.** At 900 points or wider (iPad landscape, desktop), pages
  rearrange rather than stretch: browsing pages put their actions in one toolbar or sidebar and give
  the rest to the grid; detail pages (Person, Tag faces, Deep match, Find & confirm) go master/detail;
  card pages (Scan, Settings, lists) use two or three columns; single-task flows (Name people, Same
  person?) stay centred. The design for every screen is in `docs/mockups/wide-layout.html`.

---

## 14. Data model (for context, not exhaustive — see `README.md`)

`Photos` (id/size/dates only) → `Faces` (box + embedding + quality) → `PersonFaces` (state:
automatic / user-confirmed / user-rejected, one row per person↔face link) → `Persons` (name,
representative/primary face, ignored flag). `ScanJobs` and `Settings` round out the schema. SQLite,
private app storage, excluded from device backup.
