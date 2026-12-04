# Manual test scenarios — person workspace, undo, storage

Run these on a real device/simulator after the automated test suite passes
(`dotnet test tests/FaceVault.Core.Tests`). Each scenario lists the steps and
what to check.

## 1. Reject a face, then undo it

1. Open a named person who has at least one pending match ("Find & confirm
   all their faces").
2. In **To confirm** or **Possible**, tick a face and tap **Not this
   person**.
3. Check: the face disappears from the list, and an undo banner appears
   ("Marked N faces as not <Name>").
4. Tap **Undo** before leaving the page.
5. Check: the face reappears in its original tab (To confirm/Possible), and
   it is no longer listed under **Not them**.

## 2. Put a face back from the "Not them" tab

1. Repeat steps 1–3 above, but this time leave the page instead of tapping
   Undo (or close the undo banner).
2. Re-open the person's matches and go to the **Not them** tab.
3. Check: the rejected face is listed there.
4. Tick it and tap **Put back**.
5. Check: it disappears from **Not them** and reappears under **To
   confirm**/**Possible**, ready to be accepted again.

## 3. Add a face by hand

1. Find a face that the matcher never offers for a named person — for
   example a sideways/upside-down photo, or a face sitting alone in its own
   unnamed group.
2. Open the person's workspace and tap **Add faces by hand…**.
3. Tick the face(s) you want to attach and tap **Add N to <Name>**.
4. Check: the face is now listed under **Confirmed** for that person, and an
   undo banner appears.
5. Tap **Undo** and check the face is detached again (back in "not
   grouped" / its original group).

## 4. Stop tracking someone (and track them again)

1. On **People**, open a person (named or unnamed) you don't want tracked
   any more and tap **Stop tracking this person** (or use multi-select on
   the People page and tap **Stop tracking**).
2. Check: the person disappears from the People grid, from merge
   suggestions, and from naming prompts.
3. Import/scan a new photo containing that person (or simulate by checking
   the match search) — check they are *not* offered as a new unknown
   person; their existing faces stay linked quietly.
4. On **People**, open **Stopped tracking (N)**.
5. Tap **Track again** on that person.
6. Check: they reappear on the main People grid and are eligible for
   matches/merge suggestions again.

## 5. Check the storage numbers

1. Open **Settings** and find the "Storage used by FaceVault" card.
2. Check it shows: database size, face picture cache size, photo preview
   cache size, total size — and the picked-photos size only if you've ever
   imported a photo via the system picker.
3. Cross-check roughly against the device's real usage (Settings → General
   → Storage, or the Files app) — the numbers should be in the same ballpark,
   not wildly off (e.g. not reporting 0 B when you've scanned thousands of
   photos).
4. Import one photo via the picker (People → a person → Add faces by
   hand → pick from device, or wherever the picker is wired up), return to
   Settings, and check the "picked" size becomes visible and non-zero.

## 6. Face workspace works for unnamed people too

An earlier version of this screen blocked unnamed people with a "name them
first" popup — that turned out to also block the only way to split/unmerge
an unnamed merged group (see scenario 12), so it was removed.

1. Open an **unnamed** person and tap **Find & confirm all their faces**.
2. Check: it opens the matches workspace directly (no popup), with the page
   title showing "Unnamed person".
3. Check **To confirm** / **Possible** / **Confirmed** / **Not them** all
   work the same as for a named person.
4. Name the person from their own page, then reopen the workspace and check
   the title now shows their name.

## 7. Browse Photos by date

1. Open **Photos** and tap the **Date** chip (next to **All**).
2. Check: a list of years appears, each with a photo count — only years that
   actually have photos.
3. Tap a year, then a month, then a day.
4. Check: each level only shows months/days that have photos, newest first,
   and the breadcrumb at the top updates (e.g. "March 2026").
5. On the day level, check the usual photo grid appears, filtered to just
   that day's photos.
6. Tap **‹ Back** repeatedly and check it steps back up one level at a time
   (day → days-in-month list → months-in-year list → years list), ending
   back at **All** only when you tap the **All** chip.
7. Tap **All** and check the normal paged "all photos" grid comes back
   exactly as before.

## 8. Wide-window layout (Windows / Mac Catalyst / iPad landscape)

1. Resize the app window to be very wide (desktop/tablet-sized).
2. Check **Scan**, **Settings**, **Naming**, **Merge review**, **Deep
   match**, **Folder picker**, and the card/button areas at the top of
   **Photos**, **People**, **Person**, **Person matches**, **Unsorted
   faces**, and **Stopped tracking** — cards and buttons should stay a
   comfortable reading width and sit centered, not stretch edge-to-edge.
3. Check the photo/face/people **grids** still use the extra width to show
   more columns (this is intentional — only the single-column card/button
   stacks are capped, not the tile grids).
4. Check the full-screen photo viewer (Tag faces page) still fills the
   available width — it's intentionally not capped.

## 9. Face & people tile size

1. Open **Settings → Appearance** and find "Face & people tile size"
   (Small / Medium / Large / X-Large).
2. Switch between the four sizes and check **People**, **Person**,
   **Photos**, **Person matches**, and **Unsorted faces** — bigger settings
   should show fewer, larger tiles per row; smaller settings should show
   more, smaller tiles per row.
3. Switch sizes while one of those pages is already open (don't navigate
   away) and check it updates immediately, without needing to reopen the
   page.
4. Restart the app and check the chosen size is remembered.

## 10. Tag faces page in landscape

1. Open a photo to tag (from Photos, or "Choose a photo").
2. Rotate the device/window to landscape, where the naming panel (face
   thumbnail, name entry, "already named" suggestions, Save/Skip/Clear) no
   longer fits on screen all at once.
3. Check you can scroll that lower section to reach **Save & next** /
   **Skip** — nothing should be permanently cut off or unreachable.
4. Rotate back to portrait and check the page still looks and behaves as
   before (photo large at top, face strip and naming panel below).

## 11. Undo a merge

1. On **People**, tap **Merge**, select two (or more) people, and tap
   **Merge** to confirm.
2. Check: an undo banner appears ("Merged N people into "<Name>"") with
   **Undo** / **Done**.
3. Tap **Undo** and check: the merged-away person(s) reappear exactly as
   before (same name/unnamed, same faces, same photo counts), and the
   target person loses the faces/name it picked up from them.
4. Repeat via **People → Review merges** (the guided "are these the same
   person?" flow): merge a suggested pair, check the same kind of undo
   banner appears there too, and tapping **Undo** reverses just that pair
   without disturbing merges you've already confirmed.
5. Check that dismissing the banner with **Done** (or navigating away) and
   then trying to merge again still works normally afterward.

## 12. Split/unlink a face, any time (not just right after merging)

1. Open a named person's workspace (**Find & confirm all their faces**) and
   go to the **Confirmed** tab.
2. Tick one or more faces that don't actually belong to this person (e.g.
   ones left over from an old merge, or a wrong "It's Name" tap days ago).
3. Tap **Move to another person…** and choose **A new person** — optionally
   give them a name, or leave it blank.
4. Check: the ticked face(s) disappear from this person's Confirmed tab, a
   new person appears on **People** with exactly those faces, and an undo
   banner shows ("Moved N face(s) to …") with **Undo**/**Done**.
5. Tap **Undo** and check the face(s) come straight back to the original
   person's Confirmed tab.
6. Repeat, but this time choose **An existing person…** and pick someone
   already named — check the face(s) move into that person's Confirmed set
   instead, and merge/stop-tracking/rename all still work normally on both
   people afterward.
7. Confirm this works well after the fact — close the app, reopen it, go
   straight to the person's Confirmed tab, and move a face. No "fresh merge"
   or undo banner needs to still be showing for this to work.

## 13. Real percentages, and per-item reject on "To confirm"

1. Merge two unrelated people (so one gets an unconfirmed face that clearly
   isn't them — the "100% itself" bug this fixes).
2. Open that person's matches workspace, **To confirm** tab.
3. Check: no face shows 100% unless it is genuinely a near-perfect match —
   a wrongly merged, unrelated face should show its real (low) percentage,
   or not appear at all if it's too dissimilar to qualify.
4. On the **To confirm** tab, tick one or more faces (this tab is now
   selectable, same as Possible) and check **It's <Name> (N)** / **Not this
   person** appear and work per-selection, not just via "Accept all".

## 14. Just unlink a confirmed face (no move needed)

1. On a person's **Confirmed** tab, tick one or more faces that don't
   belong to this person.
2. Check there are now two options side by side: **Move to another
   person…** and **Remove**.
3. Tap **Remove**, confirm, and check: the face(s) disappear from Confirmed
   (no new/other person is created or touched), an undo banner appears, and
   the face(s) show up under **Not them**.
4. Tap **Undo** (or put them back from **Not them** later) and check they
   return to Confirmed.
