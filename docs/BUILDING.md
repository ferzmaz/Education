# Building Education

You need Windows 10 or 11 and the .NET SDK named in `global.json`.

## Windows app

```powershell
.\build.ps1
```

This restores the packages, runs the tests, builds the program into `artifacts\build\win-x64` and checks its windows on test data. Test windows appear for about half a minute. `-SkipTests` only builds.

To try it, give it a folder for its data:

```powershell
.\artifacts\build\win-x64\Education.exe --data C:\Temp\education-test
```

A program that is not installed never looks for a database on its own, so a test build cannot open your real words by mistake.

One test at a time: `dotnet run --project tests/Education.Tests -c Release -- --only "update:"`.

## Android app

```powershell
.\build-mobile.ps1
```

It needs the .NET SDK with the `maui-android` workload, a JDK and the Android SDK in one folder with the subfolders `dotnet`, `jdk` and `sdk`. Name the folder in `EDUCATION_ANDROID_TOOLS`. The first build makes a signing key in `mobile\signing`. Keep it: Android updates an app only when the signature is the same. `-Emulator` builds for the x86-64 emulator.

The phone screens also run in a browser: `dotnet run --project tools/Education.MobilePreview -- --data C:\Temp\education-test`, then open `http://127.0.0.1:5188`.

## What is different in your own build

- **Updates:** the Update button opens the release page. Only the packages from there can replace themselves, because your build has another signature.
- **Google account:** signing in needs your own client from Google Cloud with the Drive API and the scope `drive.appdata`. For Windows, put the downloaded file of a *Desktop* client at `google\client.json`. For Android, register the package name and the SHA-1 of your key. Exchange over the home network works without this.

## Where things are

`SyncMerge.cs`, `SyncEngine.cs`, `SyncLink.cs`, `SyncCloud.cs` and `Updates.cs` in `src/Education.Core` each begin with a description of how that part works. The scripts for a release are described in [RELEASING.md](RELEASING.md).
