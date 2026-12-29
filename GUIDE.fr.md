# Music Player Studio 1.9.3 — guide de configuration

🇬🇧 [English version](GUIDE.md)

## 1. Suivre deux ou trois plateformes

Dans les réglages de n'importe quel widget du plugin, champ **Applis** : coche par exemple **Spotify** et
**YouTube Music**. Le widget ne suit que ces applis ; si les deux jouent, il garde celle qu'il affichait et passe à
l'autre quand elle prend la main. Une appli fermée reste dans la liste avec la mention « pas ouverte ».
« Se rabattre sur ce qui joue » : si aucune des applis choisies n'est ouverte, le widget montre ce qui joue ailleurs.

## 2. Sortie audio (aucun compte)

- Affiche la sortie de l'appli suivie (« Casque », « Haut-parleurs — Par défaut · Spotify ») et la change **pour
  cette appli seulement**, exactement comme *Paramètres Windows › Son › Mélangeur de volume*.
- Réglage **Un appui** : *Ouvre la liste* (affichée dans le widget lui-même : les sorties + « Par défaut » ; la croix
  ou 5 s sans toucher la referment) ou
  *Sortie suivante* (alterne entre les sorties cochées, toutes si rien n'est coché).
- **Icône par sortie** : section *Icône par sortie* des réglages ; pour chaque sortie, une icône au choix (casque,
  haut-parleur, écran, étoile…) et/ou *« sortie » — image perso* (un fichier PNG, JPEG, GIF ou WebP, qui passe
  avant l'icône). Utilisées sur le widget et dans la liste. *Automatique* = casque ou haut-parleur d'après le nom.
- Windows 10 version 1803 ou plus récent. L'appli doit avoir joué du son au moins une fois depuis son lancement
  pour être déplacée ; sinon le widget le dit.
- Windows retient le choix par appli, comme le mélangeur. « Sortie par défaut du système » annule le choix.
- YouTube Music **dans un navigateur** : c'est le navigateur entier qui change de sortie (Windows ne sépare pas
  les onglets). Avec l'appli de bureau, seule l'appli bouge.

## 3. Connecter les comptes

Macro Deck › **Intégrations** › **Music Player Studio** › **Ajouter une configuration**. Un compte par
configuration ; recommence pour chaque service. Le lecteur et la sortie audio marchent sans aucun compte.

### Spotify via Spicetify — volume et playlists, compte gratuit (recommandé)

Il faut [Spicetify](https://spicetify.app) déjà installé.

1. Assistant › **Spotify via Spicetify** › laisse « Installer l'extension » coché › **Continuer**.
2. Le plugin copie son extension `music-player-studio.js` dans `%appdata%\spicetify\Extensions`, l'active et lance
   `spicetify apply` : Spotify redémarre. L'assistant attend que l'extension se connecte, puis se termine.
3. Si le plugin ne trouve pas la commande `spicetify`, il copie quand même le fichier : lance alors dans un terminal
   `spicetify config extensions music-player-studio.js` puis `spicetify apply`, et clique **Continuer**.

Ensuite, tant que Spotify (avec Spicetify) est ouvert, le volume « Dans l'appli » et « Ajouter à une playlist »
passent par l'extension : sans Premium, sans appli développeur. L'extension ne parle qu'au plugin, sur ce PC
(`ws://127.0.0.1:26560`). Après une mise à jour de Spotify, relance `spicetify apply` si elle ne répond plus. Pour mettre l'extension à jour
avec le plugin, refais simplement « Spotify via Spicetify » dans Intégrations (Installer l'extension coché).

### Spotify — compte développeur (Premium obligatoire)

1. Ouvre <https://developer.spotify.com/dashboard>, connecte-toi, **Create app** (nom au choix), coche **Web API**.
2. Dans **Redirect URIs**, colle exactement l'adresse que l'assistant affiche
   (`http://127.0.0.1:<port>/api/integrations/oauth/callback`), puis **Save**.
3. Copie le **Client ID** dans l'assistant, continue et accepte dans le navigateur.
4. Spotify exige **Premium** pour les applis développeur (règle de février 2026) et pour régler le volume. Si
   le compte qui écoute n'est pas celui qui a créé l'appli, ajoute son e-mail dans **User Management**.
5. Le volume pilote l'appareil Spotify actif : si rien ne joue, Spotify répond « aucun appareil actif ».

### YouTube Music — playlists (compte Google)

1. <https://console.cloud.google.com> › nouveau projet › **API et services** › active **YouTube Data API v3**.
2. **Écran de consentement OAuth** : type *Externe*, puis **Publier l'application** (statut *En production*).
   En *Test*, Google te déconnecte tous les 7 jours. Aucune validation Google n'est nécessaire pour toi seul.
3. **Identifiants › Créer › ID client OAuth** › type **TV et appareils à entrée limitée**. Copie l'ID client et le
   code secret dans l'assistant.
4. L'assistant affiche un code : ouvre <https://www.google.com/device>, saisis-le, autorise YouTube (si Google
   prévient que l'appli n'est pas validée : *Paramètres avancés › Continuer*, c'est la tienne), puis **Continuer**.
5. Quota gratuit : 10 000 unités/jour. Un ajout coûte 50 unités (≈ 200 ajouts/jour). Sans appli de bureau
   connectée (étape suivante), le titre est retrouvé par une recherche (100 unités) : connecte Pear Desktop,
   YouTube Music Desktop ou Limusic pour ajouter la vidéo exacte et économiser le quota.

### YouTube Music — volume interne (appli de bureau)

YouTube Music n'a pas d'API de volume : il faut l'une de ces applis de bureau.

- **Pear Desktop** (anciennement *YouTube Music* de th-ch) : *Plugins* › active **API Server** (port 26538).
  Dans l'assistant, choisis Pear Desktop, continue, puis clique **Autoriser** dans la fenêtre de l'appli.
- **YouTube Music Desktop App** (ytmdesktop) : *Paramètres › Intégrations* › active **Companion server** et
  **Enable companion authorization**. L'assistant affiche un code : vérifie qu'il est identique dans l'appli et
  autorise.
- **Limusic** : elle utilise la même API et le même port (9863) que YouTube Music Desktop App. *Paramètres ›
  Intégrations* › active **Laisser d'autres programmes contrôler Limusic**, puis **Autoriser de nouvelles applis**.
  Dans l'assistant, choisis *YouTube Music Desktop App ou Limusic* et autorise le code affiché (30 secondes).
  Ferme YouTube Music Desktop App avant, et si tu l'avais déjà connectée, supprime cette configuration : son
  autorisation ne vaut pas pour Limusic. Les widgets affichent Limusic sous le nom « YouTube Music ».

Ces deux applis ne donnent leur état que toutes les 5 secondes : un volume changé dans l'appli elle-même met jusqu'à
5 secondes à apparaître sur le widget.

### Jellyfin Desktop — barre de progression, volume interne, morceau exact et playlists

Sans rien connecter, les widgets affichent déjà le titre, l'artiste et la pochette de Jellyfin Desktop, avec les
boutons, la sortie audio et le volume du mélangeur. Pour le reste, connecte ton serveur :

1. Assistant › **Jellyfin Desktop** › saisis l'adresse de ton serveur (par exemple `http://192.168.1.10:8096`).
2. L'assistant affiche un code. Dans Jellyfin, avec **le même compte que dans Jellyfin Desktop** : ton profil ›
   **Connexion rapide**, saisis le code, puis clique **Continuer** dans l'assistant.
3. Si la connexion rapide est désactivée, active-la dans *Tableau de bord › Général* du serveur.

Jellyfin Desktop ne donne pas la position de lecture à Windows : la barre de progression vient de ton serveur et ne
s'affiche donc qu'une fois celui-ci connecté. Un déplacement dans le morceau peut mettre 3 secondes à apparaître.
Pour un épisode ou un film, le widget montre l'affiche de la série ou du film, entière sur un fond flou, au lieu de la
capture que l'appli donne à Windows (serveur connecté).
Si rien ne s'affiche, vérifie que l'intégration média de Windows est activée dans ses réglages.

## 4. Volume de l'appli

Le curseur règle le volume **de l'appli**, jamais celui du PC. Pour Spotify, YouTube Music et Jellyfin, choisis dans les
réglages du widget (« Ce que le curseur règle ») :

| Choix | Ce qui bouge | Compte |
|---|---|---|
| **Mélangeur** | le curseur de l'appli dans le mélangeur de volume de Windows | aucun |
| **Dans l'appli** | le volume interne de l'appli (sa propre barre de volume) | Spotify Premium, ou YouTube Music Desktop / Limusic / Pear Desktop / Jellyfin connecté |
| **Auto** (défaut) | dans l'appli si elle est connectée, sinon le mélangeur | — |

Sans Spotify Premium : mets Spotify sur **Mélangeur** (ou laisse Auto). Avec YouTube Music Desktop connecté :
**Dans l'appli** pour bouger sa propre barre de volume. Toute autre appli (Deezer, navigateur…) utilise le
mélangeur. L'icône du widget l'indique : curseurs = mélangeur, haut-parleur = dans l'appli.

- Sens automatique (vertical sur un widget haut), horizontal ou vertical ; pas de 1 à 25 %.
- Couleur du curseur au choix pour Spotify, YouTube Music et Jellyfin (sinon la couleur d'accent, sinon vert / rouge / violet).
- Variable **`music_player_studio_volume`** (0–100, modifiable) : lie-la au widget *Curseur* de Macro Deck, à un
  bouton ou à un script. Elle suit l'appli qui joue (Auto : dans l'appli si connectée, sinon le mélangeur).

## 5. Ajouter à une playlist

Un appui note le titre en cours et affiche, **dans le widget lui-même**, la liste de tes playlists sur la plateforme
qui le joue (Spotify, YouTube Music ou Jellyfin) ; les flèches ↑ ↓ en haut de la liste (ou un glissé) la font défiler, touche une
playlist pour y ajouter le titre. La croix, ou 5 s sans toucher,
referment la liste. Si le service ne répond pas, la liste le dit au bout de 15 s au lieu de charger sans fin. Le widget affiche « Ajouté ! » et le nom de la playlist.
Seules les playlists que tu peux modifier apparaissent (les tiennes et les collaboratives). Avec Jellyfin,
une playlist partagée en lecture seule apparaît aussi, mais refuse l'ajout.

**Déjà dedans ?** Une coche apparaît sur les playlists qui contiennent déjà le titre. Si tu en choisis une quand même,
le widget affiche « Déjà dedans » et n'ajoute rien. À savoir :

- YouTube Music : c'est la vidéo exacte qui est comparée. Le clip et la version audio d'un même titre sont deux vidéos
  différentes. Chaque playlist vérifiée coûte 1 unité du quota (10 000 par jour) ; seules les 50 premières ont une coche,
  mais celle que tu choisis est toujours vérifiée.
- Spotify via Spicetify : refais *Spotify via Spicetify* dans l'assistant (« Installer l'extension » coché) pour mettre
  l'extension à jour, sinon les coches n'apparaissent pas.

## 6. Icônes et couleurs

Sur Sortie audio et Playlist, la section **Liste à l'appui** des réglages (pour la Sortie audio, visible quand
*Un appui* = *Ouvre la liste*) règle la liste affichée après un appui : **Taille de la liste** (40–300 %),
**Titre de la liste** (décoche pour retirer « Sortie · Spotify »), **Texte du titre de la liste** (pour l'écrire toi-même),
**Animation d'ouverture et de fermeture** (petit fondu-zoom de 0,2 s, décochable), **Flèches haut et bas** et **Croix de fermeture** (à retirer pour gagner de la place ; sans
rien, la liste n'a plus d'en-tête du tout), et **Se ferme toute seule après** (3 à 120 s, 5 s par défaut ; le compte repart à zéro quand tu lèves le doigt, et la liste ne se ferme jamais pendant que tu la fais défiler ni pendant le chargement).

**Tes propres textes** : *Texte principal*, *Deuxième ligne* et *Texte du titre de la liste*. Vide = automatique.
`{app}`, `{track}`, `{artist}` et `{output}` sont remplacés par l'appli, le titre, l'artiste et la sortie
(ex. `🎧 {output}`). Les messages (appli fermée, compte manquant…) et « Ajouté ! » gardent leur texte.

**Ta propre icône** : *Image de l'icône* = un fichier image sur le PC où tourne Macro Deck (PNG, JPEG, GIF ou
WebP, 2 Mo max), affiché à la place de l'icône.

Sur les widgets Sortie audio, Volume et Playlist : **Icône** (automatique ou au choix : casque, haut-parleur,
note, cœur, étoile…) et **Couleur de l'icône**. « Ajouté ! » garde sa coche verte.

## Bouton physique

Sur un bouton de deck physique (sans écran pour afficher une liste), la Sortie audio passe à la sortie suivante
au lieu d'ouvrir la liste.

## En cas de souci

- « Connecte … dans Intégrations » : le compte de cette plateforme n'est pas connecté.
- « … n'accepte plus la connexion » : supprime la configuration et reconnecte le compte.
- Les messages d'erreur d'un appui s'affichent sur l'appareil qui a appuyé.
