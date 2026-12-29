"""Summarize measured CSVs; unavailable/NaN samples stay unavailable.

Usage: python scripts/profile-network.py artifacts/network/stabilization/<run>
No network, capture, dependencies, or generated video. Times in the input units.
"""
import csv
import json
import math
import re
import statistics
import sys
from pathlib import Path


def stats(values):
    values = sorted(x for x in values if math.isfinite(x))
    if not values:
        return None

    def percentile(p):
        at = (len(values) - 1) * p
        lo = int(at)
        hi = min(lo + 1, len(values) - 1)
        return values[lo] + (values[hi] - values[lo]) * (at - lo)

    return dict(n=len(values), mean=statistics.fmean(values),
                p50=percentile(.50), p95=percentile(.95),
                p99=percentile(.99), min=values[0], max=values[-1])


def viewer_intervals(rows):
    """Counter deltas alone cannot distinguish idle desktops from outages."""
    keys = ("rtp_received", "decoded_frames", "presented_frames")
    counts = {}
    for before, after in zip(rows, rows[1:]):
        try:
            seconds = float(after["elapsed_s"]) - float(before["elapsed_s"])
            prev = [int(before[key]) for key in keys]
            current = [int(after[key]) for key in keys]
        except (ValueError, TypeError, KeyError):
            continue
        if not math.isfinite(seconds) or seconds <= 0 or any(
                first < 0 or last < first for first, last in zip(prev, current)):
            continue
        packets, decoded, presented = (last - first for first, last in zip(prev, current))
        if presented:
            state = "presented"
        elif decoded:
            # Classify only intervals where every decoded frame was intentionally
            # skipped. Keep mixed samples and legacy data in the general bucket.
            try:
                start, end = int(before["hidden_render_skips"]), int(after["hidden_render_skips"])
                hidden = 0 <= start <= prev[1] and end - start == decoded
            except (KeyError, ValueError, TypeError):
                hidden = False
            state = "hidden_render_skipped" if hidden else "decoded_without_presentation"
        elif packets:
            state = "rtp_without_decode"
        else:
            state = "idle_or_no_rtp"
        entry = counts.setdefault(state, {"intervals": 0, "sampled_seconds": 0.0})
        entry["intervals"] += 1
        entry["sampled_seconds"] += seconds
    return counts or None


