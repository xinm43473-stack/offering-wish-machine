# 🛐 Offering Wish Machine

> A tiny Windows desktop widget: pick a deity, lay out the offerings, hit "Offer".
>
> Some features always break, and gacha rates always feel rigged — so bow first.

<p align="center">
  <img src="./images/ico.png" alt="Offering Wish Machine icon" width="160">
</p>

**English** | [简体中文](./README.md)

## ✨ Features

- **Deities**: each one owns a folder with its image (animated GIF supported), a title, a wish, the layout of its three offering slots and several texts popped at random when offering
- **Offerings**: images (animated GIF supported) are the assets, right-click to rename; drop a file, folder, program or shortcut on a slot to create an offering right there
- **Offering / Auto offering**: click manually, or turn on "Auto offering" to loop at the current speed; 1–50×
- **Popping texts**: auto offering above 5× may pop several texts per offering (manual offerings always pop one, at most 8), composited into a single layered window
- **Title & wish**: loaded per deity and written back to that deity's folder as you type
- **Editing popping texts**: right-click the avatar for a built-in editor, no need to dig through folders
- **Bilingual UI**: follows the system language (English for English systems, Chinese otherwise), switchable from the gear menu
- **New / delete / rename**: deities and offerings can be added, removed and renamed from the side panel, with a confirmation before deleting
- **Background**: right-click the background around the deity to pick a file in `Assets/background`, or add another one
- **UI settings**: the gear menu collapses either panel, makes list backgrounds transparent, changes the hotkey and jumps to the speed slider
- **Animated GIFs**: the background, deity avatars and all three offering slots can play multi-frame GIFs in a loop
- **Auto cutout**: right-click a deity avatar or an offering slot to remove a plain white or black background and get a transparent PNG; the original is backed up to `Assets/cutout_backups/`
- **Starter assets**: the current assets are embedded in the exe and laid out into `Assets/` on first run; deleted assets do not come back by themselves
- **Log**: `Assets/logs/incense.log` records every offering plus session start/end, rotated to `incense.1.log` past 512 KB
- **Drag & drop**: drop a file, folder, program or shortcut to create a deity, see below

<p align="center">
  <img src="./images/2d8ccdfcf908ea3186b1ca28c0f024ad.png" alt="Main window" width="70%">
</p>
<p align="center">
  <img src="./images/bf61e7b6-3dca-4baa-ae22-c1c39a620a15.png" alt="Offering view" width="70%">
</p>

## 🖱️ Drag to create a deity

Drop a file, a folder or a shortcut onto the avatar in the middle and it becomes a deity that looks exactly like it does in Explorer; the name defaults to the file name:

- **Image files**: copied as-is, no preset icon
- **Programs / shortcuts**: use the icon Explorer shows; a shortcut uses its own icon first (an Edge web-app shortcut shows the site icon instead of the Edge icon)
- **Folders**: use Explorer's thumbnail; when the system has not cached one yet, the first 4 images inside are tiled into one (1 fills / 2 side by side / 3 left big + two right / 4 in a 2×2 grid)
- **Default popping text**: always "This time for sure" (only for drag & drop; the "New deity" button keeps the regular defaults)
- **Right-click the avatar**: "Edit popping texts…" opens a built-in editor, "Open deity folder" hands it to Explorer, or "Auto cutout (remove white/black background)" makes the background transparent
- **No duplicates**: an existing deity with the same name is only selected, never overwritten and never renamed to "name (2)"

Dropping onto an offering slot or the offering list creates an offering instead, see the next section.

<p align="center">
  <img src="./images/drag-drop-folder.png" alt="Dropping the deepsleep folder onto the avatar to create a deity" width="49%">
  <img src="./images/drag-drop-shortcut.png" alt="Dropping a Visual Studio Code shortcut onto the avatar to create a deity" width="49%">
</p>
<p align="center">
  <img src="./images/drag-drop-popping-text.png" alt="The default popping text showing after an offering" width="70%">
</p>

## 🧺 Drag to create an offering

Drop a file, folder, program or shortcut onto:

- **one of the three offering slots**: an offering is created and placed on that slot right away
- **the offering list**: an offering is created and selected, without taking a slot

The rules match dragging a deity: images are copied as-is, everything else takes the real Explorer icon; an offering with the same name is only selected, never overwritten or renamed to "(2)".

Each deity remembers what sits on each of its three slots (kept in its own `<name>.offerings`), restored when you switch back.

## 🙏 Offering and auto offering

Once a deity and its offerings are picked:

- Click **"Offer"** for a single offering
- Turn on **"Auto offering"** to loop at the current speed
- Drag the speed slider anywhere between **1× and 50×**; the current speed is shown right next to it
- `F10` toggles auto offering by default and can be changed in the gear menu

