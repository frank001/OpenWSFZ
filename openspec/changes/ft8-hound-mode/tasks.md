## 1. Implementation (Developer)

- [x] 1.1 Shared parsing in `QsoMessageParsing`: the two halves of a 0.1 message and the third-field match (design D1, D8-2).
- [x] 1.2 `QsoHoundService`: FR-155 to FR-158, on the shared transmit path (D8-1).
- [x] 1.3 `QsoControllerRouter`: the third role and the switch, not persisted (FR-154, D6, D8-3).
- [x] 1.4 Web: the switch, the active-mode text, engaging from the Fox's decodes (FR-155), the refusal reasons.
- [x] 1.5 `REQUIREMENTS.md` FR-154 to FR-158 with traceability; user documentation including the SuperFox line; `VERSION`.
- [x] 1.6 Tests: every scenario with a scripted Fox; router tests; existing answerer and caller tests unchanged.

## 2. Not the Developer's (QA)

- [ ] 2.1 HK-039 review record; `pre_merge_check` once.
- [ ] 2.2 Look at the switch and the engagement flow in a browser against a test daemon with no radio or audio device in use.
