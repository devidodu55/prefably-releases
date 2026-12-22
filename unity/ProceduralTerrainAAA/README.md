# Générateur de mondes — documentation

Moteur de génération de cartes de jeu complètes : relief, érosion, climat, rivières et lacs, biomes répartis par
régions géographiques, matériaux, eau. Il remplace l'ancien « Procedural Terrain AAA » (préréglages Montagne et
Désert, « World Generator » à masques).

Trois couches, strictement séparées :

| Dossier | Rôle | Dépend de |
|---|---|---|
| `Engine/` | Le moteur. C# pur (`noEngineReferences`), aucune API Unity, aucune interface. | rien |
| `Unity/` | Transforme un monde du moteur en objets Unity (tuiles, couches, splatmaps, eau). | `Engine` |
| `Editor/` | Fenêtre du générateur, génération en arrière-plan, enregistrement des assets. | `Engine`, `Unity` |

Parce que le moteur ne dépend pas de Unity, il se compile et se teste hors de Unity :
`Tools~/terrain-engine` génère des cartes en PNG et exécute les tests de validation en ligne de commande.

## 1. Utilisation

**Dans Unity** — `Window > Prefably > Générateur de mondes`.

- *Simple* : un profil, la seed (saisie, tirage aléatoire, copie), la qualité (Low, Medium, Ultra), la résolution,
  les options d'eau (rivières et lacs activables, quantités ; taille et profondeur dans une section dépliable) et
  quelques curseurs (taille, altitude maximale, relief, montagnes, érosion, détails, climat, biomes).
- *Avancé* : tous les paramètres du catalogue par catégorie, et les listes : régions, couches de bruit, filtres,
  modificateurs par masque, poids des biomes et des matériaux.
- *Pinceaux* : sculpture, peinture de biomes, de matériaux et de masques, tracé de rivières dans la scène.
- L'aperçu se recalcule après chaque réglage ; le menu des vues montre la donnée de son choix (§ 7).

**Depuis le hub** — nœuds `generate_terrain_aaa` et `preview_terrain_aaa` de l'éditeur de workflow, Atelier, bouton
« Générer le terrain » de la fenêtre du plugin. Voir § 8.

**En code** :

```csharp
WorldConfig config = Profiles.Create("mountain_island");
config.Seed = 42;
config.Climate.Rainfall = 1.4f;
World world = new TerrainPipeline().Generate(config);          // moteur seul
WorldSceneBuilder.Result built = WorldSceneBuilder.Build(world, "Ile");   // objets Unity
```

## 2. Pipeline

Huit étapes. Chacune écrit ses propres champs dans `World` et ne modifie jamais ceux des précédentes.

| # | Étape | Fichier | Produit |
|---|---|---|---|
| 1 | Régions | `Stages/LayoutStage.cs` | forme des terres, distance à la côte, côtes à falaises, régions placées |
| 2 | Relief | `Stages/ReliefStage.cs` | relief brut : régions, montagnes, collines, canyons, littoral, couches de bruit |
| 3 | Érosion | `Stages/ErosionStage.cs` | érosion fluviale, thermique, hydraulique ; dunes ; filtres ; sculptures |
| 4 | Climat | `Stages/ClimateStage.cs` | température, précipitations (ombre pluviométrique), neige, glaciers |
| 5 | Hydrologie | `Stages/HydrologyStage.cs` | écoulements, lacs, débits, rivières, lits creusés, plaines alluviales, deltas |
| 6 | Biomes | `Biomes/BiomeStage.cs` | pente, humidité du sol, biomes, transitions, caractéristiques locales, végétation |
| 7 | Détail | `Materials/MaterialStage.cs` (`DetailStage`) | micro-relief propre à chaque milieu |
| 8 | Matériaux | `Materials/MaterialStage.cs` | poids par matériau (splatmaps) |

