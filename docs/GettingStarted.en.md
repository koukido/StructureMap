# StructureMap quick start

[简体中文](快速入门.md) · [日本語](はじめに.md)

## Run the portable edition

1. On a Windows 10 or 11 x64 computer, extract the entire ZIP to a writable folder. Keep all extracted files together. No .NET SDK, runtime install, or web connection is required.
2. Double-click `Start StructureMap.cmd` at the top of the extracted folder. For the older 0.3.0 package, open `StructureMap.exe` instead. The project library opens. Choose **Language** if needed, then **New project** or **Open example**. In the editor, use **A/文** to save a new language preference for the next start. The app does not close or rewrite your work when the preference changes.
3. If the canvas reports **GPU unavailable**, confirm the Windows graphics driver supports hardware Direct2D and retry in a normal desktop session. If Windows shows a SmartScreen warning for the unsigned EXE, confirm the source and SHA-256 before deciding whether to run it.

## Draw and save a diagram

| Goal | Control |
| --- | --- |
| Draw a text box | Choose **Rectangle** on the left or press `R`, then drag on the canvas. Double-click to type, or drag a corner of the selected box to resize. |
| Turn a box into a table | Right-click the box and choose **Convert → Table**. Right-click a cell to add rows or columns and configure ports. Rows have left/right ports; columns have top/bottom ports. |
| Connect or disconnect | Right-click a box, choose **Connect to another node**, then click the target. You can also use `C` or drag a port. Right-click a line to disconnect only that line. |
| Branch a connection | Right-click the connection and choose **Insert junction on connection**. Connect the resulting junction to the new destination. |
| Explore nested diagrams | Right-click a node and choose **Create subdiagram**. Double-click the node to enter it, then use **Back**. |
| Navigate | Middle-drag to pan; scroll to zoom; press `F` to fit the view or `G` to toggle grid snapping. |
| Save and reopen | Press `Ctrl+S`. Use the project library (`Ctrl+O`) to reopen; **Import file** reads an existing `.structmap` or supported project JSON. |

**Export** writes into `导出` beside the launcher. PNG and SVG capture the current viewport only; choose **AI discussion notes (Markdown)** to export the entire nested project with Mermaid and explicit port connections. Project data stays in the `项目库` folder. To carry your saved work to another copy, copy that folder or import individual `.structmap` files. Archive exports separately if you need them.

**Compare** opens another project in a second window. Live editing is opt-in and local to the current Windows account; it does not sync with other computers. Human-authored diagram text is never translated by the app.
