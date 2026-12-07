"""Generate NanoNeuro shared UI sound assets (48 kHz, 16-bit mono WAV)."""
import math
import os
import shutil
import struct
import wave

SAMPLE_RATE = 48000


def write_wav(path: str, samples: list[float]) -> None:
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with wave.open(path, "wb") as wf:
        wf.setnchannels(1)
        wf.setsampwidth(2)
        wf.setframerate(SAMPLE_RATE)
        frames = bytearray()
        for s in samples:
            clamped = max(-1.0, min(1.0, s))
            frames.extend(struct.pack("<h", int(clamped * 32767)))
        wf.writeframes(bytes(frames))


def gen_complete() -> list[float]:
    # ~90 ms: 2 ms click transient + 1.8 kHz sine with exponential decay (tau ~ 25 ms), peak ~ -18 dBFS
    duration = 0.090
    n = int(SAMPLE_RATE * duration)
    peak = 10 ** (-18.0 / 20.0)  # ~0.1259
    tau = 0.025
    samples: list[float] = []
    for i in range(n):
        t = i / SAMPLE_RATE
        # 2 ms click transient (band-limited impulse via damped 3.6 kHz + 5.2 kHz)
        click = 0.0
        if t < 0.002:
            click_env = math.sin(math.pi * t / 0.002)
            click = 0.45 * click_env * (math.sin(2 * math.pi * 3400 * t) + 0.5 * math.sin(2 * math.pi * 5100 * t))
        tone_env = math.exp(-t / tau)
        # Fade out last 8 ms to zero crossing safety
        if t > duration - 0.008:
            tone_env *= (duration - t) / 0.008
        tone = math.sin(2 * math.pi * 1800.0 * t) * tone_env
        samples.append(peak * (0.75 * tone + click))
    return samples


def gen_phase() -> list[float]:
    # ~1.2 s: soft bell with partials at 660, 990, 1320 Hz, 10 ms attack, exponential decay, ~ -16 dBFS
    duration = 1.2
    n = int(SAMPLE_RATE * duration)
    peak = 10 ** (-16.0 / 20.0)  # ~0.1585
    attack = 0.010
    samples: list[float] = []
    for i in range(n):
        t = i / SAMPLE_RATE
        atk = min(1.0, t / attack)
        s = (
            0.60 * math.sin(2 * math.pi * 660.0 * t) * math.exp(-t / 0.42)
            + 0.28 * math.sin(2 * math.pi * 990.0 * t) * math.exp(-t / 0.30)
            + 0.14 * math.sin(2 * math.pi * 1320.0 * t) * math.exp(-t / 0.20)
        )
        tail = 1.0
        if t > duration - 0.040:
            tail = max(0.0, (duration - t) / 0.040)
        samples.append(peak * atk * tail * s)
    return samples


def gen_error() -> list[float]:
    # ~260 ms: two low pulses (220 Hz, then 180 Hz) of 90 ms each with a 40 ms gap, ~ -18 dBFS
    duration = 0.260
    n = int(SAMPLE_RATE * duration)
    peak = 10 ** (-18.0 / 20.0)
    samples: list[float] = []
    for i in range(n):
        t = i / SAMPLE_RATE
        val = 0.0
        if 0.0 <= t < 0.090:
            u = t / 0.090
            env = math.sin(math.pi * u) ** 0.6
            val = env * (0.85 * math.sin(2 * math.pi * 220.0 * t) + 0.15 * math.sin(2 * math.pi * 440.0 * t))
        elif 0.130 <= t < 0.220:
            local_t = t - 0.130
            u = local_t / 0.090
            env = math.sin(math.pi * u) ** 0.6
            val = env * (0.85 * math.sin(2 * math.pi * 180.0 * local_t) + 0.15 * math.sin(2 * math.pi * 360.0 * local_t))
        samples.append(peak * val)
    return samples


def main() -> None:
    repo_win = r"D:\gits\NanoNeuroSchedule"
    repo_and = r"D:\gits\NanoNeuroWorkCenter\android"

    win_dir = os.path.join(repo_win, "src", "NanoNeuroSchedule", "Assets", "Sounds")
    and_dir = os.path.join(repo_and, "app", "src", "main", "res", "raw")

    files = {
        "complete.wav": gen_complete(),
        "phase.wav": gen_phase(),
        "error.wav": gen_error(),
    }

    for name, data in files.items():
        win_path = os.path.join(win_dir, name)
        and_path = os.path.join(and_dir, f"nn_{name}")
        write_wav(win_path, data)
        os.makedirs(and_dir, exist_ok=True)
        shutil.copyfile(win_path, and_path)
        print(f"Generated {win_path} and {and_path} ({len(data)} samples)")


if __name__ == "__main__":
    main()
