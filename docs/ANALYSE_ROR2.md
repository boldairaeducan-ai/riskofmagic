# Risk of Magic vs Risk of Rain 2 — analyse comparative

Valeurs Risk of Magic lues dans les assets (`Configs/*`, `Resources/GameBalance.asset`) au commit `b7ec6740`.
Les valeurs RoR2 viennent de la version de base (avant DLC). Celles marquées « ≈ » sont approximatives.

Légende des verdicts : ✅ garder · ⚠️ à surveiller · 🔧 à changer.

## 1. Statistiques des personnages

| Stat | RoR2 (Commando) | RoM | Verdict |
|---|---|---|---|
| PV de base | 110 (Huntress 90 → Acrid/Loader 160, MUL-T 200, avec 20 d'armure pour les mêlées) | 85 – 130 | ⚠️ Fourchette plus basse et pas d'armure. Les mêlées RoR2 ont en plus 20 d'armure (−17 % de dégâts). Le Guerrier (130, sans armure) est nettement plus fragile que Loader ou Acrid. |
| PV / niveau | +30 % | +30 % | ✅ |
| Dégâts de base | 12 | 10 (Guerrier 11) | ✅ C'est une unité, compensée par les PV ennemis (voir §3). |
| Dégâts / niveau | +20 % | +15 % | ⚠️ Combiné à des PV ennemis à +40 %/niveau (RoR2 : +30 %), le niveau compte moins et les objets davantage. C'est cohérent avec un jeu « build », mais à garder en tête. |
| Régén de base | 1 PV/s (Acrid 2,5) | 0,5 PV/s | ✅ |
| Régén / niveau | +0,2 PV/s (20 % de la base) | **+1 PV/s** (200 % de la base) | 🔧 Au niveau 10, 9,5 PV/s contre 2,8 dans RoR2. Au niveau 15, le Guerrier se régénère de 2,1 %/s de ses PV max (RoR2 : 0,66 %/s), ce qui efface les dégâts d'usure. **Proposition : 0,2–0,25.** |
| Vitesse d'attaque de base | 1,0 | 0,8 (Guerrier, Druide 0,64) | ✅ Ça ne change que la cadence de référence. Les objets en % agissent pareil. |
| Critique | 1 %, ×2 | 1 %, ×2 | ✅ |
| Vitesse de marche | 7 m/s | 5,6 – 6,8 m/s | ⚠️ 3 à 20 % plus lent, alors que les ennemis rapides (Assassin et Araignée 7,3, Loup 6,8) vont plus vite que tous les joueurs hors sprint. Ça se justifie en vue FPS (la vitesse paraît plus grande) et parce que ces ennemis sont des chasseurs. À garder si les tests ne montrent pas de frustration. |
| Sprint | ×1,45 | ×1,45 | ✅ |

### Équivalents par classe

| RoM | Proche de | Écarts notables |
|---|---|---|
| Guerrier | Mercenary / Loader / Acrid | Sans armure (cf. ci-dessus). Bond d'exécution à 400 % (cd 10) ≈ Loader. Parade 100 % ≈ Merc. |
| Archer | Huntress | PV 95 contre 90 ✅. Pluie de flèches 8 × 75 % = 600 % (cd 15), contre environ 330 %/s pendant ~3 s (cd 12) dans RoR2 : nettement plus faible, mais le reste du kit compense. ⚠️ |
| Arcaniste | Artificer | PV 90 contre 110. Rayon du néant : environ 13,5 × base sur 3 s (cd 12), contre le Lance-flammes RoR2 à 2000 % sur 2 s (cd 5). C'est 3 à 4 fois moins de dégâts par seconde de recharge. ⚠️ Volontaire si le rayon sert surtout d'arme d'item-proc (coefficient 0,6), mais **proposition : cd 8 ou 55 % par tick**. |
| Ombre | Bandit | PV 85 contre 110. Marque +50 % = Death Mark RoR2 ✅. Voile 3 s / cd 10 contre fumigène 4 s / cd 6 dans RoR2. ⚠️ PV un peu bas pour une classe de contact : **proposition 95**. |
| Paladin | Captain / REX (soutien) | Pas d'équivalent direct ✅ |
| Druide | Acrid / REX | Le poison est la grosse différence, voir ci-dessous. |

**Poison (Druide).**
- *Valeurs actuelles.* Dans `Dot_Poison.asset` : 0,4 % des PV max par seconde et par cumul, 10 cumuls max, ×0,5 sur boss et élites. Soit 4 %/s sur un ennemi normal et 2 %/s sur un boss à 10 cumuls.
- *RoR2.* Le poison d'Acrid fait 1 %/s, ne se cumule pas et ne peut pas tuer.
- *Conséquence.* Un boss de 1300 PV meurt en environ 50 s rien qu'au poison, **quel que soit son niveau**. Les dégâts en % des PV ignorent le scaling, donc le Druide surpasse les autres classes contre les boss en fin de partie. ⚠️ Le plafond de 10 cumuls et le ×0,5 limitent déjà l'effet. Garder, mais tester au stage 5+.
- 🔧 **Bug de texte.** La description de *Dard empoisonné* annonce « 0,6 % / 15 max » alors que l'asset contient 0,4 % / 10. À corriger.

## 2. Difficulté et ennemis

| Paramètre | RoR2 | RoM | Verdict |
|---|---|---|---|
| Échelle de temps / min | 0,0506 × (1 Drizzle / 2 Rainstorm / 3 Monsoon) | 0,05 × (2 Normal / 3 Difficile) | ✅ Normal correspond à Rainstorm, Difficile à Monsoon. |
| Facteur joueurs | +0,3 / joueur, temps × joueurs^0,2 | identique | ✅ |
| Multiplicateur d'étape | ×1,15 | ×1,08 | ✅ Compensé par les PV ennemis (ligne suivante). |
| Niveau ennemi | 1 + (coef − facteur joueurs) / 0,33 | identique | ✅ |
| PV ennemis / niveau | +30 % | +40 % | ✅ Avec ×1,08 par étape : à 30 min et au stage 5, l'ennemi est niveau 14 avec ×6,2 PV ici, contre niveau 19 avec ×6,4 PV dans RoR2. C'est équivalent. |
| Dégâts ennemis / niveau | +20 % | +20 % (et ×1,15 global) | ✅ Au même moment, ×3,6 (×4,1 avec le bonus global) contre ×4,6 : les ennemis tapent un peu moins fort en fin de partie, ce qui équilibre les PV joueurs plus bas. |
| Ennemis vivants max | ~40 | 22 | ✅ FPS + mêlée + réseau. Justifié. |
| Élites | ×4 PV, ×2 dégâts, ×6 coût (T1 historique) | ×4 / ×2 / ×6, or ×4 | ✅ Identique. Élite boss ×1,5 PV / ×1,25 dégâts : plus doux, ✅. |
| PV boss / joueur en plus | aucun (plus de boss via les crédits) | +50 % | ✅ Plus lisible avec 1 seul boss principal. |

### Temps pour tuer (TTK, niveau 1, sans objet)

| | RoR2 | RoM |
|---|---|---|
| Dégâts d'un tir principal par seconde (en coefficient) | ≈ 3 à 5 (Commando ≈ 5, Huntress ≈ 3) | ≈ 1,5 à 2,4 (Druide 1,3–1,5, Guerrier 1,7, Archer/Arcaniste 2,4) |
| DPS de base | ≈ 36 à 60 | ≈ 13 à 24 |
| Ennemi de base | Lémurien / Scarabée : 80 PV → 1,3 à 2,2 s | Goule : 70 PV → 3 à 5 s |
| Ennemi lourd | Golem : 480 PV | Ogre : 240 PV |
| Boss de TP | 2100 PV | 1300 à 1600 PV |

⚠️ **Le TTK est environ 2 fois plus long que dans RoR2.** C'est défendable (combats plus lents et plus lisibles, mêlée, moins d'ennemis), mais l'effet « foule fauchée » de RoR2 arrive plus tard dans la partie. Si tu veux la sensation RoR2 : environ +40 % de DPS principal (coefficients ou vitesse d'attaque de base à 1,0).

