# To-Dune List

Windows overlay checklist and notepad for Dune: Awakening. C#, WPF, .NET 8, packaged with Velopack.

Where things are in the code: `docs/code-layout.md`. Read it when you need to find a file.

## Commands

Windows with the .NET 8 SDK: `dotnet run --project src/ToDuneList`. There are no tests.

Releasing: see `docs/development.md`.

## Gotchas

- The app must never touch the game: no injection, memory reading or packet capture. Game detection reads process names only.
- Debug builds use `%APPDATA%\ToDuneList-Dev`, run beside an installed copy, and accept loopback list URLs.
- Users have their own deployed copy of `Code.gs` and their own Firebase rules, so changes to either don't reach existing lists by themselves. Keep the app compatible with old copies.
- Item and notes length limits appear in the UI, `Code.gs` and the Firebase rules; change them together.
- Subtasks are items with id `parentId~ownId`.
- In-app setup text says "see the README" for Firebase, so `README.md` must keep a link to `docs/setup.md`.

## Docs

- `docs/using.md`: features and controls. Update it when behaviour changes.
- `docs/setup.md`: list setup and privacy.
- `docs/development.md`: build and release.