**Recalcul partiel.** `TerrainPipeline` (`Core/Pipeline.cs`) calcule pour chaque étape une clé : l'empreinte des
réglages qu'elle lit, combinée à la clé de l'étape précédente. Une étape dont la clé n'a pas changé n'est pas
recalculée. Changer un matériau ne refait que l'étape 8 ; changer le climat refait 4 à 8 mais ni le relief ni
l'érosion ; une sculpture refait 3 à 8. `pipeline.LastRun` liste les étapes recalculées.

**Qualité et résolution** sont deux réglages distincts.

| Qualité | Ce que le moteur calcule | Érosion fluviale |
|---|---|---|
| `Low` | Structure géographique : grandes formes, biomes, relief général. Rapide. | jusqu'à 513 |
| `Medium` | Terrain détaillé : vallées fluviales, ravins, crêtes secondaires, bancs rocheux, plaines ondulées. | jusqu'à 1025, géologie |
| `Ultra` | Géomorphologie complète : ravines, gorges, strates, escarpements, fractures, micro-relief structuré. | jusqu'à la grille entière, géologie |

`Output.Resolution` (257, 513, 1025, 2049, 4097 ; 0 = automatique) est la finesse de la grille, donc la taille du plus
petit détail que la géométrie peut porter. En automatique, le moteur prend la plus petite grille dont la cellule
atteint la finesse visée par la qualité (10 m, 4 m, 1,5 m), bornée à 513, 1025 et 2049. Les anciens noms `preview` et
`final` sont lus comme `Low` et `Ultra`. L'aperçu de la fenêtre garde la qualité choisie, sur une grille de 257.

**Multi-échelle.** Chaque échelle modifie la géométrie réelle, pas seulement les textures :

- *grande* : régions, massifs, chaînes, plateaux, bassins (étapes 1 et 2), identiques quelle que soit la résolution ;
- *intermédiaire* : réseau de vallées, affluents, ravins, crêtes secondaires, bancs et corniches (étape 3) ;
- *petite* : ressauts des strates, fractures de la roche, bosses du sol, ondulations et anciens chenaux des plaines
  (étape 7), limitée à ce que la cellule peut représenter.

Une résolution plus haute n'agrandit pas un terrain plus grossier : la pyramide d'érosion compte un niveau de plus, et
ce niveau creuse des bassins versants plus petits (voir « Les algorithmes »).

### Les algorithmes, en bref

- **Régions.** La forme des terres est un champ continu seuillé pour atteindre exactement la part de terres
  demandée. Chaque région du profil est placée en notant 900 emplacements candidats (règle de placement, part sur la
  terre ferme, éloignement des régions de même nature). Les paramètres de relief sont *mélangés* entre régions avant
  d'évaluer le bruit : il n'y a pas de couture, le caractère du terrain change progressivement.
- **Montagnes.** Un massif est un jeu de lignes de crête (crêtes maîtresses rayonnantes, crêtes secondaires) ; une
  chaîne, une crête sinueuse et ses contreforts. L'enveloppe est modulée par un multifractal à crêtes.
- **Érosion fluviale.** Loi de puissance du courant, schéma implicite (Braun et Willett) : stable sans condition.
  Elle est résolue du plus grossier au plus fin sur une pyramide de grilles (513, 1025, 2049, 4097). Le niveau 513
  dessine les grandes vallées ; chaque niveau plus fin reprend ce creusement (adouci) et y retrace ses propres
  talwegs, en travaillant surtout les bassins plus petits que ceux du niveau précédent : le seuil de chenalisation
  descend à une vingtaine de cellules. Aux qualités Medium et Ultra, le bassin versant est calculé à écoulements
  multiples (l'eau ne se concentre que là où le relief converge, pas le long des axes de la grille).
- **Géologie** (`Geology`, Medium et Ultra). Dureté de fond plus strates inclinées et ondulées (pendage tiré de la
  seed). La dureté dépend de l'altitude : l'incision ralentit dans les bancs durs (ressauts, verrous, corniches),
  l'érosion thermique y tient des pentes plus raides (falaises au-dessus d'éboulis), et l'étape Détail découpe les
  versants rocheux en marches le long des mêmes strates.
