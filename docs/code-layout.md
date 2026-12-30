# Code layout

[Back to the README](../README.md)

- `src/ToDuneList/`: the app. `MainWindow.xaml(.cs)` holds most UI and behaviour; `IListBackend.cs` is the storage interface, implemented by `LocalBackend.cs`, `SheetBackend.cs` and `SyncClient.cs` (Firebase).
- `google-sheet/Code.gs`: Apps Script for the Sheet backend, embedded in the app.
- `firebase/database.rules.json`: rules users paste into their own database.
- `release-notes/<version>.md`: one file per release.
- `.github/workflows/release.yml`: builds and publishes on a `v*` tag.
