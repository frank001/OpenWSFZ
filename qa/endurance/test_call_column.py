#!/usr/bin/env python3
"""Unit tests for call_column.py (spec 2026-12-13-1423 section 4). Synthetic Q-prefix callsigns only (NFR-021).

  python -m unittest test_call_column      (from qa/endurance)
"""
import argparse
import ast
import json
import os
import tempfile
import unittest

import call_column as CC
import compose_final_report as CFR

HERE = os.path.dirname(os.path.abspath(__file__))
T1, T2, T3 = "261213_000000", "261213_000015", "261213_000030"


def row(ts, message, freq=1000.0):
    return {"ts": ts, "snr": -10.0, "dt": 0.1, "freq_hz": freq, "message": message}


FIELD_CASES = [
    ("CQ Q1ABC AA00", (["Q1ABC"], 1)),
    ("CQ DX Q1ABC AA00", (["Q1ABC"], 1)),
    ("CQ 290 Q1ABC AA00", (["Q1ABC"], 1)),
    ("Q1ABC Q2DEF -10", (["Q1ABC", "Q2DEF"], 2)),
    ("TU; Q1ABC Q2DEF 579 MA", (["Q1ABC", "Q2DEF"], 2)),
    ("<...> Q2DEF RR73", (["Q2DEF"], 2)),
    ("<Q1ABC> Q2DEF 73", (["Q1ABC", "Q2DEF"], 2)),
    ("Q1ABC RR73; Q2DEF <Q3XYZ> -08", (["Q1ABC", "Q2DEF", "Q3XYZ"], 3)),
    ("CQ <...>", ([], 1)),
    ("", ([], 0)),
]


class Fields(unittest.TestCase):
    def test_field_rules(self):
        for message, want in FIELD_CASES:
            self.assertEqual(CC.fields(message), want, message)

    def test_same_answers_as_call_check(self):
        src = open(os.path.join(HERE, "..", "decoder-rebuild", "call_check.py"), encoding="utf-8").read()
        fn = next(n for n in ast.parse(src).body if isinstance(n, ast.FunctionDef) and n.name == "fields")
        ns = {"DXPEDITION": "RR73;"}
        exec(compile(ast.Module(body=[fn], type_ignores=[]), "call_check.fields", "exec"), ns)
        for message, _ in FIELD_CASES:
            self.assertEqual(CC.fields(message), ns["fields"](message), message)


