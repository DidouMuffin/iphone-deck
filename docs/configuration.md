# Configurer les boutons

Le fichier se trouve dans `%APPDATA%\IphoneDeck\config.json`. Pour l'ouvrir : clic droit sur l'icône
d'iPhone Deck dans la barre des tâches, puis **Modifier les boutons**, ou double-clic sur l'icône.
**Il est rechargé automatiquement à chaque enregistrement** : l'iPhone se met à jour tout de suite.
Les commentaires `//` sont autorisés.

**Le plus simple : tout se règle depuis l'iPhone** (onglet ⚙︎ Réglages, puis « Enregistrer sur le PC »).
L'agent vérifie la config, l'écrit dans ce fichier et garde l'ancienne version en `config.json.bak`.
Attention : un enregistrement depuis l'iPhone réécrit le fichier proprement et **efface vos commentaires `//`**
(ils restent dans le `.bak`).

## Structure

```jsonc
{
  "cols": 5,            // colonnes (1 à 8)
  "rows": 3,            // lignes (1 à 6)
  "brightness": 0.8,    // luminosité de l'écran allumé (0.05 à 1)
  "sleepOnLock": true,  // écran noir quand Windows est verrouillé
  "glass": true,        // effet verre coloré (Liquid Glass sous iOS 26)
  "haptics": true,      // vibrations de l'iPhone
  "autoStream": true,   // passer sur l'onglet Stream quand OBS s'ouvre
  "wallpaperColor": "#1B1F3B", // couleur de fond (facultatif)
  "wallpaper": "…",     // fond d'écran JPEG en base64 (choisi depuis l'iPhone, 3 Mo au plus)
  "obsPort": 0,         // port d'obs-websocket ; 0 = celui réglé dans OBS (4455)
  "pages": [
    { "name": "Principal", "buttons": [ /* boutons, de gauche à droite et de haut en bas */ ] },
    { "name": "Jeux", "hidden": true, "buttons": [ /* un dossier */ ] }
  ]
}
```

Mettez `null` pour laisser une case vide. On passe d'une page à l'autre en glissant sur l'iPhone
ou avec une action `page`. Une page `"hidden": true` est un **dossier** : on ne la voit pas en glissant,
elle s'ouvre par-dessus avec une action `page` (et se referme avec son bouton Retour).
Limites : 30 pages, 48 boutons par page.

## Un bouton

```jsonc
{
  "label": "Micro",              // texte (facultatif)
  "icon": "mic.fill",            // symbole SF Symbols ou emoji (facultatif)
  "color": "#FFFFFF",            // couleur du texte et de l'icône
  "background": "#2B2D31",       // couleur du fond
  "toggle": true,                // bouton à deux états (facultatif)
  "iconOn": "mic.slash.fill",    //   icône quand il est actif
  "labelOn": "Coupé",            //   texte quand il est actif
  "backgroundOn": "#B3261E",     //   fond quand il est actif
  "image": "…",                  // image en base64 : JPEG = photo en fond, PNG = icône (facultatif)
  "show": "cpu",                 // info en direct (facultatif, voir plus bas)
  "action": { "type": "hotkey", "keys": "CTRL+SHIFT+M" },
  "longAction": { "type": "launch", "path": "notepad.exe" },   // appui long (facultatif)
  "doubleAction": { "type": "media", "key": "next" }           // double appui (facultatif)
}
```

Sans `background`, le bouton prend une couleur vive fixe (chaque bouton la sienne).
Avec un `doubleAction`, l'appui simple part après un court délai (¼ s), le temps de voir si un second appui arrive.

Les noms d'icônes viennent de **SF Symbols** (catalogue d'Apple, par exemple
`play.fill`, `mic.slash.fill`, `gamecontroller.fill`, `lightbulb.fill`). Un emoji marche aussi : `"icon": "🎮"`.

## Actions

