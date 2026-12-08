// CAPOT : cadre avant clipsé + 4 vis M3 x 10 (tête cylindrique) par-dessous
// Impression : face visible sur le plateau (plots et jupe vers le haut)
include <commun.scad>

post_h = cav_d;   // plots qui descendent dans le boîtier

difference() {
  union() {
    linear_extrude(bez_t) outline();
    // jupe qui vient dans la feuillure
    translate([0,0,bez_t]) linear_extrude(rab_h)
      difference() { outline(); offset(-skirt_t) outline(); }
    // bourrelets d'encliquetage
    for (y=[0, BY]) for (x=[BX*0.2, BX*0.5, BX*0.8])
      translate([x-11, y>0 ? BY-skirt_t-0.5 : skirt_t-0.1, bez_t+rab_h/2-0.3])
        cube([22, 0.6, 0.6]);
    // plots de vissage
    for (s=screws) translate([s[0], s[1], bez_t]) cylinder(d=6.4, h=post_h);
  }
  // fenêtre de l'écran
  translate([0,0,-1]) linear_extrude(bez_t+2) phone2d(-clr-overlap);
  // chanfrein doux autour de la fenêtre
  translate([0,0,-0.01]) hull() {
    linear_extrude(0.01) phone2d(-clr-overlap+0.8);
    translate([0,0,0.8]) linear_extrude(0.01) phone2d(-clr-overlap);
  }
  // avant-trous M3 (vis auto-taraudeuses dans le plastique)
  for (s=screws) translate([s[0], s[1], bez_t]) cylinder(d=2.5, h=post_h+1);
}
