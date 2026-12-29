"""Check two RouteCheck summaries offline. Never read application identities."""

from pathlib import Path
import re
import sys


def read_report(path, role):
    with Path(path).open("rb") as stream:
        data = stream.read(4097)
    if len(data) > 4096:
        raise ValueError("oversize")
    lines = data.decode("ascii").splitlines()
    events = []
    observed = {1: set(), 2: set(), 3: set()}
    current = 0
    trial = None
    previous = 0
    for line in lines:
        stamp, body = line.split(" ", 1)
        if not stamp.isdigit() or int(stamp) < previous or int(stamp) > 330000:
            raise ValueError("time")
        previous = int(stamp)
        detail = re.fullmatch(r"step=([123]) event=(selected|presented|peer-tool|sent|received) ms=0", body)
        if detail:
            step, name = int(detail[1]), detail[2]
            if current != step or name in observed[step]:
                raise ValueError("invalid observation")
            observed[step].add(name)
        elif re.fullmatch(r"trial=[A-F0-9]{8}", body):
            if trial is not None or len(events) != (1 if role == "VIEWER" else 2):
                raise ValueError("trial")
            trial = body[6:]
        else:
            if re.fullmatch(r"step=[123] event=negotiating ms=0", body):
                current += 1
            events.append((previous, body))
    if not trial or trial == "00000000" or not events or events[0][1] != role:
        raise ValueError("role")
    pos = 1

    def take(pattern):
        nonlocal pos
        if pos >= len(events):
            raise ValueError("missing")
        stamp, text = events[pos]
        match = re.fullmatch(pattern, text)
        if not match:
            raise ValueError("event")
        pos += 1
        return stamp, match

    loss = None
    gaps = []
    for step in range(1, 4):
        if any(observed.values()):
            required = {"selected", "sent", "received"}
            if role == "VIEWER":
                required.add("presented")
            if not required <= observed[step]:
                raise ValueError("incomplete observation")
        take(f"step={step} event=negotiating ms=0")
        when, match = take(f"step={step} event=verified ms=([0-9]+)")
        elapsed = int(match[1])
        if role == "VIEWER" and step > 1:
            # Elapsed is measured at the native presentation, before the UI
            # receives the peer's confirmation. Allow for UI scheduling.
            if not 0 < elapsed <= when - loss + 1500:
                raise ValueError("gap")
            gaps.append(elapsed)
        elif elapsed:
            raise ValueError("unexpected timing")
        if step != 3:
            if role == "VIEWER":
                loss, _ = take(f"step={step} event=loss ms=0")
            take(f"step={step} event=detected ms=0")
    take("PASS")
    if pos != len(events):
        raise ValueError("trailing")
    return trial, gaps


def match_reports(viewer, host):
    a, gaps = read_report(viewer, "VIEWER")
    b, _ = read_report(host, "HOST")
    if a != b:
        raise ValueError("unpaired")
    return gaps


def host_transport(path):
    """Only check B's selected routes and RTCP evidence, never infer A's display time."""
    with Path(path).open("rb") as stream:
        data = stream.read(4097)
    if len(data) > 4096:
        raise ValueError("oversize")
    rows = iter(data.decode("ascii").splitlines())
    previous = 0

    def take(pattern):
        nonlocal previous
        match = re.fullmatch(r"([0-9]+) " + pattern, next(rows, ""))
        if not match or not previous <= int(match[1]) <= 330000:
            raise ValueError("incomplete host report")
        previous = int(match[1])
        return previous, match

    take("HOST_TRANSPORT")
    result = []
    for step in range(1, 4):
        negotiated, _ = take(f"step={step} event=negotiating ms=0")
        selected, _ = take(f"step={step} event=selected ms=0")
        confirmed, match = take(f"step={step} event=rtcp ms=([0-9]+)")
        elapsed = int(match[2])
        if step == 1:
            if elapsed:
                raise ValueError("unexpected timing")
        else:
            detection = detected - loss
            if not 0 < detection < elapsed <= 300000 or abs(elapsed - (confirmed - loss)) > 1500:
                raise ValueError("inconsistent recovery time")
            result.append(dict(detection_ms=detection, resume_to_grant_ms=negotiated-detected,
                               ice_ms=selected-negotiated, feedback_ms=confirmed-selected,
                               network_recovery_ms=elapsed))
        if step < 3:
            loss, _ = take(f"step={step} event=loss ms=0")
            detected, _ = take(f"step={step} event=detected ms=0")
    take("HOST_TRANSPORT_OK")
    if next(rows, None) is not None:
        raise ValueError("trailing")
    return result


if __name__ == "__main__":
    if len(sys.argv) == 3 and sys.argv[1] == "--host-probe":
        try:
            for target, detail in zip(("TURN_UDP", "TURN_TLS"), host_transport(sys.argv[2])):
                print("HOST_ONLY", target, detail)
        except (ValueError, OSError):
            sys.exit("UNVERIFIED - incomplete transport evidence")
        sys.exit(0)
    if len(sys.argv) != 3:
        sys.exit("Usage: python verify.py Route-A-....txt Route-B-....txt OR python verify.py --host-probe Route-B-....txt")
    try:
        udp, tls = match_reports(*sys.argv[1:])
    except (ValueError, OSError):
        sys.exit("UNVERIFIED - missing, mismatched or incomplete reports")
    print(f"PAIRED_ROUTE_REPORTS_OK p2p_to_udp_ms={udp} udp_to_tls_ms={tls}")