Not every offering pops just one text:

- a manual offering always pops exactly one
- auto offering only pops several above 5×, more likely the faster it runs, up to 8 at a time
- both the on-screen text count and the catch-up work after a stall are capped, so a hitch never snowballs

The default popping text is:

> **This time for sure**

Right-click the avatar and pick "Edit popping texts…" to change it, see the next section.

<p align="center">
  <img src="./images/preview-offering.jpg" alt="Three offering slots, the offering speed slider, and the Auto offering and Offer buttons" width="90%">
</p>

## 🎞️ Animated GIFs

The background, deity avatars and all three offering slots support GIFs. Multi-frame GIFs loop automatically using the frame delays stored in the file; single-frame GIFs are shown like ordinary static images.

- **Drag & drop**: drop a `.gif` onto the avatar or an offering slot to create the deity/offering and start playing it right away
- **Background gallery**: right-click the background → "Add background image…" and pick a GIF to add it to the gallery and apply it immediately
- **Fault tolerance**: a damaged or truncated GIF never crashes the app; it falls back to a static image or shows a failure message
- **Interaction with cutout**: auto cutout only handles static images; multi-frame GIFs (even when renamed to `.png`/`.jpg`) are rejected with a clear message and the original file is left untouched

## 🪄 Auto cutout

Right-click a deity avatar or one of the offering slots and choose **"Auto cutout (remove white/black background)"** to turn a plain white or black background into transparency.

- **Scope**: only backgrounds that are plain white or plain black and connected to the image edge are removed; already transparent images, solid-color images, colorful or busy backgrounds are left unchanged with an explanation
- **Subject protection**: only background connected to the edge is removed, so same-colored areas inside the subject are kept; up to two rings of neutral-gray anti-aliasing pixels next to the background are feathered to translucent
- **Output and backup**: the result is saved as a transparent PNG with the same base name (a `.jpg`/`.jpeg`/`.bmp` source also becomes a same-named `.png`). The original is first moved to `Assets/cutout_backups/` with a name like `yyyyMMdd-HHmmss_<random>_<original file name>`; look there if you need it back
- **Name conflicts**: if the target `.png` already exists (as a file or a folder), or a non-PNG source has a same-named `.png` next to it, the operation refuses to overwrite anything and leaves the image unchanged
- **Limits**: up to 16 megapixels; animated GIFs are not supported yet (multi-frame GIFs are detected and rejected even if renamed to `.png`/`.jpg`)
- **Failure safety**: if detection, encoding or saving fails, the original stays unchanged; in the rare case a rollback fails, the message tells you where the backup is. Operations are logged to `Assets/logs/incense.log`

## ✍️ Editing popping texts

The text that pops out when you offer is stored per deity: each `*.txt` under `Assets/Deities/<name>/` is one candidate, and one is picked at random per offering.

Right-clicking the deity avatar gives you three entries:

- **Edit popping texts…**: opens the built-in editor. The left side lists every `.txt` of this deity, the right side edits the selected file; you can create, delete and save, and closing the window still writes unsaved edits back.
- **Open deity folder**: hands the folder to Explorer if you would rather use Notepad.
- **Auto cutout (remove white/black background)**: makes the avatar background transparent; see "Auto cutout" above.

A few rules:

- **Empty file**: that candidate pops nothing
- **No txt at all**: falls back to the default text "Merit +1"
- **Takes effect within 300 ms**: text contents are cached for 300 ms, so every offering does not hit the disk
- **Deities created by drag & drop**: come with one candidate, "This time for sure"

<p align="center">
  <img src="./images/screenshots/deity-menu.png" alt="Right-click the avatar: Edit popping texts… / Open deity folder" width="49%">
  <img src="./images/screenshots/popping-text-editor.png" alt="The built-in popping-text editor" width="49%">
</p>
<p align="center">
  <img src="./images/screenshots/offering-text.png" alt="A custom popping text after an offering" width="70%">
</p>

## ⚙️ Settings and UI

The gear button opens:

| Menu entry | What it does |
| --- | --- |
| Collapse left panel | hides the deity list; below 560 px wide both panels hide on their own anyway |
| Collapse right panel | hides the offering list |
| Transparent list background | lists stop painting a solid color and show the background image through |
| Speed | shows the current speed (x1 in the example) |
| Offering hotkey: F10 | press `F1`–`F24` (or `Pause` / `Scroll` / `PrintScreen` / `Insert`) in the dialog to change it; typing keys such as letters, digits, `Esc` and `Enter` are rejected; `F10` by default |
| Language | Follow system / 中文 / English |

