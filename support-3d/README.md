# Support 3D : V couché, boîtier fermé

| Fichier | Rôle |
|---|---|
| `corps.stl` | lame au sol + boîtier incliné (une seule pièce) |
| `capot.stl` | cadre avant, clipsé puis vissé |
| `commun.scad` | **tous les réglages** (angle, jeux, recouvrement…) |
| `corps.scad`, `capot.scad` | sources OpenSCAD des deux pièces |
| `assemblage.scad` | vue d'ensemble pour les rendus |

## Impression
- **Corps** : posé sur la lame, sans supports (angle ≥ 45°).
- **Capot** : face visible contre le plateau.
- PETG conseillé (tient mieux à la chaleur d'un téléphone en charge permanente).
- Conseil : imprimez d'abord le capot seul pour vérifier la fenêtre de l'écran.

## Montage
1. Fiche Lightning **droite et courte** branchée sur l'iPhone, câble passé par le trou du fond.
2. Posez l'iPhone (sans coque) dans le boîtier, port à gauche.
3. Clipsez le capot, puis serrez **4 vis M3 × 10** par-dessous (dans le creux du V).
4. 4 patins silicone Ø10 mm sous la lame.

Les positions du bouton latéral et du bloc caméra sont estimées d'après les dimensions publiques
de l'iPhone 11 Pro : ajustez-les dans `corps.scad` si besoin.

Pour modifier : ouvrez `commun.scad` dans [OpenSCAD](https://openscad.org) (gratuit), changez une valeur,
puis exportez en STL (F6, puis F7).
