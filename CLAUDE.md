# iPhone Deck : notes pour Claude

Projet : transformer un iPhone 11 Pro en Stream Deck filaire pour un PC Windows. Le propriétaire
débute avec GitHub et la ligne de commande : expliquer simplement, en français, étape par étape.

## Architecture
- `ios/` : app SwiftUI « Deck ». Serveur TCP sur le port 2345, boucle locale uniquement.
  Trames = 4 octets big-endian + JSON (voir `docs/protocole.md`). Projet généré par XcodeGen
  (`ios/project.yml`). Aucun Mac : compilation sans signature sur GitHub Actions, puis
  installation avec Sideloadly et un Apple ID gratuit (valable 7 jours).
- `windows/IphoneDeck.Core` : usbmuxd (service Apple Mobile Device, 127.0.0.1:27015),
  session, config, logique des boutons. Tests : `dotnet test windows/IphoneDeck.Core.Tests`
  (y compris un test de bout en bout avec un faux usbmuxd et un faux iPhone).
- `windows/IphoneDeck.Agent` : app WinForms dans la zone de notification. Config dans
  `%APPDATA%\IphoneDeck\config.json` (rechargée à chaud), journal dans
  `%APPDATA%\IphoneDeck\agent.log`, démarrage auto via la clé Run de HKCU.
- Lien avec Islet (l'île dynamique de l'utilisateur, projet à part) : `IphoneDeck.Core/Islet.cs`.
  L'agent interroge `http://127.0.0.1:43823/deck/state` (en-tête `X-Islet-Deck: 1`), action `islet`
  et propriété de bouton `islet` ; Islet fermé = boutons au repos. Voir `docs/protocole.md`.
- Version 0.2 (10 décembre 2026) : réglages depuis l'iPhone (`getConfig`/`saveConfig`, `ConfigLoader.Validate/Save`),
  liste des programmes (`getApps`, `WindowsPlatform`), musique (`DeckHub`, Islet sinon GSMTC), OBS
  (`IphoneDeck.Core/Obs.cs`, obs-websocket v5, mot de passe DPAPI dans `%APPDATA%\IphoneDeck\obs.bin`),
  infos en direct (`Live.cs`, propriété `show`), double appui, dossiers (`hidden`), actions `obs`/`volume`/`lock`.
  Côté iOS : `Glass.swift` (verre `#if compiler(>=6.2)` + `#available(iOS 26)`, repli matériau), onglets
  Deck/Musique/Stream/Réglages, `SettingsView`/`ButtonEditor` (éditeur, glisser-déposer, PhotosPicker).
  La plateforme Windows est derrière `IDeckPlatform` pour que les tests tournent sans matériel.
  **Le Swift de la 0.2 n'a jamais été compilé ni testé** : vérifier d'abord le build GitHub Actions.
- `support-3d/` : OpenSCAD. Réglages dans `commun.scad`. Corps (V couché, congé de 14 mm)
  et capot clipsé avec 4 vis M3 × 10. Les STL sont régénérés avec `openscad -o corps.stl corps.scad`.
- `.github/workflows/build.yml` : compile l'exe (windows-latest) et l'IPA (macos-15-intel),
  puis remplace la release `derniere-version` (exe, ipa, STL).

## État au 9 décembre 2026
- Tout compile sur GitHub et la release `derniere-version` est à jour.
- **Rien n'a encore été testé sur le vrai matériel.** L'iPhone vient d'être réinitialisé
  (le compte Apple d'un ami bloquait l'appareil).
- Prochaine étape : premier test réel. Installer « Appareils Apple » (Microsoft Store),
  brancher l'iPhone et choisir « Se fier », lancer IphoneDeck.exe, installer Deck.ipa avec
  Sideloadly, faire confiance au profil (Réglages › Général › VPN et gestion de l'appareil),
  le mode développeur étant activé, ouvrir Deck. En cas de problème, lire `agent.log`.
- Points à surveiller au premier test : la connexion usbmuxd sous Windows (format plist,
  port en ordre réseau), le NWListener restreint à `.loopback` côté iOS, la luminosité
  et la veille, la position du bouton latéral et du bloc caméra dans le support.
