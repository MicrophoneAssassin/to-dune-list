![To-Dune List: a shared checklist that floats over Dune: Awakening](docs/banner.png)

# To-Dune List

A checklist and notepad that floats over Dune: Awakening, so you can see what to do next without alt-tabbing. Use it on your own, or share it so you and your friends all see the same list.

- **List:** add next steps, tick them off, drag to reorder, double-click to edit, delete with undo.
- **Subtasks:** break a step into smaller ones. Hover an item and click **+**; the parent shows progress like "1/3 done".
- **Notes:** a notepad for coordinates, base codes, who's farming what.
- **Solo or co-op:** playing alone, keep the list in a file on your PC: no account, works offline. Playing together, keep it in a Google Sheet or a free Firebase database that you own and send the link to your friends: changes reach everyone within a few seconds (Sheet) or under a second (Firebase).
- **Overlay:** see-through, always on top, clicks pass straight through to the game. While pinned it can show everything, hide done items, or just the next 3, and it can show itself only while Dune: Awakening is running.
- **Quick add** (`Ctrl+\` by default): add an item from in-game without opening the list.
- **Show / hide hotkey** (`\` by default, change it in Settings): press to edit, press again to pin it back over the game. While the app runs, that key is reserved for it, so `\` can't be typed elsewhere; pick another key in Settings if you need it.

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
3. If a friend sent you a list link, paste it and click **Join list**. Playing solo, click **Use a list on this PC** and you're done. Otherwise, set up a shared list (below).

The app updates itself from this repo's releases. Updates install when you quit the app, or right away with **Restart to update** in the tray menu.

Run the game in **borderless windowed** mode; true fullscreen hides every overlay.

## Using it

| Do this | How |
|---|---|
| Edit the list | Press **\\** (or click the tray icon) |
| Pin it over the game | Press **\\** again, press **Esc**, or just click the game |
| Hide it | The **–** button, or left-click the tray icon |
| Move it | Drag the empty space between the tabs and the buttons at the top while editing |
| Resize it | Drag the bottom-right corner while editing |
| Edit an item | Double-click it |
| Reorder items | Drag an item by its text |
| Add an item without opening the list | Press **Ctrl+\\**, type, press **Enter** |
| Change hotkey, name, size, opacity | The ⚙ button |
| Fetch the list again right now | **Resync**, bottom right while editing |

## Setting up a list

Pick one. Playing with friends, only one of you sets up a Sheet or Firebase; everyone else just pastes the list link you send them.

| | On this PC | Google Sheet | Firebase |
|---|---|---|---|
| For | Solo, offline | Solo or co-op | Solo or co-op |
| You need | Nothing | A Google account | A Google account |
| Setup | One click | ~5 min: paste a script, deploy | ~5 min: create a database, paste rules |
| Sync speed | Doesn't sync | A few seconds | Under a second |
| See the list outside the app | Yes, it's a JSON file | Yes, it's a normal Sheet you can tick in | Only in the Firebase console |

### On this PC

Click **Use a list on this PC** when you first start the app (or ⚙ Settings → **Switch list…** later). The list and notes are saved to `%APPDATA%\ToDuneList\list.json` as you go; ⚙ Settings → **Show** opens its folder. Back that file up to keep your list, and click **Resync** after editing it by hand. Switching to a shared list later starts that list empty; the file stays, so switching back brings your list back.

### Option A: Google Sheet

1. Create a new Google Sheet at [sheets.new](https://sheets.new) and give it a name.
2. Open **Extensions → Apps Script**.
3. Delete what's in the editor and paste the setup script: click **Copy setup script** in To-Dune List, or copy [`google-sheet/Code.gs`](google-sheet/Code.gs). Click **Save** (the disk icon).
4. Click **Deploy → New deployment**. Click the gear next to **Select type** and choose **Web app**.
5. Set **Execute as: Me** and **Who has access: Anyone**, then click **Deploy**.
6. Google asks you to authorize the script. Pick your account. Because the script is yours and not published, Google warns "Google hasn't verified this app": click **Advanced → Go to (your project) (unsafe)**, then **Allow**. The script can only access this one Sheet.
7. Copy the **Web app URL**. It looks like `https://script.google.com/macros/s/AKfy…/exec`.
8. In To-Dune List, paste it in **Connect a list** and click **Join list**. That URL is your list link: if you're playing with friends, send it to them.

The Sheet gets two tabs, **Items** and **Notes**. You can tick checkboxes, edit text, or type a new item in the **text** column, and the app picks it up within a few seconds. Leave the `id` and `at` columns alone.

If you later change the script, use **Deploy → Manage deployments → Edit → Version: New version**, so the link stays the same.

### Option B: Firebase

1. Go to the [Firebase console](https://console.firebase.google.com/), sign in with a Google account, and **Create a project** (any name; you can turn off Google Analytics).
2. In the project, open **Build → Realtime Database → Create Database**. Pick the location closest to you and start in **locked mode**.
3. Open the database's **Rules** tab, replace everything with the contents of [`firebase/database.rules.json`](firebase/database.rules.json), and click **Publish**.
4. Copy the database URL shown at the top of the **Data** tab. It looks like `https://your-project-default-rtdb.firebaseio.com/` or `https://your-project-default-rtdb.europe-west1.firebasedatabase.app/`.
5. In To-Dune List, paste it under **Or start a list in Firebase** and click **Create new list**.
6. Playing with friends? Open ⚙ Settings, click **Copy** next to the list link and send it to them.

The free Spark plan is far more than a solo player or a small group needs.

### Privacy

Anyone with a list link can read and change that list, so share it only with people you play with (or nobody, if you play solo). Firebase links use long random codes and nobody can browse the database to find them; a Google Sheet web app link is just as hard to guess. To cut someone off, start a new list and share the new link (for a Sheet, you can also **Deploy → Manage deployments → Archive**).

## Building from source

Requires the .NET 8 SDK on Windows.

```powershell
dotnet run --project src/ToDuneList
```

### Making a release

1. Write the release notes in `release-notes/<version>.md` (for example `release-notes/0.0.6.md`). Start them with a `**Codename:**` line; the release build stops if the file or that line is missing.
2. Push a version tag. GitHub Actions builds the installer with [Velopack](https://velopack.io) and publishes the release with those notes:

```powershell
git tag v0.0.6
git push origin v0.0.6
```

The update check in `src/ToDuneList/MainWindow.xaml.cs` (`RepoUrl`) must point at this repository.
