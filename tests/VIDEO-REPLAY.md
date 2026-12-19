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

## Narrow rod calibration and delayed input

Run the comparison from the project root after saving the v1.1.1 executable and building v1.1.2. The harness copies the same settings for both executables. Supply `-Config` to use a different JSON file. The default render rates are 30, 60 and 90 Hz.

~~~powershell
$previous = '.\build\before-1.1.2\FischMacro.exe'
& .\tests\compare-tracking.ps1 -Baseline $previous -Seeds 101,4321,2718,39117,777,819,9041,8553,317,29287 | Export-Csv build/tracking-v111-v112.csv
& .\tests\compare-tracking.ps1 -Baseline $previous -VariableDelay -Seeds 16438,91337,53734,5667,88675,32107,44057,88712,22357,61103 | Export-Csv build/variable-v111-v112.csv
& .\tests\compare-tracking.ps1 -Baseline $previous -RodSweep -Seeds 831,7384,55792,7718,438,10148,3971,24847,55638,6910 | Export-Csv build/rods-v111-v112.csv
~~~

The first two runs create a fresh tracker for every catch. The fixed run includes wide bars for comparison. The variable run uses widths of 100, 120, 140 and 180 pixels. The queue changes every half second through 8, 14, 11, 14, 8 and 11 ticks at 90 Hz. All delay labels are nominal. These delays model input to visible response, independently of network ping.

The rod sweep uses a 140 px bar and five synthetic pairs of right and left accelerations. Each row covers a separate session of 100 catches, 25 per difficulty, including the first catch. Catch resets preserve calibration and clear transient motion. The same simulated paths are used across compared conditions. These runs measure a controller with rounded, sometimes repeated positions. They do not model all detection failures or guarantee live catch rates.

In the app, the selected rod profile name identifies the calibration. Motion is normalized to a 776 px track. Switching profiles restores the corresponding estimates within the session. Restarting the macro clears them. Rods using the same Default UI profile share a calibration.
