![Music Player Studio, le lecteur de musique personnalisable pour Macro Deck 3](docs/banniere.png)

# 🎵 Music Player Studio

**Le lecteur de musique entièrement personnalisable pour Macro Deck 3** — titre, pochette, contrôles, sortie audio
par appli, volume de l'appli et ajout à une playlist, pour Spotify, YouTube Music et toute appli du panneau média
de Windows.

![Macro Deck 3](https://img.shields.io/badge/Macro%20Deck-3-1db954)
![.NET 10](https://img.shields.io/badge/.NET-10-512bd4)
![Windows](https://img.shields.io/badge/Windows-10%201803%2B-0078d4)
![Licence MIT](https://img.shields.io/badge/licence-MIT-green)
![Version](https://img.shields.io/badge/version-1.9.3-informational)

> 🇬🇧 *A fully customizable now-playing widget for Macro Deck 3 on Windows, plus per-app audio output, in-app volume
> and add-to-playlist widgets for Spotify (free, via Spicetify), YouTube Music and Jellyfin Desktop. UI in English and French.*

---

## ✨ Les 4 widgets

| Widget | Ce qu'il fait | Compte nécessaire |
|---|---|---|
| **Music Player Studio** | Titre, artiste, album, pochette, progression, précédent / lecture / suivant | aucun |
| **Sortie audio** | Change la sortie (casque, enceintes, TV…) **de l'appli de musique seulement**, comme le mélangeur de volume de Windows | aucun |
| **Volume de l'appli** | Curseur du volume de l'appli (jamais celui du PC), dans le mélangeur Windows ou dans l'appli elle-même + variable `music_player_studio_volume` | aucun pour le mélangeur |
| **Ajouter à une playlist** | Ajoute le titre en cours à une de tes playlists, sur la bonne plateforme ; une coche marque celles qui l'ont déjà | Spicetify (gratuit), compte Google ou serveur Jellyfin |

Tous partagent le réglage **Applis** : choisis par ex. Spotify + YouTube Music, et le widget ne suit qu'elles — une
vidéo dans le navigateur ou le son d'un jeu ne le détourne plus.

## 🎨 Tout se personnalise

- **Dispositions** : pochette à gauche, en haut, en fond, ou texte seul — chacune s'adapte aux widgets larges,
  carrés ou hauts. Jamais de texte qui déborde : le plugin réduit intelligemment ce qui ne tient pas.
- **Tailles** séparées (40–300 %) pour chaque élément, polices Windows ou importées, graisse, nombre de lignes.
- **Couleurs** : textes, accent, boutons, fond ou fond transparent, teinte automatique tirée de la pochette,
  couleur du curseur de volume par plateforme (vert Spotify, rouge YouTube Music, violet Jellyfin…).
- **Icônes** : une icône au choix ou **ta propre image** (PNG, JPEG, GIF, WebP), avec sa couleur ; sur la Sortie
  audio, **une icône ou une image différente pour chaque sortie**.
- **Tes propres textes**, avec `{app}`, `{track}`, `{artist}`, `{output}` (ex. `🎧 {output}`).
- **Liste dans le widget** (sorties, playlists) : pas de grosse fenêtre, la liste s'ouvre dans la tuile avec une
  courte animation. Taille réglable, titre modifiable ou masqué, flèches et croix optionnelles, fermeture
  automatique 5 s (réglable) après le dernier contact — tant que le doigt est dessus, même pour défiler, elle reste ouverte.

## 🟢 Spotify sans Premium grâce à Spicetify

Avec [Spicetify](https://spicetify.app) installé, le plugin installe sa propre extension (`music-player-studio.js`)
en un clic depuis l'assistant de comptes. Le volume interne et l'ajout aux playlists fonctionnent alors avec un
**compte Spotify gratuit**, sans application développeur. L'extension ne communique qu'avec le plugin, en local
(`ws://127.0.0.1:26560`).

YouTube Music fonctionne avec l'appli **YouTube Music Desktop**, **Limusic** ou **Pear Desktop** (volume) et un compte Google
(playlists, via l'API YouTube Data gratuite).

**Jellyfin Desktop** fonctionne avec ton serveur Jellyfin : affiche de la série ou du film, barre de progression, volume interne, morceau exact et playlists. La connexion
se fait avec un code (connexion rapide), sans donner de mot de passe.

## 📦 Installation

1. Télécharge **`Music Player Studio 1.9.3.macroDeckPlugin`** dans les [Releases](../../releases).
2. Macro Deck → **Intégrations → Installer depuis un fichier…** → choisis le fichier.
3. Le paquet n'est pas signé par le Store : coche la case de consentement. Les mises à jour gardent les réglages
   de tes widgets.
4. Ajoute un widget sur ton deck et ouvre ses réglages.
5. Pour le volume interne et les playlists, connecte tes comptes : **Intégrations → Music Player Studio →
   Ajouter une configuration**. Le guide pas à pas est dans [GUIDE.md](GUIDE.md).

**Prérequis** : Windows 10 version 1803 ou plus récent, Macro Deck 3.

## 🛠️ Compiler depuis les sources

Prérequis : SDK .NET 10 et l'outil `macrodeck-plugin` (`dotnet tool install -g MacroDeck.Plugin.Cli`).

```bash
dotnet test                                   # 356 tests
cd src/MusicPlayerStudio
macrodeck-plugin build --output ../../dist    # produit le .macroDeckPlugin
macrodeck-plugin preview render --project . --cells 4x2 --cells 2x2   # aperçus PNG
```

## 🗂️ Structure

| Dossier | Contenu |
|---|---|
| `Media/` | Sessions média de Windows (titre, pochette, position, commandes) ; `Media/Audio/` : sorties et volume par appli (Core Audio) |
| `Accounts/` | Spotify, YouTube Data, Pear Desktop, YouTube Music Desktop / Limusic, Jellyfin, OAuth, assistant de comptes, pont Spicetify local |
| `Widget/` | Le lecteur (vue adaptative, ajustement, couleurs) ; `Output/`, `Volume/`, `Playlist/` : widgets compagnons ; `Tiles/` : vue, liste intégrée et réglages communs |
| `Spicetify/` | L'extension Spicetify et son installateur |
| `Variables/` | La variable `music_player_studio_volume` |
| `Localization/` | Textes anglais et français |
| `tests/` | Tests unitaires et d'intégration (harnais officiel Macro Deck) |

## 🔒 Confidentialité

Aucune donnée n'est envoyée ailleurs qu'aux services que tu connectes toi-même (Spotify, Google, ton serveur Jellyfin). Les jetons
restent dans la configuration Macro Deck de ton PC ; le pont Spicetify n'écoute que sur `127.0.0.1`.

## 📄 Licence

Distribué sous licence [MIT](LICENSE) : libre d'utiliser, modifier et redistribuer, en gardant cette licence.

---

*Projet indépendant, non affilié à Spotify, Google / YouTube ou Macro Deck.*