- **Érosion thermique.** Deux temps parallèles par passe (ce que chaque cellule cède, ce que chacune reçoit).
- **Érosion hydraulique.** Gouttes traitées par lots : chaque lot ruisselle en parallèle sur le même état du relief,
  puis ses prélèvements et dépôts sont appliqués dans l'ordre des gouttes, bornés pour ne pas creuser sous le point
  aval. Le départ de chaque goutte ne dépend que de la seed et de son numéro.
- **Routage.** Inondation prioritaire (Barnes) : ordre topologique, surface remplie et receveur en un passage. Le
  graphe est sans cycle par construction : l'eau ne remonte jamais.
- **Lacs.** Surcreusement d'un axe d'écoulement, en terrain peu pentu, là où il pleut assez : le terrain est abaissé
  (pas remplacé par une cuvette lisse), le fond adouci, et l'eau monte jusqu'au seuil aval resté en place. Le rivage
  suit donc les courbes de niveau de la vallée. Deux cuvettes en cascade sont deux lacs, chacun à son niveau. Une
  dépression démesurée est entaillée par une gorge au lieu de devenir un lac géant. Les emplacements sont tirés sur
  une maille fixe du monde : ils ne changent pas avec la résolution.
- **Rivières.** Tronçons extraits au-delà d'un débit seuil ; à chaque confluence le plus gros débit continue, les
  autres sont des affluents (ordre de Strahler). Largeur ∝ √débit. Le lit est forcé à descendre.
- **Climat.** L'humidité est transportée le long du vent dominant : elle se recharge sur la mer, se vide sur les
  versants gravis et l'air redescend sec.
- **Biomes.** Note d'aptitude par biome = climat × sol × terrain × voisinage × préférences de la région × poids de
  l'utilisateur ; le mieux noté l'emporte. Filtre majoritaire, absorption des fragments trop petits, puis
  élargissement des limites en zones de transition.

## 3. Configuration

`WorldConfig` (`Config/WorldConfig.cs`) décrit entièrement une génération : **même seed + même configuration =
même monde**, au bit près, quels que soient la machine et le nombre de threads. Tous les tirages du moteur dérivent
de `Seed` (un flux nommé par système : `Hash.Seed`, `Rng`) ; les calculs parallèles écrivent chacun leurs propres
cellules ou sont appliqués dans un ordre fixe. Elle se sérialise en JSON (`JsonMapper`).

| Section | Contenu |
|---|---|
| `map` | type de carte, taille, altitude maximale, profondeur de l'océan, niveau de la mer, part de terres, côtes |
| `relief` | intensité, montagnes, collines, rugosité, raideur, forme des sommets, vallées, falaises, plages |
| `erosion` | intensité générale ; fluviale, hydraulique, thermique, neige, glaciers, sable (activables une à une) ; ravinement, strates |
| `hydrology` | présence de l'eau ; rivières (activées ou non, quantité, largeur, profondeur, méandres, plaines alluviales) ; lacs (activés ou non, quantité, taille, profondeur) ; deltas |
| `climate` | température, précipitations, écart nord-sud, vent, ombre pluviométrique, océan |
| `biomes` | variété, forêts, transitions, taille minimale, `weights`, `custom` |
| `materials` | pente rocheuse, neige, mélange, couleur du couvert forestier, `amounts`, `custom` |
| `detail` | micro-relief |
| `output` | qualité (Low, Medium, Ultra), résolution, tuiles |
| `regions`, `noise`, `filters`, `modifiers`, `edits` | listes (§ 4 à 6) |

