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

## 8. Wide-window layout

Replaced by scenario 21 (the full wide-screen redesign). The earlier
"centred" and then "left-aligned" approaches are gone.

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

## 15. Wide-window layout, part 2

Replaced by scenario 21. The select-mode check still applies: on **People**,
tap **Select**, tick several people, scroll down a long list, and check
**Cancel**, **Stop tracking** and **Merge** are together in the bar pinned
at the bottom.

## 16. Quick per-person actions ("⋯" button)

(Originally built as a long-press via `TouchBehavior` — switched to a visible button after that
caused a crash on launch, via an invalid `RelativeSource` binding on a non-`Element` behavior, and
then a tap-conflict on iPad where it worked on iPhone but the card stopped responding to normal
taps. The button avoids both.)

1. On **People**, outside of merge mode, tap the small **⋯** in the top-right corner of a
   person's card.
2. Check a sheet appears with **Merge with…**, **Stop tracking**,
   **Remove**, **Cancel**.
3. **Merge with…**: pick another person. If neither is named, check you
   get "name them first" and nothing merges. If one is named, check it
   confirms, merges, and shows the usual Undo banner.
4. **Stop tracking**: confirms, then the person disappears from People (and
   reappears under **Stopped tracking**).
5. **Remove**: confirms (mentioning they're recoverable), then the person
   disappears from People — check they now show up under **Recently
   removed** (see scenario 17), not gone for good.
6. Check tapping anywhere else on the card (not the "⋯") still opens the
   person as normal — on an iPad in particular, since that's exactly what
   broke before.
7. Tap "⋯" while merge mode is active and check nothing happens (no
   sheet) — merge mode's own selection should take over tapping instead.

## 16b. Wide-screen two-pane layout on first launch (iPad)

Replaced by scenario 21. The People page no longer has two side-by-side
cards: they became a one-line stats strip and slim Next steps banners.

## 16c. A thumbnail that fails to load should never block the rest of the grid

1. If you ever see a person/face tile stuck on its loading spinner forever
   while the others around it loaded fine (as happened on iPad for the
   last card in a small library), that specific bug is fixed: one failed
   thumbnail could throw and silently abandon every item scheduled after
   it in the same batch, leaving them spinning forever instead of showing
   a loaded or failed state.
2. Hard to force deliberately, but if you ever reproduce it (e.g. by
   deleting a face thumbnail file from disk while the app is running),
   check only that one tile shows a failed/placeholder state and every
   other tile in the grid still loads normally — and that the stuck tile
   is still tappable (this fix doesn't address a separate, unconfirmed
   report that the stuck tile wasn't clickable; flag it again with
   specifics if it recurs after this fix).

## 17. Recently removed (trash) and Merge history

1. Remove a person (via long-press **Remove**, or the **Remove this
   person** button on their own page).
2. Open **People → Recently removed (N)**.
3. Check the removed person is listed with how long ago they were removed
   and how many days are left before they're gone for good.
4. Tap **Restore** and check they're back on the main People grid exactly
   as they were (same name, same faces/photos).
5. Remove someone again, then **Remove for good** from the Recently
   removed list, confirm, and check they're gone from Recently removed too
   (not recoverable any more).
6. Merge a couple of people, then open **People → Merge history** and
   check an entry appears ("X → Y", face count, date/time). Rename the
   survivor afterwards and check the history entry still shows the
   original name (it's a snapshot, not a live link).

## 18. Photos: Tagged filter

1. Open **Photos** and switch the filter row from **All** to **Needs
   tagging** (unchanged from before) and to **Tagged**.
2. Check **Tagged** shows only photos where every detected face already
   has a confirmed name, and **Needs tagging** shows the opposite (at
   least one face still unconfirmed).
3. Switch back to **All** and check nothing is missing.

## 19. Continuous date scroll (new default) and the drill-down fallback

1. Open **Settings → Browsing photos** and confirm **Date view style** is
   set to **Continuous scroll** (the new default) and **Group headers** to
   **By day**.
2. On **Photos**, tap **Date**. Check it's now one scrolling grid with
   section labels ("March 2, 2026", etc.) as you scroll — no separate
   screens to tap into.
3. Switch **Group headers** to **By month** in Settings, come back, and
   check the same view now groups by month instead ("March 2026").
4. Switch **Date view style** to **Years/months/days** in Settings, come
   back to **Date**, and check it's back to the original drill-down (years
   list → months → days → photo grid) behavior from scenario 7.
5. Switch the **Tagged/Needs tagging/All** filter while on the continuous
   date view and check it re-filters correctly.

## 20. Browse by folder

1. On a device/simulator with more than one photo folder/album, open
   **Photos** and check a **Folders** chip appears next to All/Date (it's
   hidden entirely if there's only one folder).
2. Tap **Folders**: check the folders appear as cards with a cover photo,
   the folder name and a photo count. Covers fill in shortly after the cards
   appear; a folder with no photo yet keeps a plain placeholder.
3. Tap a folder and check it shows just that folder's photos (with the
   usual grid, thumbnails, tagging badges).
4. Tap **‹ Folders** and check you're back at the folder cards.
5. Tap **⋯** on a folder card → **Hide from this list**. Check it
   disappears and a **Hidden folders (N)** button appears.
6. Tap **Hidden folders (N)**: check it shows just the hidden ones. Use
   **⋯** → **Show in this list again** on one and check it reappears, then
   tap **Show all folders** to go back.
7. Check that hiding a folder here has **no effect** on Settings → Scan →
   Choose folders (the two are independent — hiding here is a display
   filter only, never changes what gets scanned).
8. While a scan is running in the background, browse into a folder and
   back — check the scan isn't disrupted (progress keeps advancing
   normally on the Scan tab).