## 3. Économie

| | RoR2 | RoM | Verdict |
|---|---|---|---|
| Petit coffre | 25 or · 79 / 20 / 1 % | 25 or · 70 / 24 / 5 / 1 % (commun / peu commun / rare / légendaire) | ✅ RoM a un palier de plus (« Rare », entre vert et rouge), d'où 6 % au-delà du vert. |
| Grand coffre | 50 or · 0 / 80 / 20 | 50 or · 0 / 60 / 32 / 8 | ✅ Même logique. |
| Prix × coef^ | 1,25 | 1,4 (et or ennemi ×0,5) | ✅ Calibré : en solo, on achète toute la carte (simulateur). |
| Récompense de TP | 1 vert par joueur (+ objet de boss parfois) | 0 / 65 / 28 / 7 | ⚠️ Généreux (35 % de rare ou mieux). Ça compense un pool sans imprimantes, à garder tant qu'elles n'existent pas. |

## 4. Objets

**Valeurs identiques à RoR2 ✅**

| Objet RoM | Équivalent RoR2 |
|---|---|
| Bottes +14 % | Paul's Goat Hoof |
| Gantelet +15 % VA | Soldier's Syringe |
| Œil de faucon +10 % crit | Lens-Maker's Glasses |
| Viande séchée +25 PV | Bison Steak |
| Breuvage +25 % sprint | Energy Drink |
| Dague barbelée 10 % / 240 % | Tri-Tip Dagger |
| Bouclier de chêne −5 | Repulsion Armor Plate (blanc aussi) |
| Carquois 10 % / 300 % | AtG Missile |
| Orbe de tempête 25 % / 3 cibles / 80 % | Ukulele |
| Plume de griffon +1 saut | Hopoo Feather |
| Œil du chaos 60 % / 4 m (+2,5) | Brilliant Behemoth |
| Plume de phénix | Dio's Best Friend (50 % des PV au lieu de 100 %) |

