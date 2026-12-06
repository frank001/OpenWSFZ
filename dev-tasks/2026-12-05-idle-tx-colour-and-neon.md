# Developer task: the idle TX lines get a colour of their own; Neon ships; Pastel updated

**From:** QA, 2026-12-05. **Authorised by:** the Captain ("yes, do those things. create a Neon palette.").

## 1. Idle TX message lines follow the palette

`web/css/app.css` `.tx-msg-muted .tx-msg-text { opacity: 0.4; }` is a fixed transparency, so a light palette cannot
make those lines readable. Replace it with a colour token `--color-tx-idle-text` (group "Transmit", a short label).

**The default is derived, not fixed** (Architect's objection, accepted):
`color-mix(in srgb, var(--color-text) 40%, transparent)`, so it follows each palette's text colour unless the palette
sets the token. Default looks as it does today, the muted-and-active line included (say how you handled that one).

**A trap in that:** `color-mix(...)` is not one of the accepted palette value forms (E1). So the store, the API and the
editor must not treat the derived default as a stored value: Copy and Save SHALL NOT write it (it would be refused or
ignored with a Warning on the next read), the editor shows the **computed** colour in its R G B A boxes without
marking them invalid or making the tab dirty, and the token is stored only when the operator changes it. Contrast and
preview code must cope with it. Add a test for each: Copy of Default, Save with the token untouched, and the editor's
boxes.

**Its own commit**, after the others. QA runs a screenshot check on it: identical outside the muted TX lines;
differences inside them are listed and looked at.

## 2. Shipped files (replaces the hashes in `2026-12-05-shipped-palettes.md`)

From `D:\Projects\claude\_qa-scratch\palette\ship\` into `web/palettes/`:

| file | SHA-256 |
|---|---|
| `Crimson red.json` | `8055c98b9680534f08bb683b6f76d1ee515df632bd9797f819990f3e22e8bfb8` |
| `Navy blue.json` | `3c462bffe939daa7305f2e433fcbff3df938584b142bf61332420d740a422f18` |
| `Neon.json` | `d6844b4da3c2c026990f4491dd0bc9e5012e04748aa196c6647a189027d35fad` (the Captain is still tuning it: take the current file from `ship\` when you reach this item and report its hash) |
| `Pastel.json` | take the hash from the command below |

Run `sha256sum` on the four files in `ship\` and use those; `Pastel.json` was changed (a pale waterfall panel, and the
new `--color-tx-idle-text`). Report the four hashes of the committed blobs.

## Branch and rules

Same branch, after the three open items; the same rules (station untouched, AOT publish if C# changes, full suite).
One report for everything.
