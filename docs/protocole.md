# Protocole PC ↔ iPhone

## Transport

- L'app iPhone écoute en TCP sur le **port 2345**, en local uniquement (boucle locale).
- Le PC s'y connecte **à travers le câble USB** via `usbmuxd` (service « Apple Mobile Device »
  sous Windows, `127.0.0.1:27015`) : commande `Connect` avec le `DeviceID` et le port.
- Une seule connexion à la fois : une nouvelle connexion remplace l'ancienne.

## Trames

Chaque message = **4 octets de longueur (big-endian)** + **JSON UTF-8**.
Taille maximale : **8 Mio** (avant : 1 Mio ; la config peut contenir un fond d'écran et des icônes).
Chaque JSON a un champ `type`. Un message de type inconnu est ignoré des deux côtés : une vieille app
fonctionne avec un nouvel agent, et inversement.

## PC → iPhone

| type | champs | rôle |
|---|---|---|
| `hello` | `agent`, `version` | premier message après connexion |
| `layout` | `cols`, `rows`, `page`, `pages[]`, `brightness?`, `glass?`, `haptics?`, `autoStream?`, `wallpaper?`, `wallpaperColor?` | mise en page complète à afficher |
| `state` | `id`, `on`, `label?`, `icon?`, `color?`, `background?`, `image?`, `double?` | remplace l'aspect d'un bouton (ex. micro coupé, nouvelle pochette) |
| `page` | `index` | affiche une page (si c'est un dossier, l'iPhone l'ouvre par-dessus) |
| `sleep` | – | écran noir, luminosité minimale |
| `wake` | – | rallume l'écran |
| `ping` | – | battement de cœur (toutes les 2 s) |
| `toast` | `text`, `error` | petit message en haut de l'écran (ex. action en échec) |
| `config` | `config` | réponse à `getConfig` : le contenu de `config.json` (objet JSON) |
| `configSaved` | `ok`, `error?` | réponse à `saveConfig` |
| `apps` | `offset`, `total`, `done`, `items[]` | programmes du PC, par paquets de 25 : `{ "name", "path", "icon?" }` (`icon` = PNG 96 px en base64) |
| `media` | voir plus bas | musique en cours |
| `obs` | voir plus bas | état d'OBS |
| `pc` | `cpu`, `ram` | charge du processeur et de la mémoire en % (toutes les 2 s) |

`layout` :
- `glass` (vrai par défaut) : effet verre ; `haptics` (vrai) : vibrations ; `autoStream` (vrai) : passer
  sur l'onglet Stream quand OBS se connecte.
- `wallpaper` : fond d'écran JPEG en base64 ; `wallpaperColor` : couleur de fond `#RRGGBB`.

`pages[]` : `{ "name": "...", "hidden?": true, "buttons": [ { "id", "label", "icon", "color", "background", "on", "image?", "double?" } ] }`
- `hidden: true` : page « dossier », absente du balayage ; elle s'ouvre par-dessus quand le PC envoie `page`.
- `icon` : nom d'un symbole SF Symbols (ex. `mic.slash.fill`) ou un emoji.
- `color` / `background` : couleur hexadécimale `#RRGGBB`. Sans `background`, l'iPhone choisit une
  couleur fixe d'après l'`id` du bouton.
- `image` (facultatif) : image en base64. JPEG = photo ou pochette affichée en fond du bouton ;
  PNG = icône (programme du PC) affichée à la place du symbole. Le même champ peut venir dans `state`.
- `double: true` : le bouton a une action de double appui (l'iPhone attend alors ¼ s avant d'envoyer un appui simple).
- Un bouton `null` = case vide.

`media` :
`{ "has", "playing", "title", "artist", "album", "app", "pos", "dur", "source": "islet"|"windows"|"none", "coverId", "cover?", "volume?", "muted?" }`
- `pos` / `dur` en secondes. L'iPhone fait avancer la barre lui-même ; le PC renvoie l'état à chaque
  changement, ou quand la position dérive de plus de 2,5 s.
- `cover` (JPEG base64) n'est envoyé que quand `coverId` change ; `coverId: 0` = pas de pochette.
- `volume` (0 à 100) et `muted` : son de Windows.

`obs` :
`{ "running", "connected", "live", "rec", "recPaused", "liveMs", "recMs", "scene", "scenes": [..], "sources": [ { "id", "name", "on" } ], "audio": [ { "name", "kind": "mic"|"desktop"|"", "muted", "vol" } ], "error?" }`
- `vol` : position du curseur de 0 à 1 (racine cubique du volume d'OBS, comme le curseur d'OBS).
- `sources` : éléments de la scène active.

## iPhone → PC

| type | champs | rôle |
|---|---|---|
| `hello` | `app`, `version`, `device` | réponse au `hello` (`version` 2 depuis cette mise à jour) |
| `press` | `id`, `page`, `long`, `double?` | bouton appuyé (`long` = appui long, `double` = double appui) |
| `pong` | – | réponse au `ping` |
| `pageShown` | `index` | l'utilisateur a changé de page en glissant |
| `getConfig` | – | demande `config.json` (réponse `config`) |
| `saveConfig` | `config` | remplace `config.json` (vérifié d'abord ; réponse `configSaved`). L'ancien fichier est gardé en `config.json.bak` |
| `getApps` | `refresh?` | demande la liste des programmes (réponse `apps`, gardée 10 min sauf `refresh`) |
| `media` | `do`: `playpause`, `next`, `previous`, `seek` (`value` en s), `volume` (`value` 0 à 100), `mute` (`muted?`) | lecteur : via Islet s'il est ouvert, sinon Windows ; volume et muet toujours via Windows |
| `obs` | `do` + champs (voir plus bas) | commande OBS |
| `obsPassword` | `password` | enregistre le mot de passe OBS sur le PC, chiffré (DPAPI). Vide = l'oublier. Jamais écrit dans le journal |
| `action` | `action` | exécute une action comme un bouton (même format que dans `config.json`) |

Commandes `obs` (`do`) : `toggleStream`, `startStream`, `stopStream`, `toggleRecord`, `startRecord`,
`stopRecord`, `pauseRecord`, `replay`, `virtualcam`, `marker` (`name?`), `scene` (`name` ou `index`),
`source` (`id` ou `name`, `on?`), `mute` (`input`: `mic`, `desktop` ou un nom ; `muted?`),
`volume` (`input`, `value` 0 à 1 ou `delta`). Les mêmes commandes servent aux boutons :
`{ "type": "obs", "do": "toggleStream" }`. En cas d'échec, l'agent répond par un `toast`.

# Lien agent ↔ OBS

L'agent se connecte à **obs-websocket v5** (intégré à OBS 28+) sur `127.0.0.1` uniquement, port
`obsPort` de `config.json` ou, à défaut, celui du réglage d'OBS (4455 par défaut). Il n'essaie que
lorsque `obs64.exe` tourne. Mot de passe : celui envoyé depuis l'iPhone (fichier
`%APPDATA%\IphoneDeck\obs.bin`, chiffré DPAPI pour la session Windows), sinon celui de
`%APPDATA%\obs-studio\plugin_config\obs-websocket\config.json`. Un mot de passe refusé n'est pas
réessayé en boucle (il faut en envoyer un autre). OBS fermé = l'onglet Stream l'indique, rien ne plante.

## Veille

- Plus de `ping` pendant 6 s, ou connexion coupée → l'iPhone passe en veille (écran noir).
- À la reconnexion, l'agent renvoie `hello` + `layout` → l'iPhone se rallume.
- Extinction ou verrouillage de Windows → l'agent envoie `sleep` avant de partir.

# Lien agent ↔ Islet

Islet (l'île dynamique pour Windows) ouvre un mini serveur HTTP **sur `127.0.0.1:43823` uniquement**
(réglage « Lien avec iPhone Deck » dans Islet, activé par défaut). L'agent l'interroge ; l'iPhone n'y
touche jamais directement.

## Sécurité

Islet répond `403` à toute requête qui :
- n'a pas l'en-tête **`X-Islet-Deck: 1`** ;
- a un en-tête `Origin` (toute requête venant d'une page web en a un) ;
- n'a pas `Host: 127.0.0.1:43823` ou `localhost:43823` (protection contre le « DNS rebinding »).

Un site ouvert dans le navigateur ne peut pas ajouter un en-tête personnalisé sans demander la
permission (requête `OPTIONS`), qu'Islet refuse : il ne peut donc ni lire l'état ni déclencher d'action.

## Requêtes

| requête | réponse |
|---|---|
| `GET /deck/state` | état d'Islet en JSON (voir ci-dessous) |
| `GET /deck/cover` | pochette du morceau en cours, JPEG ≤ 160 px (`404` s'il n'y en a pas) |
| `POST /deck/action` | corps `{ "do": "…", … }` → `{ "ok": true }` ou `400 { "ok": false, "error": "…" }` |

`GET /deck/state` (champs principaux) :

```json
{
  "ok": true, "v": 1,
  "media":   { "has": true, "playing": true, "title": "…", "artist": "…", "album": "…", "app": "…", "pos": 63, "dur": 248, "coverId": 7 },
  "spotify": { "open": true, "playing": true, "title": "…", "api": true, "liked": false },
  "obs":     { "running": true, "connected": true, "live": false, "recording": false, "liveMs": 0, "scene": "…", "scenes": ["…"] },
  "discord": { "ready": true, "voice": true, "channel": "…", "mute": false, "deaf": false, "speaking": true },
  "films":   { "last": "Dune", "lastDate": "2026-12-08", "year": 12, "total": 340 },
  "vinyls":  [ { "id": "…", "title": "…", "artist": "…" } ],
  "timer":   { "active": false, "left": "5:00", "leftSec": 300 },
  "volume":  { "level": 42, "muted": false },
  "island":  { "open": false, "page": "music", "big": false, "game": false }
}
```

`coverId` change à chaque nouvelle pochette (0 = aucune) : l'agent ne télécharge `/deck/cover` que
quand il change. `liked` vaut `null` si Islet ne le sait pas encore.

## Actions (`do`)

| `do` | autres champs | effet dans Islet |
|---|---|---|
| `playpause`, `next`, `previous` | `player?`: `"spotify"` | lecteur actif de Windows (ou Spotify) |
| `seek` | `seconds`, `player?` | se place dans le morceau |
| `like` | – | j'aime / je n'aime plus (API Spotify connectée dans Islet) |
| `shuffle`, `repeat` | – | aléatoire, répétition de Spotify |
| `spotify` | – | ouvre Spotify |
| `vinyl` | `title` ou `id` ou `random: true`, `track?` | met un vinyle de la collection |
| `volume` | `set` (0 à 100) ou `delta` (ex. -5) | volume de Windows |
| `mute` | – | coupe / remet le son |
| `scene` | `name` (sans accents ni emoji, « contient ») ou `index` | change de scène OBS |
| `page` | `page` : `music`, `spotify`, `vinyl`, `films`, `dash`, `apps`, `shelf`, `clip`, `today`, `folders`, `calc`, `settings` | ouvre l'île sur cet onglet |
| `open`, `close`, `toggle`, `big` | – | ouvre / ferme l'île, mode grand |
| `search`, `reader`, `perf`, `overlay`, `films` | – | recherche, lecteur téléphone, mode perf, overlay de jeu, historique des films |
| `timer` | `minutes?` | lance un minuteur (sans `minutes` : pause / reprise) |
| `timerreset` | – | remet le minuteur à zéro |

## Côté agent

`IsletLink` (dans `IphoneDeck.Core`) interroge `/deck/state` chaque seconde (toutes les 3 s quand Islet
est fermé, sans jamais planter), et tout de suite après une action. À chaque changement,
`DeckController.ApplyIslet` recalcule les boutons qui ont une propriété `islet` et n'envoie à l'iPhone
que les messages `state` des boutons dont l'aspect a changé. Islet fermé = boutons au repos.
