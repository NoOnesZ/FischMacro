# Fishing video regression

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


The current build also calibrates a new Color Lab profile from nine moving frames starting 7.8 seconds into the manual clip. The saved palette is replayed on the other clip. Both the fish line and bar center must be within 5 pixels on at least 98% of annotated frames. No frame in the 13–17 second post-catch interval may permit control. The optional baseline only runs the built-in profile.

The controller unit test uses synthetic 90 Hz input with known coordinates. Each simulated fight runs up to 14 seconds or until progress reaches 0% or 100%. Only full progress counts as success. Short recorded paths measure containment separately. Use actual gameplay to assess the catch rate.

## Astraeus Serenade

Append both arguments to the command above to replay the second pair of recordings.

~~~powershell
--astra-manual ".\videos\2026-12-14 21-43-25.mp4" --astra-macro ".\videos\2026-12-14 21-43-54.mp4"
~~~

The tracker must acquire each of the five fights from a cold start and report a usable pair of rails about 500 pixels wide (±12 px) on at least 99% of stable frames. Outside the transitions, bait text and water must never keep the bar active. The Color Lab run learns from nine moving frames at 6.0 seconds in the manual clip and replays the macro clip. These checks measure visibility and width. They do not score individual fish coordinates or catch outcomes for Astraeus.