Chaque paramètre scalaire porte un attribut `[Param]` : nom, description, bornes, unité, niveau (simple ou avancé).
`ParamCatalog` en tire le catalogue utilisé par la fenêtre Unity, par le nœud de workflow et par les tests. La liste
complète, à jour, est dans `backend/resources/terrain-catalog.json`.

**Eau.** `hydrology.rivers = false` : aucun réseau de rivières n'est extrait ni creusé (les vallées de l'érosion
restent, à sec ; une rivière tracée à la main est conservée). `hydrology.lakes = false` : aucune cuvette n'est creusée
et aucune dépression n'est remplie d'eau.

**Couleurs.** Le terrain produit porte les couleurs de la vue « terrain final » : chaque matériau a sa texture, et
chaque biome boisé reçoit un matériau « couvert » (`canopy_<biome>`) à la teinte de son feuillage, réparti par
bouquets selon la densité d'arbres. `materials.canopy = 0` rend le sol nu des sous-bois (utile si de vrais arbres
sont plantés ensuite).

### Demande (`ConfigResolver.FromRequest`)

```json
{
  "profile": "mountain_island",
  "seed": 1337,
  "size": 6000, "maxElevation": 950, "quality": "ultra", "resolution": 2049, "rivers": true, "lakes": false,
  "relief": 1.0, "mountains": 1.0, "erosion": 0.5, "water": 0.5,
  "temperature": 12.5, "rainfall": 1.1, "biomeVariety": 0.5, "forests": 1.0,
  "tiles": 1, "tileResolution": 0,
  "config": {
    "relief.roughness": 0.8,
    "climate": { "windDirection": 90 },
    "biomes": { "weights": { "forest": 1.5, "moor": 0 } },
    "regions": [ { "name": "Pic", "kind": "Peak", "x": 0.3, "y": 0.7, "size": 0.1, "elevation": 1 } ]
  }
}
```

Tout est facultatif. Ordre d'application : profil → réglages simples → `config`. Dans `config`, une clé à point est un
paramètre du catalogue ; les autres clés fusionnent une section. Une liste fournie remplace celle du profil.
`"fullConfig": { … }` reprend une configuration complète telle quelle (reproduction exacte).

Les demandes de l'ancien générateur (`mode`, `biome`, `worldType`, `terrainSize`, `heightScale`, curseurs 0..1 du
« World Generator ») sont converties : `preset/mountain` → `mountain_range`, `preset/desert` → `desert`,
`world/Island` → `mountain_island`, `world/Archipelago` → `archipelago`, les autres → `temperate_world`.

### Profils

`mountain_island`, `tropical_island`, `archipelago`, `forest_valley`, `mountain_range`, `desert`, `alpine`,
`great_plain`, `temperate_world`, `canyonlands`, `arctic_coast` (`Config/Profiles.cs`). Un profil est une
configuration complète : type de carte, climat, régions, préférences de biomes, réglages d'eau et d'érosion.

## 4. Régions

```json
{ "name": "Massif central", "kind": "Massif", "placement": "center", "size": 0.19, "aspect": 0.82, "elevation": 1,
  "relief": 1, "softness": 0.5, "temperature": 0, "moisture": 1, "rivers": 1, "lakes": 1, "count": 1,
  "biomes": { "forest": 1.5 } }
```

- `kind` : `Massif`, `Range`, `Peak`, `Volcano` (reliefs) ; `Hills`, `Plain`, `Plateau`, `Basin`, `Wetland`,
  `Dunes`, `Canyons`, `Badlands`, `RockField` (terrains) ; `Valley`, `Crater` (formes en creux).
- `placement` : `auto`, `center`, `inland`, `coast`, `north`, `south`, `east`, `west`, `edge`, `near:Nom`,
  `around:Nom`. `x` et `y` (0..1) imposent la position.
