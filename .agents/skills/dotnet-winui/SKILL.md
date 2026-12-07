---
name: dotnet-winui
description: Develop and troubleshoot this repository's .NET 11, C# 15, WinUI 3, Windows App SDK, and WinApp CLI code.
---

# .NET 11 and WinUI 3 development

Use this skill for changes to the Ink Canvas Windows application, its WinUI controls, project files, packaging, or Windows-specific build tooling.

## Repository toolchain

- The solution targets .NET 11 and C# 15. `global.json` pins SDK 11.0.100 and permits later feature-band SDKs. Keep `Directory.Build.props` at `LangVersion` 15.0 unless a project has a documented compatibility constraint.
- The app uses WinUI 3 and Windows App SDK 2.7.0 with Windows SDK target 10.0.26100.0. The Windows SDK target version is independent of the .NET target framework.
- Follow repository `AGENTS.md` and use the existing custom UI components when building or changing frontend surfaces.
- Build and test with `.\build.ps1 build` and `.\build.ps1 test`, or call `dotnet` with `-p:Platform=x64` when invoking the solution directly.
- The app is unpackaged and uses MSI/ZIP release tooling. Do not change its packaging model as part of ordinary UI or build work.

## C# 15 guidance

Use C# 15 features where they simplify the code and fit its existing style. The language version is selected by the SDK and target framework.

- Collection expression arguments can initialize collections with constructor arguments, such as capacity or comparers.
- Union types provide compiler-checked alternatives and exhaustive switch expressions.
- `closed` classes define closed hierarchies and support exhaustive pattern matching over direct descendants.
- Extension blocks can define indexers on existing receiver types.
- Labeled `break` and `continue` can express flow through nested loops directly.
- Non-virtual static interface members can run on older target runtimes that don't support default interface implementations.
- Memory-safety updates remain preview-only. Do not enable preview language mode or `updated-memory-safety-rules` repository-wide without a specific task and validation plan.

Consult the Microsoft Learn MCP server for current API and language details when available. The canonical C# feature overview is https://learn.microsoft.com/dotnet/csharp/whats-new/csharp-15.

## WinApp CLI and WinUI workflows

WinApp CLI is in public preview. Check its current `winapp --help` before relying on command details. Its `find-ui` and `find-api` commands can ground new WinUI/XAML and Windows Runtime work in real samples and API metadata. If the API index is missing or stale, refresh it with `winapp find-api refresh --project-dir src/InkCanvas.App`. Use `winapp ui` or `winapp devtools` for interactive inspection when the app is running and the task requires it.

Install the CLI with `winget install Microsoft.winappcli --source winget` when it is not available. The official overview and usage reference are https://learn.microsoft.com/windows/apps/dev-tools/winapp-cli/ and https://learn.microsoft.com/windows/apps/dev-tools/winapp-cli/usage.

WinApp CLI can scaffold new apps, run apps with package identity, and produce MSIX packages. For this repository, use it for agent code search and targeted diagnostics while preserving the existing unpackaged build, MSI/ZIP release, and custom-component conventions.

## Official references

- C# 15: https://learn.microsoft.com/dotnet/csharp/whats-new/csharp-15
- .NET 11: https://learn.microsoft.com/dotnet/core/whats-new/dotnet-11/overview
- WinUI 3: https://learn.microsoft.com/windows/apps/winui/winui3/
- Windows App SDK release channels: https://learn.microsoft.com/windows/apps/windows-app-sdk/release-channels