def summarize(path):
    result = {"path": str(path), "metrics": {}, "results": {}}
    result["counter_rates_per_second"] = {}
    for file in sorted(path.glob("*.csv")):
        if not re.fullmatch(r"(host|viewer|media)(\.g\d+)?(\.attempt\d+)?\.csv", file.name):
            continue
        with file.open(newline="", encoding="utf-8-sig") as stream:
            rows = list(csv.DictReader(stream))
        if not rows:
            continue
        columns = ("capture_attempts", "captured_frames", "encoder_inputs", "encoded_frames", "rtp_sent") if rows[0].get("role") == "host" or file.name.startswith("host") else ("received_frames", "decoded_frames", "presented_frames", "rtp_received")
        if "presented_frames" in columns:
            columns += tuple(k for k in ("hidden_render_skips", "input_wakeups",
                                         "queue_age_drops", "queue_idr_recoveries") if k in rows[0])
            if "receiver_target_bps" in rows[0]:
                # This is a sampled target, not a counter or the actual wire rate.
                targets = [int(value) for row in rows
                           if (value := row.get("receiver_target_bps"))
                           and value.isascii() and value.isdigit() and len(value) <= 9
                           and 100000 <= int(value) <= 100000000]
                result.setdefault("receiver_target_bps", {})[file.name] = stats(targets)
            result.setdefault("viewer_intervals", {})[file.name] = viewer_intervals(rows)
        rates = {key: [] for key in columns}
        for before, after in zip(rows, rows[1:]):
            try:
                elapsed = float(after["elapsed_s"]) - float(before["elapsed_s"])
                if elapsed <= 0 or not math.isfinite(elapsed):
                    continue
                for key in columns:
                    if not before.get(key) or not after.get(key):
                        continue
                    delta = float(after[key]) - float(before[key])
                    if delta >= 0:
                        rates[key].append(delta / elapsed)
            except (KeyError, TypeError, ValueError):
                continue
        result["counter_rates_per_second"][file.name] = {key: stats(values) for key, values in rates.items()}
    for pattern in ("*.stages.csv", "*.transport-stages.csv", "*.presentations.csv", "*.delay.csv",
                    "*.resources.csv", "*.threads.csv", "*-gpu.csv"):
        for file in sorted(path.glob(pattern)):
            with file.open(newline="", encoding="utf-8-sig") as stream:
                reader = csv.DictReader(stream)
                columns = {key: [] for key in reader.fieldnames or []}
                intervals = {"encoded_output_gap_ms": [], "arrival_gap_ms": [], "estimated_arrival_gap_ms": []}
                # Count the first measured interval already over 100 ms. A
                # wide RTP interval may be idle time or skipped frames, so
                # none of these observations alone diagnoses packet loss.
                long_gaps = dict(rtp_spacing=0, arrival_spacing=0, presentation_only=0, unknown=0)
                previous_sample = None
                previous_estimate = None
                for row in reader:
                    stage = "unknown"
                    if "received_us" in columns and "rtp_timestamp" in columns:
                        try:
                            sample = (int(row["received_us"]), int(row["rtp_timestamp"]))
                        except (ValueError, TypeError):
                            previous_sample = None
                        else:
                            if previous_sample:
                                arrival = sample[0] - previous_sample[0]
                                ticks = (sample[1] - previous_sample[1]) % (1 << 32)
                                if arrival >= 0 and 0 < ticks < (1 << 31):
                                    intervals["arrival_gap_ms"].append(arrival / 1000)
                                    intervals["encoded_output_gap_ms"].append(ticks / 90)
                                    stage = ("rtp_spacing" if ticks > 9000 else
                                             "arrival_spacing" if arrival > 100000 else "presentation_only")
                            previous_sample = sample
                    elif "gap_ms" in columns:
                        # Legacy builds lack arrival timestamps. Work backwards
                        # from Present return using only same-process durations.
                        try:
                            estimate = (float(row["present_us"]) / 1000 - float(row["frame_queue_age_ms"])
                                        - float(row["decode_render_ms"]))
                        except (KeyError, TypeError, ValueError):
                            previous_estimate = None
                        else:
                            if previous_estimate is not None and estimate >= previous_estimate:
                                intervals["estimated_arrival_gap_ms"].append(estimate - previous_estimate)
                            previous_estimate = estimate
                    for key in columns:
                        try:
                            value = float(row[key])
                        except (ValueError, TypeError):
                            continue
                        if key == "gap_ms" and columns[key] and math.isfinite(value) and value > 100:
                            long_gaps[stage] += 1
                        columns[key].append(value)
            result["metrics"][file.name] = {
                key: stats(values) for key, values in columns.items()
                if not key.endswith("_us") and key not in ("frame", "frame_id")
            }
            if "capture_interval_ms" in columns:
                result["metrics"][file.name]["capture_interval_ms"] = stats(
                    x for x in columns["capture_interval_ms"] if x > 0)
            if "gap_ms" in columns:
                result["metrics"][file.name].update({k: stats(v) for k, v in intervals.items()})
                gaps = columns["gap_ms"]
                result["metrics"][file.name]["startup_connected_to_first_present_ms"] = gaps[0] if gaps else None
                result["metrics"][file.name]["steady_gap_ms"] = stats(gaps[1:])
                result["metrics"][file.name]["steady_gaps_over_100ms"] = sum(long_gaps.values())
                result["metrics"][file.name]["steady_gaps_over_100ms_by_stage"] = long_gaps
                result["metrics"][file.name]["steady_gaps_over_250ms"] = sum(math.isfinite(x) and x > 250 for x in gaps[1:])
    for role in ("host", "viewer"):
        log = path / f"{role}.log"
        if not log.exists():
            continue
        text = log.read_text(encoding="utf-8-sig", errors="replace")
        result["results"][role] = [
            dict(re.findall(r"(\w+)=([^\s]+)", line))
            for line in text.splitlines() if line.startswith("NETWORK_RESULT")
        ]
        result["results"][role + "_startup"] = [
            line for line in text.splitlines() if line.startswith("STARTUP")
        ]
    output = path / "profile-summary.json"
    output.write_text(json.dumps(result, indent=2, allow_nan=False) + "\n", encoding="utf-8")
    print(output)


if __name__ == "__main__":
    if len(sys.argv) < 2:
        raise SystemExit("Usage: profile-network.py <run-directory> [...]")
    for argument in sys.argv[1:]:
        summarize(Path(argument))
