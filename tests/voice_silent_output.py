"""Optional Windows check of the local Release DLL. Silent output, no camera or microphone."""
from contextlib import ExitStack
import ctypes
from pathlib import Path
import time


def measure(dll, count):
    silence = ctypes.create_string_buffer(640)
    with ExitStack() as resources:
        outputs = []
        for _ in range(count):
            device = dll.deviceOpen(3)  # playback only
            if not device:
                raise RuntimeError("Default output unavailable")
            resources.callback(dll.deviceClose, device, 3)
            outputs.append(device)
        stats = [[0, 0, 0] for _ in outputs]
        start = time.perf_counter()
        for frame in range(200):
            time.sleep(max(0, start + 0.020 * frame - time.perf_counter()))
            for index, output in enumerate(outputs):
                status = dll.tryPlayVoice(output, silence)
                if status not in (0, 1, 2):
                    raise RuntimeError("Unexpected device status")
                stats[index][status] += 1
        time.sleep(0.1)
        for index, (errors, accepted, full) in enumerate(stats):
            print(f"WinMM streams={count} slot={index} offered=200 accepted={accepted} full={full} error={errors}")
        return all(errors == 0 and accepted >= 196 for errors, accepted, _ in stats)


def main():
    path = Path(__file__).resolve().parents[1] / "build/call/Release/ChatDevices.dll"
    dll = ctypes.WinDLL(str(path))
    dll.deviceOpen.argtypes = [ctypes.c_int]
    dll.deviceOpen.restype = ctypes.c_void_p
    dll.tryPlayVoice.argtypes = [ctypes.c_void_p, ctypes.c_void_p]
    dll.tryPlayVoice.restype = ctypes.c_int
    dll.deviceClose.argtypes = [ctypes.c_void_p, ctypes.c_int]
    dll.deviceClose.restype = None
    single = measure(dll, 1)
    multiple = measure(dll, 4)
    return 0 if single and multiple else 1


if __name__ == "__main__":
    raise SystemExit(main())
