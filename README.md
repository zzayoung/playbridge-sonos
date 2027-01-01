# PlayBridge · Use Sonos like a Bluetooth speaker over Wi-Fi

Keep your usual music app and pick a room in PlayBridge. Audio travels across your home network without Bluetooth pairing or a cloud audio relay. Speaker buffering can put video and games out of sync.

[Website](https://zzayoung.github.io/playbridge-sonos/en/) · [中文指南](README.zh-CN.md) · [Releases & checksums](https://github.com/zzayoung/playbridge-sonos/releases/tag/v1.1.0) · [Build instructions](BUILD.md)

![PlayBridge mode selector with PC casting, Sonos player, NetEase Music and line-in](docs/en/modes.png)

## Downloads and validation

| Platform | Download | Current scope |
| --- | --- | --- |
| Windows x64 | [Portable EXE](https://github.com/zzayoung/playbridge-sonos/releases/download/v1.1.0/PlayBridge.exe) | WASAPI loopback. The Windows audio path was heard on Play:5. The new UI and handoff passed simulated speaker tests. |
| Android 10+ | [Signed APK preview](https://github.com/zzayoung/playbridge-sonos/releases/download/v1.1.0/PlayBridge-Android.apk) | App audio capture where permitted. Emulator read a physical Play:5 and sent 16-bit FLAC and WAV to a simulated receiver. No phone listening test. |
| macOS 13+ | [Universal app preview](https://github.com/zzayoung/playbridge-sonos/releases/download/v1.1.0/PlayBridge-macOS.zip) | ScreenCaptureKit. Ad hoc signature, no Apple notarization. Gatekeeper may prevent launch. Source build available. |
| iOS 16+ | [Simulator only](https://github.com/zzayoung/playbridge-sonos/releases/download/v1.1.0/PlayBridge-iOS-Simulator.zip) | ReplayKit broadcast extension. Unsigned device build checked. Simulator launched. Xcode signing and App Groups are needed to install on an iPhone. |

Android, iOS and macOS share a local controller for room selection, Sonos volume, transport, queue, playlist and favorite management, grouping, saved NetEase favorites and line-in. Use the system for local output volume. Actual Apple device playback, source app compatibility, latency and hardware control coverage remain unverified.

The interface follows your system language. Change it on the home screen or in the Windows header when idle. Supported languages are Simplified Chinese, Traditional Chinese, English, Japanese, Korean, German, French, Spanish and Brazilian Portuguese. Some secondary messages use machine-assisted translations and have not had native-speaker review.

## Play PC sound on a Sonos speaker

1. Put the PC and speaker on the same trusted LAN. A wired PC and Wi-Fi speaker work together. Start the EXE and select the room. Try the speaker's local IPv4 address if discovery fails.
2. Open **Cast PC audio**, click **Allow speaker** and review the administrator prompt. This scopes TCP port 51965 to the selected speaker and application path. Native playback controls work without starting a stream.
3. Select the Windows endpoint your player uses. Start with **FLAC · 24-bit** and leave **Low latency** unchecked. Click **Start casting**. The chosen endpoint's notifications and calls can be captured too.
4. For speaker-only playback, route the music app and PlayBridge to the same virtual output, such as CABLE Input if already installed. Selecting a physical output also plays sound locally.
5. Click **Stop casting** to return to the previous source. Closing the window keeps the app running in the system tray. Click the tray icon or run the EXE again to restore it. Choose **Quit** to quit.

## Windows controller

| Area | Features |
| --- | --- |
| Now playing | Track info, timeline and seek where supported, play, pause, previous, next, stop, shuffle, repeat, crossfade and sleep timer |
| Queue | Play, append, play next, drag to reorder, remove, clear, save as a Sonos playlist |
| Sonos playlists | Browse tracks, play a list, create, rename, add tracks, rearrange, remove and delete |
| Favorites | Read real Sonos Favorites, play resolvable items, save, rename and remove entries |
| Library | Search across queue, playlists, favorites and indexed music. Browse shares, radio and line-in. Recent items stay in memory for this session. |
| Rooms and volume | Select a speaker, request grouping or leave a group, control room and Windows endpoint volume separately |

The bridge pauses the original source before changing it. A stop-only source may be stopped instead. With resume enabled, PlayBridge attempts to return to the previous queue track and time only if it was playing. Choosing another source from a phone takes precedence. Live streams may return to live playback.

## Compatibility and limits

- Developed on Windows 11 x64 with a Sonos Play:5. Grouping, other models, codecs and individual services depend on speaker firmware and available sources. Group controls have not been tested on a multi-room system.
- Stereo 44.1 or 48 kHz shared-mode capture. FLAC uses 24-bit verbatim subframes. WAV uses 16-bit PCM. Neither recovers information lost before capture. The 10 ms block size is not an end-to-end latency measurement. Speaker buffering can make this unsuitable for games or lip sync.
- Some favorites point to a service directory without a playable URI. They offer the [Sonos web player](https://play.sonos.com/) for manual lookup. There is no provider-wide catalog search or sign-in inside PlayBridge. A provider may reject expired or unsupported items. When saving service tracks Sonos may resolve its default linked account.
- Works through local Sonos UPnP services. Availability varies. No device setup or account management. Exclusive-mode or protected audio may be unavailable.

## Build and test

Use Windows x64 with .NET Framework 4.8 and PowerShell. No NuGet packages are needed.

```powershell
.\Build.ps1
.\Test.ps1
```

The build produces `PlayBridge.exe`. Tests also need Python 3.9+ on PATH. They run a simulated speaker on loopback port 1400 and exercise WPF, browsing, playback, volume and handoff. The optional transport checks use NumPy and FFmpeg. The real-device capture check also requires VB-CABLE.

## NetEase Music

The default view filters saved Sonos Favorites. Windows alone offers an experimental opt-in QR flow for the NetEase Sonos service. No personal library authorization was confirmed during testing. Online search, personal playlists and account likes remain unverified. A QR scan alone is insufficient. A token is stored with per-user Windows DPAPI only after checking playlist access. Sign out locally to remove it.

## Privacy and removal

The Windows language preference, last speaker ID and any linked session live in %LOCALAPPDATA%\\PlayBridge. Mobile and Mac builds keep room and language preferences locally. The iOS extension shares the selected speaker and broadcast status via an App Group.

PlayBridge serves unencrypted HTTP audio on the selected LAN interface while casting. It checks the speaker address and a per-session path. Use a trusted network. No cloud relay or analytics. The speaker can contact its configured services. The web player link opens your browser on request. Firewall authorization uses Windows PowerShell with elevation, scoped to the application path and speaker IP on Private and Public profiles. Reauthorize if either changes. To uninstall, quit from the tray, remove the EXE and remove the matching PlayBridge rules in Windows Defender Firewall.

Licensed under [MIT](LICENSE). Independent community software. Sonos is a trademark of Sonos, Inc. This project has no affiliation with Sonos.
