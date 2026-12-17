"""Compare two verbose CTest logs without exporting endpoint or credential data."""
import argparse
import re
from pathlib import Path

CASES = {
    "midstream": ("Đối chứng, tắt phát hiện sớm", 0),
    "early": ("Bật phát hiện sớm", 0),
    "dual": ("2 phiên mới", 1),
    "dual_partial": ("2 phiên, ít phản hồi", 1),
    "dual_warm": ("2 phiên ổn định", 1),
    "chain": ("2 phiên, chuyển tuyến liên tiếp", 1),
    "dual_udp_resume": ("2 phiên, khôi phục UDP", 1),
    "triple": ("3 phiên ổn định", 2),
    "quad": ("4 phiên ổn định", 3),
    "quad_rotate": ("4 phiên, TLS bị chặn, UDP thứ hai", 3),
}


def read_run(path, cases=CASES):
    raw = path.read_bytes()
    log = raw.decode("utf-16" if raw.startswith(b"\xff\xfe") else "utf-8-sig")
    rows = {}
    for key, (_, siblings) in cases.items():
        name = f"turn_{key}_h264"
        ids = re.findall(rf"Start\s+(\d+): {name}\s", log)
        if len(ids) != 1 or not re.search(rf"Test\s+#{ids[0]}: {name} [ .]*Passed\b", log):
            raise ValueError(f"{path.name}: {name} missing, repeated or failed")
        lines = re.findall(rf"^{ids[0]}: (.*)$", log, re.M)
        block = "\n".join(lines)
        cut = re.findall(r"UDP_CUT .*detect_ms=(\d+)", block)
        first = re.findall(r"UDP_TO_(?:UDP|FIXTURE) first_frame_ms=(\d+)", block)
        if key == "quad_gap":
            if cut or first or "GAP_RECOVERED same_peer=1 gap_ms=1600 frames=331" not in block:
                raise ValueError(f"{name}: expected recovery on the same peer")
            cut, first = ["0"], ["0"]
        elif len(cut) != 1 or len(first) != 1 or int(first[0]) < int(cut[0]):
            raise ValueError(f"{name}: invalid time sequence")
        elif "VIDEO_OK frames=150 relay=both reverse=ok" not in block:
            raise ValueError(f"{name}: no verified recovery")
        if key == "quad_stable" and not 3000 <= int(cut[0]) < 4000:
            raise ValueError(f"{name}: invalid detection window")
        blocked = re.search(r"ALTERNATE_UDP_OK blocked_tls=(\d+)", block)
        if key == "quad_rotate" and (not blocked or int(blocked[1]) < 2):
            raise ValueError(f"{name}: missing TLS block evidence")
        peers = re.findall(r"SIBLING frames=(\d+)/(\d+) max_gap_us=(\d+) p95_gap_us=(\d+) .*new_alarm=0 slot=(\d+) reverse=ok", block)
        if sorted(int(p[4]) for p in peers) != list(range(1, siblings+1)):
            raise ValueError(f"{name}: incomplete sibling evidence")
        if any(a != b or int(a) == 0 for a,b,*_ in peers):
            raise ValueError(f"{name}: missing sibling frames")
        rows[key] = (int(cut[0]), int(first[0]), sum(int(p[0]) for p in peers),
                     max((int(p[3]) for p in peers), default=0)/1000,
                     max((int(p[2]) for p in peers), default=0)/1000)
    return rows


def stable_summary(path):
    rows = read_run(path, {"quad_stable": ("", 3), "quad_gap": ("", 3)})
    detect, first, peers, _, gap = rows["quad_stable"]
    short = rows["quad_gap"]
    return [
        "", "## Bốn phiên sau chuỗi phản hồi nhanh", "",
        f"- Khi cắt hẳn UDP, máy phát phát hiện sau {detect} ms. Máy nhận có khung đầu sau {first} ms. Ba phiên khác nhận đủ {peers} khung, khoảng cách lớn nhất {gap:.2f} ms.",
        f"- Khi gián đoạn 1.600 ms, khung hình kế tiếp đến trên cùng kết nối. Ba phiên khác nhận đủ {short[2]} khung, khoảng cách lớn nhất {short[4]:.2f} ms.",
        "- Đây là hai kịch bản bổ sung chỉ đo trên bản đang xét. Không đối chiếu trực tiếp với bài bốn phiên có thời gian chạy trước khi cắt ngắn hơn.",
    ]


def compare(base, current, check_stable=False):
    old, new = read_run(base), read_run(current)
    lines = [
        "# Khôi phục khi mất UDP trên đường truyền mô phỏng",
        "",
        f"So sánh {base.stem} với {current.stem}. Mỗi kịch bản chạy một lần trên mỗi bản.",
        "Thời gian tính bằng ms kể từ khi cắt UDP. Chênh lệch âm nghĩa là nhận lại hình sớm hơn.",
        "",
        "| Kịch bản | Phát hiện mới | Khung đầu cũ | Khung đầu mới | Chênh | Khung phiên khác | P95 cao nhất | Khoảng ngắt lớn nhất |",
        "|---|---:|---:|---:|---:|---:|---:|---:|",
    ]
    for key, (label, _) in CASES.items():
        detect, first, count, p95, gap = new[key]
        previous = old[key][1]
        others = f"{count} | {p95:.2f} | {gap:.2f}" if count else "— | — | —"
        lines.append(f"| {label} | {detect} | {previous} | {first} | {first-previous:+d} | {others} |")
    lines.extend(["", "## Thời gian từ khi phát hiện sự cố đến khung hình đầu", "",
                  "Lấy thời điểm nhận khung đầu trừ thời điểm phát hiện. Phần này bao gồm dựng lại kết nối và truyền khung đầu trong mô phỏng.", "",
                  "| Kịch bản | Cũ (ms) | Mới (ms) | Chênh (ms) | P95 phiên khác cũ → mới (ms) |",
                  "|---|---:|---:|---:|---:|"])
    for key, (label, siblings) in CASES.items():
        before = old[key][1] - old[key][0]
        after = new[key][1] - new[key][0]
        gaps = f"{old[key][3]:.2f} → {new[key][3]:.2f}" if siblings else "—"
        lines.append(f"| {label} | {before} | {after} | {after-before:+d} | {gaps} |")
    lines.extend(["", "Mỗi đường phục hồi đã nhận đủ 150 khung và kiểm tra chiều về. Các phiên còn lại nhận đủ khung, không có báo động mới.",
                  "Bài UDP thứ hai bắt đầu từ lần chọn tuyến dự phòng. Thời gian không bao gồm lần thử trước.",
                  "Đo tại đầu nhận WebRTC cục bộ. Chưa tính thời gian xác thực lại với máy chủ, giải mã, hiển thị và phản hồi chuột trên hai máy thật."])
    if check_stable:
        lines.extend(stable_summary(current))
    return "\n".join(lines) + "\n"


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("baseline", type=Path)
    parser.add_argument("candidate", type=Path)
    parser.add_argument("report", type=Path)
    parser.add_argument("--check-stable", action="store_true")
    args = parser.parse_args()
    args.report.write_text(compare(args.baseline, args.candidate, args.check_stable), encoding="utf-8")
