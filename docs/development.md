# Building and releasing

[Back to the README](../README.md)

## Building from source

Requires the .NET 8 SDK on Windows.

```powershell
dotnet run --project src/ToDuneList
```

## Making a release

1. Write the release notes in `release-notes/<version>.md` (for example `release-notes/0.0.6.md`). Start them with a `**Codename:**` line; the release build stops if the file or that line is missing.
2. Push a version tag. GitHub Actions builds the installer with [Velopack](https://velopack.io) and publishes the release with those notes:

```powershell
git tag v<version>
git push origin v<version>
```

The update check in `src/ToDuneList/MainWindow.xaml.cs` (`RepoUrl`) must point at this repository.
