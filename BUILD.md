# Building PlayBridge 1.1

Use a trusted local network. The speaker must be able to connect back to the selected device. The Windows program listens on TCP 51965. The Android and Apple previews request a dynamic TCP port. The stream is plain HTTP and only the selected speaker address and current session path are accepted. Local sounds may remain audible. Cast only content you have permission to share.

## Windows

Run `./Build.ps1` from the repository root in PowerShell with .NET Framework 4.8. Keep the controller directory available at build time, as it supplies the translation table. The resulting EXE is standalone. Run `./Test.ps1` with Python 3.9+ installed. The fake speaker uses loopback TCP 1400 and does not change hardware settings. The EXE is not Authenticode signed.

## Android

Open `android/` in Android Studio or use JDK 17, Gradle 8.11.1, SDK 35 and Build Tools 35.0.1. Keep the adjacent `controller/` directory. Run `gradle assembleDebug` inside `android/` for a local debug build. For distribution, use `gradle assembleRelease` and sign the resulting APK with your own key using apksigner. The release signing key is not part of this repository.

Choose a speaker, then Cast phone audio. Approve the system capture request each time. Android requires RECORD_AUDIO for [AudioPlaybackCapture](https://developer.android.com/media/platform/av-capture) and user consent for [MediaProjection](https://developer.android.com/media/grow/media-projection). PlayBridge selects eligible playback audio from the same user profile. It does not start microphone recording. Apps may opt out and transmit silence. The foreground service exposes a stop action. Both formats use 48 kHz stereo at 16 bits.

## macOS and iOS

Install Xcode and XcodeGen on a Mac. The public workflow checks macOS universal compilation, iOS device compilation, an iOS Simulator launch and synthetic audio round trips. The build uses the source files in `apple/` and the shared `controller/` folder.

```sh
cd apple
xcodegen generate
open PlayBridge.xcodeproj
```

**Mac** — Choose the PlayBridge scheme and My Mac. Allow local network and screen/system audio recording when prompted. [ScreenCaptureKit](https://developer.apple.com/documentation/screencapturekit/capturing-screen-content-in-macos) feeds only audio to the relay. Closing the window leaves the application running. Quit restores the prior source when possible. The downloadable archive has an ad hoc signature and has not passed Apple notarization. If macOS blocks this build, use your own Xcode build.

**iPhone** — Use the PlayBridgePhone scheme. The [ReplayKit broadcast extension](https://developer.apple.com/documentation/replaykit/rpbroadcastsamplehandler) receives system broadcast samples and consumes app audio only. On a device, choose a signing team for both targets. Use unique bundle IDs, with the extension ID equal to the app ID plus `.broadcast`. Replace `group.io.github.zzayoung.playbridge` in both entitlements in project.yml and in Room.swift with your registered App Group, regenerate the project, enable the same group for both targets and sign. Select the speaker first, then open the system broadcast picker, select PlayBridge and start the broadcast. Stop in Control Center. Some apps prevent audio sharing. For a simulator preview, unzip the Simulator archive and use `xcrun simctl install booted PlayBridgePhone.app`. It is not an iPhone installer.

**Discovery** — Android and Windows use SSDP. Apple builds browse Bonjour and support manual IPv4 entry. Allow [local network access](https://developer.apple.com/documentation/technotes/tn3179-understanding-local-network-privacy) and enter the room's current address if automatic discovery misses it.

## Tests and languages

From a separate Node.js test environment install playwright-core, export NODE_PATH for that installation and set CHROME to your Chromium executable. Run `node tests/controller.cjs` from the repository root. The test uses fake native responses and checks all nine locales on three viewport profiles. No speaker is required. The test asserts that choosing a page makes no transport writes.

`controller/strings.js` contains Chinese keys and an array per string. The order is Traditional Chinese, English, Japanese, Korean, German, French, Spanish and Brazilian Portuguese. Keep the right side valid JSON. Windows embeds it, Apple and Android bundle it. Track metadata and speaker names stay in their source language. Add permission text under `apple/Translations` when adding locales.
