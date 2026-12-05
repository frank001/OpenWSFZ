# Colour palettes

The colours of the web pages can be changed. Each set of colours is a *palette*. The sign-in page always
keeps its built-in colours.

## In Settings

**Settings → Colours.** Choosing a palette applies it at once. Colours you change show at once, on Settings
and on the page behind it, and are kept with **Save**. Closing Settings without saving puts the saved
colours back.

- **Default** is the built-in palette. You can change it; **Reset to built-in** undoes every change.
- **Copy** makes a palette of your own, which you can **Rename** or **Delete**.
- A warning appears when text may be hard to read. It does not stop you from saving.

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
