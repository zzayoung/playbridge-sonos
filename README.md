# PlayBridge · Windows audio to Sonos over Wi-Fi

Stream Windows system audio to a Sonos speaker over your home network. PlayBridge combines WASAPI loopback capture, lossless FLAC or PCM streaming and a desktop Sonos controller in one portable Windows x64 application. The interface is in Simplified Chinese.

[Download PlayBridge.exe](https://github.com/zzayoung/playbridge-sonos/releases/latest/download/PlayBridge.exe) · [中文使用说明](README.zh-CN.md) · [Setup guide](https://zzayoung.github.io/playbridge-sonos/en/) · [Releases & checksums](https://github.com/zzayoung/playbridge-sonos/releases/latest)

![PlayBridge for Windows showing the Sonos queue, transport controls, separate PC and speaker volume and FLAC streaming. Fictional demo tracks.](docs/player.png)

## Play PC sound on a Sonos speaker

1. Put the PC and speaker on the same trusted LAN. A wired PC and Wi-Fi speaker work together. Start the EXE and select the room. Try the speaker's local IPv4 address if discovery fails.
2. To stream, click **连接授权** and review the administrator prompt. This scopes TCP port 51965 to the selected speaker and application path. Native playback controls work without starting a stream.
3. Select the Windows endpoint your player uses. Start with **FLAC · 24 位** and leave **低延迟** unchecked. Click **开始投送**. The chosen endpoint's notifications and calls can be captured too.
4. For speaker-only playback, route the music app and PlayBridge to the same virtual output, such as CABLE Input if already installed. Selecting a physical output also plays sound locally.
5. Click **停止投送** to return to the previous source. Closing the window keeps the app running in the system tray. Click the tray icon or run the EXE again to restore it. Choose **退出** to quit.

## What the player controls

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

## Privacy and removal

PlayBridge serves unencrypted HTTP audio on the selected LAN interface while casting. It checks the speaker address and a per-session path. Use a trusted network. No cloud relay or analytics. The speaker can contact its configured services. The web player link opens your browser on request. Firewall authorization uses Windows PowerShell with elevation, scoped to the application path and speaker IP on Private and Public profiles. Reauthorize if either changes. To uninstall, quit from the tray, remove the EXE and remove the matching PlayBridge rules in Windows Defender Firewall.

Licensed under [MIT](LICENSE). Independent community software. Sonos is a trademark of Sonos, Inc. This project has no affiliation with Sonos.
