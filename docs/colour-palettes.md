# Colour palettes

The colours of the web pages can be changed. Each set of colours is a *palette*. The sign-in page always
keeps its built-in colours.

## In Settings

**Settings → Colours.**

**The list on the left** holds your palettes; the one in use is marked *(in use)*. Clicking a palette selects it
**for editing**: it does not change which one is in use. While the Colours tab is open, Settings and the page
behind it show the selected palette, including your unsaved changes. Leaving the tab or closing Settings shows
the palette in use again.

| Button | What it does |
|---|---|
| **Use** | makes the selected palette the one in use |
| **Copy** | asks for a name, makes a copy and selects it (without using it) |
| **Rename**, **Delete** | for your own palettes; deleting the one in use puts **Default** in use |
| **Reset to built-in** | for **Default** only: undoes every change you made to it |

**The colours.** The waterfall is shown as one bar from quiet to strong, with its five steps under it. **Show
group** picks which other colours you see. For each colour, click its square for a picker, or type **R G B** (0 to
255). An **A** box (opacity, 0 to 1) appears only for colours that are see-through.

**Save** writes the selected palette; **Undo changes** returns it to what was last saved. A value that is out of
range gets a red box and a reason, and Save is switched off until it is corrected. If you try to leave with
unsaved changes you are asked **Save, Discard or Cancel**. A warning appears when text may be hard to read; it
does not stop you from saving.

## If a page cannot be read any more

Add `?palette=default` to the end of its address, for example `http://127.0.0.1:8080/?palette=default`.
The page then shows the built-in colours, and so does Settings opened from it. Choose or fix a palette there.

## The files

Palettes are not in the configuration file. They are in a folder `palettes` next to it:

| File | What it is |
|---|---|
| `<name>.json` | one palette |
| `Default.json` | your changes to the built-in palette, if any |
| `active.json` | which palette is used: `{ "name": "Night" }` |

You can edit, copy, rename or delete these files by hand; the change shows at the next page load.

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
- A file that is not valid JSON is listed as invalid and not used. The daemon never rewrites it.
- A name is 1 to 40 letters, digits, spaces, `_` or `-`. `active`, `Default` and the Windows device names
  (`CON`, `NUL`, `COM1` and so on) cannot be used.