## 21. Wide-screen layouts (iPad landscape, desktop)

The design for each screen is in `docs/mockups/wide-layout.html`. "Wide" means
the window is at least 900 points across (iPad landscape, a desktop window,
or a large iPhone in landscape). Below that, every screen keeps its phone
layout. For each screen below, check it on a wide window, then rotate or narrow
the window and check it switches back to the phone layout without reopening
the page.

1. **Photos:** one compact toolbar above the grid: title with the stats line
   ("89 faces · 16 photos · 0 named") on the left, **＋ Choose a photo** on
   the right, then the Browse chips (All / Date / Folders) and the All /
   Needs tagging / Tagged filter on one row. The old collage card is gone on
   every screen size. The grid starts right under the toolbar.
2. **Photos → Date (continuous):** a year/month jump list runs down the
   right. Tap a year or month and check the scroll jumps to it. The jump
   list is hidden on a phone.
3. **Photos → Date (Years/months/days):** the year, month and day rows
   flow in several columns instead of one narrow list.
4. **People:** title on the left, and Merge history, Stopped tracking,
   Recently removed and **Select** together on the right. Below: a one-line
   stats strip and one slim banner per next step (name people, confirm
   matches, review duplicates), then the people grid.
5. **People → Select:** the pinned bottom bar shows the hint on the left and
   Cancel / Stop tracking / Merge together on the right.
6. **Person page:** the person's details on the left: the name, Find &
   confirm, "Is this them?", and Stop tracking / Remove at the bottom of that
   column. Their photos fill the right. Rename them, confirm and reject a
   face in "Is this them?", and check it all still works from the side panel.
7. **Find & confirm workspace:** the four tabs run down a left sidebar with
   each tab's actions underneath. The faces fill the right. Switch tabs,
   accept, reject and move faces from the sidebar.
8. **Tag faces:** the photo fills the left at full height. The header, face
   strip and naming panel are in a column on the right. Tap faces on the
   photo, name them, and check the strip follows the selection. Check
   **Look closer** and **Find them in my library** fit in the side panel.
9. **Deep match:** the face, the "who is this?" candidates and the name box
   are in the left column, with the confirm button right under them. The
   look-alike faces fill the right.
10. **Name people** and **Same person?**: both are centred in the middle of
    the screen (single-task flows, like a dialog). Name people shows the
    face on the left and the name and choices on the right.
11. **Confirm matches:** one card per person, two cards per row. The
    confirm button sits on the right of the pinned bottom bar.
12. **Not grouped yet** (and **Add faces by hand**): a full-width face grid.
    In add-by-hand mode the **Add N to …** button sits on the right of the
    bottom bar.
