# Contributing

This is a private development preview. Start from the repository README and ROADMAP. Before any public contribution or redistribution, the maintainer must choose and publish an explicit project license; the included .NET runtime notices do not license this project's own source.

## Development
- Windows x64; .NET 9 SDK; vendor apps installed separately. Restore uses the official NuGet source for the Microsoft runtime.
- `dotnet build -c Release`
- `dotnet bin/Release/net9.0-windows/NVBroadcastSwitcher.dll --self-test`
- For a portable local build: `powershell -NoProfile -File scripts/Build-Release.ps1` (fresh version output; creates the ZIP and SHA-256 in dist).
- Follow [Microsoft Fluent design and the project design notes](DESIGN.md). Preserve diagnostic labels and keyboard focus. Use passive checks and test against fictional profiles first.

## Pull requests and issues
Use a focused branch and describe the behavior, test evidence, version of vendor apps, and any limitations. Do not commit settings, endpoint names, tokens, logs, device IDs, or installed vendor binaries. Reproduce problems with fictional names where possible. Never bind a duplicate hotkey, alter PowerToys' unrelated modules, auto-accept license terms, force installs, or update installed dependencies without deliberate approval. Live tests require a disposable or explicitly available audio setup. For security concerns, contact the maintainer privately rather than posting credentials or raw logs.

Portable builds are unsigned prereleases until a signing/release process is approved. Public publication, licensing, and clean-machine validation remain separate milestones.