- `size`, `aspect`, `angle` : demi-longueur en fraction de la carte, élancement, orientation en degrés.
- `elevation` : pour un relief, hauteur des sommets en fraction de l'altitude maximale ; sinon altitude de base en mètres.
- `temperature`, `moisture`, `rivers`, `lakes` : climat et hydrologie propres à la région.
- `biomes` : préférences (identifiant de biome ou de famille → multiplicateur).

## 5. Masques, filtres, modificateurs

**Masque** : pile de couches combinées dans l'ordre (`Masks/MaskEngine.cs`).

```json
{ "layers": [
  { "source": "altitude", "min": 200, "max": 600, "falloff": 50 },
  { "source": "noise", "op": "Multiply", "wavelength": 400 },
  { "source": "slope", "op": "Subtract", "min": 30, "max": 90, "falloff": 5 } ] }
```

Sources : `altitude`, `slope`, `curvature`, `oceanDistance`, `moisture`, `temperature`, `rainfall`,
`waterDistance`, `flow`, `erosion`, `deposit`, `snow`, `biome`, `region`, `noise`, `shape`, `painted`, `image`,
`constant`. Opérations : `Add`, `Subtract`, `Multiply`, `Max`, `Min`, `Replace`, avec `opacity` et `invert`.
Pour une mesure (altitude, pente…), `min`/`max`/`falloff` sélectionnent une plage ; pour les autres sources, ils
règlent les niveaux.

Une source n'existe qu'une fois son étape calculée : un masque d'humidité ne peut pas piloter le relief, puisque
l'humidité en découle. La couche vaut alors 0 et un diagnostic l'explique.

**Filtre** (`Masks/Filters.cs`) — `terrace`, `smooth`, `sharpen`, `flatten`, `raise`, `canyon`, `ridge`, `noise`,
`plateau`, `thermal` :

```json
{ "type": "terrace", "when": "erosion", "strength": 1, "params": { "steps": 6 }, "mask": { "layers": [ … ] } }
```

`when` : `relief` (avant l'érosion) ou `erosion` (après, avant l'hydrologie).

**Modificateur** — fait varier un système dans l'espace :

```json
{ "target": "biome:prairie", "amount": 3, "mask": { "layers": [ { "source": "altitude", "min": 0, "max": 120 } ] } }
```

Cibles : `height` (mètres), `erosion`, `rainfall`, `temperature`, `detail`, `vegetation`, `biome:<id>`,
`material:<id>`.

**Couche de bruit** (`noise`) : base (`Perlin`, `Simplex`, `OpenSimplex`, `Worley`, `WorleyEdge`), fractale
(`Fbm`, `Ridged`, `Billow`, `Eroded`), longueur d'onde et amplitude en mètres, octaves, déformation de domaine,
mode de fusion, masque facultatif.

## 6. Retouches manuelles

`edits` contient des coups de pinceau en mètres (`height`, `biomes`, `materials`, `masks`) et des rivières tracées
(`rivers`). Ils sont vectoriels : indépendants de la résolution, enregistrés avec la configuration, rejoués à chaque
régénération. Les sculptures s'appliquent après l'érosion et avant l'hydrologie : rivières, lacs, biomes et
matériaux s'adaptent au relief sculpté, sans recalculer le relief ni l'érosion.

Outils de sculpture : `raise`, `lower`, `smooth`, `flatten`, `mountain`, `valley`, `erode`.

## 7. Données produites

`World` (`Core/World.cs`), sur une grille N × N, index `y * N + x`, première ligne au sud, hauteurs en mètres,
niveau de la mer à 0 :

`Final` (relief), `Slope`, `Curvature`, `Temperature`, `Rainfall`, `Moisture`, `Snow`, `Ice`, `Flow`, `Receiver`,
`RiverMask`, `LakeDepth`, `WaterLevel`, `WaterDist`, `SeaDist`, `BiomeMap` + `BiomeWeights`, `FeatureMap` +
`FeatureWeights`, `Vegetation`, `Forest`, `MaterialWeights`, `ErosionMap`, `DepositMap`, `Rivers`, `Lakes`,
`Regions`, `Diagnostics`, `Stats`.

