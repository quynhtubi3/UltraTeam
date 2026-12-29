import tempfile
from pathlib import Path
import unittest

from verify import host_transport, match_reports


def example(viewer, detailed=True):
    rows = ["1 VIEWER" if viewer else "1 HOST"]
    for step in range(1, 4):
        start = step * 20000
        rows.append(f"{start} step={step} event=negotiating ms=0")
        if detailed:
            markers = ["selected", "presented", "sent", "received"] if viewer else [
                "selected", "received", "sent", "peer-tool"]
            for offset, marker in enumerate(markers, 1):
                rows.append(f"{start+offset} step={step} event={marker} ms=0")
        gap = (4300 if step == 2 else 6600) if viewer and step > 1 else 0
        rows.append(f"{start+100} step={step} event=verified ms={gap}")
        if step < 3:
            if viewer:
                rows.append(f"{start+7200} step={step} event=loss ms=0")
            rows.append(f"{start+11000} step={step} event=detected ms=0")
    rows.append("68000 PASS")
    rows.insert(1 if viewer else 2, "2 trial=ABCD0123" if viewer else "20000 trial=ABCD0123")
    return "\n".join(rows)


class PairedReports(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.a = Path(directory.name, "A.txt")
        self.b = Path(directory.name, "B.txt")

    def verify(self, a, b):
        self.a.write_text(a, encoding="ascii")
        self.b.write_text(b, encoding="ascii")
        return match_reports(self.a, self.b)

    def test_pairs(self):
        for detailed in (True, False):
            self.assertEqual(self.verify(example(True, detailed), example(False, detailed)), [4300, 6600])

    def test_no_false_success(self):
        a, b = example(True), example(False)
        for invalid in (a.replace("ABCD0123", "EF450123"), a.replace("step=2", "step=3"),
                        a.replace("event=loss", "event=detected"), a.replace("ms=4300", "ms=0"),
                        a.replace("ms=6600", "ms=19000"), a.replace("PASS", "INCOMPLETE"),
                        a.replace("event=presented", "event=selected"), a + "\n69000 PASS",
                        b, a[:30], a * 20):
            with self.assertRaises(ValueError):
                self.verify(invalid, b)

    def test_host_only(self):
        rows = ["5 HOST_TRANSPORT"]
        for step in range(1, 4):
            t = step * 14000
            rows += [f"{t} step={step} event=negotiating ms=0",
                     f"{t+300} step={step} event=selected ms=0",
                     f"{t+500} step={step} event=rtcp ms={0 if step==1 else 7000}"]
            if step < 3:
                rows += [f"{t+7500} step={step} event=loss ms=0",
                         f"{t+12500} step={step} event=detected ms=0"]
        rows.append("53000 HOST_TRANSPORT_OK")
        good = "\n".join(rows)
        self.b.write_text(good, encoding="ascii")
        result = host_transport(self.b)
        self.assertEqual([r["network_recovery_ms"] for r in result], [7000, 7000])
        self.assertEqual([r["detection_ms"] for r in result], [5000, 5000])
        with self.assertRaises(ValueError):
            self.verify(example(True), good)
        for invalid in (good.replace("rtcp", "verified"), good.replace("7000", "1000"),
                        good.replace("HOST_TRANSPORT_OK", "INCOMPLETE"), good.replace("step=3", "step=2"),
                        good.replace("loss", "detected"), good + "\n53001 HOST_TRANSPORT_OK"):
            self.b.write_text(invalid, encoding="ascii")
            with self.assertRaises(ValueError):
                host_transport(self.b)


if __name__ == "__main__":
    unittest.main()
