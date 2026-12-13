# Colour palettes

The colours of the web pages can be changed. Each set of colours is a *palette*. The sign-in page always
keeps its built-in colours.

## In Settings

**Settings → Colours.**

**The list on the left** holds the palettes: **Default** first, then the palettes that come with the application,
then your own, each in alphabetical order. The one in use is marked *(in use)*; palettes that come with the
application are marked *(built-in)*, and *(changed)* when you have changed one. Clicking a palette selects it
**for editing**: it does not change which one is in use. While the Colours tab is open, Settings and the page
behind it show the selected palette, including your unsaved changes. Leaving the tab or closing Settings shows
the palette in use again.

| Button | What it does |
|---|---|
| **Use** | makes the selected palette the one in use |
| **Copy** | asks for a name, makes a copy and selects it (without using it) |
| **Rename**, **Delete** | for your own palettes; deleting the one in use puts **Default** in use. Built-in palettes cannot be renamed or deleted: **Copy** one to get your own variant |
| **Reset to built-in** | for a built-in palette you have changed: undoes every change you made to it |

**The colours.** The waterfall is shown as one bar from quiet to strong, with its five steps under it. **Show
group** picks which other colours you see. For each colour, click its square for a picker, or type **R G B** (0 to
255). An **A** box (opacity, 0 to 1) appears only for colours that are see-through.

**Save** writes the selected palette; **Undo changes** returns it to what was last saved. A value that is out of
range gets a red box and a reason, and Save is switched off until it is corrected. If you try to leave with
unsaved changes you are asked **Save, Discard or Cancel**. A warning appears when text may be hard to read; it
does not stop you from saving.

**Several screens.** When you use, save, rename or delete the palette in use on one screen, every other open
page follows at once, without a reload. If the Colours tab has unsaved changes when this happens, your
changes are kept and so is the preview; the list is brought up to date. If the palette you are editing
was itself changed, renamed or deleted on another screen, the tab says **This palette was changed on another
screen.** **Load theirs** drops your changes; **Keep mine** keeps them, and Save then overwrites the file (or
creates the palette again under the name the tab shows).

## Palettes that come with the application

Besides **Default**, the application ships a few palettes (currently Crimson red, Navy blue, Neon and Pastel).
They behave like **Default**: you can edit and use them, and **Reset to built-in** undoes your changes. Your
changes are kept in your own `palettes` folder as `<name>.json`, holding only what differs from the shipped
palette; a save that leaves no difference removes that file. Their names are taken: you cannot Copy or Rename
a palette to one of them.

A file in your `palettes` folder with the name of a shipped palette (for example one you made yourself before it
shipped) is read as that palette's changes. It is not a second palette. If its colours are the shipped ones, the
palette shows no *(changed)* mark. Nothing in your folder is renamed or rewritten when the application is
upgraded. A shipped palette is a file in the application's own `web/palettes` folder; the list is whatever is
in it.

## If a page cannot be read any more

Add `?palette=default` to the end of its address, for example `http://127.0.0.1:8080/?palette=default`.
The page then shows the built-in colours, and so does Settings opened from it. Such a page ignores palette
changes made elsewhere. Choose or fix a palette there.

## The files

Palettes are not in the configuration file. They are in a folder `palettes` next to it:

| File | What it is |
|---|---|
| `<name>.json` | one palette |
| `Default.json`, `Navy blue.json`, … | your changes to a built-in palette, if any (only what differs) |
| `active.json` | which palette is used: `{ "name": "Night" }` |

You can edit, copy, rename or delete these files by hand; the change shows within about 10 seconds on every
open page (each page asks the daemon again every 10 seconds, and when you come back to it), without a reload.

```json
{
  "name": "Night",
  "tokens": { "--color-bg": "#000000", "--color-text": "#d0d0d0" },
  "waterfall": ["#000000", "#00461e", "#009646", "#50e650", "#e6ffe6"]
}
```

- A colour left out is the built-in one. In `waterfall`, `null` means the same for that step.
- A colour is written as `#rgb`, `#rrggbb`, `#rrggbbaa` or `rgba(r, g, b, a)`. Anything else is ignored, and
  the daemon logs a warning naming the file and the setting.
- `--color-tx-idle-text` (the greyed message lines in the transmit panel, when transmitting is off) is, unless a
  palette sets it, the text colour at 40 % opacity, so it follows each palette's text colour. Settings shows
  that computed colour in its R G B A boxes; it is stored only when you change it.
- A file that is not valid JSON is listed as invalid and not used. The daemon never rewrites it.
- A name is 1 to 40 letters, digits, spaces, `_` or `-`. `active`, `Default` and the Windows device names
  (`CON`, `NUL`, `COM1` and so on) cannot be used.