Biomes et caractéristiques locales sont distincts : un biome découle du climat (forêt, steppe…) ; une
caractéristique locale découle de la forme du terrain (plage, falaise, éboulis, berge…) et se superpose au biome.
Les matériaux sont un troisième système : le biome propose une palette, puis des règles physiques s'appliquent
(roche sur les pentes, sédiments dans les replats, boue au bord de l'eau, neige selon le climat).

**Vues** (`Views.Render`) : `final`, `relief` (géométrie seule, ombrée), `height`, `biomes`, `altitude`, `slope`, `moisture`, `temperature`,
`rainfall`, `erosion`, `hydrology`, `materials`, `regions`, `vegetation`, `features`, `snow`, `mask:<nom>`.

**Dans Unity**, un monde généré est enregistré dans `Assets/Generated/Terrains/<nom>/` :

| Fichier | Contenu |
|---|---|
| `<nom>_x_y.asset` | `TerrainData` de chaque tuile (hauteurs, splatmaps) |
| `Layer_<matériau>.terrainlayer`, `Tex_<matériau>.asset` | couches et textures générées |
| `Eau.mat`, `Eau_*.asset` | matériau et maillages de la mer, des lacs, des rivières |
| `Cartes/heightmap_<N>.raw` | heightmap 16 bits little-endian, plage dans `metadata.json` |
| `Cartes/biomes.png`, `caracteristiques.png` | indice dans le canal rouge (0 = aucun), légende dans `metadata.json` |
| `Cartes/vegetation.png`, `foret.png`, `humidite.png`, `pente.png`, `rivieres.png`, `lacs.png`, `neige.png` | masques 0..1 |
| `Cartes/materiau_<id>.png` | poids de chaque matériau |
| `metadata.json` | statistiques, diagnostics, régions, rivières (tracé, largeur, altitude), lacs, légendes |
| `config.json` | configuration complète, pour reproduire la génération |

La racine porte un composant `GeneratedWorld` (configuration, plage d'altitudes, dossier). Les tuiles partagent
exactement leurs bords (aucune fissure) et sont raccordées par `SetNeighbors`. Une tuile plus fine que la simulation
reçoit un détail supplémentaire, fonction des coordonnées du monde, donc continu d'une tuile à l'autre.

## 8. Nœuds de workflow

Définis dans `backend/terrain-tools.js` à partir de `backend/resources/terrain-catalog.json`.

`generate_terrain_aaa` — six réglages sur le bloc (`profile`, `seed`, `size`, `quality`, `relief`, `water`), seize
repliés, dont `resolution`, `rivers`, `lakes`, `config` (réglages avancés) et `maskImages`. Sorties : `terrainName`, `assetFolder`, `summary`,
`maps`, `stats`, `diagnostics`, `config`, `result`.

`preview_terrain_aaa` — mêmes réglages plus `view`. Sorties : `previewUrl` (image), `summary`, `stats`,
`diagnostics`, `config`, `result`. Ne crée rien dans la scène.

Après un changement du catalogue (paramètre, profil, biome, matériau, vue), régénérer la copie du backend :

```
cd unity-plugin/Tools~/terrain-engine
dotnet run -c Release -- catalog --out ../../../backend/resources/terrain-catalog.json
```

## 9. Étendre le moteur

| Ajouter | Comment |
|---|---|
| un biome | `BiomeLibrary.Register(new BiomeDef { … })`, ou `biomes.custom` dans la configuration |
| un matériau | `MaterialLibrary.Register(new MaterialDef { … })`, ou `materials.custom` |
| un filtre | `FilterLibrary.Register("nom", "description", (ctx, height, spec, mask) => { … })` |
| un profil | `Profiles.Register("id", "Nom", "Description", () => config)` |
| un paramètre | un champ public avec `[Param]` dans une section de `WorldConfig`, lu par une étape |
| une source de masque | un `case` dans `MaskEngine.EvaluateLayer` |
| une vue | un `case` dans `Views.Render` et une entrée dans `Views.Names` / `Views.Labels` |

Un nouveau paramètre apparaît de lui-même dans la fenêtre Unity et dans le catalogue. Le test « chaque paramètre
agit » échoue s'il ne modifie pas la génération.

## 10. Diagnostics

`world.Diagnostics` : relief trop raide pour la taille de la carte, biome favorisé mais absent (avec ses conditions),
biome unique, aucune rivière, masque utilisé trop tôt dans le pipeline, filtre ou région inconnus, hauteur invalide,
mémoire excessive, cellule de simulation trop grosse. `world.Stats` : part de terres, altitudes, pente moyenne,
couverture par biome et par matériau, rivières, lacs, neige, durée par étape.

## 11. Tests

```
cd unity-plugin/Tools~/terrain-engine
dotnet run -c Release -- test [--filter texte] [--out dossier-images]
```

Dix-huit tests, environ 1 070 vérifications, une minute et demie : les trois qualités à résolution égale (relief fin
croissant, même géographie, reproductibilité en Ultra) ; la résolution (mêmes formes principales, géométrie nouvelle
et non interpolée) ; les options d'eau (rivières et lacs désactivables, quantités, profondeurs, lacs dans leur
cuvette, lits creusés) ; l'annulation ; reproductibilité ; scénario de référence « île montagneuse
tempérée » (massif central, reliefs secondaires, collines, plaines, forêts, roche, plages réparties, falaises,
rivières nées en altitude, lacs en cuvette, transitions) ; diversité des graines et des profils ; effet réel de
chacun des 74 paramètres ; recalcul partiel ; tuiles sans fissure ; masques, filtres et modificateurs ; retouches
manuelles ; cohérence hydrologique ; extensibilité ; demandes et compatibilité ; exports ; performances.

`Tools~/terrain-selftest` vérifie dans un vrai Unity (mode batch) la création du terrain, des couches, des
splatmaps, de l'eau et des fichiers, ainsi que les commandes du hub. `Tools~/compile-check` vérifie la compilation
contre les versions de Unity installées. Côté backend : `backend/test/terrain-tools.test.js`.

## 12. Choix techniques

- **Processeur, multi-thread, sans GPU.** L'érosion fluviale et le routage sont des parcours de graphe ordonnés,
  mal adaptés au GPU ; les étapes par cellule (bruit, climat, biomes, matériaux) sont parallélisées par lignes.
  Aucune dépendance (Burst, Mathematics) n'est ajoutée au plugin.
- **Du grossier au fin.** L'érosion fluviale part de 513 et monte jusqu'au niveau que la qualité autorise ; ce qu'un
  niveau a creusé est reporté sur le suivant, qui garde son détail fin. Les tuiles peuvent être plus fines que la
  simulation.
- **Temps et mémoire** (8 threads, île de 6 km) : Low 513² ≈ 1 s, Medium 1025² ≈ 6 s, Ultra 2049² ≈ 25 s et environ
  1 Go ; une carte entièrement émergée de 14 km en Ultra 2049² ≈ 50 s. 4097² demande plusieurs gigaoctets.
- **Annulation.** `TerrainPipeline.Generate(config, inputs, progress, cancel)` : `World.Step` publie l'avancement à
  chaque passe et interrompt le calcul si l'arrêt est demandé ; les étapes interrompues sont recalculées ensuite.
- **Bruit limité par la grille.** Une octave dont la longueur d'onde passe sous 4 cellules n'est pas évaluée : elle
  ne donnerait qu'un moucheté. Un aperçu est donc une version adoucie du résultat final, pas une autre carte.
- **Génération en arrière-plan.** Dans l'éditeur, le moteur tourne dans un thread de travail ; seule la construction
  des objets Unity se fait sur le thread principal.
