## ADDED Requirements

### Requirement: FR-147 Types 0.1 and 3 are unpacked exactly as WSJT-X prints them

`ftx_message_decode` SHALL render a payload of type 0.1 (DXpedition: 28 28 10 5) and of type 3 (ARRL RTTY Roundup: 1 28 28 1 3 13),
with and without the `TU;` bit and the `R` bit, in WSJT-X's token order and formats (the `;`, `R`, the report and exchange
formats, `<...>` for an unresolved hash). The field layout is `message.h`'s table. Every 28-bit call a payload carries SHALL be saved
to the hash table as the existing types do. The 10-bit hash of type 0.1 SHALL be looked up through the existing hash interface.

#### Scenario: Round trip

- **WHEN** a payload is built from the field table for each form, in each of {hash resolved, unresolved} x {`TU;` set, clear} x {`R` set, clear}
- **THEN** unpacking returns the expected text

#### Scenario: Unresolved hash

- **WHEN** no earlier message saved the hashed call
- **THEN** the hash field renders `<...>`; after a message saved the call it renders the bracketed call

#### Scenario: State or province multiplier (#343)

- **WHEN** a type 3 payload carries `s13` from 8001 to 8065
- **THEN** the exchange is entry `s13 - 8000` (counting from 1) of `states_provinces.txt`, without padding; the table comes from the public-domain archive of the published protocol description, and the plausibility form check and every consumer treat the text as they treat the serial form

#### Scenario: Unassigned exchange value

- **WHEN** a type 3 payload carries `s13` of 8000, or above 8065
- **THEN** nothing is rendered and neither call is saved to the hash table

### Requirement: FR-148 A 10-bit hash never names a call when two candidates share it

The shim's lookup for a 10-bit hash SHALL return not-found (rendering `<...>`) when two or more table entries on the probe chain match,
exactly as the 12-bit lookup does. The `tls_h12_*` counters SHALL NOT change.

#### Scenario: Ambiguous

- **WHEN** two entries share a 10-bit hash
- **THEN** the lookup returns not-found

#### Scenario: Unique

- **WHEN** exactly one entry has it
- **THEN** the lookup resolves it

### Requirement: FR-149 A payload of a supported type is remembered, fitted and subtracted

After this change no CRC-valid payload of type 0.1 or 3 SHALL be dropped at `FTZ_PG_UNPACK`; it SHALL pass the same remember, fit and subtract
path as any decoded payload. The plausibility filter (R5 Rule B) SHALL accept these two forms, SHALL still shape-check each call field
(a `<...>` field exempt), and SHALL still reject any other text of 4 or more spaces. (The subtraction does not depend on the filter.)

#### Scenario: A strong Fox beside a weak signal

- **WHEN** a synthetic 0.1 signal at +10 dB has a standard-type signal 20 Hz away at -12 dB
- **THEN** the weak one is decoded in a subtract round (before this change the strong payload is recorded as `FTZ_PG_UNPACK`)

#### Scenario: Other 5-token text

- **WHEN** a 5-token text of any other shape, or a new form with a malformed call field, is offered
- **THEN** it is rejected

### Requirement: FR-150 The new decodes are display only

`ALL.TXT`, the decode panel and the feed SHALL receive them as text. No auto-answer, QSO step, Hound mode or ADIF record SHALL follow from
either form. Every text splitter (QSO answerer, QSO caller, external reporting, region/primary-call extraction) SHALL neither throw on, nor
treat as a message to `MyCall`, either form. A 0.1 text naming `MyCall` SHALL be displayed and highlighted as any message to `MyCall`
and SHALL trigger nothing. The PSK Reporter extractor SHALL continue to reject any text containing `;`.

#### Scenario: Splitters

- **WHEN** either form, with `MyCall` absent and with `MyCall` present, is given to each splitter
- **THEN** none throws and none starts or advances a QSO
