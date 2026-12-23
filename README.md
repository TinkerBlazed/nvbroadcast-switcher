# NVBroadcast Switcher

An **unofficial Windows companion for SoundSwitch and NVIDIA Broadcast**. Save audio scenes that combine Windows sound output, SoundSwitch profiles, physical Broadcast input/output devices and Broadcast audio effects. Switch all of them with one action. No AI account, online service, audio recording or telemetry is needed.

> Development preview 0.1.1; private repository. Not affiliated with NVIDIA or the SoundSwitch project. No NVIDIA or SoundSwitch binaries, assets or vendor skills are redistributed.

## Getting started

- Windows 10/11, .NET 9 Desktop Runtime, PowerToys Keyboard Manager, SoundSwitch with its documented CLI, and NVIDIA Broadcast 2.3 or later with its local MCP gateway. SoundSwitch and Broadcast must be running; PowerToys must be running with Keyboard Manager enabled for global shortcuts. Hardware/driver effects availability varies. Install them separately from their official websites.
- Build with `dotnet build -c Release`; open `bin/Release/net9.0-windows/NVBroadcastSwitcher.exe`.
- Refresh devices. Create a scene, choose its SoundSwitch named profile OR direct playback target, choose a Broadcast microphone/speaker (or Keep current), and set each effect Keep/On/Off. Optionally choose Studio Voice tone. Save settings, use **Preview changes**, then Apply when ready. A scene can combine as many supported audio options as you choose.
- Direct playback works for exactly two distinct devices selected in SoundSwitch because the CLI cycles, not selects by arbitrary device ID. For more outputs or recording/communication combinations, create named SoundSwitch profiles in SoundSwitch, then select their names here. Existing SoundSwitch profiles may apply their own volume and device settings.
- **PowerToys owns the global hotkey.** Enter a shortcut in NVBroadcast Switcher and choose Set PowerToys hotkey. The app saves a normal-user Open app rule (launching NVBroadcastSwitcher.exe with --cycle) through the documented PowerToys DSC profile resource, only if it can preserve all existing remaps losslessly. Complex or conflicting remaps stop with manual instructions; Copy setup lets you add the rule in Keyboard Manager yourself. Enable Keyboard Manager in PowerToys if needed. The app never enables modules, restarts PowerToys or registers its own hotkey; no background service is needed. You can close NVBroadcast Switcher and still use the PowerToys hotkey. Alternatively use --apply <scene-id> for a specific scene. CLI accepts --dry-run and --config <file>; --hotkey-preview checks the PowerToys plan without writing. For printable CLI output invoke the DLL via dotnet.
- Windows apps must use system defaults or Broadcast virtual endpoints to follow scene changes. The software never changes default recording away from Broadcast when managing its physical mic.

## Reliability and privacy
Settings are local in %LOCALAPPDATA%/NVBroadcastSwitcher/settings.json, not tracked by Git. Exact matching, ambiguous names and conflicting microphone effects fail before the first write. Effects left on Keep are not intentionally changed. The local gateway is limited to the installed Broadcast loopback port and only audio device/effect APIs; file jobs are checked before making Live changes. There is no upload/recording or credentials stored. Dry runs only read state. Cross-process mutex prevents overlapping applies. On a partial failure, the preview reports confirmed steps and stops; inspect state before retrying. Not a transactional Windows audio API; rollback and disconnected-device recovery are roadmap items, not shipped claims.

## Tests
`dotnet build -c Release`, then `dotnet bin/Release/net9.0-windows/NVBroadcastSwitcher.dll --self-test` uses synthetic devices and settings. A live hardware dry run is separate from actual switching. No public installer, auto-update, or release artifacts yet.

## References
- [SoundSwitch CLI](https://soundswitch.aaflalo.me/usage/cli) and [profiles](https://soundswitch.aaflalo.me/usage/profiles).
- [NVIDIA Broadcast setup and AI Agent Resources](https://www.nvidia.com/en-us/geforce/guides/broadcast-app-setup-guide/), [release highlights](https://www.nvidia.com/en-us/geforce/broadcasting/broadcast-app/release-notes/).
- [PowerToys Keyboard Manager](https://learn.microsoft.com/windows/powertoys/keyboard-manager) and [DSC profile resource](https://github.com/microsoft/PowerToys/blob/v0.103.3551/doc/dsc/profile-resource.md).
- [Roadmap](ROADMAP.md).
