# Music Player Studio 1.9.3 — setup guide

🇫🇷 [Version française](GUIDE.fr.md)

## 1. Following two or three platforms

In the settings of any of the plugin's widgets, choose the apps to follow, for example **Spotify** and **YouTube
Music**. The widget follows only those apps. If both play, it keeps the one it was showing and switches when the other
takes over. A closed app stays in the list, marked as not open.
**Show the playing app while this one is closed**: if none of the chosen apps is open, the widget shows what plays
elsewhere.

## 2. Audio output (no account)

- Shows the output of the followed app ("Headphones", "Speakers") and changes it **for that app only**, exactly like
  *Windows Settings › Sound › Volume mixer*.
- **A press**: *Opens the list* (inside the widget itself: the outputs plus "System default"; the cross, or 5 s without a
  touch, closes it) or *Next output* (goes through the ticked outputs, or all of them if none is ticked).
- **Icon per output**: for each output, an icon (headphones, speaker, screen, star…) and/or your *own picture* (a PNG,
  JPEG, GIF or WebP file, which takes precedence over the icon). Used on the widget and in the list. *Automatic* picks
  headphones or a speaker from the name.
- Needs Windows 10 version 1803 or later. The app must have played sound at least once since it started before it can be
  moved; otherwise the widget says so.
- Windows remembers the choice per app, like the mixer does. "System default" undoes it.
- YouTube Music **in a browser**: the whole browser changes output, as Windows does not separate tabs. With the desktop
  app, only that app moves.

## 3. Connecting accounts

In Macro Deck, open **Integrations** › **Music Player Studio** and add a configuration. One account per configuration;
start again for each service. The player and the audio output work without any account.

### Spotify through Spicetify: volume and playlists, free account (recommended)

