# QA code review (HK-039): #309, every screen shows every action (FR-130), Developer head `cc2eccee`

Reviewed-commit: cc2ecceecc5c819cb97242aa9d4380424d2e0764
Verdict: APPROVED

Covers `b0dd353c` and `cc2eccee` on `97955119`. **`src/` changes** (`OpenWSFZ.Web`, `OpenWSFZ.Daemon`), authorised by the Captain on 2026-12-04.

## Read (the whole `src/` diff and the page diff)

- **No configuration on the wire:** the notice is `{"type":"stateChanged"}`; `StateNotifier` serialises the configuration only to compare it, and sends the same `status` frame a new connection already gets.
- **Auth:** the TX-notice middleware is registered after the authentication middleware, which short-circuits a refused request first.
- **Sends** go through the existing per-socket lock and timeout.
- **TX path:** `ResendScheduler` raises its change outside the lock; the publish is fire-and-forget, so it does not delay the resend.
- **Page:** re-reads are coalesced; an answer overtaken by a newer apply is dropped and read again; `applyConfig` does not bump the TX epoch, so the re-read cannot chase itself. The re-read sends no write.
- **Also fixed on the way:** a duplicate-question button listener left from an earlier QSO could re-save that earlier QSO; the buttons are now replaced at each open.

## Rulings on the Developer's limits

1. Only the dial selector is held while focused (not the checkboxes): accepted.
2. With CAT connected, `cat_status` drives the dial and badge as before: accepted.
3. A Settings window already open elsewhere keeps its old values (design D8): accepted; the Captain is told.
4. No notice for a QSO the daemon logs itself: accepted (no dialog exists then).

## Not repeated by QA

Test counts are the Developer's (Web 480, Daemon 1022 plus 2 skipped, E2E 9, Config 192, JS 157). QA runs the full suite with `pre_merge_check` before any push. The two-page run was the Developer's, on a backend without audio, CAT or a QSO controller; Resend arm and a real log-QSO across two pages were not shown live.
