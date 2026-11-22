# Changelog

What is new in WFastPic, version by version. The newest is on top. ([Italiano](CHANGELOG.md))
Technical details (bug causes, files touched) are in [`doc/correzioni-e-novita.md`](doc/correzioni-e-novita.md) (in Italian).
The app interface is in Italian: names of buttons and menus below are given as they appear in the app.

## Unreleased

### New
- **Faces in the details panel even with recognition off**: in the viewer, faces already in the catalogue (for example
  imported from Picasa) show with their name and state (suggested or confirmed) even when people recognition is off,
  read-only. If there are none, the message tells you to turn recognition on instead of "not analysed yet".
- **Right-click on the photo in the viewer**: menu with Copy image, Copy path, Rotate left/right, Flip, Undo edits,
  Save a copy with the edits, Show in File Explorer, Open with the default program. It does not appear while
  cropping or straightening; pan and zoom are unchanged. Right-click on the grid also finds the photo by walking up
  to its cell when the click lands outside its content.
- **Analyses follow your eyes**: the photo you are looking at (open in the viewer or selected in the grid) is analysed
  right away (fingerprint, faces or people, quality and automatic ☆ rating) in an express lane that does not wait for the
  background loops; if you change photo, the new one jumps ahead and work on the old one stops. Then come the photos
  visible in the grid (settled 300 ms after the last scroll) and finally the rest, as before. Faces and rating show up in
  the viewer as soon as they are ready. Analyses stay resumable with no duplicate work. Duplicate comparison stays
  global (it needs the whole folder); only fingerprints follow the priority.
- **Actions on the open photo**: in the viewer the **Copia** (Copy) button (or **Ctrl+C**) puts the photo on the
  clipboard with your edits applied (crop, straightening, rotate/flip, adjustments) and the file too, so it pastes
  into an image app as well as into File Explorer or a chat. With no edits it copies the original, not the
  thumbnail; above 4096 px on the long side it is scaled down (the notice says so). The **Azioni** (Actions) menu
  adds Copy path, Show in File Explorer, Open with the default program and Save a copy with the edits (full size).
  A notice at the bottom confirms the action or explains the error. The original file is never touched.
- **Huge folders open piece by piece**: with tens of thousands of photos the window no longer freezes. A folder that is
  already catalogued appears at once from the catalogue; re-reading it from disk happens in the background, in blocks of
  300 («Lettura cartella…» bar at the bottom), and new photos are added as they are found (vanished ones are removed at
  the end). A never-opened folder fills in blocks while it is read. Thumbnails load only for the visible cells and at
  most 2,500 stay in memory (the rest come back from disk when needed): memory no longer grows with the folder. Changing
  the filter is a single operation on the grid, paired videos are looked up in batches, and near-duplicate detection no
  longer compares every photo with all the others. Opening another folder stops the reading at once. Faces, quality and
  duplicates start when reading is done, one photo at a time, and resume where they left off.
- **Parent folders**: reading now includes subfolders (skipping hidden, system, `Scarti` and `Export`), so you can
  catalogue a whole collection such as `E:\Fotocamera`. The first time you open it, work already done in the
  subfolders (selections, ratings, edits, positions, people, measurements) is carried into the parent, once and
  without overwriting what you already touched there; the subfolders' data is not modified.
- **Reload** («Ricarica») in a folder's menu: rereads it from disk.
- **People in groups** (Me, Family, Friends, Acquaintances, Other people, Unknown people) and a **nickname** for each person
  (in the name dialog). A person's or group's picture is now the sharpest face, not the first one; in the «Chi è?» (Who is it?) dialog you
  can browse the group's faces with arrows before naming.
- **Right-click menu on grid photos**: open, select, reject, «Seleziona tutte» (Select all), «Inverti selezione»
  (Invert selection), show in File Explorer and, on a selected photo, **«Salva selezione…» (Save selection…)**: the
  selected photos are saved under a name, to find them again or prepare a package to share. Select all and Invert
  warn that your selection will be lost and offer to save it first. A folder's saved selections appear in the
  filter menu under «Selezioni salvate» (Saved selections): picking one shows only those photos.
- **Faces to confirm**: «Conferma volti…» (Confirm faces…) in a person's menu, with thumbnails of the suggested faces
  to check one by one (next to «Conferma tutte le proposte»).
