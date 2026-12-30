# Setting up a list

[Back to the README](../README.md)

Pick one. Playing with friends, only one of you sets up a Sheet or Firebase; everyone else just pastes the list link you send them.

| | On this PC | Google Sheet | Firebase |
|---|---|---|---|
| For | Solo, offline | Solo or co-op | Solo or co-op |
| You need | Nothing | A Google account | A Google account |
| Setup | One click | ~5 min: paste a script, deploy | ~5 min: create a database, paste rules |
| Sync speed | Doesn't sync | A few seconds | Under a second |
| See the list outside the app | Yes, it's a JSON file | Yes, it's a normal Sheet you can tick in | Only in the Firebase console |

## On this PC

Click **Use a list on this PC** when you first start the app (or ⚙ Settings → **Switch list…** later). The list and notes are saved to `%APPDATA%\ToDuneList\list.json` as you go; ⚙ Settings → **Show** opens its folder. Back that file up to keep your list, and click **Resync** after editing it by hand. Switching to a shared list later doesn't copy these items into it; the file stays, so switching back brings your list back.

## Option A: Google Sheet

1. Create a new Google Sheet at [sheets.new](https://sheets.new) and give it a name.
2. Open **Extensions → Apps Script**.
3. Delete what's in the editor and paste the setup script: click **Copy setup script** in To-Dune List, or copy [`google-sheet/Code.gs`](../google-sheet/Code.gs). Click **Save** (the disk icon).
4. Click **Deploy → New deployment**. Click the gear next to **Select type** and choose **Web app**.
5. Set **Execute as: Me** and **Who has access: Anyone**, then click **Deploy**.
6. Google asks you to authorize the script. Pick your account. Because the script is yours and not published, Google warns "Google hasn't verified this app": click **Advanced → Go to (your project) (unsafe)**, then **Allow**. The script can only access this one Sheet.
7. Copy the **Web app URL**. It looks like `https://script.google.com/macros/s/AKfy…/exec`.
8. In To-Dune List, paste it in **Connect a list** and click **Join list**. That URL is your list link: if you're playing with friends, send it to them.

The Sheet gets two tabs, **Items** and **Notes**. You can tick checkboxes, edit text, or type a new item in the **text** column, and the app picks it up within a few seconds. Leave the `id` and `at` columns alone.

If you later change the script, use **Deploy → Manage deployments → Edit → Version: New version**, so the link stays the same.

## Option B: Firebase

1. Go to the [Firebase console](https://console.firebase.google.com/), sign in with a Google account, and **Create a project** (any name; you can turn off Google Analytics).
2. In the project, open **Build → Realtime Database → Create Database**. Pick the location closest to you and start in **locked mode**.
3. Open the database's **Rules** tab, replace everything with the contents of [`firebase/database.rules.json`](../firebase/database.rules.json), and click **Publish**.
4. Copy the database URL shown at the top of the **Data** tab. It looks like `https://your-project-default-rtdb.firebaseio.com/` or `https://your-project-default-rtdb.europe-west1.firebasedatabase.app/`.
5. In To-Dune List, paste it under **Or start a list in Firebase** and click **Create new list**.
6. Playing with friends? Open ⚙ Settings, click **Copy** next to the list link and send it to them.

The free Spark plan is far more than a solo player or a small group needs.

## Privacy

Anyone with a list link can read and change that list, so share it only with people you play with (or nobody, if you play solo). Firebase links use long random codes and nobody can browse the database to find them; a Google Sheet web app link is just as hard to guess. To cut someone off, start a new list and share the new link (for a Sheet, you can also **Deploy → Manage deployments → Archive**).
