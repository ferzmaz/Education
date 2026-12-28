# Making a release

1. Raise `Version` in `Directory.Build.props`. Both apps use it.
2. Say what is new in `release-notes.json` (shown in the message about the new version and by the Update button, English and Russian, one or two short sentences) and in `CHANGELOG.md`.
3. Run `.\release.ps1`. It builds and checks both apps and puts `Education-Setup.exe`, `Education.apk` and `update.json` into `artifacts\release\v<version>`.
4. Commit and push the sources.
5. Create a **draft** release with the tag `v<version>` and upload all three files. Publish it only when all of them are there: from that moment installed apps find it within about six hours, show a message and offer the update.

Keep the three file names. The download links in the README and the Update button depend on them.

## Keys

`mobile\signing` is not in the repository. It holds the Android signing key with its password and `update.key`, which signs `update.json`. Without them nobody can publish an update that installed apps accept, not even the author, so keep a copy in a safe place.

## How an update is checked

The app reads `update.json` from the latest release and accepts it only with the signature of `update.key`. It holds the version, the sizes and the SHA-256 of both packages. After the button is pressed the package is loaded, compared and only then started. On Windows the installer exchanges the whole `app` folder and brings the previous one back if something fails. The `data` folder is never touched.
