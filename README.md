# StructureMap

StructureMap is a Windows desktop editor for software architecture, data flows, interface tables and nested diagrams. Connections follow their nodes when they move, and can branch without losing their endpoint bindings.

Version 0.2.0 exports the current canvas as PNG or SVG and the entire project as an AI discussion document (UTF-8 Markdown with Mermaid, subpages and explicit port relationships). A local, opt-in live-edit interface can queue changes while the editor remains open. It is not a network collaboration service.

## Build from source

Use Windows with the .NET 10 SDK. Open `StructureMap.sln` in Visual Studio with the **.NET desktop development** workload, or run:

```powershell
dotnet build StructureMap.sln -c Release
dotnet run --project src/StructureMap -c Release
```

The canvas uses hardware Direct2D and requires a compatible graphics driver. Files and exports stay on your computer. To get started, choose the built-in example in the project picker.

[English quick start](docs/GettingStarted.en.md) · [简体中文快速入门](docs/快速入门.md) · [日本語ガイド](docs/はじめに.md) · [Version history](docs/ReleaseNotes.en.md)
