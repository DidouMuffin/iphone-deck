// CORPS : lame au sol + boîtier incliné, une seule pièce
// Impression : lame à plat sur le plateau, sans supports (angle >= 45°)
include <commun.scad>

module place() { rotate([angle,0,0]) children(); }

module box_solid() {
  difference() {
    linear_extrude(Hb) outline();
    // feuillure extérieure qui reçoit la jupe du capot (finition affleurante)
    translate([0,0,Hb-rab_h]) linear_extrude(rab_h+1)
      difference() { offset(1) outline(); offset(-skirt_t-fit) outline(); }
  }
}

module box_cuts() {
  translate([0,0,floor_t]) linear_extrude(cav_d+1) {
    phone2d();
    // logement de la fiche + des têtes de vis gauches
    translate([wall, wall]) rrect([port_L+phone_R, pkW], 4);
  }
  // dégagements boutons (1,2 mm dans les parois), côté droit du téléphone
  translate([px0+pkL-58, py0-1.2, floor_t]) cube([33, 1.3, cav_d+1]);       // bouton latéral (bas)
  translate([px0+pkL-64, py0+pkW-0.1, floor_t]) cube([50, 1.3, cav_d+1]);   // volume + silencieux (haut)
  // rainures d'encliquetage sur les grands côtés (face de la feuillure)
  for (y=[skirt_t+fit-0.5, BY-skirt_t-fit-0.5]) for (x=[BX*0.2, BX*0.5, BX*0.8])
    translate([x-12, y, Hb-rab_h/2-0.4]) cube([24, 1, 0.8]);
  // passage du câble vers le creux du V
  translate([wall+4, BY/2-8, -16]) linear_extrude(floor_t+17) rrect([13,16], 5);   // traverse aussi le congé
  // bloc caméra (bas droite vu de face)
  translate([px0+pkL-48, py0+3, -1]) linear_extrude(floor_t+2) rrect([44,44], 9);
  // aération sous le téléphone (au-dessus du congé de renfort)
  for (i=[0:4]) translate([px0+16, vent_y0+i*6.5, -1]) linear_extrude(floor_t+2) rrect([66,3.5], 1.7);
  // vis M3 par-dessous : passage + lamage tête, logement des plots du capot
  for (s=screws) translate([s[0], s[1], 0]) {
    translate([0,0,-1]) cylinder(d=3.4, h=Hb+2);
    translate([0,0,-1]) cylinder(d=6.2, h=1.8);   // tête à 0,8 mm de profondeur
    translate([0,0,floor_t]) cylinder(d=6.8, h=Hb);
    // accès tournevis : perçage dans l'axe de la vis à travers le congé et la lame
    translate([0,0,-80]) cylinder(d=7.5, h=80.8);
  }
}

blade_y0 = -Hb*sin(angle) - 2;
blade_y1 = BY*cos(angle) + blade_extra;
nose_r   = blade_t/2;     // pointe du V arrondie
fillet_r = 14;            // congé de renfort à l'intérieur du V
// le congé touche le dessous du boîtier jusqu'à environ y = vent_y0 (repère du boîtier)
vent_y0  = blade_t/sin(angle) + fillet_r/tan(angle/2) + 2;

function rot2(y, z) = [y*cos(angle) - z*sin(angle), y*sin(angle) + z*cos(angle)];

// profil (coupe de côté) de la lame et du dessous du boîtier
module side_profile() {
  translate([blade_y0, 0]) square([blade_y1-blade_y0, blade_t]);
  polygon([rot2(0,0), rot2(BY,0), rot2(BY,Hb-rab_h), rot2(0,Hb-rab_h)]);
}

// congé arrondi qui remplit le creux du V : renfort de la jonction
module fillet_profile() {
  intersection() {
    difference() {
      offset(r=-fillet_r) offset(r=fillet_r) side_profile();
      side_profile();
    }
    translate([0.5, 0]) square([300, 300]);   // uniquement côté intérieur du V
  }
}

difference() {
  union() {
    place() box_solid();
    // lame au sol
    translate([0, blade_y0+nose_r, 0]) cube([BX, blade_y1-blade_y0-nose_r, blade_t]);
    // pointe du V, arrondie
    hull() {
      place() cube([BX, 14, Hb-rab_h]);
      translate([0, blade_y0+nose_r, nose_r]) rotate([0,90,0]) cylinder(r=nose_r, h=BX);
      translate([0, blade_y0+16, 0]) cube([BX, 1, blade_t]);
    }
    // congé de renfort sur toute la largeur
    rotate([90,0,90]) linear_extrude(BX) fillet_profile();
  }
  place() box_cuts();
  // dégage tout autour de la feuillure pour la jupe et le capot
  place() translate([0,0,Hb-rab_h]) linear_extrude(40)
    difference() { translate([-50,-50]) square([BX+100, BY+100]); offset(-skirt_t-fit) outline(); }
  // logements patins Ø10
  for (x=[24, BX-24], y=[blade_y0+12, blade_y1-12])
    translate([x,y,-0.01]) cylinder(d=10.4, h=1.2);
}
