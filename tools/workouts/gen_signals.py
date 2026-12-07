"""Writes the four signals of a workout session (spec 22, D4) as small WAV files.

The sounds are made here from sine waves, so they are the project's own: nothing is taken from a
sound library. Plain Python, no packages.

Usage: python -I tools/workouts/gen_signals.py Resources/Raw/workout
"""
import math
import os
import struct
import sys
import wave

RATE = 44100
PEAK = 0.55


def note(frequency, seconds, decay):
    """One soft bell-like note: a sine with a quiet octave above it, a short fade-in, a decay."""
    samples = []
    count = int(RATE * seconds)
    for i in range(count):
        t = i / RATE
        attack = min(1.0, t / 0.004)
        release = min(1.0, (seconds - t) / 0.012)
        envelope = attack * release * math.exp(-t / decay)
        wave_value = math.sin(2 * math.pi * frequency * t) + 0.22 * math.sin(4 * math.pi * frequency * t)
        samples.append(envelope * wave_value / 1.22)
    return samples


def silence(seconds):
    return [0.0] * int(RATE * seconds)


def mix(*parts):
    """Notes laid one after another; each part is (start in seconds, samples), so a note may ring over the next."""
    length = max(int(start * RATE) + len(samples) for start, samples in parts)
    out = [0.0] * length
    for start, samples in parts:
        offset = int(start * RATE)
        for i, value in enumerate(samples):
            out[offset + i] += value
    loudest = max(abs(v) for v in out) or 1.0
    return [v / loudest * PEAK for v in out]


A5, C5, E5, G5, C6, E6 = 880.0, 523.25, 659.25, 783.99, 1046.5, 1318.51

SIGNALS = {
    # An exercise begins: two notes up.
    'signal-start.wav': mix((0.0, note(A5, 0.16, 0.09)), (0.11, note(E6, 0.34, 0.14))),
    # Three seconds left: two short, quiet ticks.
    'signal-ending.wav': mix((0.0, note(1000.0, 0.06, 0.03)), (0.14, note(1000.0, 0.06, 0.03))),
    # A rest begins: the same two notes down, softer.
    'signal-rest.wav': mix((0.0, note(E6, 0.16, 0.08)), (0.11, note(A5, 0.40, 0.16))),
    # The session is over: four notes up, the last one left to ring.
    'signal-finish.wav': mix(
        (0.00, note(C5, 0.20, 0.10)),
        (0.11, note(E5, 0.20, 0.10)),
        (0.22, note(G5, 0.20, 0.10)),
        (0.33, note(C6, 0.62, 0.22))),
}


def main():
    folder = sys.argv[1]
    os.makedirs(folder, exist_ok=True)
    for name, samples in SIGNALS.items():
        samples = samples + silence(0.02)
        with wave.open(os.path.join(folder, name), 'wb') as out:
            out.setnchannels(1)
            out.setsampwidth(2)
            out.setframerate(RATE)
            out.writeframes(b''.join(struct.pack('<h', int(max(-1.0, min(1.0, v)) * 32767)) for v in samples))
        print(f'{name}: {len(samples) / RATE:.2f} s, {os.path.getsize(os.path.join(folder, name)) // 1024} KB')


if __name__ == '__main__':
    main()
