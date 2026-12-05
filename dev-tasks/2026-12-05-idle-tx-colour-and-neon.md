# Developer task: the idle TX lines get a colour of their own; Neon ships; Pastel updated

**From:** QA, 2026-12-05. **Authorised by:** the Captain ("yes, do those things. create a Neon palette.").

## 1. Idle TX message lines follow the palette

`web/css/app.css` `.tx-msg-muted .tx-msg-text { opacity: 0.4; }` is a fixed transparency, so a light palette cannot
make those lines readable. Replace it with a colour token `--color-tx-idle-text` (group "Transmit", a short label),
**default `rgba(230, 237, 243, 0.4)`**, so Default looks as it does today, the muted-and-active line included. Add it
to the token list; the T15 stray-literal test still applies.

## 2. Shipped files (replaces the hashes in `2026-12-05-shipped-palettes.md`)

From `D:\Projects\claude\_qa-scratch\palette\ship\` into `web/palettes/`:

| file | SHA-256 |
|---|---|
| `Crimson red.json` | `8055c98b9680534f08bb683b6f76d1ee515df632bd9797f819990f3e22e8bfb8` |
| `Navy blue.json` | `3c462bffe939daa7305f2e433fcbff3df938584b142bf61332420d740a422f18` |
| `Neon.json` | `852b8dff52d1301a88f20c735457f18c742bb11e4282f44edddf750fcdb6478c` |
| `Pastel.json` | take the hash from the command below |

Run `sha256sum` on the four files in `ship\` and use those; `Pastel.json` was changed (a pale waterfall panel, and the
new `--color-tx-idle-text`). Report the four hashes of the committed blobs.

## Branch and rules

Same branch, after the three open items; the same rules (station untouched, AOT publish if C# changes, full suite).
One report for everything.
