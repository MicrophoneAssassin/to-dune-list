# To-Dune List

A shared checklist and notepad that floats over Dune: Awakening, so you and your friends can see what to do next without alt-tabbing.

- **List:** add next steps, tick them off, double-click to edit, delete with undo.
- **Notes:** one shared notepad for coordinates, base codes, who's farming what.
- **Live sync:** changes appear for everyone on the list within a second.
- **Overlay:** see-through, always on top, clicks pass straight through to the game.
- **One hotkey** (`\` by default, change it in Settings): press to edit, press again to pin it back over the game. While the app runs, that key is reserved for it, so `\` can't be typed elsewhere; pick another key in Settings if you need it.

It never touches the game: no injection, no memory reading, no packet capture. It's an ordinary window drawn on top, like Discord's or OBS's.

## Install

1. Download `ToDuneList-win-Setup.exe` from the [latest release](../../releases/latest).
2. Run it. Windows may say "Windows protected your PC" because the installer isn't code-signed: click **More info → Run anyway**.
3. Paste the list link your friend sent you and click **Join list**.

The app updates itself from this repo's releases. Updates install when you quit the app, or right away with **Restart to update** in the tray menu.

Run the game in **borderless windowed** mode; true fullscreen hides every overlay.

## Using it

| Do this | How |
|---|---|
| Edit the list | Press **\\** (or click the tray icon) |
| Pin it over the game | Press **\\** again, press **Esc**, or just click the game |
| Hide it | The **–** button, or left-click the tray icon |
| Move it | Drag the title while editing |
| Resize it | Drag the bottom-right corner while editing |
| Edit an item | Double-click it |
| Change hotkey, name, opacity | The ⚙ button |

## Setting up a list (only the person who starts it)

The list lives in a free Firebase Realtime Database you own. One-time setup, about 5 minutes:

1. Go to the [Firebase console](https://console.firebase.google.com/), sign in with a Google account, and **Create a project** (any name; you can turn off Google Analytics).
2. In the project, open **Build → Realtime Database → Create Database**. Pick the location closest to you and start in **locked mode**.
3. Open the database's **Rules** tab, replace everything with the contents of [`firebase/database.rules.json`](firebase/database.rules.json), and click **Publish**.
4. Copy the database URL shown at the top of the **Data** tab. It looks like `https://your-project-default-rtdb.firebaseio.com/` or `https://your-project-default-rtdb.europe-west1.firebasedatabase.app/`.
5. In To-Dune List, paste it under **Starting a new list?** and click **Create new list**.
6. Open ⚙ Settings, click **Copy** next to the list link and send it to your friend.

The free Spark plan is far more than two players need.

### Privacy

Anyone with a list link can read and change that list, so share it only with people you play with. The rules only allow access to lists with long, random codes, and nobody can browse the database to find them. To cut someone off, create a new list and share the new link.

## Building from source

Requires the .NET 8 SDK on Windows.

```powershell
dotnet run --project src/ToDuneList
```

### Making a release

Push a version tag. GitHub Actions builds the installer with [Velopack](https://velopack.io) and publishes the release:

```powershell
git tag v0.0.2
git push origin v0.0.2
```

The update check in `src/ToDuneList/MainWindow.xaml.cs` (`RepoUrl`) must point at this repository.
