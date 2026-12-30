# Using To-Dune List

[Back to the README](../README.md)

## Features

- **List:** add next steps, tick them off, drag to reorder, double-click to edit, delete with undo.
- **Subtasks:** break a step into smaller ones. Hover an item and click **+**; the parent shows progress like "1/3 done".
- **Notes:** a notepad for coordinates, base codes, who's farming what.
- **Solo or co-op:** playing alone, keep the list in a file on your PC: no account, works offline. Playing together, keep it in a Google Sheet or a free Firebase database that you own and send the link to your friends: changes reach everyone within a few seconds (Sheet) or under a second (Firebase).
- **Overlay:** see-through, always on top, clicks pass straight through to the game. While pinned it can show everything, hide done items, or just the next 3, and it can show itself only while Dune: Awakening is running.
- **Quick add** (`Ctrl+\` by default): add an item from in-game without opening the list.
- **Show / hide hotkey** (`\` by default, change it in Settings): press to edit, press again to pin it back over the game. While the app runs, that key is reserved for it, so `\` can't be typed elsewhere; pick another key in Settings if you need it.

It never touches the game: no injection, no memory reading, no packet capture. It's an ordinary window drawn on top, like Discord's or OBS's.

## Controls

| Do this | How |
|---|---|
| Edit the list | Press **\\** (or left-click the tray icon while the list is hidden) |
| Pin it over the game | Press **\\** again, press **Esc**, or just click the game |
| Hide it | The **–** button, or left-click the tray icon |
| Move it | Drag the empty space between the tabs and the buttons at the top while editing |
| Resize it | Drag the bottom-right corner while editing |
| Edit an item | Double-click it |
| Reorder items | Drag an item by its text |
| Add an item without opening the list | Press **Ctrl+\\**, type, press **Enter** |
| Change hotkey, name, size, opacity | The ⚙ button |
| Fetch the list again right now | **Resync**, bottom right while editing |

## Updates

The app updates itself from this repo's releases. Updates install when you quit the app, or right away with **Restart to update** in the tray menu.
