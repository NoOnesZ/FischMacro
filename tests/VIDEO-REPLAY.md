# Onirifalx video regression

This replay runs the fishing tracker and the cast-meter reader against 1080p/30 fps screen recordings. It does not start Roblox or send input.

- Use `2026-12-14 19-27-29.mp4` as the manual recording and `2026-12-14 19-27-59.mp4` as the macro recording.
- The CSV contains estimated left and right bar edges and fish-line centers for 820 readable frames. Positions are relative to the 776 × 36 capture area at screen coordinates (573, 906). Strongly occluded or deformed frames were excluded from the reference.
- The cast test samples three charge windows from the macro recording. The test checks that the meter reader identifies a near-full charge and ignores the post-catch animation.

Build the standalone app with `build.ps1`. Run the following command from the project directory with Python 3 and FFmpeg available.

```powershell
python .\tests\video_regression.py --manual ".\videos\2026-12-14 19-27-29.mp4" --macro ".\videos\2026-12-14 19-27-59.mp4" --baseline ".\build\before-1.0.1\FischMacro.exe"
```

Remove `--baseline` to check only the candidate. Pass `--ffmpeg` with the executable path if FFmpeg is outside PATH.

## Reading the results

Detection coverage and median error on detected frames are reported together. The videos contain the original gameplay, so replay can measure perception and release timing. It cannot measure the new catch rate or how the fish and control bar react to new mouse input. The 30 fps timestamps are rounded to the nearest recorded frame.
