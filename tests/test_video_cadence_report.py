"""Offline frame timing fixtures. Run with python tests/test_video_cadence_report.py."""
import csv
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest

module = Path(__file__).resolve().parents[1] / "scripts" / "profile-network.py"
spec = importlib.util.spec_from_file_location("network_profile", module)
profile = importlib.util.module_from_spec(spec)
spec.loader.exec_module(profile)


class FrameTimingReportTests(unittest.TestCase):
    def measure(self, rows, *, columns=("gap_ms", "received_us", "rtp_timestamp")):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            name = "media.g2.attempt1.presentations.csv"
            with (root / name).open("w", newline="") as stream:
                writer = csv.writer(stream)
                writer.writerow(columns)
                writer.writerows(rows)
            profile.summarize(root)
            return json.loads((root / "profile-summary.json").read_text())["metrics"][name]

    def test_interval_states_are_per_attempt(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            name = "media.g2.attempt1.csv"
            columns = "elapsed_s,role,rtp_received,decoded_frames,presented_frames\n"
            (root / name).write_text(columns + "0,viewer,0,0,0\n1,viewer,0,0,0\n"
                                     "2,viewer,2,0,0\n4,viewer,3,1,0\n5,viewer,4,2,1\n")
            (root / "media.g2.attempt2.csv").write_text(columns + "6,viewer,5,2,1\n")
            profile.summarize(root)
            reports = json.loads((root / "profile-summary.json").read_text())["viewer_intervals"]
            self.assertIsNone(reports["media.g2.attempt2.csv"])
            self.assertEqual({"idle_or_no_rtp": 1, "rtp_without_decode": 1,
                              "decoded_without_presentation": 2, "presented": 1},
                             {k: v["sampled_seconds"] for k, v in reports[name].items()})

    def test_receiver_target_is_not_a_counter(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            header = "elapsed_s,role,queue_age_drops,queue_idr_recoveries,receiver_target_bps\n"
            (root / "viewer.csv").write_text(header + "0,viewer,0,0,8000000\n"
                                               "2,viewer,2,1,6000000\n3,viewer,3,2,broken\n")
            (root / "host.csv").write_text(header + "0,host,0,0,0\n1,host,0,0,0\n")
            profile.summarize(root)
            data = json.loads((root / "profile-summary.json").read_text())
            self.assertEqual(7000000, data["receiver_target_bps"]["viewer.csv"]["mean"])
            self.assertNotIn("host.csv", data["receiver_target_bps"])
            rates = data["counter_rates_per_second"]["viewer.csv"]
            self.assertEqual(1, rates["queue_age_drops"]["mean"])
            self.assertEqual(.75, rates["queue_idr_recoveries"]["mean"])
            self.assertNotIn("receiver_target_bps", rates)

    def test_hidden_and_mixed_intervals(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            (root / "viewer.csv").write_text(
                "elapsed_s,role,rtp_received,decoded_frames,presented_frames,hidden_render_skips,input_wakeups\n"
                "0,viewer,0,0,0,0,0\n1,viewer,45,30,0,30,0\n2,viewer,90,60,0,59,0\n"
                "3,viewer,130,90,30,59,8\n")
            profile.summarize(root)
            data = json.loads((root / "profile-summary.json").read_text())
            counts = data["viewer_intervals"]["viewer.csv"]
            self.assertEqual(1, counts["hidden_render_skipped"]["intervals"])
            self.assertEqual(1, counts["decoded_without_presentation"]["intervals"])
            self.assertEqual(1, counts["presented"]["intervals"])
            rates = data["counter_rates_per_second"]["viewer.csv"]
            self.assertEqual(8, rates["input_wakeups"]["max"])
            self.assertEqual(30, rates["hidden_render_skips"]["max"])

    def test_invalid_samples_and_counter_resets_are_not_stalls(self):
        def sample(t, packets):
            return dict(elapsed_s=t, rtp_received=packets, decoded_frames=0, presented_frames=0)
        self.assertIsNone(profile.viewer_intervals([
            sample(1, 9), sample(2, 1), {}, sample(4, 3), sample("nan", 4), sample(6, 5), sample(6, 5)
        ]))

    def test_source_and_arrival_gaps_across_rtp_wrap(self):
        for source, arrival, displayed in [(33, 33, 33), (67, 67, 67), (33, 80, 80), (33, 33, 80)]:
            with self.subTest(source=source, arrival=arrival, displayed=displayed):
                first = (1 << 32) - 10
                data = self.measure([[400, 10, first], [displayed, 10 + arrival * 1000, (first + source * 90) % (1 << 32)]])
                self.assertEqual(source, data["encoded_output_gap_ms"]["p95"])
                self.assertEqual(arrival, data["arrival_gap_ms"]["p95"])
                self.assertEqual(displayed, data["steady_gap_ms"]["p95"])

    def test_legacy_and_incomplete_rows(self):
        old = self.measure([[1400], [32]], columns=["gap_ms"])
        self.assertIsNone(old["arrival_gap_ms"])
        self.assertEqual(32, old["steady_gap_ms"]["p95"])
        broken = self.measure([[100, 1000, 30], [33, "", ""], [33, 67000, 6000]])
        self.assertIsNone(broken["encoded_output_gap_ms"])

    def test_decoder_residence_kept_separate_from_queue_and_arrival(self):
        data = self.measure([[31, 100, 3000, 0.15, 30.75], [160, 30100, 5700, 0.40, 160.50]],
                            columns=["gap_ms", "received_us", "rtp_timestamp", "frame_queue_age_ms", "decoder_residence_ms"])
        self.assertEqual(30, data["arrival_gap_ms"]["p95"])
        self.assertEqual(0.4, data["frame_queue_age_ms"]["max"])
        self.assertEqual(160.5, data["decoder_residence_ms"]["max"])

    def test_long_gaps_use_first_measured_stage_excluding_startup(self):
        data = self.measure([[1300, 0, (1 << 32) - 3000],
                             [125, 120000, 7800], [139, 240000, 10800], [141, 273333, 13800],
                             [100, 306666, 16800], [142, "", 19800], [140, 373333, 22800],
                             ["inf", 406666, 25800]])
        self.assertEqual(5, data["steady_gaps_over_100ms"])
        self.assertEqual(0, data["steady_gaps_over_250ms"])
        self.assertEqual(dict(rtp_spacing=1, arrival_spacing=1, presentation_only=1, unknown=2),
                         data["steady_gaps_over_100ms_by_stage"])
        legacy = self.measure([[700], [160]], columns=["gap_ms"])
        self.assertEqual(1, legacy["steady_gaps_over_100ms_by_stage"]["unknown"])

    def test_legacy_estimate_is_separate_from_measured_arrival(self):
        data = self.measure([[120, 120000, 2, 3], [55, 175000, 12, 3]],
                            columns=["gap_ms", "present_us", "frame_queue_age_ms", "decode_render_ms"])
        self.assertEqual(45, data["estimated_arrival_gap_ms"]["p95"])
        self.assertIsNone(data["arrival_gap_ms"])


if __name__ == "__main__":
    unittest.main()