- **Where the face is**: in the details column, hovering a face draws a circle on the photo.
- **Rotate and flip**: there is now a vertical flip too (besides the horizontal one), and the 90° rotate buttons are also
  in the crop and straighten panel (they apply the crop in progress first).
- **Export**: the progress bar is below the buttons and always visible (it used to sit at the bottom of the options and
  only showed when scrolling).
- **Activity log** (`attivita.db`): what the app did (names, merges, imports, exports, errors), to understand later what
  happened. An error in a People menu action now shows in the status bar.
- **MCP server** (`src/WFastPic.Mcp`): an assistant can search by folder, people, dates and place, save named
  selections and prepare folders or zips of copies to share. Read-only on your photos.
- **Naming faces from the assistant** (MCP server): face analysis of a folder or of the whole archive without opening
  the app (in the background, in batches, resumable, also from a terminal with `WFastPic.Mcp.exe analizza <folder>`),
  groups of unnamed faces most frequent first with period and folders, faces shown as small images, a name for a group
  or for single faces (also merging them into a known person), confirming suggestions, faces to ignore, undo, and who
  was there on a given day. After each name, recognition suggests that person in every catalogued folder. The server
  now writes to the `.wfastpic` catalogues and to `persone.db`; original photos stay untouched. It must be registered
  with the new path (`bin\Debug\net10.0-windows10.0.22621.0\WFastPic.Mcp.dll`).
- **Names from Picasa**: «Import names from Picasa» in the People section (and the `importa_picasa` MCP tool) takes the
  faces you named in Picasa (`Picasa.ini` files) and gives those names to the faces WFastPic found in the same photos, as
  confirmed; recognition then suggests those people in the rest of your photos. Faces already confirmed as someone else
  do not change, names that are an email address are skipped, and it can be undone right after.

### Fixes
- **Duplicates with parent folders**: a photo is no longer a duplicate of itself when both a folder and one of its
  subfolders are known (before, «Scarta le copie» could offer to reject the only original). Copies you selected are
  never rejected, and the list is recomputed after you confirm.
- **Unreadable subfolders** (permissions, network): their photos no longer vanish from the library together with
  selections and edits; files disappearing while reading, links to parent folders and folders renamed by changing
  only letter case are handled too.
- **Recycle Bin**: on USB sticks, SD cards and network drives (which have no Recycle Bin) the app no longer deletes
  forever: it asks you to use «Sposta in Scarti/». Read-only photos can be moved.
- **Export**: never replaces files that may be originals (photo subfolders, other catalogued folders); a new export
  folder is marked and does not come back into the library as duplicates; stable names when exporting again; GPS
  coordinates always valid.
- **Map**: changing folder during «Riscansiona GPS» no longer puts positions on the wrong photos.
- **People**: an automatic suggestion no longer overwrites a name you just gave; «Elimina la persona…» is back in
  the menu; photo counts no longer add up a parent folder and its subfolders twice.
- **Viewer**: Space while cropping with a filter applies the crop instead of losing it; after Esc from cropping the
  latest edit is shown; more precise undo with sliders; no wrong thumbnail when scrolling fast; less memory while
  the viewer is closed.
- **Rotated JPEG thumbnails** (Android phones, cameras) upright in the grid.
- **MCP server**: the parent folder always wins over subfolders; searching a subfolder of a parent folder finds its
  photos; packages copy only catalogued photos, never land inside photo folders and are never left half-done; video
  names are always distinct.
- **Saved selections**: a damaged file is no longer overwritten (a `.bak` copy is kept), and the app and the MCP
  server no longer lose each other's saves.
- Background errors after changing folder no longer show the error window.

### Other
- The export option is now called «Sovrascrivi i file già esportati con lo stesso nome» (Overwrite already exported files with the same name).

## [1.1.0] — 2026-10-14

Duplicate search like in Picasa, also across folders, and a clear note on what stays on your PC.

### New
- **Duplicates, like Picasa's "Show duplicate files"**: new «Doppioni» filter (also with Tab) with the
  photos that are in the folder more than once, split into groups, also with copies in the other folders you
  have already opened ("anche in «Puglia»": those folders are only read, never touched). It finds identical
  files and also the same photo saved again smaller or recompressed (WhatsApp copy, exported photo); two
  different shots of a burst are not duplicates. In each group the copy to keep has a green tick: the one
  you chose, otherwise the largest original with the shooting date. "Scarta le copie" (with confirmation) or
  `Shift+Space` on the copy to keep mark the others as rejects: nothing is deleted without going through
  «Gestisci scarti».