13. **Stopped tracking**, **Recently removed**, **Merge history** and
    **Choose folders**: two or three columns of cards instead of one narrow
    list down the left. Merge history shows the day on each card ("Today ·
    7:12 pm").
14. **Scan:** two columns: the progress ring, scan buttons, What to scan
    and any warnings on the left, and Next steps, the summary and the help
    text on the right. Start a scan and check Pause / Stop stay with the
    ring.
15. **Settings:** two columns of cards, roughly equal in height.
16. On a phone, check every screen above looks as it did before. The only
    intended phone differences are: no collage card on Photos; the People
    stats strip and banners; Scan and Settings cards in a slightly different
    order (the left-column cards come first).

## 22. Busy indicators on slow actions

Any action that takes longer than about a quarter of a second dims the screen and shows a spinner
("Working…", or a message such as "Opening…"). It disappears by itself when the work is done.

1. **People:** open the page on a big library (first visit shows "Loading people…"). Tap **⋯ → Remove** or
   **Stop tracking**: confirm the dialog. While the dialog is open there is **no** spinner; after you confirm,
   the card disappears immediately (and a spinner appears only if it takes more than a moment).
2. **Person page:** tap a person with many photos. A spinner with "Opening…" shows while it loads.
3. **Find & confirm:** accept/reject/move a large selection and check the spinner shows until it finishes.
4. **Settings:** Rebuild face index / Delete face data show the spinner after you confirm.
5. **Photos → Date / Folders:** the empty area says "Loading photos…" (not "No photos yet").
6. Scrolling a long list (paging) must **not** flash the full-screen spinner.
7. Rapid taps: while the spinner is up, taps on the page behind it do nothing.

## 23. Leaving a page while it loads

1. **People → View ungrouped** on a big library: the subtitle shows the face count first ("1,234 faces"), then
   the boxes appear, then the pictures fill in.
2. Tap **Back** while it is still loading. You should leave immediately and the previous page should respond
   straight away (no waiting for the faces to finish).
3. Do the same from **People → a person** (photos loading) and **Find & confirm** (matches loading).
4. Switch tabs (Photos → People → Scan) quickly while lists load: nothing should lag behind you.
5. Come back to a page you left mid-load: it should reload and finish by itself.
6. **People** top buttons (Merge history, Stopped tracking, Recently removed, Select) sit on their own row under
   the title and wrap onto a second line if the window is narrow; none are cut off.

## 24. Home dashboard and favourites

Home is the first tab and the screen the app opens on.

1. **Open the app.** It lands on **Home**. The number tiles show "–" for a moment, then fill in; the
   sections load top-down and the pictures appear last. Nothing blocks the page.
2. **Greeting and scan pill:** the greeting matches the time of day. The pill says "✓ Scan up to date",
   "N photos waiting to scan" (with a **Scan now** button), or "Scanning… 42%" while a scan runs; tapping
   it opens the Scan tab.
3. **Number tiles:** tapping photos opens Photos; people or named opens People.
4. **Needs you** lists only things that apply, each opening its screen: **Name N people**, **N likely
   matches to confirm**, **N faces aren't grouped yet**, **N possible duplicates** (only after a duplicate
   check on People), or **Look for duplicates** (opens People). If none apply it says "You're all caught up ✓".
   The likely-matches row can appear a moment after the others.
5. **Favourites:** open a person → **☆ Add to favourites**. Go back to Home: they're in the Favourites row
   with a ★. On **People** they have a ★ badge and sort first. Use **⋯ → Add to / Remove from favourites**
   on a People card. Remove them and check they leave Home. Tap **＋ Add** on Home to pick someone.
6. **Edge cases:** a favourite you Remove (trash) or Stop tracking disappears from Home; restoring them brings
   the star back. With no favourites you see the hint "Star the people you care about…".
7. **Most photographed** shows the top four people with bars; tapping opens the person.
8. **Recent photos** scrolls sideways; tapping opens the photo in Tag faces. **See all photos** opens Photos.
9. **Library health** shows the named share and storage used.
10. **Empty library** (fresh install or after Delete face data): the "Nothing here yet" card with **Open Scan**.
11. **Leave Home mid-load** (switch tabs quickly): nothing lags; returning reloads.
12. **Wide screen:** numbers in one row of four; Needs you on the left, Favourites and Most photographed on the
    right. **Phone:** one column, numbers two-by-two.
13. **Upgrade:** install over an older build; people and names are intact and nobody is a favourite yet.
