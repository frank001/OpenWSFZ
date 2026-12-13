# Architect branch archive (2026-12-06)

These 60 documents (Architect specs, rulings and reviews, 2026-10 to 2026-11) were committed only on the `arch/*` branches below and never reached `main`. They are added here at their ORIGINAL paths so that every citation of them in other documents keeps working. Each branch's tip is recorded so the branch can be recovered from a bundle or reflog if ever needed; the branches themselves are deleted after this PR merges (Captain, 2026-12-06: "go with your recommendations. take the cleanest option").

No document was edited. Callsign scan (NFR-021): clean (the only callsign-shaped tokens are project names such as DI7COH).

| branch | tip at archive time | documents |
|---|---|---:|
| `arch/122-latency` | `08002c7f` | 7 |
| `arch/194-audio-setup` | `703b940c` | 1 |
| `arch/coh-multiset` | `640896f6` | 4 |
| `arch/coh-res-cand` | `dca35607` | 2 |
| `arch/coh-res-cand-v2` | `ab1e937f` | 2 |
| `arch/coherent-limb2` | `b69fb6e5` | 12 |
| `arch/cq-ap` | `8d5730c2` | 4 |
| `arch/cs-refit` | `c476c8b5` | 2 |
| `arch/di7-era-runs` | `dfa31391` | 1 |
| `arch/dxped-225-review` | `d2b32736` | 1 |
| `arch/ext-reporting-251` | `4905e411` | 1 |
| `arch/framer-266` | `757d49bc` | 1 |
| `arch/kmin-osd-recal` | `71ec8b8d` | 2 |
| `arch/late-sub` | `eb422516` | 8 |
| `arch/nhard-replication` | `003d4f30` | 3 |
| `arch/psk-reporter-262` | `74b04d23` | 1 |
| `arch/reply-parse` | `8cc90876` | 1 |
| `arch/rf4-l1p-default-on` | `3b09d198` | 1 |
| `arch/sub-coverage` | `1985b7d6` | 4 |
| `arch/sub-feas-stage-b` | `89bd15fe` | 2 |

## Documents by branch

### `arch/122-latency` (`08002c7f`)
- `qa/rr-study/2026-10-03-1000-architect-to-qa-spec-122-step1-end-to-end-latency.md`
- `qa/rr-study/2026-10-03-1005-architect-122-latency-roadmap.md`
- `qa/rr-study/2026-10-03-1015-architect-to-qa-spec-122-gate4a-truncation-replay.md`
- `qa/rr-study/2026-10-03-1420-architect-122-gate4a-v2-fail-ruling.md`
- `qa/rr-study/2026-10-03-1435-architect-122-gate4a-report-ruling.md`
- `qa/rr-study/2026-10-03-1440-architect-to-qa-spec-122-step4-early-decode.md`
- `qa/rr-study/2026-10-05-1540-architect-s3c-third-battery-ruling.md`

### `arch/194-audio-setup` (`703b940c`)
- `qa/rr-study/2026-10-03-1105-architect-194-audio-setup-validation-ruling.md`

### `arch/coh-multiset` (`640896f6`)
- `qa/rr-study/2026-10-24-1235-architect-wsjtx-deep-read.md`
- `qa/rr-study/2026-10-24-1240-architect-to-qa-spec-coh-multiset.md`
- `qa/rr-study/2026-10-24-1436-architect-coh-multiset-ruling.md`
- `qa/rr-study/2026-10-24-1455-architect-to-qa-spec-coh-multiset-build.md`

### `arch/coh-res-cand` (`dca35607`)
- `qa/rr-study/2026-11-08-1614-architect-to-qa-spec-coh-res-cand.md`
- `qa/rr-study/2026-11-08-1859-architect-coh-res-cand-acceptance-ruling.md`

### `arch/coh-res-cand-v2` (`ab1e937f`)
- `qa/rr-study/2026-11-12-1340-architect-to-qa-spec-coh-res-cand-v2.md`
- `qa/rr-study/2026-11-12-1538-architect-coh-res-cand-v2-stage2-ruling.md`

### `arch/coherent-limb2` (`b69fb6e5`)
- `qa/rr-study/2026-10-06-1610-architect-a-prime-limb2-review.md`
- `qa/rr-study/2026-10-06-1625-architect-to-qa-spec-coh-gain-step1.md`
- `qa/rr-study/2026-10-06-1815-architect-coh-gain-ruling.md`
- `qa/rr-study/2026-10-07-1043-architect-coh-gain-wrongid-and-pooled-ruling.md`
- `qa/rr-study/2026-10-07-1115-architect-q-gate-ruling.md`
- `qa/rr-study/2026-10-07-1254-architect-field-id-ruling.md`
- `qa/rr-study/2026-10-07-1330-architect-enc-id-ruling.md`
- `qa/rr-study/2026-10-07-1330-architect-to-qa-spec-coh-fallback-step3-build.md`
- `qa/rr-study/2026-10-20-1530-architect-to-qa-spec-q-gate-2.md`
- `qa/rr-study/2026-10-20-1710-architect-q-gate-2-ruling.md`
- `qa/rr-study/2026-10-22-1735-architect-to-qa-spec-coh-fallback-merge-order.md`
- `qa/rr-study/a-prime-review/recall_shape.py`

