// Vue d'ensemble pour les rendus (ne pas imprimer)
include <commun.scad>
color([0.20,0.21,0.23]) import("corps.stl");
rotate([angle,0,0]) {
  color([0.05,0.05,0.07]) translate([px0+clr, py0+clr, floor_t]) linear_extrude(phone_T) rrect([phone_L, phone_W], phone_R);
  color([0.24,0.25,0.27]) translate([0, BY, Hb+bez_t]) rotate([180,0,0]) import("capot.stl");
}
