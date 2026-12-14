"""Replay the 1080p/30 fps Onirifalx and optional Astraeus recordings with no mouse input."""

import argparse
import csv
from pathlib import Path
import os
import shutil
import statistics
import subprocess
import tempfile


TESTS = Path(__file__).resolve().parent
TRACK = "fps=30,crop=776:36:573:906:exact=1"
METER = "fps=30,crop=614:388:652:334:exact=1"
FALSE_SCENE = (13, 17)
CHARGES = [(6.00, 6.75), (20.45, 21.26), (31.24, 32.06)]


def replay(ffmpeg, path, probe, mode, start=None, end=None):
    cmd = [ffmpeg, "-nostdin", "-v", "error"]
    if start is not None:
        cmd += ["-ss", str(start)]
    cmd += ["-i", str(path)]
    if end is not None:
        cmd += ["-t", str(end - start)]
    crop = METER if mode == "meter" else TRACK
    cmd += ["-vf", crop, "-an", "-pix_fmt", "bgr0", "-f", "rawvideo", "pipe:1"]
    with subprocess.Popen(cmd, stdout=subprocess.PIPE) as video:
        result = subprocess.run([str(probe), mode], stdin=video.stdout, capture_output=True, text=True)
        video.stdout.close()
        if result.returncode:
            raise RuntimeError(result.stderr or "FischMacro replay failed")
        code = video.wait()
        if code:
            raise RuntimeError("FFmpeg failed while decoding the recording")
    return result.stdout.splitlines()


def build_probe(exe, folder, lab=False):
    folder.mkdir()
    assembly = folder / "FischMacro.exe"
    shutil.copyfile(exe, assembly)
    csc = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
    probe = folder / "VideoReplay.exe"
    subprocess.run([str(csc), "/nologo", "/platform:x64", f"/r:{assembly}", f"/out:{probe}",
                    *(["/define:LAB", "/r:System.Drawing.dll"] if lab else []),
                    str(TESTS / "VideoReplay.cs")], check=True)
    return probe


def assess(probe, ffmpeg, clips, reference):
    readings = []
    for clip, path in zip(("29", "59"), clips):
        series = [(float(row[1]), float(row[2]), row[3]) for row in
                  csv.reader(replay(ffmpeg, path, probe, "track"))]
        errors = []
        for row in reference:
            if row["clip"] != clip:
                continue
            box, fish, _ = series[int(row["frame"])]
            errors.append((abs(box - (float(row["left_x"]) + float(row["right_x"])) / 2),
                           abs(fish - float(row["target_x"])), box >= 0, fish >= 0))
        centers = [box for box, _, found, _ in errors if found]
        targets = [fish for _, fish, _, found in errors if found]
        print(f"{clip}  center median {statistics.median(centers):.2f}px, "
              f"fish median {statistics.median(targets):.2f}px, "
              f"box {len(centers)}/{len(errors)}, target {len(targets)}/{len(errors)}")
        readings.append((series, errors, centers, targets))
    return readings


def calibrated_replay(probe, ffmpeg, clips, start, mode):
    # Calibrate with a moving 9-frame sequence from the manual clip. Evaluate on a different recording.
    with tempfile.TemporaryFile() as frames:
        for path, extra in [(clips[0], ["-ss", str(start), "-frames:v", "9"]), (clips[1], [])]:
            subprocess.run([ffmpeg, "-nostdin", "-v", "error", "-i", str(path), *extra,
                            "-vf", TRACK, "-an", "-pix_fmt", "bgr0", "-f", "rawvideo", "pipe:1"],
                           stdout=frames, check=True)
        frames.seek(0)
        result = subprocess.run([str(probe), mode], stdin=frames, stdout=subprocess.PIPE, text=True, check=True)
    return result.stdout.splitlines()


def check_lab(probe, ffmpeg, clips, reference):
    lines = calibrated_replay(probe, ffmpeg, clips, 7.8, "lab")
    series = [(float(r[1]), float(r[2])) for r in csv.reader(lines)]
    hits = 0
    targets = [row for row in reference if row["clip"] == "59"]
    for row in targets:
        center, fish = series[int(row["frame"])]
        expected = (float(row["left_x"]) + float(row["right_x"])) / 2
        hits += abs(center - expected) <= 5 and abs(fish - float(row["target_x"])) <= 5
    phantom = sum(x >= 0 and y >= 0 for x, y in series[390:510])
    print(f"Lab burst, both coordinates within 5px: {hits}/{len(targets)}, phantom: {phantom}/120")
    assert hits >= len(targets) * 0.98 and phantom == 0, "Lab position or post-catch regression"


