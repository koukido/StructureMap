# Version history

## 0.3.5

- See whether a project is unsaved, an imported copy, modified, or saved. Open the file location, copy its path, save to a chosen folder, and search the project library. Opening the original and importing a copy are separate actions.
- Draw colored group frames and add multiline annotations on the canvas. Markup is saved with the project and included in PNG, SVG, and discussion exports without adding graph ports. Open projects containing the new markup in 0.3.5 or a compatible newer version.

## 0.3.4 (local)

- The canvas text editor uses an activatable window so the input method can locate the caret. Enter and Escape are left to the input method during composition.

## 0.3.3 (local)

- Drag out a blank text box with the Rectangle tool. Resize from its corners or double-click to type on the canvas.
- Start a connection from a node's menu and click a second node. Disconnect an individual line from its own context menu.
- Convert a box into a table, add rows and columns, and choose left/right row ports and top/bottom column ports. Port placement and arrow direction are independent in new tables.
- The portable package has one startup entry. Runtime files and diagnostic tools stay in the app folder.

## 0.3.2 (local)

- The canvas menu starts with Node, Port table and Note. Specialized types and page tools have their own submenus.
- Port tables show only their row sockets: a hollow blue ring for input and an orange arrow for output. The striped square is the resize grip. Add inputs and outputs separately from the table's context menu.
- General-purpose sockets on other nodes are teal rings with a center dot, distinct from the gray resize grip.
- Edit titles, summaries and port names on the canvas with Enter to confirm or Esc to cancel. The full inspector and subdiagram navigation remain available.

## 0.3.1 (local)

- Independent grid snapping and smart guides, with temporary Alt override.
- Select nodes to align edges or centers, distribute equal gaps, or snap the selection as a group. Port connections are preserved.

## 0.3.0

- Choose English, Japanese, or Simplified Chinese in the project picker or via **A/文** in the editor.
- Interface settings, labels and built-in resource example follow the selected language. Existing diagram text is unchanged.
- Separate self-contained Windows x64 ZIP. No .NET installation is required.

## 0.2.0

- Exports full AI discussion notes as Markdown and Mermaid, including nested diagrams and their port connections.
- PNG and SVG export only the visible region of the current canvas.

## 0.1.0

- Added contextual creation, port tables and route junctions, saved projects, and opt-in local live editing.
