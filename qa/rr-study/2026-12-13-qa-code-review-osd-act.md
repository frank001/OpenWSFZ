# QA code review: OSD-ACT

Reviewed-commit: 7cea373f41123bd27c5fed39c4de24154ce29f70

Verdict: APPROVED

Developer commits on `feat/osd-act`: `3308f2e1` (OSD-ACT), `255fb020` (the engaged-partner row skips the heard gate), `7cea373f` (merge of `qa/tb-recheck`). Read: the source diff of the decoder, daemon and web, and the screenshot of the mark. Tests not re-run by QA here (Developer: all ten assemblies and 294 web tests pass); `pre_merge_check` runs them. No native change.

Checked against spec `2026-12-13-1649` with amendments 1 to 4, and `openspec/changes/osd-act/design.md`:
- **Paths that can transmit (D9).** A row is marked only in `Ft8Decoder`, only while the QSO services have armed the partner's constraints, and only when it is from that partner to our call. The pump gives the answerer and caller only marked rows, the hound channel none. Both services filter again on their own state, before any path reads the batch: idle, calling CQ and waiting for a responder have no partner. So an OSD row cannot start a QSO, including one queued across an abort.
- **The gate exception (B).** Only the marked row skips OSD-SEEN; `IsPlausibleMessage` still applies; OSD rows still enter no store.
- **Live test (D1, D2):** the port agrees with `osd_act.py` **row for row: 837 of 837, 408 actionable, 0 differ** (spec §7, on the OSD-WEAK replay's ON rows, through the build's `OsdActTest`).
- **Channels (D6):** spot and external feeds get actionable rows only, including an all-OSD batch; no OSD-only batch reaches a service unless it holds a marked row.
- **Panel (D7):** an unconfirmed row gets the tag, no click or double-click handler and no action sheet; its filter, transcript and row data are set before the early exit.
- **With both OSD keys off:** nothing changes (the new stores are fed but never read).

Notes, none blocking:
- An unconfirmed row addressed to us still appears in the QSO transcript panel, without the mark (only with the show setting on; display only).
- No single test spans the decoder and the QSO service for a partner row; each half is tested.
- A partner whose call does not match exactly in text (for example a compound call) gets no OSD row: the cautious side.