[Spicetify](https://spicetify.app) must already be installed.

1. In the wizard, choose **Spotify through Spicetify**, leave **Install the extension** ticked and continue.
2. The plugin copies its extension `music-player-studio.js` into `%appdata%\spicetify\Extensions`, enables it and runs
   `spicetify apply`: Spotify restarts. The wizard waits for the extension to connect, then finishes.
3. If the plugin cannot find the `spicetify` command, it still copies the file: in a terminal, run
   `spicetify config extensions music-player-studio.js`, then `spicetify apply`, and continue.

From then on, while Spotify (with Spicetify) is open, the in-app volume and "Add to playlist" go through the extension:
no Premium, no developer app. The extension only talks to the plugin, on this PC (`ws://127.0.0.1:26560`). After a Spotify
update, run `spicetify apply` again if it stops answering. To update the extension along with the plugin, go through
"Spotify through Spicetify" again with **Install the extension** ticked.

### Spotify: developer account (Premium required)

1. Open <https://developer.spotify.com/dashboard>, sign in, **Create app** (any name) and tick **Web API**.
2. In **Redirect URIs**, paste exactly the address the wizard shows
   (`http://127.0.0.1:<port>/api/integrations/oauth/callback`), then **Save**.
3. Copy the **Client ID** into the wizard, continue and accept in the browser.
4. Spotify requires **Premium** for developer apps (February 2026 rule) and for setting the volume. If the account that
   listens is not the one that created the app, add its e-mail under **User Management**.
5. The volume controls the active Spotify device: if nothing plays, Spotify answers that there is no active device.

### YouTube Music: playlists (Google account)

1. Open <https://console.cloud.google.com>, create a project, go to **APIs & Services** and enable **YouTube Data API
   v3**.
2. **OAuth consent screen**: type *External*, then **Publish app** (status *In production*). In *Testing*, Google signs
   you out every 7 days. No Google verification is needed for your own use.
3. **Credentials › Create credentials › OAuth client ID**, type **TVs and Limited Input devices**. Copy the client ID and
   client secret into the wizard.
4. The wizard shows a code: open <https://www.google.com/device>, enter it and allow access to YouTube. If Google warns
   that the app is not verified, open *Advanced* and continue: it is your own app. Then continue in the wizard.
5. Free quota: 10,000 units a day. Adding a track costs 50 units (about 200 a day). Without a connected desktop app (next
   step), the track is found through a search (100 units): connect Pear Desktop, YouTube Music Desktop or Limusic to add
   the exact video and save quota.

### YouTube Music: in-app volume (desktop app)

YouTube Music has no volume API, so one of these desktop apps is needed.

- **Pear Desktop** (formerly th-ch's *YouTube Music*): in *Plugins*, enable **API Server** (port 26538). In the wizard,
  choose Pear Desktop, continue, then allow the request in the app's window.
- **YouTube Music Desktop App** (ytmdesktop): in *Settings › Integrations*, enable **Companion server** and **Enable
  companion authorization**. The wizard shows a code: check that the app shows the same one, then allow it.
- **Limusic**: it uses the same API and the same port (9863) as YouTube Music Desktop App. In its integration settings,
  turn on **Let other programs control Limusic**, then **Allow new apps**. In the wizard, choose *YouTube Music Desktop
  App or Limusic* and allow the code shown (30 seconds). Close YouTube Music Desktop App first, and if you had already
  connected it, delete that configuration: its authorization is not valid for Limusic. The widgets show Limusic as
  "YouTube Music".

YouTube Music Desktop App and Limusic only give their state every 5 seconds: a volume changed inside the app can take up
to 5 seconds to show on the widget.

### Jellyfin Desktop: progress bar, in-app volume, exact track and playlists

With nothing connected, the widgets already show Jellyfin Desktop's title, artist and cover, with the controls, the audio
output and the mixer volume. For the rest, connect your server:

1. In the wizard, choose **Jellyfin Desktop** and enter your server's address (for example `http://192.168.1.10:8096`).
2. The wizard shows a code. In Jellyfin, with **the same account as in Jellyfin Desktop**, open your profile ›
   **Quick Connect**, enter the code, then continue in the wizard.
3. If Quick Connect is off, turn it on in the server's *Dashboard › General*.

Jellyfin Desktop does not give Windows the playback position: the progress bar comes from your server, so it only shows
once the server is connected. Seeking can take 3 seconds to show.
For an episode or a film, the widget shows the poster of the series or film, whole over a blurred background, instead of
the still the app gives Windows (server connected).
If nothing shows at all, check that Windows media integration is enabled in the app's settings.

## 4. App volume

The slider sets the volume **of the app**, never the PC's. For Spotify, YouTube Music and Jellyfin, choose in the
widget's settings, under **What the slider moves**:

| Choice | What moves | Account |
|---|---|---|
| **Mixer** | the app's slider in the Windows volume mixer | none |
| **In the app** | the app's internal volume (its own volume bar) | Spotify Premium or Spicetify, or YouTube Music Desktop / Limusic / Pear Desktop / Jellyfin connected |
| **Automatic** (default) | in the app if it is connected, otherwise the mixer | — |

Any other app (Deezer, a browser…) uses the mixer. The widget's icon tells which: sliders for the mixer, a speaker for in
the app.

- Automatic direction (vertical on a tall widget), horizontal or vertical; step from 1 to 25%.
- Slider colour of your choice for Spotify, YouTube Music and Jellyfin (otherwise the accent colour, otherwise green /
  red / purple).
- Variable **`music_player_studio_volume`** (0–100, writable): bind it to Macro Deck's *Slider* widget, a button or a
  script. It follows the app that plays (in the app if connected, otherwise the mixer).

## 5. Add to playlist

A press notes the current track and shows, **inside the widget itself**, your playlists on the platform playing it
(Spotify, YouTube Music or Jellyfin). Scroll with the ↑ ↓ arrows at the top or by dragging, and touch a playlist to add
the track to it. The cross, or 5 s without a touch, closes the list. If the service does not answer, the list says so
after 15 s instead of loading forever. The widget then shows "Added!" and the playlist's name.
Only playlists you can edit appear (your own and collaborative ones). With Jellyfin, a playlist shared read-only also
appears, but refuses the track.

**Already in it?** A tick marks the playlists that already have the track. If you pick one anyway, the widget shows
"Already in it" and adds nothing. Good to know:

- YouTube Music: the exact video is compared. The music video and the audio version of a song are two different videos.
  Each playlist checked costs 1 unit of quota (10,000 a day). Only the first 50 playlists get a tick, but the one you pick
  is always checked.
- Spotify through Spicetify: if you installed the extension before version 1.9.3, go through *Spotify through Spicetify*
  again in the wizard (**Install the extension** ticked) to update it; otherwise the ticks do not appear.

## 6. Icons and colours

On Audio output and Add to playlist, the **List on press** section (for Audio output, shown when *A press* = *Opens the
list*) sets up the list:

- **List size** (40–300%).
- **List title** (untick it to remove "Output · Spotify") and **List title text** (to write your own).
- **Opening and closing animation** (a short 0.2 s fade and zoom).
- **Up and down arrows** and **Close cross**: remove them to save space. With all of them off, the list has no header.
- **Closes by itself after** (3 to 120 s, 5 s by default). The countdown restarts when you lift your finger, and the list
  never closes while you scroll a row or while it loads.

**Your own texts**: *Main text*, *Second line* and *List title text*. Empty means automatic. `{app}`, `{track}`, `{artist}`
and `{output}` are replaced by the app, track, artist and output (e.g. `🎧 {output}`). Messages (app closed, missing
account…) and "Added!" keep their text.

**Your own icon**: *Icon picture* is an image file on the PC running Macro Deck (PNG, JPEG, GIF or WebP, 2 MB at most),
shown instead of the icon.

On the Audio output, App volume and Add to playlist widgets: **Icon** (automatic, or headphones, speaker, note, heart,
star…) and **Icon colour**. "Added!" keeps its green tick.

## Physical button

On a physical deck button, which has no screen to show a list, Audio output goes to the next output instead of opening the
list.

## If something goes wrong

- "Connect … in Integrations": that platform's account is not connected.
- A message saying the service no longer accepts the sign-in: delete the configuration and connect the account again.
- Error messages from a press show on the device that was pressed.
