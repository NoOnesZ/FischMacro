"""Replay the paired 1080p/30 fps Onirifalx recordings with no mouse input."""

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
    crop = TRACK if mode == "track" else METER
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


def build_probe(exe, folder):
    folder.mkdir()
    assembly = folder / "FischMacro.exe"
    shutil.copyfile(exe, assembly)
    csc = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
    probe = folder / "VideoReplay.exe"
    subprocess.run([str(csc), "/nologo", "/platform:x64", f"/r:{assembly}", f"/out:{probe}",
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


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--manual", type=Path, required=True)
    parser.add_argument("--macro", type=Path, required=True)
    parser.add_argument("--exe", type=Path, default=TESTS.parent / "build" / "FischMacro.exe")
    parser.add_argument("--baseline", type=Path)
    parser.add_argument("--ffmpeg", default="ffmpeg")
    args = parser.parse_args()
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
        probe = build_probe(args.exe, folder / "after")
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
        print("Video regressions passed.")


if __name__ == "__main__":
    main()
