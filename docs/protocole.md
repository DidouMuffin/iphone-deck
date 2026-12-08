# Protocole PC ↔ iPhone

## Transport

- L'app iPhone écoute en TCP sur le **port 2345**, en local uniquement (boucle locale).
- Le PC s'y connecte **à travers le câble USB** via `usbmuxd` (service « Apple Mobile Device »
  sous Windows, `127.0.0.1:27015`) : commande `Connect` avec le `DeviceID` et le port.
- Une seule connexion à la fois : une nouvelle connexion remplace l'ancienne.

## Trames

Chaque message = **4 octets de longueur (big-endian)** + **JSON UTF-8**.
Taille maximale : 1 Mio. Chaque JSON a un champ `type`.

## PC → iPhone

| type | champs | rôle |
|---|---|---|
| `hello` | `agent`, `version` | premier message après connexion |
| `layout` | `cols`, `rows`, `page`, `pages[]`, `brightness?` | mise en page complète à afficher |
| `state` | `id`, `on`, `label?`, `icon?`, `color?` | met à jour un bouton (ex. micro coupé) |
| `page` | `index` | affiche une page |
| `sleep` | – | écran noir, luminosité minimale |
| `wake` | – | rallume l'écran |
| `ping` | – | battement de cœur (toutes les 2 s) |

`pages[]` : `{ "name": "...", "buttons": [ { "id", "label", "icon", "color", "background" } ] }`
- `icon` : nom d'un symbole SF Symbols (ex. `mic.slash.fill`) ou un emoji.
- `color` / `background` : couleur hexadécimale `#RRGGBB`.
- Un bouton `null` = case vide.

## iPhone → PC

| type | champs | rôle |
|---|---|---|
| `hello` | `app`, `version`, `device` | réponse au `hello` |
| `press` | `id`, `page`, `long` | bouton appuyé (`long` = appui long) |
| `pong` | – | réponse au `ping` |

## Veille

- Plus de `ping` pendant 6 s, ou connexion coupée → l'iPhone passe en veille (écran noir).
- À la reconnexion, l'agent renvoie `hello` + `layout` → l'iPhone se rallume.
- Extinction ou verrouillage de Windows → l'agent envoie `sleep` avant de partir.
