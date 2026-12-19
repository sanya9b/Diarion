"""Records the voice of a workout session (spec 22, D4): one small audio file per line and language.

The voice is recorded ahead, not synthesized on the phone: the phone's own synthesizer put the
stresses of Ukrainian words in the wrong places (owner, 2026-12-07). Every line is said once by
Gemini-TTS on Vertex AI and kept in the repository, so the app says the same thing on every phone
and needs no network to say it.

What is said lives in the app's resources. How it is said - the voice, the manner, and the stress
marks the generator is given - lives in voice.json beside this file. voice-lock.json remembers
what each kept clip was made from: a line whose words, voice or pronunciation changed is recorded
again, everything else is left alone.

From the repository root:

    python tools/workouts/gen_voice.py                       record what is missing or out of date
    python tools/workouts/gen_voice.py --check               record nothing; fail if anything is missing or stale
    python tools/workouts/gen_voice.py --redo uk:exercise-squat ...
                                                             record these again (a wrong stress, a slip of the tongue)
    python tools/workouts/gen_voice.py --verify              have a listening model write down every clip; list what differs
    python tools/workouts/gen_voice.py --verify --only uk:exercise-squat ...
                                                             the same for a few lines, after recording them again
    python tools/workouts/gen_voice.py --page D:/somewhere/voice.html
                                                             a page for listening to every clip, outside the repository

Recording and verifying need the google-genai package, Application Default Credentials and
GOOGLE_CLOUD_PROJECT (the calls are billed to that project) and ffmpeg (on PATH, or its path in
FFMPEG). --check and --page need nothing but Python. Only the words of the lines leave the machine.
"""
import argparse
import array
import concurrent.futures
import hashlib
import html
import io
import json
import math
import os
import re
import subprocess
import sys
import time
import unicodedata
import wave
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
HERE = Path(__file__).resolve().parent
CONFIG = HERE / "voice.json"
LOCK = HERE / "voice-lock.json"
CLIPS = ROOT / "Resources" / "Raw" / "workout" / "voice"
CATALOG = ROOT / "Diarion.Core" / "Resources" / "Workouts" / "workout-catalog.json"
RESOURCES = {
    "en": ROOT / "Diarion.Core" / "Resources" / "Localization" / "AppResources.resx",
    "uk": ROOT / "Diarion.Core" / "Resources" / "Localization" / "AppResources.uk.resx",
}

RATE = 24000                  # what the generator returns: 16-bit mono
STRESS = "\u0301"             # the combining acute the pronunciations carry

# The ids and their words are WorkoutCueScript's (Diarion.Core); the test keeps the two in step.
FIXED = {
    "get-ready": "WorkoutCueGetReady",
    "rest-next": "WorkoutCueRestNext",
    "halfway": "WorkoutCueHalfway",
    "switch-side": "WorkoutCueSwitchSide",
    "three": "WorkoutCueThree",
    "two": "WorkoutCueTwo",
    "one": "WorkoutCueOne",
    "finished": "WorkoutCueFinished",
}
LEAD_INS = ("get-ready", "rest-next")      # said before the name of an exercise, which is a clip of its own
COUNTED = ("three", "two", "one")          # a second apart on the clock, so each has to fit well inside one
EXERCISE = "exercise-"


def resource_key(prefix, ident):
    """WorkoutText.ResourceKey: 'glute-bridge' -> prefix + 'GluteBridge'."""
    return prefix + "".join(word[:1].upper() + word[1:] for word in ident.split("-"))


def read_resources(path):
    return {node.get("name"): (node.findtext("value") or "") for node in ET.parse(path).getroot().iter("data")}


def lines_of(language):
    """Every line the voice can say in a language: id -> words, in the order of the script."""
    strings = read_resources(RESOURCES[language])
    out = {}
    for ident, key in FIXED.items():
        words = strings[key]
        if ident in LEAD_INS:
            if not words.rstrip().endswith("{0}"):
                raise SystemExit(f"{language}: {key} no longer ends with the name of the exercise; the clips are joined in that order")
            words = words.replace("{0}", "").strip()
        out[ident] = words
    catalog = json.loads(CATALOG.read_text(encoding="utf-8"))
    for exercise in catalog["exercises"]:
        out[EXERCISE + exercise["id"]] = strings[resource_key("WorkoutCatalogExercise", exercise["id"])]
    return out