def check_astra(probe, ffmpeg, clips):
    manual = [(116, 267), (321, 473), (527, 679)]
    macro = [(219, 346), (704, 856)]
    for label, spans, sample, lines in [
        ("manual", manual, range(38, 740), replay(ffmpeg, clips[0], probe, "astra")),
        ("macro", macro, range(120, 1400), replay(ffmpeg, clips[1], probe, "astra")),
        ("Lab macro", macro, range(120, 1400), calibrated_replay(probe, ffmpeg, clips, 6.0, "astra-lab")),
    ]:
        rows = [(int(a), float(w), int(p), int(c)) for a, w, p, c in csv.reader(lines)]
        # Stable bar frames only. Leave 10 frames of margin for entrance and exit animations.
        live = [rows[i] for lo, hi in spans for i in range(lo, hi + 1)]
        idle = [rows[i] for i in sample if all(i < lo - 10 or i > hi + 10 for lo, hi in spans)]
        hits = sum(active and abs(width - 500) <= 12 for active, width, _, _ in live)
        false = sum(bool(active or present or cold) for active, _, present, cold in idle)
        print(f"Astraeus {label} usable with expected width {hits}/{len(live)}, phantom {false}/{len(idle)}")
        assert hits >= len(live) * 0.99 and not false, "Astraeus rails or post-catch regression"
        for lo, hi in spans:
            assert any(rows[i][3] and rows[i+1][3] for i in range(lo, lo + 4)), "Missed cold start"
            assert not any(r[2] for r in rows[hi+10:hi+18]), "Bar stuck after fight"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--manual", type=Path, required=True)
    parser.add_argument("--macro", type=Path, required=True)
    parser.add_argument("--exe", type=Path, default=TESTS.parent / "build" / "FischMacro.exe")
    parser.add_argument("--baseline", type=Path)
    parser.add_argument("--ffmpeg", default="ffmpeg")
    parser.add_argument("--astra-manual", type=Path)
    parser.add_argument("--astra-macro", type=Path)
    args = parser.parse_args()
    if bool(args.astra_manual) != bool(args.astra_macro):
        parser.error("Pass both Astraeus recordings together")
    with (TESTS / "Onirifalx-2026-12-14.csv").open(newline="") as handle:
        reference = list(csv.DictReader(handle))
    clips = (args.manual, args.macro)
    with tempfile.TemporaryDirectory(prefix="FischVideoReplay-") as folder:
        folder = Path(folder)
        baseline = None
        if args.baseline:
            print("Before")
            baseline = assess(build_probe(args.baseline, folder / "before"), args.ffmpeg, clips, reference)
        print("After")
        probe = build_probe(args.exe, folder / "after", lab=True)
        check_lab(probe, args.ffmpeg, clips, reference)
        after = assess(probe, args.ffmpeg, clips, reference)
        for (_, errors, centers, targets) in after:
            assert len(centers) >= len(errors) * 0.97, "Control bar detection regressed"
            assert len(targets) >= len(errors) * 0.93, "Fish detection regressed"
            assert statistics.median(centers) <= 3, "Control bar center error regressed"
            assert statistics.median(targets) <= 3, "Fish line error regressed"
        start, end = (int(sec * 30) for sec in FALSE_SCENE)
        false_frames = sum(box >= 0 and fish >= 0 for box, fish, _ in after[1][0][start:end])
        print(f"Phantom minigame frames after the first macro catch: {false_frames}/{end-start}")
        assert false_frames == 0
        if baseline:
            print("Before phantom frames:", sum(box >= 0 and fish >= 0 for box, fish, _ in baseline[1][0][start:end]))
        for start, end in CHARGES:
            result = replay(args.ffmpeg, args.macro, probe, "meter", start, end)
            assert result, f"Charge meter missed during {start:.2f}–{end:.2f}s"
            print(f"Full charge observed at {start + int(result[0]) / 30:.2f}s")
        empty = replay(args.ffmpeg, args.macro, probe, "meter", 13, 14)
        assert not empty, "Catch animation falsely detected as a charged cast"
        if args.astra_manual:
            check_astra(probe, args.ffmpeg, (args.astra_manual, args.astra_macro))
        print("Video regressions passed.")


if __name__ == "__main__":
    main()
