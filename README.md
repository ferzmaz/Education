<p align="center"><img src="docs/images/icon.png" width="96" alt=""></p>
<h1 align="center">Education</h1>
<p align="center">Learn words and phrases so that they stay in your memory.<br>A free app for Windows and Android. Both work together.</p>
<p align="center">
  <a href="https://github.com/ferzmaz/Education/releases/latest/download/Education-Setup.exe"><img src="https://img.shields.io/badge/Download-Windows-F5873A?style=for-the-badge&labelColor=141414" alt="Download for Windows"></a>
  <a href="https://github.com/ferzmaz/Education/releases/latest/download/Education.apk"><img src="https://img.shields.io/badge/Download-Android-F5873A?style=for-the-badge&labelColor=141414" alt="Download for Android"></a>
</p>
<p align="center"><img src="docs/images/home.png" width="820" alt="The main page with topics and folders"></p>

## What it does

- **You type the answer.** The app checks it and shows the right one. Words you get wrong come back until you know them.
- **It repeats at the right time.** After 15 minutes, 1 hour, 8 hours, 1 day, 3 days, 7 days and then every 30 days. A reminder tells you when.
- **Your words, your order.** Make topics and folders, add cards one by one or paste a whole list.
- **You see your progress.** Statistics show what you have learned and what needs another look.
- **Computer and phone together.** Start on one, continue on the other: through your Google account or directly over your home Wi-Fi.
- **It is yours.** No ads, no subscription. It works without internet, and your words stay on your devices.

Cards can be in English, Russian, Ukrainian and Slovak, in any combination. The app itself speaks English and Russian.

<p align="center">
  <img src="docs/images/study.png" width="560" alt="A question and a typed answer">
  <img src="docs/images/phone.png" width="190" alt="The same words on the phone">
</p>

## Install

| | |
|---|---|
| **Windows 10 or 11** | Download [Education-Setup.exe](https://github.com/ferzmaz/Education/releases/latest/download/Education-Setup.exe) and open it. No administrator rights are needed. |
| **Android 8 or newer** | Download [Education.apk](https://github.com/ferzmaz/Education/releases/latest/download/Education.apk) on the phone and open it. |

Windows may say that the publisher is unknown: choose **More info → Run anyway**. Android asks once whether your browser may install apps. Both appear because the app does not come from a store.

> Please do not use the green **Code** button to install the app. It downloads the source code for developers, not the program.

## Updates

When a new version is out, a message comes by itself, on the computer and on the phone. Press **Update** in it, or the button at the bottom of the app. Nothing is installed until you press it. Your words, statistics and schedule stay, and a backup is made first.

## Connect the computer and the phone

Open **Sync** in both apps and choose a way, or use both:

- **Google account:** sign in to the same account on both devices. Works anywhere with internet. The app sees only its own hidden folder in your Google Drive, not your files.
- **Home network:** show the code on the computer and scan it with the phone. No internet or account needed.

## Questions and ideas

Something does not work, or you have an idea? [Open an issue](https://github.com/ferzmaz/Education/issues).

What happens with your data: [Privacy policy](https://ferzmaz.github.io/Education/privacy.html). What changed: [Changelog](CHANGELOG.md).

## For developers

C# and .NET 10: WPF on Windows, .NET MAUI with Blazor on Android, SQLite, one shared core.

| Folder | What is inside |
|---|---|
| `src/Education.Core` | Rules, schedule, statistics, storage, exchange between devices, updates |
| `src/Education.Desktop` | Windows app |
| `src/Education.Mobile`, `src/Education.Mobile.UI` | Android app and its screens |
| `tests/Education.Tests` | Tests |

How to build and change it: [docs/BUILDING.md](docs/BUILDING.md). The code is under the [MIT license](LICENSE). Fonts and libraries have [their own licenses](THIRD-PARTY-NOTICES.md).