### `arch/cq-ap` (`8d5730c2`)
- `qa/rr-study/2026-11-10-1153-architect-to-qa-spec-cq-ap-psk-check.md`
- `qa/rr-study/2026-11-10-1541-architect-cq-ap-psk-ruling.md`
- `qa/rr-study/2026-11-10-1546-architect-to-qa-spec-cq-ap-build.md`
- `qa/rr-study/2026-11-11-2152-architect-cq-ap-arms-ruling.md`

### `arch/cs-refit` (`c476c8b5`)
- `qa/rr-study/2026-11-09-1720-architect-to-qa-spec-cs-refit.md`
- `qa/rr-study/2026-11-09-1825-architect-cs-refit-ruling.md`

### `arch/di7-era-runs` (`dfa31391`)
- `qa/rr-study/2026-10-22-1945-architect-to-qa-k-review-di7-test-plans.md`

### `arch/dxped-225-review` (`d2b32736`)
- `qa/2026-10-19-1732-architect-to-qa-review-225-phase2-spec.md`

### `arch/ext-reporting-251` (`4905e411`)
- `qa/rr-study/2026-10-22-1750-architect-to-qa-spec-251-external-reporting-ephemeral-socket.md`

### `arch/framer-266` (`757d49bc`)
- `qa/rr-study/2026-10-26-1810-architect-to-qa-spec-266-orphaned-cycleframer.md`

### `arch/kmin-osd-recal` (`71ec8b8d`)
- `qa/rr-study/2026-11-09-1906-architect-to-qa-spec-kmin-osd-recal.md`
- `qa/rr-study/2026-11-09-2145-architect-kmin-osd-recal-ruling.md`

### `arch/late-sub` (`eb422516`)
- `qa/rr-study/2026-10-29-1913-architect-to-qa-spec-late-sub.md`
- `qa/rr-study/2026-10-30-0655-architect-late-sub-ruling.md`
- `qa/rr-study/2026-10-30-0704-architect-to-qa-spec-late-sub-l1p.md`
- `qa/rr-study/2026-10-30-1318-architect-late-sub-l1p-ruling.md`
- `qa/rr-study/2026-10-30-1322-architect-to-qa-build-spec-late-sub-l1p.md`
- `qa/rr-study/2026-10-30-1731-architect-late-sub-l1p-build-s3-ruling.md`
- `qa/rr-study/2026-10-30-1802-architect-late-sub-l1p-t2-4-ruling.md`
- `qa/rr-study/2026-10-31-1034-architect-late-sub-l1p-acceptance-ruling.md`

### `arch/nhard-replication` (`003d4f30`)
- `qa/rr-study/2026-10-06-1430-architect-to-qa-spec-nhard-replication.md`
- `qa/rr-study/2026-10-06-1705-architect-nhard-rep-ruling.md`
- `qa/rr-study/2026-10-07-0728-architect-osd-off-ruling.md`

### `arch/psk-reporter-262` (`74b04d23`)
- `qa/rr-study/2026-10-25-1131-architect-to-qa-spec-262-psk-reporter-upload.md`

### `arch/reply-parse` (`8cc90876`)
- `qa/rr-study/2026-10-23-1610-architect-to-qa-spec-reply-parse-wire-layout.md`

### `arch/rf4-l1p-default-on` (`3b09d198`)
- `qa/rr-study/2026-11-09-1634-architect-to-qa-spec-rf4-l1p-default-on.md`

### `arch/sub-coverage` (`1985b7d6`)
- `qa/rr-study/2026-11-08-1903-architect-to-qa-spec-sub-coverage-oracle.md`
- `qa/rr-study/2026-11-08-1950-architect-sub-cover-ruling.md`
- `qa/rr-study/2026-11-09-1632-architect-to-qa-spec-sub-cover-v2.md`
- `qa/rr-study/2026-11-09-1709-architect-sub-cover-v2-ruling.md`

### `arch/sub-feas-stage-b` (`89bd15fe`)
- `qa/rr-study/2026-10-03-1235-architect-to-qa-spec-keying-latency.md`
- `qa/rr-study/2026-10-04-0220-architect-sub-feas-stage-b-b2-ruling.md`
