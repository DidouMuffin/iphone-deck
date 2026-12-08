# iPhone Deck

Transformer un ancien **iPhone 11 Pro** en **Stream Deck filaire** pour Windows, gratuitement.

- L'iPhone affiche une grille de boutons (icônes, couleurs, pages, retours d'état).
- Connexion **par le câble USB uniquement**, automatique, sans Wi-Fi.
- L'agent Windows démarre avec le PC. L'écran de l'iPhone s'allume quand le PC démarre
  et passe au noir quand il s'éteint ou se verrouille.
- Support imprimé en 3D en **V couché**, téléphone enfermé sous un capot vissé (`support-3d/`).

```
PC Windows                                   iPhone
IphoneDeck.exe (barre des tâches)  ──USB──►  app Deck (plein écran, Accès guidé)
 • lit config.json                  usbmuxd   • affiche les boutons
 • exécute les actions                        • renvoie les appuis
```

| Dossier | Contenu |
|---|---|
| `ios/` | app iPhone (SwiftUI), compilée par GitHub Actions : aucun Mac nécessaire |
| `windows/` | agent Windows (C# .NET 8) et tests |
| `support-3d/` | fichiers d'impression et sources OpenSCAD |
| `docs/` | [configuration des boutons](docs/configuration.md), [protocole](docs/protocole.md) |

---

## 1. Récupérer les fichiers

Onglet **Actions** du dépôt GitHub → dernière exécution réussie de chaque workflow :
- **App iPhone** → artefact `Deck-ipa` (contient `Deck.ipa`)
- **Agent Windows** → artefact `IphoneDeck-exe` (contient `IphoneDeck.exe`)

Pour une version stable, créez un tag `v0.1.0` : les deux fichiers sont alors joints à une *Release*.

## 2. Préparer le PC

1. Installez **Appareils Apple** (*Apple Devices*) depuis le Microsoft Store, ou iTunes.
   Il fournit le service « Apple Mobile Device » qui permet de parler à l'iPhone par le câble.
2. Branchez l'iPhone. Sur l'iPhone, répondez **Se fier** à « Faire confiance à cet ordinateur ? ».
3. Copiez `IphoneDeck.exe` où vous voulez (par exemple `C:\Outils\IphoneDeck\`) et lancez-le.
   - Une icône apparaît près de l'horloge. Le lancement au démarrage de Windows est activé automatiquement
     (vous pouvez le désactiver dans le menu de l'icône).
   - Windows SmartScreen peut avertir au premier lancement (programme non signé) : **Informations
     complémentaires** → **Exécuter quand même**.

Couleur du petit carré en bas à droite de l'icône : 🟢 connecté · 🟠 iPhone branché mais app fermée ·
⚪ iPhone non branché · 🔴 service Apple introuvable.

## 3. Installer l'app sur l'iPhone (gratuit, avec Sideloadly)

1. Installez **Sideloadly** sur le PC (sideloadly.io).
2. iPhone branché, glissez `Deck.ipa` dans Sideloadly, saisissez votre **Apple ID**, cliquez **Start**.
   (Un Apple ID secondaire, créé exprès, convient très bien.)
3. Sur l'iPhone :
   - **Réglages › Confidentialité et sécurité › Mode développeur** → activer (l'iPhone redémarre).
   - **Réglages › Général › VPN et gestion de l'appareil** → faire confiance à votre Apple ID.
4. Ouvrez l'app **Deck** : les boutons apparaissent en quelques secondes.

**Validité de 7 jours** avec un Apple ID gratuit : il suffit de refaire l'étape 2 (ça écrase l'app,
la configuration est côté PC donc rien n'est perdu). Sideloadly propose aussi un rafraîchissement automatique
dans ses options avancées : pratique ici puisque l'iPhone reste branché au PC.

## 4. Mode « appareil dédié »

Après avoir réinitialisé l'iPhone :
1. **Réglages › Accessibilité › Accès guidé** : activer, définir un code.
   Dans **Options**, désactivez *Bouton latéral* (l'iPhone ne peut plus être verrouillé par erreur).
2. Ouvrez Deck, puis **triple-clic sur le bouton latéral** → **Démarrer**. L'iPhone reste bloqué sur l'app.
   (Le bouton latéral est accessible par le dessous du support. Pour sortir : triple-clic + code.)
3. **Réglages › Batterie › État de la batterie** : laissez **Recharge optimisée** activée.
4. Facultatif : désactivez le Wi-Fi, le Bluetooth, les notifications et les mises à jour automatiques.

L'app empêche elle-même la mise en veille automatique. Quand le PC s'éteint, se met en veille ou se
verrouille, l'écran passe au noir (pixels OLED éteints, luminosité au minimum). Il se rallume dès que le PC
redémarre. Un appui sur l'écran noir affiche l'état de la connexion pendant 5 secondes.

**Alimentation** : si votre PC coupe l'USB quand il est éteint, l'iPhone vit sur sa batterie pendant ce temps.
Pour qu'il reste toujours chargé, branchez-le plutôt sur un **hub USB alimenté** relié au PC, ou activez
« USB power in S5 / ErP désactivé » dans le BIOS.

**Limite** : si l'iPhone redémarre (batterie vide, mise à jour), il faut le déverrouiller et rouvrir Deck à la main.
iOS ne permet pas à une app de se lancer toute seule.

## 5. Configurer les boutons

Clic droit sur l'icône → **Modifier les boutons**. Voir [docs/configuration.md](docs/configuration.md).

## Développement

```bash
cd windows
dotnet test IphoneDeck.Core.Tests     # tests (fonctionnent aussi sous Linux/macOS)
```

L'app iOS est générée par [XcodeGen](https://github.com/yonaskolb/XcodeGen) depuis `ios/project.yml` et
compilée sans signature par `.github/workflows/ios.yml`. Sideloadly s'occupe de la signer avec votre Apple ID.