def plain(text):
    return unicodedata.normalize("NFC", text.replace(STRESS, ""))


def recipe(config, language, ident, words):
    """What a clip is made from. Two clips with the same recipe need not be recorded twice."""
    voice = config["languages"][language]
    say = voice.get("say", {}).get(ident, words)
    if plain(say) != unicodedata.normalize("NFC", words):
        raise SystemExit(f"{language}:{ident}: the pronunciation '{say}' is not the words '{words}' with stress marks; fix voice.json")
    return {"words": words, "say": say, "voice": voice["voice"], "style": voice["style"], "model": config["model"]}


def fingerprint(made_from):
    return hashlib.sha256(json.dumps(made_from, ensure_ascii=False, sort_keys=True).encode("utf-8")).hexdigest()[:16]


def clip_path(language, ident):
    return CLIPS / language / f"{ident}.m4a"


def load_lock():
    return json.loads(LOCK.read_text(encoding="utf-8")) if LOCK.exists() else {}


def save_lock(lock):
    text = json.dumps(lock, ensure_ascii=False, indent=2, sort_keys=True) + "\n"
    LOCK.write_bytes(text.encode("utf-8"))


def stale(config, lock):
    """(language, id, recipe) of every clip that is missing or was made from something else."""
    out = []
    for language in config["languages"]:
        for ident, words in lines_of(language).items():
            made_from = recipe(config, language, ident, words)
            kept = lock.get(language, {}).get(ident)
            if kept is None or kept.get("fingerprint") != fingerprint(made_from) or not clip_path(language, ident).exists():
                out.append((language, ident, made_from))
    return out


def strays(config):
    """Clips nothing asks for any more."""
    wanted = {clip_path(language, ident) for language in config["languages"] for ident in lines_of(language)}
    return sorted(path for path in CLIPS.glob("*/*.m4a") if path not in wanted)


# -- the sound ---------------------------------------------------------------------------------

def window_peaks(samples, size):
    return [max(abs(s) for s in samples[i:i + size]) for i in range(0, len(samples), size)]


