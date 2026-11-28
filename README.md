# 逻辑结构绘图工具

在 Windows 上绘制软件逻辑图、资源流向图、物理构成图和方案笔记。连线绑定节点，拖动时自动跟随；两端可设置自动换边或锁定在指定边和比例上。支持本地项目库，以及 JSON、PNG、SVG 批量导出。

## 从源码运行

**本仓库只发布源码和完整 Visual Studio 解决方案，不提供 EXE、安装包或预编译 DLL。**

1. 在 Windows 上安装或更新 [Visual Studio 2026](https://visualstudio.microsoft.com/)，在 Visual Studio Installer 勾选「.NET 桌面开发」工作负载，并确保已安装 .NET 10 SDK。[查看 IDE 和 .NET SDK 兼容性](https://learn.microsoft.com/dotnet/core/porting/versioning-sdk-msbuild-vs)
2. 通过本仓库的 **Code → Download ZIP** 下载并解压整个仓库，或克隆仓库。不要只下载 `StructureMap.sln`，它还需要同目录下的 `src`。
3. 在 Visual Studio 2026 打开 [StructureMap.sln](StructureMap.sln)。等待 NuGet 还原。在解决方案资源管理器中右键 `StructureMap`，设为启动项目。
4. 用 `F5` 调试，或用 `Ctrl+F5` 运行本机编译的版本。程序打开后可在项目库里选「查看示例」。

也可以在仓库根目录使用 .NET CLI：

```powershell
dotnet build StructureMap.sln -c Release
```

## 项目结构

| 项目 | 职责 |
| --- | --- |
| `src/StructureMap` | C# / WPF 窗口、Direct2D 硬件画布、交互和导出 |
| `src/StructureMap.Core` | 图页、节点、连线与端口、文件格式、撤回重做和本地项目库 |

画布需要可用的 Direct2D 硬件渲染能力，不回退到软件绘制。保存和导出在本机生成，数据放在编译出的程序同目录下，不纳入 Git。

[使用说明](使用说明.md) · [工具调研与设计](工具调研与设计.md)
