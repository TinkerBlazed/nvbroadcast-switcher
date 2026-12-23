# NVBroadcast Switcher roadmap

**Goal:** one deliberate scene switch across Windows audio and Broadcast, with visible state and no duplicate hotkeys.

## Phase 0 — Personal proof
- [x] Two-device switcher with local hotkey, device preflight and Broadcast Studio Voice on/off targets.
- [x] Compiled engine reduced read-only preflight from ~1.5–2.2s to ~0.5s warm on one test PC.
- [ ] Physical hotkey and both live directions independently verified with effect readback.

## Phase 1 — Configurable preview 0.1.1
- [x] Separate project and private repository. Local settings, named scenes, exact device selection, SoundSwitch named profiles or two-device direct switch.
- [x] Broadcast mic and speaker choices, tri-state mic/speaker audio effects, optional Studio Voice tone, conflict checks.
- [x] Scene editor, preview/apply, editable PowerToys Keyboard Manager hotkey, explicit CLI commands.
- [x] Build: zero warnings/errors; 15 synthetic tests passed; two real-device dry runs and cycle preview passed; scene editor opened on Windows. PowerToys-only revision compiled and existing remap preservation dry run passed.
- [ ] Manual live scene switching, PowerToys rule installation and hotkey on clean PC; test unplugged audio, duplicate names, existing conflicting hotkeys, disabled GPU effects, SoundSwitch not running, concurrent file processing and partial failure recovery.

## Phase 2 — Reliability and polish
- [ ] Better per-step receipts and bounded, verified rollback; safe recovery of partial operations without blind retries.
- [ ] One-click scene capture from current defaults and optional imported SoundSwitch profile metadata. Reorder scenes, optional per-scene hotkeys, device IDs where exposed.
- [ ] Dynamic effect capability/strength controls, discover unsupported combinations; handle renamed devices and hardware availability. Optional tray/app launch behavior and system theme/keyboard accessibility tests.
- [ ] SoundSwitch CLI compatibility matrix and Broadcast release notes; independently test on Windows 10/11 with more than two playback devices and multiple different RTX GPUs.

## Phase 3 — Ship
- [ ] Decide project license and review names/trademarks and distribution terms; official companion disclaimer; no vendor binaries bundled.
- [x] Portable Windows x64 self-contained packaging script and checksum, contributor guide, design notes, changelog, CI workflow.
- [ ] Clean-machine install/uninstall, signing strategy and security review; optional release checks without auto-install.
- [x] Private GitHub prerelease [v0.2.0](https://github.com/TinkerBlazed/nvbroadcast-switcher/releases/tag/v0.2.0): self-contained portable ZIP + SHA-256 verified against the uploaded asset, source commit 060b4ae, 19 tests and Windows CI passed.
- [ ] Public visibility and project license only after owner approval; validate live switching and clean-machine installation; signed release if appropriate.
