# AudioFusion 0.5.0
Bluetooth Connect and Wi-Fi Create invitation previously owned independent renderers. A single desktop coordinator now cancels superseded starts, waits for the old input to close, and switches to one incoming transport. Overview shows phone audio status and remembers the last selection. Stop phone audio releases incoming sources. Wi-Fi needs a fresh invitation when reactivated. Optional fallback after setup failure allows at most one retry on the alternate transport per minute. Phone consent may still be required.

## Distortion investigation
Fresh reels distort most often according to the user. Cached reels improve and local files play properly. Phone Wi-Fi activity is the strongest observed trigger. No trace establishes chipset contention, source buffering, or a codec change as the cause. The current Windows sample showed laptop 2.4 GHz channel 4, Realtek speakers selected, no incoming Bluetooth connection and no phone frequency. It was not a during-fault measurement. Compare fresh and cached content directly on the earbuds and through the PC, then repeat with mobile data and 5 GHz Wi-Fi. Timestamp glitches in Diagnostics. The app does not measure Instagram traffic or phone firmware scheduling.

## Verification
Six xUnit cases passed for ownership, stop order, superseding activation, failure and cleanup. Six desktop tabs, wireless diagnostics and 20 authenticated silent PCM frames passed on repeat. An earlier automated run failed to find a UI control. Physical dual-connected switching, call/profile changes, concurrent laptop audio, phone-side network comparisons and CPU/memory before/after remain unverified. No measured acoustic improvement is claimed.

## Changed files
AudioTransportCoordinator.cs, MainWindow.xaml.cs, MainWindow.xaml, WifiReceiver.cs, tests/Transport.Tests/TransportTests.cs, tests/Transport.Tests/Transport.Tests.csproj, tests/Test-Desktop.ps1, installer/Build.ps1, installer/AudioFusion.iss and the release artifacts.