<p align="center">
  <img src="./images/screenshots/settings-menu.png" alt="The gear menu: collapse panels, transparent lists, speed, hotkey, language" width="70%">
</p>

Outside the gear menu:

- **Right-click the background**: add a background image (copied into the gallery and applied at once), or pick one from the gallery. The gallery only grows, duplicates get a `(2)` suffix, nothing is ever overwritten
- **Right-click the deity list**: rename, which renames the folder along with its image, title, wish, slots and texts
- **Right-click the offering list**: rename the offering image

<p align="center">
  <img src="./images/screenshots/background-menu.png" alt="Right-click the background: add a background image… or pick one from the gallery" width="70%">
</p>

Settings live in `Assets/ui.ini` as `speed` / `hotkey` / `language` / `background`; collapsing panels and transparent lists are not persisted and reset on restart.

## 🧩 Asset layout

```
Assets/
  Deities/<name>/          # deity: <name>.png, <name>.meta (title), <name>.wish, <name>.offerings (slot layout), 1.txt/2.txt… (popping texts)
  Offerings/               # offering images, file name = offering name
  background/              # background gallery, switchable by right-clicking the background
  cutout_backups/          # original images backed up before auto cutout (written by the app, never loaded as assets)
  logs/incense.log         # offering log
  ui.ini                   # UI settings (speed / hotkey / language / background)
```

- `Deities/<name>/`: the deity itself — image, title, wish, slot layout and popping texts all live here
- `Offerings/`: offering images; the file name is the displayed name
- `background/`: the background gallery, which only grows — the program never deletes an image from it
- `cutout_backups/`: originals backed up before auto cutout, named with a timestamp and a random suffix; not loaded as assets — look here to recover an original
- `1.txt`, `2.txt`…: this deity's popping-text candidates, one is picked at random per offering
- `ui.ini`: four settings — speed, hotkey, language and current background

With no txt at all in `Deities/<name>/` the default "Merit +1" is used; an empty txt only silences the offering that happens to pick it.

## 🚀 Run

Double-click `上贡许愿机.exe`. On first launch it creates `Assets/` next to the exe and lays out the starter assets.

The gear button lets you set:

- Collapse the left / right panel
- Transparent list background
- Offering speed (jumps to the speed slider)
- Offering hotkey (`F10` by default)
- UI language (follow system / 中文 / English)

See "Settings and UI" above for the full menu.

## 🧪 Verify

```powershell
.\verify.ps1
```

Runs in turn, six stages:

- the UI regression
- the feature regression: speed, popping texts, hotkeys, settings persistence, switching deities, background gallery, layout, drag & drop
- the language regression: bilingual UI, system language detection, language persistence
- the GIF regression: multi-frame playback, single-frame and damaged-file fallbacks, background/avatar/offering-slot loading, GIF drag & drop
- the auto-cutout regression: white/black background detection, edge feathering, avatar and offering-slot replacement, original backup, failure safety
- the review-fix regression: startup failure message, keeping edits when saving fails, slot migration, typing after Esc, timer overflow, cutout edge cases

Every stage prints `RESULT_OK` on success.

## 🆕 Changelog

### v1.3.0

- New: the background, deity avatars and all three offering slots support animated GIFs
- New: right-click a deity avatar or an offering slot for auto cutout (remove white/black background); the result is saved as a transparent PNG and the original is backed up automatically
- Fixed: an unwritable program folder now shows a startup failure message instead of crashing silently; a failed save in the popping-text editor no longer overwrites the editor with stale text; renaming an offering now migrates every deity's slot memory; editing can continue after Esc; extreme GIF timer values no longer stall the animation; a missing offering image clears stale slot pictures; auto cutout now handles same-named folders, multi-frame GIFs disguised as PNG, and same-named offerings with several extensions
- Tests: added GIF, auto-cutout and review-fix regressions; `verify.ps1` now has six stages

## 🔧 Tech

C# / .NET Framework 4.x / WinForms, compiled directly with `csc`; the whole UI lives in a single `Form1.cs`.

## 📌 What this is

A personal, entertainment-only project.

It will not fix a single bug, and it will not change any game's odds.

It is just what you do when a feature starts misbehaving again, or the rates look a little too suspicious:

**Bow first.**

> **This time for sure.**

## ⚠️ Disclaimer

- Images, texts and other assets in this project come from the internet or the author's own use, and are provided for personal learning and exchange only. All rights belong to their original owners.
- If any material infringes your rights, please reach me via [GitHub Issues](https://github.com/xinm43473-stack/offering-wish-machine/issues). It will be removed promptly after verification.
- This project is provided "as is", without warranty of any kind, and the user bears any consequences of using this software.