def tidy(pcm, tail_silence):
    """Cuts the silence off both ends, brings the loudness to one level, softens the edges."""
    samples = array.array("h")
    samples.frombytes(pcm[:len(pcm) // 2 * 2])
    if sys.byteorder == "big":
        samples.byteswap()
    if not samples:
        return samples

    size = RATE // 200                                   # 5 ms
    peaks = window_peaks(samples, size)
    floor = 330                                          # about -40 dBFS: breath and hiss stay below
    loud = [i for i, peak in enumerate(peaks) if peak > floor]
    if not loud:
        return array.array("h")
    start = max(0, loud[0] * size - int(0.03 * RATE))
    end = min(len(samples), (loud[-1] + 1) * size + int(0.08 * RATE))
    cut = samples[start:end]

    # loudness of the spoken part only, so a clip with a pause in it is not turned up
    frame = RATE // 50
    spoken = []
    for i in range(0, len(cut) - frame + 1, frame):
        power = sum(s * s for s in cut[i:i + frame]) / frame
        if power > 330 * 330:
            spoken.append(power)
    level = math.sqrt(sum(spoken) / len(spoken)) if spoken else 1.0
    gain = (32768 * 10 ** (-20 / 20)) / level            # the spoken part at -20 dBFS
    top = max(abs(s) for s in cut)
    gain = min(gain, (32768 * 10 ** (-1.5 / 20)) / top)  # and nothing above -1.5 dBFS

    fade_in, fade_out = int(0.005 * RATE), int(0.03 * RATE)
    count = len(cut)
    out = array.array("h", bytes(2 * int(0.02 * RATE)))
    for i, s in enumerate(cut):
        edge = min(1.0, i / fade_in, (count - 1 - i) / fade_out)
        out.append(int(max(-32767, min(32767, round(s * gain * edge)))))
    out.extend(array.array("h", bytes(2 * int(tail_silence * RATE))))
    return out


def encode(samples, path):
    """AAC in an m4a: both phones play it, and a line weighs a few kilobytes."""
    path.parent.mkdir(parents=True, exist_ok=True)
    data = array.array("h", samples)
    if sys.byteorder == "big":
        data.byteswap()
    ffmpeg = os.environ.get("FFMPEG", "ffmpeg")
    command = [ffmpeg, "-hide_banner", "-loglevel", "error", "-y", "-f", "s16le", "-ar", str(RATE), "-ac", "1", "-i", "pipe:0",
               "-c:a", "aac", "-b:a", "48k", "-map_metadata", "-1", "-fflags", "+bitexact", "-flags:a", "+bitexact",
               "-movflags", "+faststart", str(path)]
    subprocess.run(command, input=data.tobytes(), check=True)


def decode(path):
    """A clip as plain samples, 16 kHz mono, for a listener."""
    ffmpeg = os.environ.get("FFMPEG", "ffmpeg")
    command = [ffmpeg, "-hide_banner", "-loglevel", "error", "-i", str(path), "-f", "s16le", "-ar", "16000", "-ac", "1", "pipe:1"]
    return subprocess.run(command, capture_output=True, check=True).stdout


def as_wav(pcm, rate):
    import io
    import wave
    buffer = io.BytesIO()
    with wave.open(buffer, "wb") as out:
        out.setnchannels(1)
        out.setsampwidth(2)
        out.setframerate(rate)
        out.writeframes(pcm)
    return buffer.getvalue()


def letters(text):
    return sum(1 for ch in plain(text) if ch.isalpha())


def plausible(ident, words, seconds):
    """A clip far too short was cut off; one far too long had the manner read out with the words."""
    count = letters(words)
    if ident in COUNTED and seconds > 0.9:
        return False
    return 0.035 * count + 0.15 <= seconds <= 0.17 * count + 0.9


# -- the generator -----------------------------------------------------------------------------

def client():
    from google import genai
    project = os.environ["GOOGLE_CLOUD_PROJECT"]
    location = os.environ.get("GOOGLE_CLOUD_LOCATION", "global")
    try:
        return genai.Client(enterprise=True, project=project, location=location)
    except TypeError:
        return genai.Client(vertexai=True, project=project, location=location)


def samples_of(data):
    """Raw 16-bit mono samples, whatever the service wrapped them in: the newer models answer with a whole WAV file."""
    if data[:4] != b"RIFF":
        return data
    with wave.open(io.BytesIO(data), "rb") as sound:
        if (sound.getnchannels(), sound.getsampwidth(), sound.getframerate()) != (1, 2, RATE):
            raise RuntimeError("the service answered with a sound that is not 16-bit mono at 24 kHz")
        return sound.readframes(sound.getnframes())


def speak(api, config, language, made_from):
    from google.genai import types
    say = made_from["say"]
    if say[-1:] not in ".!?:":
        say += "."                                      # a name said alone ends like a sentence
    if made_from["model"].startswith("gemini-2.5"):
        # The 2.5 models take the manner as words before the line, and the voice as a prebuilt one.
        contents = f"{made_from['style']}: {say}"
        speech = types.SpeechConfig(
            language_code=config["languages"][language]["locale"],
            voice_config=types.VoiceConfig(prebuilt_voice_config=types.PrebuiltVoiceConfig(voice_name=made_from["voice"])),
        )
    else:
        # The newer ones read the line as it stands: the manner rides on the part, the voice is named outright.
        part = types.Part(text=say, speech_metadata=types.SpeechMetadata(style=made_from["style"]))
        contents = [types.Content(role="user", parts=[part])]
        speech = types.SpeechConfig(voice_config=types.VoiceConfig(voice=made_from["voice"]))
    response = api.models.generate_content(
        model=made_from["model"],
        contents=contents,
        config=types.GenerateContentConfig(response_modalities=["AUDIO"], speech_config=speech),
    )
    parts = response.candidates[0].content.parts or []
    return samples_of(b"".join(part.inline_data.data for part in parts if getattr(part, "inline_data", None)))


def record(api, config, language, ident, made_from, attempts=4):
    tail = 0.18 if ident in LEAD_INS else 0.0
    problem = "nothing came back"
    for attempt in range(attempts):
        try:
            samples = tidy(speak(api, config, language, made_from), tail)
        except Exception as error:                      # the service is busy, or refused this once
            problem = f"{type(error).__name__}: {str(error)[:120]}"
            time.sleep(4 * (attempt + 1))
            continue
        seconds = len(samples) / RATE - tail
        if samples and plausible(ident, made_from["words"], seconds):
            encode(samples, clip_path(language, ident))
            return round(len(samples) / RATE, 2)
        problem = f"{seconds:.2f} s is not a believable length for '{made_from['words']}'"
    raise RuntimeError(f"{language}:{ident}: {problem}")


def record_all(config, lock, todo, workers):
    api = client()
    failed = []

    def one(item):
        language, ident, made_from = item
        return item, record(api, config, language, ident, made_from)

    with concurrent.futures.ThreadPoolExecutor(workers) as pool:
        futures = [pool.submit(one, item) for item in todo]
        for done in concurrent.futures.as_completed(futures):
            try:
                (language, ident, made_from), seconds = done.result()
            except Exception as error:
                failed.append(str(error))
                print("FAILED", error, flush=True)
                continue
            lock.setdefault(language, {})[ident] = {**made_from, "fingerprint": fingerprint(made_from), "seconds": seconds}
            save_lock(lock)
            print(f"recorded {language}:{ident}  {seconds:.2f} s  {made_from['say']}", flush=True)
    return failed


# -- checking by ear, as far as a machine has one -----------------------------------------------

HEAR = {
    "uk": "Запиши дослівно, що сказано в записі, українською. Відповідь: лише цей текст, одним рядком.",
    "en": "Write down verbatim what is said in the recording. Answer with that text only, on one line.",
}


def bare(text):
    return re.sub(r"[^\w]+", " ", plain(text).lower().replace("\u2019", "").replace("'", "")).split()


def hearings(language):
    """What a listener is played: the lines as a session says them, never a lone word.

    A listening model makes things up when it is given half a second of sound, and hears a name
    well when it comes after its lead-in. So every name is played after "rest, next", and the
    short lines are played in a row.
    """
    names = [ident for ident in lines_of(language) if ident.startswith(EXERCISE)]
    groups = [("rest-next", name) for name in names]
    groups.append(("get-ready", names[0]))
    groups.append(("three", "two", "one"))
    groups.append(("halfway", "switch-side", "finished"))
    return groups


def verify(config, lock, model, workers, only=(), attempts=3):
    """A listening model writes down what it hears; the lines it heard differently are listed.

    It hears words, not stress: where the stress falls only a person can tell. A line is taken
    as said right when one hearing out of a few gives its words; a listener that mishears is
    common, one that mishears into exactly the right words is not.
    """
    from google.genai import types
    api = client()
    gap = bytes(2 * int(0.35 * 16000))

    def one(language, group):
        words = lines_of(language)
        expected = " ".join(words[ident] for ident in group)
        sound = as_wav(gap + gap.join(decode(clip_path(language, ident)) for ident in group) + gap, 16000)
        heard = []
        for _ in range(attempts):
            try:
                response = api.models.generate_content(
                    model=model,
                    contents=[types.Part.from_bytes(data=sound, mime_type="audio/wav"), HEAR[language]],
                    config=types.GenerateContentConfig(temperature=0),
                )
                heard.append((response.text or "").strip())
            except Exception as error:
                heard.append(f"<{type(error).__name__}>")
                time.sleep(3)
                continue
            if bare(heard[-1]) == bare(expected):
                return language, group, expected, None
        return language, group, expected, heard

    jobs = [(language, group) for language in config["languages"] for group in hearings(language)
            if all(clip_path(language, ident).exists() for ident in group)
            and (not only or any(f"{language}:{ident}" in only for ident in group))]
    suspects = []
    with concurrent.futures.ThreadPoolExecutor(workers) as pool:
        for language, group, expected, heard in pool.map(lambda job: one(*job), jobs):
            name = f"{language}:{'+'.join(group)}"
            if heard is None:
                print(f"ok    {name}", flush=True)
                continue
            print(f"DIFF  {name}  '{expected}'  heard {heard}", flush=True)
            suspects.append(name)
    return suspects


# -- a page to listen to ------------------------------------------------------------------------

def page(config, lock, target):
    rows = []
    for language in config["languages"]:
        voice = config["languages"][language]
        rows.append(f"<h2>{html.escape(language)} · {html.escape(voice['voice'])}</h2><table>")
        for ident in lines_of(language):
            kept = lock.get(language, {}).get(ident, {})
            source = clip_path(language, ident).as_uri()
            rows.append(
                f"<tr><td><audio controls preload='none' src='{html.escape(source)}'></audio></td>"
                f"<td class='say'>{html.escape(kept.get('say', '?'))}</td>"
                f"<td class='id'>{html.escape(language)}:{html.escape(ident)}</td></tr>")
        rows.append("</table>")
    body = "\n".join(rows)
    text = f"""<!doctype html>
<html lang="uk"><meta charset="utf-8"><title>Workout voice</title>
<style>
body {{ font: 16px/1.4 system-ui, sans-serif; margin: 24px; background: #f4efe6; color: #22282c; }}
table {{ border-collapse: collapse; }} td {{ padding: 4px 12px 4px 0; vertical-align: middle; }}
.say {{ font-size: 18px; }} .id {{ color: #6b7378; font-family: ui-monospace, monospace; font-size: 13px; }}
audio {{ height: 32px; width: 260px; }}
</style>
<h1>Workout voice</h1>
<p>The mark ´ shows where the stress was asked for. A line that sounds wrong is recorded again with
<code>python tools/workouts/gen_voice.py --redo &lt;id&gt;</code>.</p>
{body}
</html>
"""
    Path(target).parent.mkdir(parents=True, exist_ok=True)
    Path(target).write_bytes(text.encode("utf-8"))


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--check", action="store_true")
    parser.add_argument("--redo", nargs="+", default=[], metavar="LANGUAGE:ID")
    parser.add_argument("--verify", action="store_true")
    parser.add_argument("--only", nargs="+", default=[], metavar="LANGUAGE:ID", help="with --verify: listen to these lines only")
    parser.add_argument("--listener", default="gemini-2.5-pro")
    parser.add_argument("--page", metavar="FILE")
    parser.add_argument("--workers", type=int, default=3)
    args = parser.parse_args()

    config = json.loads(CONFIG.read_text(encoding="utf-8"))
    lock = load_lock()

    if args.page:
        page(config, lock, args.page)
        print("page:", args.page)
        return 0

    if args.verify:
        suspects = verify(config, lock, args.listener, args.workers, set(args.only))
        print(f"{len(suspects)} heard differently" + (": " + " ".join(suspects) if suspects else ""))
        return 0

    todo = stale(config, lock)
    extra = strays(config)
    if args.check:
        for language, ident, _ in todo:
            print(f"missing or stale: {language}:{ident}")
        for path in extra:
            print(f"not asked for: {path.relative_to(ROOT).as_posix()}")
        return 1 if todo or extra else 0

    wanted = set(args.redo)
    known = {f"{language}:{ident}" for language in config["languages"] for ident in lines_of(language)}
    if wanted - known:
        raise SystemExit("no such line: " + " ".join(sorted(wanted - known)))
    pending = {(language, ident) for language, ident, _ in todo}
    for name in wanted:
        language, ident = name.split(":", 1)
        if (language, ident) not in pending:
            todo.append((language, ident, recipe(config, language, ident, lines_of(language)[ident])))

    for path in extra:
        path.unlink()
        print("removed", path.relative_to(ROOT).as_posix())
    for language in list(lock):
        for ident in list(lock[language]):
            if f"{language}:{ident}" not in known:
                del lock[language][ident]
    save_lock(lock)

    if not todo:
        print("every line is recorded")
        return 0
    failed = record_all(config, lock, todo, args.workers)
    print(f"{len(todo) - len(failed)} recorded, {len(failed)} failed")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
