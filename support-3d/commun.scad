// ============================================================
//  Support "Deck" iPhone 11 Pro : V couché (<), boîtier fermé
//  Paramètres communs au corps et au capot
// ============================================================

/* [Téléphone] */
phone_L = 144.0;  phone_W = 71.4;  phone_T = 8.1;  phone_R = 10.0;
clr     = 0.5;    // jeu autour du téléphone

/* [Boîtier] */
angle    = 45;    // inclinaison de l'écran (°). >= 45 pour imprimer sans supports
wall     = 3;     // parois
floor_t  = 3;     // fond du boîtier
port_L   = 30;    // logement de la fiche Lightning (à gauche)
end_R    = 12;    // paroi droite (vis)
box_r    = 6;     // arrondi extérieur
rab_h    = 5;     // hauteur de la feuillure qui reçoit le capot
skirt_t  = 1.6;   // épaisseur de la jupe du capot
fit      = 0.2;   // jeu capot / boîtier
bez_t    = 2;     // épaisseur du capot
overlap  = 2.5;   // recouvrement du capot sur le bord du téléphone

/* [Base] */
blade_t  = 6;     // épaisseur de la lame au sol
blade_extra = 18; // dépassement de la lame derrière le boîtier

$fn = 64;

// ---------- dérivées ----------
pkL = phone_L + 2*clr;  pkW = phone_W + 2*clr;
cav_d = phone_T + 0.2;                  // profondeur de la cavité
Hb  = floor_t + cav_d;                  // hauteur du boîtier
BX  = wall + port_L + pkL + end_R;      // largeur
BY  = wall + pkW + wall;                // longueur dans la pente
px0 = wall + port_L;  py0 = wall;       // coin de la poche du téléphone
screws = [[wall+9, 12], [wall+9, BY-12], [BX-6.5, 12], [BX-6.5, BY-12]];

module rrect(s, r) { offset(r) offset(-r) square(s); }
module outline() { rrect([BX, BY], box_r); }
module phone2d(grow=0) { translate([px0-grow, py0-grow]) rrect([pkL+2*grow, pkW+2*grow], phone_R+grow); }
