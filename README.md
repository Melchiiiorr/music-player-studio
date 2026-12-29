![Music Player Studio, the customizable music player for Macro Deck 3](docs/banner.png)

# 🎵 Music Player Studio

**The fully customizable music player for Macro Deck 3**: title, cover, controls, per-app audio output, app volume
and add to playlist, for Spotify, YouTube Music, Jellyfin and any app in the Windows media panel.

![Macro Deck 3](https://img.shields.io/badge/Macro%20Deck-3-1db954)
![.NET 10](https://img.shields.io/badge/.NET-10-512bd4)
![Windows](https://img.shields.io/badge/Windows-10%201803%2B-0078d4)
![MIT license](https://img.shields.io/badge/license-MIT-green)
![Version](https://img.shields.io/badge/version-1.9.3-informational)

> 🇫🇷 [Version française](README.fr.md) · The plugin itself is in English and French.

---

## ✨ The 4 widgets

| Widget | What it does | Account needed |
|---|---|---|
| **Music Player Studio** | Title, artist, album, cover, progress, previous / play / next | none |
| **Audio output** | Changes the output (headphones, speakers, TV…) **of the music app only**, like the Windows volume mixer | none |
| **App volume** | A slider for the app's volume (never the PC's), in the Windows mixer or inside the app itself, plus the `music_player_studio_volume` variable | none for the mixer |
| **Add to playlist** | Adds the current track to one of your playlists, on the platform playing it; a tick marks those that already have it | Spicetify (free), a Google account or a Jellyfin server |

They all share the same choice of apps: pick Spotify + YouTube Music, for example, and the widget follows only those.
A video in the browser or the sound of a game no longer takes it over.

## 🎨 Everything is customizable

- **Layouts**: cover on the left, on top, in the background, or text only. Each adapts to wide, square and tall
  widgets. Text never overflows: the plugin shrinks what does not fit.
- **Sizes** set separately (40–300%) for each element, Windows or imported fonts, weight, number of lines.
- **Colours**: text, accent, buttons, solid or transparent background, automatic tint taken from the cover, volume
  slider colour per platform (Spotify green, YouTube Music red, Jellyfin purple…).
- **Icons**: pick one or use **your own picture** (PNG, JPEG, GIF, WebP), with its colour. The Audio output widget
  takes **a different icon or picture for each output**.
- **Your own texts**, with `{app}`, `{track}`, `{artist}` and `{output}` (e.g. `🎧 {output}`).
- **Lists inside the widget** (outputs, playlists): no big window, the list opens in the tile with a short animation.
  Adjustable size, editable or hidden title, optional arrows and close cross. It closes by itself 5 s (adjustable) after
  the last touch, and stays open while a finger is on it, even to scroll.

## 🟢 Spotify without Premium, thanks to Spicetify

With [Spicetify](https://spicetify.app) installed, the plugin sets up its own extension (`music-player-studio.js`) in
one click from the account wizard. In-app volume and adding to playlists then work with a **free Spotify account**, with
no developer app. The extension only talks to the plugin, locally (`ws://127.0.0.1:26560`).

## 🔴 YouTube Music

In-app volume works with the **YouTube Music Desktop**, **Limusic** or **Pear Desktop** app; playlists work with a
Google account, through the free YouTube Data API.

## 🟣 Jellyfin Desktop

Connect your Jellyfin server for the series or film poster, the progress bar, in-app volume, the exact track and
playlists. You sign in with a code (Quick Connect), never with your password.

## 📦 Installation

1. Download **`Music Player Studio 1.9.3.macroDeckPlugin`** from the [Releases](../../releases).
2. In Macro Deck, open **Integrations**, choose to install from a file, and pick it.
3. The package is not signed by the Store: tick the consent box. Updates keep your widgets' settings.
4. Add a widget to your deck and open its settings.
5. For in-app volume and playlists, connect your accounts: in **Integrations**, open **Music Player Studio** and add a
   configuration. The step-by-step guide is in [GUIDE.md](GUIDE.md).

**Requirements**: Windows 10 version 1803 or later, Macro Deck 3.

## 🛠️ Building from source

You need the .NET 10 SDK and the `macrodeck-plugin` tool (`dotnet tool install -g MacroDeck.Plugin.Cli`).

```bash
dotnet test                                   # 356 tests
cd src/MusicPlayerStudio
macrodeck-plugin build --output ../../dist    # makes the .macroDeckPlugin
macrodeck-plugin preview render --project . --cells 4x2 --cells 2x2   # PNG previews
```

## 🗂️ Structure

| Folder | Contents |
|---|---|
| `Media/` | Windows media sessions (title, cover, position, commands); `Media/Audio/`: outputs and volume per app (Core Audio) |
| `Accounts/` | Spotify, YouTube Data, Pear Desktop, YouTube Music Desktop / Limusic, Jellyfin, OAuth, account wizard, local Spicetify bridge |
| `Widget/` | The player (adaptive view, fitting, colours); `Output/`, `Volume/`, `Playlist/`: companion widgets; `Tiles/`: shared view, in-tile list and settings |
| `Spicetify/` | The Spicetify extension and its installer |
| `Variables/` | The `music_player_studio_volume` variable |
| `Localization/` | English and French texts |
| `tests/` | Unit and integration tests (Macro Deck's official harness) |

## 🔒 Privacy

Data only goes to the services you connect yourself (Spotify, Google, your Jellyfin server). Tokens stay in Macro Deck's
configuration on your PC, and the Spicetify bridge only listens on `127.0.0.1`.

## 📄 License

Released under the [MIT](LICENSE) license: free to use, modify and redistribute, as long as this license is kept.

---

*Independent project, not affiliated with Spotify, Google / YouTube, Jellyfin or Macro Deck.*
