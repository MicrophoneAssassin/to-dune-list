![To-Dune List: a shared checklist that floats over Dune: Awakening](docs/banner.png)

# To-Dune List

A checklist and notepad that floats over Dune: Awakening, so you can see what to do next without alt-tabbing. Use it on your own, or share it so you and your friends all see the same list.

- **List and notes:** steps with subtasks, plus a notepad for coordinates and base codes.
- **Solo or co-op:** keep the list on your PC, or share it through your own Google Sheet or Firebase database.
- **Overlay:** see-through and always on top; clicks pass through to the game.

It never touches the game: no injection, no memory reading, no packet capture. It's an ordinary window drawn on top, like Discord's or OBS's.

## Gallery

<table>
  <tr>
    <td align="center"><img src="docs/screenshots/list.png" width="300" alt="Editing the list"><br>Editing the list</td>
    <td align="center"><img src="docs/screenshots/pinned-next-3.png" width="300" alt="Pinned, showing the next 3"><br>Pinned, showing the next 3</td>
  </tr>
</table>

[See notes, settings and setup in the gallery](GALLERY.md)

## Install

1. Download `ToDuneList-win-Setup.exe` from the [latest release](../../releases/latest).
2. Run it. Windows may say "Windows protected your PC" because the installer isn't code-signed: click **More info → Run anyway**.
3. If a friend sent you a list link, paste it and click **Join list**. Playing solo, click **Use a list on this PC**. To start a shared list, set up a [Google Sheet](docs/setup.md#option-a-google-sheet) or [Firebase](docs/setup.md#option-b-firebase).

Run the game in **borderless windowed** mode; true fullscreen hides every overlay.

## Quick start

| Key | Does |
|---|---|
| **\\** | Edit the list; press again to pin it back over the game |
| **Ctrl+\\** | Add an item without opening the list |

While the app runs, `\` can't be typed elsewhere; you can change the key in ⚙ Settings.

## More

- [Using the app](docs/using.md): all features and controls
- [Setting up a list](docs/setup.md): on this PC, Google Sheet, Firebase, and privacy
- [Building and releasing](docs/development.md)
