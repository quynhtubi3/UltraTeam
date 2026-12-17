"""Summarize real manual 1:N raw telemetry. No fabricated missing measurements."""
import argparse
import csv
import json
import math
from pathlib import Path


def rows(path):
    if not path.is_file():
        return []
    with path.open(encoding="utf-8-sig", newline="") as stream:
        return list(csv.DictReader(stream))


def number(value):
    try:
        result = float(str(value).replace(",", "."))
        return result if math.isfinite(result) else None
    except (ValueError, TypeError):
        return None


def values(data, key):
    return [value for row in data if (value := number(row.get(key))) is not None]


def percentile(data, fraction):
    return sorted(data)[max(0, math.ceil(len(data) * fraction) - 1)] if data else None


def distribution(data):
    return {"samples": len(data), "mean": sum(data) / len(data) if data else None,
            "p50": percentile(data, .5), "p95": percentile(data, .95),
            "p99": percentile(data, .99), "max": max(data) if data else None}


def summarize(directory):
    phases = rows(directory / "manual-phases.csv")
    resources = rows(directory / "manual-resources.csv")
    result = {"scope": "same physical computer, isolated localhost apps; uncontrolled desktop",
              "hardware": json.loads((directory / "manual-hardware.json").read_text(encoding="utf-8-sig")),
              "sessions": {}, "phases": [], "resources": {}}
    for remote in ("A", "C"):
        files = directory / f"manual-viewer-{remote}"
        media = rows(files / "media.csv")
        result["sessions"][remote] = {
            "presented": max(values(media, "presented_frames"), default=None),
            "decoded": max(values(media, "decoded_frames"), default=None),
            "queue_drops": max(values(media, "queue_drops"), default=None),
            "rtp_lost": max(values(media, "rtp_lost"), default=None),
            "diagnostic_rtt_ms": distribution(values(media, "diagnostic_rtt_ms")),
            "rtp_jitter_ms": distribution(values(media, "jitter_ms")),
            "native_cpu_percent_machine": distribution(values(media, "cpu_percent")),
        }
        presentations = rows(files / "media.presentations.csv")
        for index, phase in enumerate(phases):
            start, end = number(phase.get("start_us")), number(phase.get("end_us"))
            if start is None or end is None or end <= start:
                continue
            subset = [row for row in presentations if (t := number(row.get("present_us"))) is not None and start <= t < end]
            result["phases"].append({"index": index, "session": remote, "active": phase["active"] == remote,
                "seconds": (end - start) / 1e6, "presented_samples": len(subset),
                "presented_update_fps": len(subset) * 1e6 / (end - start) if presentations else None,
                "present_interval_ms": distribution(values(subset, "gap_ms")),
                "decode_ms": distribution(values(subset, "decode_ms")),
                "render_ms": distribution(values(subset, "render_ms")),
                "frame_queue_age_ms": distribution(values(subset, "frame_queue_age_ms"))})
    for role in sorted({row["role"] for row in resources}):
        data = [row for row in resources if row["role"] == role]
        result["resources"][role] = {
            "cpu_percent_machine": distribution(values(data, "cpu_percent_machine")),
            "private_bytes": distribution(values(data, "private_bytes")),
            "handles": distribution(values(data, "handles")), "threads": distribution(values(data, "threads"))}
    result["limits"] = ["Present-return is not visible display or input-to-display latency.",
        "Diagnostic RTT includes scheduling; this is not Internet or physical LAN performance.",
        "Static desktops legitimately emit fewer frames; update FPS is workload-dependent.",
        "GPU utilization/hardware codec execution, bitrate, actual frame-queue depth and input latency are not inferred.",
        "Short samples do not establish long-term leak freedom."]
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("directory", type=Path)
    arguments = parser.parse_args()
    result = summarize(arguments.directory)
    output = arguments.directory / "manual-summary.json"
    if output.exists():
        raise SystemExit("Refusing to overwrite an existing summary")
    output.write_text(json.dumps(result, ensure_ascii=False, indent=2, allow_nan=False), encoding="utf-8")
    print(output)
