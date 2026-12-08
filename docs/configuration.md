# Configurer les boutons

Le fichier se trouve dans `%APPDATA%\IphoneDeck\config.json`. Pour l'ouvrir : clic droit sur l'icône
d'iPhone Deck dans la barre des tâches, puis **Modifier les boutons**, ou double-clic sur l'icône.
**Il est rechargé automatiquement à chaque enregistrement** : l'iPhone se met à jour tout de suite.
Les commentaires `//` sont autorisés.

## Structure

```jsonc
{
  "cols": 5,            // colonnes (1 à 8)
  "rows": 3,            // lignes (1 à 6)
  "brightness": 0.8,    // luminosité de l'écran allumé (0.05 à 1)
  "sleepOnLock": true,  // écran noir quand Windows est verrouillé
  "pages": [
    { "name": "Principal", "buttons": [ /* boutons, de gauche à droite et de haut en bas */ ] }
  ]
}
```

Mettez `null` pour laisser une case vide. On passe d'une page à l'autre en glissant sur l'iPhone
ou avec une action `page`.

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
  "action": { "type": "hotkey", "keys": "CTRL+SHIFT+M" },
  "longAction": { "type": "launch", "path": "notepad.exe" }   // appui long (facultatif)
}
```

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
| `page` | `to` : numéro (à partir de 0), `"next"` ou `"prev"` | `{ "type": "page", "to": "next" }` |
| `delay` | `ms` | `{ "type": "delay", "ms": 200 }` |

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
