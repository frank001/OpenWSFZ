## Design

The spec's Part E (E1 to E6) is the design, amended by §9:

- **K2.** The loader **fetches** the CSS endpoint with the `X-Api-Key` header (`api.js` `getApiKey`) and injects a
  `<style>`. A 401 or failed fetch applies nothing and does not redirect. It also honours the parent window's
  `?palette=default` (same origin), because the Settings iframe address does not carry it. A brief show of built-in
  colours before the palette applies is accepted.
- **K3.** `CON`, `PRN`, `AUX`, `NUL`, `COM1`-`COM9`, `LPT1`-`LPT9` are refused (400), case-insensitively. Names are
  trimmed.

The Architect's calls on the open questions of #308 are in the spec §7 and are open to the Captain's veto.