- **Privacy note** ([PRIVACY.en.md](PRIVACY.en.md)): what stays on your PC, what leaves it, to whom, when and
  how to turn it off. Also opens from About → "Privacy".
- **GitHub issue forms**: "Bug report" and "Feature request", in Italian and English, reminding not to
  attach personal photos, paths or people's names.

### Other
- The installer is built by GitHub directly from the published sources, and every change is compiled and
  tested automatically.

## [1.0.0] — 2026-10-10

First stable version: automatic photo rating, reject suggestions, most important people, error
reports without personal data, an installer and a new version notice.

### New
- **Automatic photo rating, all on your PC**: after thumbnails and faces, WFastPic measures every photo
  (sharpness, faces included, camera shake, exposure) and gives it 1 to 5 stars. They are **hollow
  purple stars at the bottom right**, clearly different from yours (filled yellow, on the left), which
  are never touched. The reason is in the thumbnail tooltip and in the viewer details: "sharp", "shaken
  or blurry", "the sharpest of the burst", "you are in it"…
- **"To reject?"**, a new filter (also with Tab): shaken, blurry, almost black or almost all white
  photos. Reject them one by one with Delete or all together with "Reject all" (with confirmation);
  nothing is rejected on its own and rejecting stays reversible.
- **Who matters most**: in the People menu, "Favourite" (star) and "Who is it" (It's me, Family, Friend,
  Acquaintance). Sharp photos with you in them get 5 stars and are marked in the grid; then come
  favourites and family, friends, people with just a name. You and your favourites are at the top.
- **Viewer, details column**: a "Rating" section (yours and the automatic one, with the reasons) and a
  **"Faces"** section as in Picasa: the people in the photo with their name ("?" if only suggested);
  click a face to say who it is, confirm or correct it.
- **"Report the problem"** in the unexpected error dialog: opens GitHub in the browser with the report
  already written, which you check and send yourself. Photo paths and names, user name and PC name are
  removed from the text shown, copied or sent; the full report stays only on your PC.
- **Installer**: besides the portable zip, every release has a setup (`WFastPic-<version>-win-x64-setup.exe`).
  It needs no administrator rights, puts WFastPic in the Start menu (and on the desktop if you want),
  updates by installing the new version over it and uninstalls from "Installed apps", keeping photos,
  sidecars and settings.
- **New version notice**: when GitHub has a newer release, a small "New version X available" appears at
  the bottom right and opens the download page. Nothing is downloaded on its own and no data is sent;
  turn it off from About.

## [0.9.2] — 2026-10-10

### New
- **App in Italian and English**: the whole interface (menus, dialogs, messages, maps, dates) has an
  English version. At startup it follows the Windows language; change it from "About" (bottom right →
  Language: Automatic / Italiano / English), applied at the next start. Place names on the map follow the
  language (names already saved stay in Italian; in English they are requested again).
- **New icon**: the sun is now a lens-sun, with a ring, an aperture and rays like the blades of a lens.
- README with the usual GitHub badges; the project presents itself as a tribute to Picasa (not affiliated
  with Google).

### Fixed
- **The release zip did not start**: `dotnet publish` did not copy the compiled XAML files (`*.xbf` and
  `WFastPic.App.pri`) and the app closed right after launching. The project now includes them in the
  package. (Release 0.9.1 had the same defect and has been replaced by this one.)

## [0.9.1] — 2026-10-10

### New
- **Faster export**: photos are processed 4 at a time (3 at original size) instead of one by one: about
  twice as fast at 2048 px and up to 3 times as fast at original size.
- **Estimated time in export**: "N of M · about X remaining", and how long it took when finished.
- **People, "Same person as…" ("È la stessa persona di…")** with faces: a large round avatar, name and
  photo count for each person, instead of a text-only menu. After merging, the list and the photos below
  update: if you were looking at that group, you see the person who remains with all their photos.
- **Crop and straighten together**, like Picasa: while cropping, the straighten slider sits under the
  photo (wider and more precise, with marks every 5° and a "0°" button to clear it).
