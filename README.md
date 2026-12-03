# StructureMap

StructureMap is a Windows desktop editor for software architecture, data flows, interface tables and nested diagrams. Connections follow their nodes when they move, and can branch without losing their endpoint bindings.

## Download

Get the [Windows x64 portable ZIP and tagged source](https://github.com/koukido/StructureMap/releases/latest) from GitHub Releases. Extract the entire ZIP and open `Start StructureMap.cmd`. No separate .NET installation is needed for the portable build; the editor requires hardware Direct2D.

[English guide](docs/GettingStarted.en.md) · [简体中文指南](docs/快速入门.md) · [日本語ガイド](docs/はじめに.md)

Use the Rectangle tool to draw a text box, then connect it or convert it into a table with configurable row and column ports. PNG and SVG export the visible canvas. AI discussion export includes the whole project as Markdown with Mermaid, nested pages and explicit port relationships. Local live editing is opt-in and queues changes while the editor remains open; it is not a network collaboration service.

## Build from source

Use Windows with the .NET 10 SDK. Open `StructureMap.sln` in Visual Studio with the **.NET desktop development** workload, or run:

```powershell
dotnet build StructureMap.sln -c Release
dotnet run --project src/StructureMap -c Release
```

The canvas uses hardware Direct2D and requires a compatible graphics driver. Files and exports stay on your computer. To get started, choose the built-in example in the project picker.

[Version history](docs/ReleaseNotes.en.md)