class Column(unittest.TestCase):
    def test_a_row_cannot_vouch_for_itself(self):
        # The only sightings are a same-text copy in the same cycle (WSJT-X has one, we have two: the surplus one is OWS-only).
        ref = [row(T1, "CQ Q1ABC AA00")]
        d = CC.call_column([row(T1, "CQ Q1ABC AA00"), row(T1, "CQ Q1ABC AA00", 1500.0)], ref)
        self.assertEqual((d["ows_only_rows"], d["testable"], d["pass"]), (1, 1, 0))

    def test_same_text_in_another_cycle_counts(self):
        d = CC.call_column([row(T2, "CQ Q1ABC AA00")], [row(T1, "CQ Q1ABC AA00")])
        self.assertEqual((d["ows_only_rows"], d["pass"]), (1, 1))

    def test_our_rows_are_not_in_the_pool(self):
        d = CC.call_column([row(T1, "CQ Q1ABC AA00"), row(T2, "CQ Q1ABC AA00")], [row(T3, "CQ Q9ZZZ AA00")])
        self.assertEqual(d["pass"], 0)

    def test_pair_needs_both_together(self):
        ours = [row(T3, "Q1ABC Q2DEF -10")]
        apart = [row(T1, "CQ Q1ABC AA00"), row(T2, "CQ Q2DEF AA00")]
        self.assertEqual(CC.call_column(ours, apart)["pass"], 0)
        self.assertEqual(CC.call_column(ours, apart + [row(T1, "Q1ABC Q2DEF AA00")])["pass"], 1)

    def test_not_testable_is_counted_and_left_out(self):
        d = CC.call_column([row(T2, "CQ <...>"), row(T2, "CQ Q1ABC AA00")], [row(T1, "CQ Q1ABC AA00")])
        self.assertEqual((d["ows_only_rows"], d["testable"], d["not_testable"], d["pass"]), (2, 1, 1, 1))

    def test_estimate_formula_and_cap(self):
        # Matched rows: Q1ABC and Q2DEF seen again (pass), Q3XYZ and Q4XYZ never again (fail) -> K-REAL pass 0.5.
        ref = [row(T1, "CQ Q1ABC AA00"), row(T2, "CQ Q1ABC AA00"), row(T1, "CQ Q3XYZ AA00"), row(T1, "CQ Q4XYZ AA00")]
        only_quarter = [row(T3, "CQ Q1ABC BB11"), row(T3, "CQ Q5XYZ AA00"), row(T3, "CQ Q6XYZ AA00"), row(T3, "CQ Q7XYZ AA00")]
        d = CC.call_column(ref + only_quarter, ref)
        self.assertEqual((d["kreal_testable"], d["kreal_pass"], d["testable"], d["pass"]), (4, 2, 4, 1))
        self.assertEqual(d["estimated_real_share"], round((0.25 - 0.0001) / (0.5 - 0.0001), 4))
        self.assertEqual(CC.call_column(ref + [row(T3, "CQ Q1ABC BB11")], ref)["estimated_real_share"], 1.0)       # capped above
        self.assertEqual(CC.call_column(ref + [row(T3, "CQ Q5XYZ AA00")], ref)["estimated_real_share"], 0.0)       # capped below

    def test_estimate_is_per_stratum_and_weighted_by_our_rows(self):
        # Matched rows. One-call: two CQs, both seen again (rate 1.0). Two-call: Q3XYZ/Q4XYZ twice (pass), Q5XYZ/Q6XYZ once (fail), rate 2/3.
        ref = [row(T1, "CQ Q1ABC AA00"), row(T2, "CQ Q1ABC AA00"),
               row(T1, "Q3XYZ Q4XYZ -01"), row(T2, "Q3XYZ Q4XYZ -01"), row(T1, "Q5XYZ Q6XYZ -01")]
        # OWS-only: three one-call rows, one passes (1/3); one two-call row that passes (1.0).
        only = [row(T3, "CQ Q1ABC BB11"), row(T3, "CQ Q7XYZ AA00"), row(T3, "CQ Q8XYZ AA00"), row(T3, "Q3XYZ Q4XYZ R-05")]
        d = CC.call_column(ref + only, ref)
        self.assertEqual((d["one_call_testable"], d["one_call_pass"], d["one_call_kreal_testable"], d["one_call_kreal_pass"]), (3, 1, 2, 2))
        self.assertEqual((d["two_call_testable"], d["two_call_pass"], d["two_call_kreal_testable"], d["two_call_kreal_pass"]), (1, 1, 3, 2))
        one = (1 / 3 - 0.0001) / (1.0 - 0.0001)
        self.assertEqual(d["one_call_estimated_real_share"], round(one, 4))
        self.assertEqual(d["two_call_estimated_real_share"], 1.0)                                  # 1.0 / (2/3), capped
        self.assertEqual(d["estimated_real_share"], round((3 * one + 1 * 1.0) / 4, 4))

    def test_a_stratum_without_an_anchor_gives_no_headline(self):
        d = CC.call_column([row(T2, "CQ Q1ABC AA00"), row(T2, "Q1ABC Q2DEF -01")], [row(T1, "CQ Q1ABC AA00"), row(T3, "CQ Q1ABC AA00")])
        self.assertEqual((d["two_call_testable"], d["two_call_kreal_testable"]), (1, 0))
        self.assertIsNone(d["estimated_real_share"])

    def test_no_testable_rows_gives_no_estimate(self):
        d = CC.call_column([row(T2, "CQ <...>")], [row(T1, "CQ Q1ABC AA00")])
        self.assertIsNone(d["estimated_real_share"])
        self.assertIn("estimated real share not available", CC.format_line(d))

    def test_ows_only_matches_match_pairs(self):
        ours = [row(T1, "CQ Q1ABC AA00"), row(T1, "CQ Q1ABC AA00"), row(T2, "Q1ABC <Q2DEF> -01"), row(T3, "CQ Q9ZZZ AA00")]
        ref = [row(T1, "CQ Q1ABC AA00"), row(T2, "Q1ABC <...> -01")]
        d = CC.call_column(ours, ref)
        self.assertEqual(d["ows_only_rows"], len(ours) - len(CC.ac.match_pairs(ours, ref)))

    def test_only_numbers_leave_the_function(self):
        d = CC.call_column([row(T2, "CQ Q1ABC AA00")], [row(T1, "CQ Q1ABC AA00")])
        for key, value in d.items():
            self.assertIsInstance(value, (int, float, type(None)), key)


class Report(unittest.TestCase):
    def test_final_report_has_the_line_and_the_json(self):
        with tempfile.TemporaryDirectory() as tmp:
            for side, messages in (("owsfz", ["CQ Q1ABC AA00", "CQ Q2DEF AA00"]), ("wsjt-x", ["CQ Q1ABC AA00"])):
                os.makedirs(os.path.join(tmp, side))
                with open(os.path.join(tmp, side, "ALL.TXT"), "w", encoding="ascii") as fh:
                    fh.writelines(f"{T1} 7.074 Rx FT8 -10 0.1 1000 {m}\n" for m in messages)
            out = os.path.join(tmp, "FINAL_REPORT.md")
            md = CFR.build(argparse.Namespace(run_dir=tmp, corpus_dir=None, scan_json=None, findings_json=None, title="test", out=out))
            self.assertIn("OWS-only 50.0 % (1 rows): 1 testable", md)
            with open(os.path.join(tmp, "FINAL_REPORT.call_column.json"), encoding="utf-8") as fh:
                self.assertEqual(json.load(fh)["ows_only_rows"], 1)


if __name__ == "__main__":
    unittest.main()