- **Landscape/portrait crop**: the crop box can be flipped (4:3 ↔ 3:4, 16:9 ↔ 9:16) with the button next
  to "Proporzioni" (Ratios) or with the `O` key.
- **About WFastPic** (bottom right): version, license, links to the project and the changelog, credits,
  the app data folder.
- MIT license included in the repository.

### Fixed
- **Stretched portrait photos**: photos with a 90° EXIF orientation (typical of phones, in JPEG) appeared
  stretched wide in the viewer, in the editor and in export. They now keep the right proportions.
- People: face analysis worked on those same stretched images; for more faithful recognition on such
  photos, use "Rianalizza le persone" (Re-analyze people).

## [0.9] — 2026-10-10

### New

**Editor (viewer)**
- **Rotate 90° and flip**: ↺ ↻ and Specchia (Flip) buttons in the basic corrections, `R` / `Shift+R`
  keys. A photo that is already cropped keeps the same crop, just rotated. It also applies to export, and
  thumbnails in the grid and filmstrip rotate immediately. Like every edit, the original is never touched.
- **Three columns**: edits on the left, photo details on the right, both collapsible from the "Modifiche"
  and "Dettagli" buttons at the top. The app remembers how you leave them.
- **Photo details**: weekday, date and time shot, name, file size and format, position in the burst,
  place with mini-map and shooting data.
- **Photos from the same burst** shown small next to the photo: above it if landscape, beside it if
  portrait. One click opens that photo, so you pick the best one on the fly.
- **Faster browsing**: while a photo loads you immediately see its enlarged thumbnail; the next 5 photos in
  the direction you are browsing are prepared in advance.
- New look: "← Grid · name · N of M" bar, card-style panel with segmented tabs and buttons with icon and
  shortcut, filmstrip centered under the photo, solid background.

**Main window**
- New Windows 11 look: integrated title bar, dark theme, grid on a darker background with rounded thumbnails.
- The toolbar no longer overflows the window: when narrow, By day / Map / Rejects show only their icon.
  "Esporta" (Export) is the highlighted action.
- Welcome screen with "Apri una cartella…" (Open a folder…); clear messages if the folder has no photos or
  if the filter finds nothing.
- Counts (photos, selected, rejects) in the bottom bar; all shortcuts in a "Scorciatoie" (Shortcuts) panel.
- **Resumes where you left off**: on restart you go back to the last photo you looked at, in the viewer if
  it was open.

**People**
- Picasa-style people recognition (optional, asked on first use, entirely on your PC): groups of similar
  faces, names valid across all folders, automatic suggestions, filter by person.
- People list in the side panel, alphabetical, with the photo count in other folders too. Rename,
  "Same person as…" (with Undo), change picture, delete.

**Other**
- "Original" ratio (the photo's own) among the crops.
- Folder panel hidden while using the editor, restored on exit.

### Fixed
- The "Lettura foto…" (Reading photos…) box could stay over the grid forever if reading the folder ended
  just as it was about to appear.
- While browsing, a photo already being prepared in advance was decoded a second time.
- Names given to people during analysis were not applied to the photos analyzed afterwards.
- `OverflowException` crash while reading a folder.

## [0.8] — 2026-10-10

### New
- **Picasa-style folder panel**, fixed next to the grid: folders split by year shot, with photo count and
  period; "Open in File Explorer" / "Remove from list"; "Browse PC" to open new ones.
- **Faces**: background search once the grid is ready, "With faces" filter; suggested crops never cut faces.
- **Location correction on a large map** in place of the photo (map or satellite, down to street level zoom).
- While cropping, the composition grid follows the crop box.
- Edit symbols (crop, straighten, color) on thumbnails, updated live.
- Version shown in the window title.

## Before 0.8

The first, unnumbered versions built the foundations of the app:
- fast reading of HEIC folders with a sidecar per folder (original photos are never written);
- grid with keyboard selection, stars, safe rejects (Recycle Bin or `Scarti/` folder, paired video always
  together with the photo), bursts and "keep this one, reject the others";
- viewer with filmstrip, zoom and Picasa-style editor: crop, straighten, I'm Feeling Lucky, adjustments, undo;
- suggested crops, full screen (F11), grid split by day;
- places with names from OpenStreetMap, photo map, shooting data (including DJI drones);
- Picasa-style JPEG export with resizing, watermark, tags and metadata (date, GPS).