| type | paramètres | exemple |
|---|---|---|
| `hotkey` | `keys` | `{ "type": "hotkey", "keys": "CTRL+SHIFT+ESC" }` |
| `media` | `key` : `playpause`, `next`, `previous`, `stop`, `volumeup`, `volumedown`, `mute` | `{ "type": "media", "key": "mute" }` |
| `launch` | `path`, `args`, `cwd` | `{ "type": "launch", "path": "C:\\Program Files\\OBS\\obs64.exe" }` |
| `url` | `url` (site web ou lien `steam://`, `discord://`, etc.) | `{ "type": "url", "url": "steam://rungameid/730" }` |
| `text` | `text` (tapé au clavier) | `{ "type": "text", "text": "gg wp" }` |
| `powershell` | `command` (exécutée en arrière-plan) | `{ "type": "powershell", "command": "Stop-Computer" }` |
| `page` | `to` : numéro (à partir de 0), nom de la page, `"next"`, `"prev"` ou `"back"` (page d'avant) ; `next`/`prev` sautent les dossiers | `{ "type": "page", "to": "Jeux" }` |
| `delay` | `ms` | `{ "type": "delay", "ms": 200 }` |
| `islet` | `do` + paramètres (voir plus bas) | `{ "type": "islet", "do": "playpause" }` |
| `obs` | `do` : `toggleStream`, `toggleRecord`, `pauseRecord`, `marker`, `replay`, `virtualcam`, `scene` (`name`), `source` (`name`), `mute` (`input` : `mic`, `desktop` ou un nom), `volume` (`input`, `delta` de -1 à 1) | `{ "type": "obs", "do": "scene", "name": "Jeu" }` |
| `volume` | `set` (0 à 100), `delta` (ex. -5) ou `mute` (`true`/`false`, autre valeur = bascule) | `{ "type": "volume", "delta": 5 }` |
| `lock` | – (verrouille la session Windows) | `{ "type": "lock" }` |

**Plusieurs actions à la suite** : mettez une liste.

```json
"action": [
  { "type": "launch", "path": "spotify.exe" },
  { "type": "delay", "ms": 1500 },
  { "type": "media", "key": "playpause" }
]
```

**Touches reconnues pour `hotkey`** : `CTRL`, `SHIFT`, `ALT`, `ALTGR`, `WIN`, lettres, chiffres, `F1` à `F24`,
`ENTER`, `ESC`, `TAB`, `SPACE`, `BACKSPACE`, `DELETE`, `INSERT`, `HOME`, `END`, `PAGEUP`, `PAGEDOWN`,
`LEFT`, `RIGHT`, `UP`, `DOWN`, `PRINTSCREEN`, `PAUSE`, `NUM0` à `NUM9`.
Astuce : `F13` à `F24` n'existent sur aucun clavier, elles sont idéales pour les raccourcis
d'OBS, Discord, etc. sans conflit.

## Infos en direct : `"show": "…"`

Comme `islet` (voir plus bas), mais sans Islet : l'agent les calcule lui-même.

| `show` | ce que fait le bouton |
|---|---|
| `clock`, `date` | texte = heure (`14:05`) ou date |
| `cpu`, `ram` | texte = `CPU 37 %` / `RAM 61 %` ; actif à partir de 90 % |
| `volume` | texte = volume du PC ; actif si le son est coupé |
| `media` | pochette en fond + titre ; actif pendant la lecture (`cover` : pochette seule ; `title`, `artist`, `playing`) |
| `obs` | actif quand OBS est connecté |
| `obs.live`, `obs.rec` | actif en live / en enregistrement, texte = durée |
| `obs.scene` | texte = scène en cours ; `obs.scene:Jeu` : actif quand la scène « Jeu » est affichée |
| `obs.mute` | actif quand le micro est coupé dans OBS (`obs.mute:Nom` pour une autre entrée) |
| `obs.source:Nom` | actif quand la source est visible |

## Islet (l'île dynamique)

Si Islet tourne sur le PC, les boutons peuvent **le piloter** (action `islet`) et
**afficher son état** (propriété `islet`). Si Islet est fermé, rien ne plante : les boutons restent au repos
et se remettent à jour tout seuls dès qu'Islet revient. Dans Islet : Réglages › iPhone Deck › « Lien avec
iPhone Deck » (activé par défaut). La configuration par défaut contient une page « Islet » toute prête.

### Piloter Islet : `"action": { "type": "islet", "do": "…" }`

| `do` | paramètres | exemple |
|---|---|---|
| `playpause`, `next`, `previous` | `player: "spotify"` (facultatif) | `{ "type": "islet", "do": "next" }` |
| `like` | – (Spotify doit être connecté dans Islet) | `{ "type": "islet", "do": "like" }` |
| `shuffle`, `repeat`, `spotify` | – | `{ "type": "islet", "do": "shuffle" }` |
| `vinyl` | `title` (un morceau du titre suffit), `id`, ou `random: true` ; `track` (numéro) | `{ "type": "islet", "do": "vinyl", "title": "Discovery" }` |
| `volume` | `set` (0 à 100) ou `delta` | `{ "type": "islet", "do": "volume", "delta": -5 }` |
| `mute` | – | `{ "type": "islet", "do": "mute" }` |
| `scene` | `name` (scène OBS, sans accents ni emoji) | `{ "type": "islet", "do": "scene", "name": "jeu" }` |
| `page` | `music`, `spotify`, `vinyl`, `films`, `dash`, `apps`, `shelf`, `clip`, `today`, `folders`, `calc`, `settings` | `{ "type": "islet", "do": "page", "page": "vinyl" }` |
| `open`, `close`, `toggle`, `big` | – | `{ "type": "islet", "do": "toggle" }` |
| `search`, `reader`, `perf`, `overlay`, `films` | – | `{ "type": "islet", "do": "perf" }` |
| `timer` | `minutes` (sans : pause / reprise) | `{ "type": "islet", "do": "timer", "minutes": 25 }` |
| `timerreset` | – | `{ "type": "islet", "do": "timerreset" }` |

Islet ne lit pas les films : l'onglet Films est un carnet des films vus. Le Deck peut l'ouvrir et
afficher le dernier film noté, pas lancer une vidéo.

### Afficher l'état d'Islet : `"islet": "…"`

Les états « actif / pas actif » utilisent les mêmes champs que les boutons à deux états
(`iconOn`, `labelOn`, `backgroundOn`), sans avoir besoin de `"toggle": true`.

| `islet` | ce que fait le bouton |
|---|---|
| `media` | pochette en fond + titre du morceau ; actif pendant la lecture |
| `cover` | pochette seule ; actif pendant la lecture |
| `title`, `artist`, `album` | texte = titre, artiste ou album |
| `playing` | actif pendant la lecture (ex. `"icon": "play.fill", "iconOn": "pause.fill"`) |
| `liked` | actif si le morceau Spotify est liké |
| `live` | actif en live OBS, texte = durée du live ; `recording` : actif en enregistrement |
| `scene` | texte = scène OBS en cours ; `scene:jeu` : actif quand la scène « jeu » est affichée |
| `discord.voice` | actif dans un salon vocal, texte = nom du salon |
| `discord.mute`, `discord.deaf`, `discord.speaking` | micro coupé, son coupé, quelqu'un parle |
| `timer` | actif pendant le minuteur, texte = temps restant |
| `volume` | texte = volume en %, actif si le son est coupé |
| `film`, `films.year` | dernier film vu, nombre de films vus cette année |
| `page:vinyl` | actif quand l'île est ouverte sur cet onglet |
| `islet` | actif quand Islet est lancé |

Exemple : un bouton qui montre la pochette et met en pause, et ouvre l'onglet Musique en appui long.

```json
{ "label": "Musique", "icon": "music.note", "islet": "media",
  "action": { "type": "islet", "do": "playpause" },
  "longAction": { "type": "islet", "do": "page", "page": "music" } }
```