**Écarts**

| Objet RoM | Équivalent RoR2 | Écart | Verdict |
|---|---|---|---|
| Masse brise-garde | Crowbar | +40 % contre +75 % (au-dessus de 90 % des PV) | ⚠️ Volontairement plus faible parce qu'il double *Pierre de première taille* (+60 % au premier coup). Ces deux objets se recouvrent : **proposition**, différencier l'un des deux (ex. Brise-garde → +75 % mais seulement sur les élites et les boss). |
| Croc de loup | Monster Tooth | 8 (+6) PV contre 8 PV + 2 % (+2 %) | 🔧 Les soins fixes deviennent inutiles en fin de partie. **Proposition : 8 PV + 2 % (+2 %) des PV max.** |
| Pendentif sanguin | Leeching Seed (vert) | 1 PV/coup, commun | ✅ Les cadences RoM sont 2 fois plus basses, donc commun reste correct. |
| Carapace d'ambre (peu commun) | Topaz Brooch (commun, 15 de barrière) | 5 de bouclier par kill, plafond 20 % | ⚠️ Plus faible que l'équivalent blanc tout en étant vert. **Proposition : 10 (+10).** |
| Croc de boucher +30 % à 4 m | Focus Crystal +20 % à 13 m | Inutile pour les classes à distance | ⚠️ Assumé comme objet de mêlée. |
| Huile incendiaire / Orbe de feu | Gasoline (blanc) / Will-o'-the-wisp (vert) | Deux objets verts quasi identiques (explosion au kill) | ⚠️ **Proposition** : passer l'Huile en commun (≈ Gasoline). |
| Sablier ancien −12 % | Alien Head (rouge, −25 %) | Vert à environ la moitié de la valeur | ✅ |
| Anneau de givre (rare) | Runald's Band | Gel 1,5 s au lieu d'un ralentissement | ✅ Le palier rare justifie l'effet de contrôle. |
| Bannière de guerre (rare) | Warbanner (blanc, posée au level-up) | Aura permanente +20 % de dégâts | ✅ Permanente, donc palier plus haut. |
| Couronne des âmes (légendaire) | (aucun) | +1 % par kill, max +60 % par étape | ✅ Le plafond évite l'emballement. |

**Pool d'objets**

| Palier | RoR2 (base) | RoM |
|---|---|---|
| Commun | ~30 | 17 |
| Peu commun | ~30 | 16 |
| Rare | (n'existe pas) | 5 |
| Légendaire | ~27 | 4 |
| Boss | ~10 | 2 |

⚠️ Les paliers rare, légendaire et boss sont très minces : on retombe vite sur les mêmes objets. C'est la priorité de contenu, pas d'équilibrage.

## 5. Systèmes RoR2 absents

| Système RoR2 | Rôle | Équivalent RoM |
|---|---|---|
| Imprimantes / recycleur | Contrôle du build | aucun (le coffre du choix compense un peu) |
| Sanctuaire du hasard | Puits à or | aucun (le marchand en tient lieu) |
| Drones / tourelles achetables | Alliés | aucun |
| Objets lunaires et du Néant | Choix à double tranchant | les runes jouent ce rôle côté méta |
| Armure (formule 100 / (100 + armure)) | Résistance des mêlées | réduction fixe et % multiplicatif seulement |
| Monnaie méta (pièces lunaires) | Achats entre parties | éclats d'âme ✅ |

## 6. Changements proposés (par priorité)

1. 🔧 **Régénération / niveau : 1 → 0,2** (toutes les classes).
2. 🔧 **Texte du poison** : aligner la description sur l'asset (0,4 % / 10 cumuls).
3. 🔧 **Croc de loup** : ajouter +2 % (+2 %) des PV max.
4. ⚠️ **Mêlées** : soit 15–20 % de réduction de dégâts innée au Guerrier, soit +20 PV.
5. ⚠️ **TTK** : décider si tu veux la vitesse de RoR2 (+40 % de DPS principal) ou garder des combats plus lents.
6. ⚠️ **Rayon du néant** : cd 12 → 8.
7. ⚠️ **Carapace d'ambre** 5 → 10 ; **Huile incendiaire** en commun ; différencier **Brise-garde** et **Première taille**.
8. Contenu : objets rares, légendaires et de boss ; recycleur ou imprimante.

## 7. Changements appliqués (2026-12-14)

- Régén / niveau 0,2 pour toutes les classes.
- Description du poison corrigée (0,4 % / 10 cumuls).
- Croc de loup : 8 PV + 2 % (+2 %) des PV max.
- Guerrier : −15 % de dégâts subis innés (`CharacterDefinition.damageReduction`). Ombre : 95 PV.
- Attaques principales (et alternatives) +20 % pour toutes les classes sauf le Guerrier.
- Rayon du néant : cd 8. Carapace d'ambre : 10 (+10). Huile incendiaire : commun.
- Masse brise-garde : +10 % (+10 %) contre les boss, +5 % (+5 %) contre les élites (`BossEliteDamageItem`).
