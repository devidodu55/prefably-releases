using System;
using System.Collections.Generic;

namespace TerrainEngine
{
    public enum MapKind { Island, Archipelago, Peninsula, Coastal, Inland }
    /// <summary>
    /// Niveau de travail géomorphologique, indépendant de la résolution :
    ///   Low    : structure géographique (grandes formes, biomes, relief général), génération rapide ;
    ///   Medium : terrain détaillé (vallées fluviales, ravins, crêtes secondaires, bancs rocheux, érosion visible) ;
    ///   Ultra  : géomorphologie complète, calculée jusqu'à la résolution de la grille (ravines, gorges, strates,
    ///            escarpements, éboulis, micro-relief structuré).
    /// Les anciens noms « preview » et « final » sont lus comme Low et Ultra (<see cref="QualityNames"/>).
    /// </summary>
    public enum Quality { Low, Medium, Ultra }

    public static class QualityNames
    {
        /// <summary>Lit un nom de qualité, anciens noms compris. Renvoie false si le texte n'en est pas un.</summary>
        public static bool TryParse(string text, out Quality quality)
        {
            switch ((text ?? "").Trim().ToLowerInvariant())
            {
                case "low": case "preview": case "aperçu": case "apercu": case "basse": quality = Quality.Low; return true;
                case "medium": case "moyenne": case "intermédiaire": quality = Quality.Medium; return true;
                case "ultra": case "final": case "finale": case "high": case "haute": quality = Quality.Ultra; return true;
            }
            quality = Quality.Medium;
            return false;
        }
    }
    public enum ParamLevel { Simple, Advanced }

    /// <summary>
    /// Décrit un paramètre exposé à l'utilisateur. Le catalogue (<see cref="ParamCatalog"/>) est construit à partir de
    /// ces attributs : nom, description, bornes et unité ne sont donc déclarés qu'une seule fois, ici.
    /// </summary>
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class ParamAttribute : Attribute
    {
        public readonly string Label;
        public readonly string Help;
        public float Min = float.NaN;
        public float Max = float.NaN;
        public string Unit = "";
        public ParamLevel Level = ParamLevel.Advanced;

        public ParamAttribute(string label, string help)
        {
            Label = label;
            Help = help;
        }
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class SectionAttribute : Attribute
    {
        public readonly string Label;
        public SectionAttribute(string label) { Label = label; }
    }

    // ------------------------------------------------------------------------------------------------ Sections

    [Serializable]
    public class MapSettings
    {
        [Param("Type de carte", "Forme générale des terres : île, archipel, péninsule, côte ou région intérieure sans mer.")]
        public MapKind Kind = MapKind.Island;
        [Param("Taille de la carte", "Côté de la carte carrée.", Min = 500, Max = 32000, Unit = "m", Level = ParamLevel.Simple)]
        public float Size = 4000f;
        [Param("Altitude maximale", "Altitude du point culminant ; tout le relief est mis à l'échelle sur cette valeur.", Min = 20, Max = 4000, Unit = "m", Level = ParamLevel.Simple)]
        public float MaxElevation = 900f;
        [Param("Profondeur de l'océan", "Profondeur atteinte au large : c'est l'altitude minimale de la carte.", Min = 5, Max = 1000, Unit = "m")]
        public float OceanDepth = 120f;
        [Param("Niveau de la mer", "Décale le niveau de l'eau : une valeur positive noie les basses terres, une valeur négative les découvre.", Min = -100, Max = 100, Unit = "m")]
        public float SeaLevel = 0f;
        [Param("Part de terres", "Proportion de la carte occupée par la terre ferme (sans effet sur une carte intérieure).", Min = 0.1f, Max = 0.95f)]
        public float LandCoverage = 0.55f;
        [Param("Découpe des côtes", "0 : côtes régulières. 1 : côtes très découpées (baies, caps, criques).", Min = 0, Max = 1)]
        public float CoastComplexity = 0.5f;
        [Param("Côté de la mer", "Direction dans laquelle se trouve la mer pour une côte ou une péninsule (0 = nord, 90 = est).", Min = 0, Max = 360, Unit = "°")]
        public float SeaSide = 180f;
        [Param("Nombre d'îles", "Nombre d'îles principales d'un archipel.", Min = 2, Max = 16)]
        public int IslandCount = 6;
    }

    [Serializable]
    public class ReliefSettings
    {
        [Param("Intensité du relief", "Amplitude générale : 0 aplatit collines et vallonnements, 2 les exagère. L'altitude maximale reste fixée à part.", Min = 0, Max = 2, Level = ParamLevel.Simple)]
        public float Amplitude = 1f;
        [Param("Montagnes", "Étendue des massifs et chaînes prévus par le profil (0 : aucune montagne).", Min = 0, Max = 2, Level = ParamLevel.Simple)]
        public float MountainAmount = 1f;
        [Param("Altitude moyenne des terres", "Altitude des plaines et basses terres, loin des côtes.", Min = 0, Max = 800, Unit = "m")]
        public float MeanElevation = 35f;
        [Param("Échelle des grandes formes", "Taille des collines et des reliefs intermédiaires : 0,5 les rend deux fois plus serrés, 2 deux fois plus larges.", Min = 0.3f, Max = 3)]
        public float FeatureScale = 1f;
        [Param("Collines", "Hauteur des collines et vallonnements hors montagne.", Min = 0, Max = 2)]
        public float HillAmount = 1f;
        [Param("Rugosité", "Quantité de relief de moyenne échelle ajoutée aux grandes formes (0 : lisse, 1 : très accidenté).", Min = 0, Max = 1)]
        public float Roughness = 0.5f;
        [Param("Raideur des pentes", "0 : versants doux et arrondis. 1 : versants raides et arêtes marquées.", Min = 0, Max = 1)]
        public float Steepness = 0.5f;
        [Param("Largeur des montagnes", "Largeur de l'emprise des massifs au sol.", Min = 0.4f, Max = 2.5f)]
        public float MountainSize = 1f;
        [Param("Forme des sommets", "0 : sommets arrondis en dôme. 1 : pics et arêtes aigus.", Min = 0, Max = 1)]
        public float PeakSharpness = 0.55f;
        [Param("Profondeur des vallées", "Encaissement des vallées entre les crêtes des massifs.", Min = 0, Max = 1)]
        public float ValleyDepth = 0.5f;
        [Param("Déformation organique", "Tord les formes pour casser les alignements du bruit (0 : désactivé).", Min = 0, Max = 1)]
        public float Warp = 0.5f;
        [Param("Part de côtes à falaises", "Proportion du littoral formée de falaises ; le reste est en plages et côtes basses.", Min = 0, Max = 1)]
        public float CliffCoast = 0.35f;
        [Param("Hauteur des falaises côtières", "Hauteur typique des falaises du littoral.", Min = 2, Max = 150, Unit = "m")]
        public float CliffHeight = 28f;
        [Param("Largeur des plages", "Largeur des plages sur les côtes basses.", Min = 5, Max = 400, Unit = "m")]
        public float BeachWidth = 55f;
        [Param("Largeur du plateau continental", "Largeur de la zone peu profonde qui borde les côtes avant le tombant.", Min = 20, Max = 4000, Unit = "m")]
        public float ShelfWidth = 380f;
    }

    public enum BlendOp { Add, Subtract, Multiply, Max, Min, Replace }

    /// <summary>Couche de bruit définie par l'utilisateur, ajoutée par-dessus le relief des régions.</summary>
    [Serializable]
    public class NoiseLayer
    {
        public string Name = "Couche";
        public bool Enabled = true;
        public NoiseBasis Basis = NoiseBasis.Perlin;
        public FractalKind Fractal = FractalKind.Fbm;
        public float Wavelength = 600f;   // m : taille de la plus grande forme
        public float Amplitude = 30f;     // m
        public int Octaves = 5;
        public float Lacunarity = 2f;
        public float Gain = 0.5f;
        public float Sharpness = 1.5f;    // crêtes (Ridged) ou amortissement (Eroded)
        public float Warp = 0f;           // m : déformation de domaine propre à la couche
        public BlendOp Blend = BlendOp.Add;
        public int SeedOffset = 0;
        public bool LandOnly = true;
        public MaskStack Mask = null;     // facultatif : limite la couche à une zone
    }

    [Serializable]
    public class ErosionSettings
    {
        [Param("Intensité de l'érosion", "Réglage général : 0 désactive toutes les érosions, 1 donne un relief très travaillé.", Min = 0, Max = 1, Level = ParamLevel.Simple)]
        public float Strength = 0.5f;

        [Param("Érosion fluviale", "Creuse les réseaux de vallées par les cours d'eau (loi de puissance du courant).")]
        public bool Fluvial = true;
        [Param("Force de l'érosion fluviale", "Vitesse d'incision des vallées.", Min = 0, Max = 2)]
        public float FluvialStrength = 1f;
        [Param("Dépôts alluviaux", "Part des creux comblée par les sédiments à chaque passe : forme les fonds de vallée plats.", Min = 0, Max = 1)]
        public float Sediment = 0.5f;

        [Param("Érosion hydraulique", "Simule le ruissellement de gouttes de pluie : rigoles, ravines et cônes de dépôt.")]
        public bool Hydraulic = true;
        [Param("Densité de pluie", "Nombre de gouttes simulées par cellule (multiplié par le niveau de qualité).", Min = 0.05f, Max = 3)]
        public float Rain = 1f;
        [Param("Capacité de transport", "Quantité de sédiments qu'une goutte peut porter : plus elle est haute, plus les ravines sont profondes.", Min = 0.5f, Max = 12)]
        public float Capacity = 4f;
        [Param("Vitesse de dépôt", "Rapidité avec laquelle une goutte surchargée dépose ses sédiments.", Min = 0.02f, Max = 1)]
        public float Deposition = 0.3f;
        [Param("Évaporation", "Vitesse d'évaporation des gouttes : une valeur haute donne des ravines courtes.", Min = 0.001f, Max = 0.1f)]
        public float Evaporation = 0.02f;

        [Param("Érosion thermique", "Fait s'ébouler les pentes plus raides que l'angle de talus et forme des éboulis.")]
        public bool Thermal = true;
        [Param("Angle de talus", "Pente maximale stable des matériaux meubles.", Min = 20, Max = 60, Unit = "°")]
        public float TalusAngle = 38f;
        [Param("Force de l'érosion thermique", "Part de la matière instable déplacée à chaque passe.", Min = 0, Max = 1)]
        public float ThermalStrength = 0.5f;

        [Param("Accumulation de neige", "Dépose la neige selon le froid et les précipitations, puis la fait glisser des pentes raides.")]
        public bool Snow = true;
        [Param("Glaciers", "Forme des langues de glace dans les hautes vallées froides et arrondit leur fond en auge.")]
        public bool Glaciers = true;
        [Param("Sable et dunes", "Ramène les dunes à l'angle de repos du sable (face sous le vent à 33°).")]
        public bool Sand = true;

        [Param("Ravinement", "Incision des petits bassins versants : ravines, ravins et crêtes secondaires sur les versants (qualités Intermédiaire et Ultra).", Min = 0, Max = 2)]
        public float Gullies = 1f;
        [Param("Strates rocheuses", "Couches de roche dure et tendre, légèrement inclinées : elles forment bancs, corniches, escarpements et terrasses là où l'érosion les met à nu (qualités Intermédiaire et Ultra).", Min = 0, Max = 2)]
        public float Strata = 1f;
    }

    [Serializable]
    public class HydrologySettings
    {
        [Param("Présence de l'eau", "Réglage général des rivières et des lacs (0 : carte sans eau douce).", Min = 0, Max = 1, Level = ParamLevel.Simple)]
        public float WaterAmount = 0.5f;
        [Param("Rivières", "Active le réseau de rivières. Désactivé : aucun cours d'eau n'est généré (les vallées restent, à sec).", Level = ParamLevel.Simple)]
        public bool Rivers = true;
        [Param("Quantité de rivières", "Part du réseau d'écoulement visible sous forme de rivières : 0 ne garde que les fleuves, 1 fait apparaître jusqu'aux ruisseaux.", Min = 0, Max = 1, Level = ParamLevel.Simple)]
        public float RiverDensity = 0.5f;
        [Param("Largeur des rivières", "Multiplicateur de la largeur calculée à partir du débit.", Min = 0.3f, Max = 4)]
        public float RiverWidth = 1f;
        [Param("Profondeur des rivières", "Multiplicateur de la profondeur du lit creusé dans le relief.", Min = 0.2f, Max = 4)]
        public float RiverDepth = 1f;
        [Param("Méandres", "Sinuosité des rivières sur les terrains peu pentus.", Min = 0, Max = 1)]
        public float Meander = 0.5f;
        [Param("Plaines alluviales", "Aplanissement du fond de vallée autour des grandes rivières.", Min = 0, Max = 1)]
        public float Floodplain = 0.5f;
        [Param("Lacs", "Active les lacs. Désactivé : aucune cuvette n'est creusée ni remplie d'eau.", Level = ParamLevel.Simple)]
        public bool Lakes = true;
        [Param("Quantité de lacs", "Nombre de lacs creusés dans les vallées et les dépressions.", Min = 0, Max = 1, Level = ParamLevel.Simple)]
        public float LakeAmount = 0.5f;
        [Param("Taille des lacs", "Multiplicateur de la taille des cuvettes lacustres.", Min = 0.3f, Max = 3)]
        public float LakeSize = 1f;
        [Param("Profondeur des lacs", "Multiplicateur de la profondeur des cuvettes lacustres.", Min = 0.3f, Max = 3)]
        public float LakeDepth = 1f;
        [Param("Deltas", "Forme un éventail de sédiments et des bras multiples à l'embouchure des grands fleuves.")]
        public bool Deltas = true;
    }

    [Serializable]
    public class ClimateSettings
    {
        [Param("Température", "Température moyenne au niveau de la mer, au centre de la carte.", Min = -25, Max = 35, Unit = "°C", Level = ParamLevel.Simple)]
        public float Temperature = 12f;
        [Param("Précipitations", "Multiplicateur des pluies : 0,3 pour un climat aride, 2 pour un climat très humide.", Min = 0.05f, Max = 3, Level = ParamLevel.Simple)]
        public float Rainfall = 1f;
        [Param("Écart nord-sud", "Différence de température entre le sud et le nord de la carte (positif : nord plus froid).", Min = -30, Max = 30, Unit = "°C")]
        public float LatitudeGradient = 3f;
        [Param("Refroidissement en altitude", "Baisse de température par 1000 m de dénivelé.", Min = 0, Max = 12, Unit = "°C/km")]
        public float LapseRate = 6.5f;
        [Param("Direction du vent", "Direction d'où vient le vent dominant (0 = nord, 90 = est, 270 = ouest).", Min = 0, Max = 360, Unit = "°")]
        public float WindDirection = 270f;
        [Param("Ombre pluviométrique", "Assèchement du versant sous le vent des reliefs (0 : pluies uniformes).", Min = 0, Max = 1)]
        public float RainShadow = 0.6f;
        [Param("Influence de l'océan", "Adoucissement des températures et apport d'humidité près des côtes.", Min = 0, Max = 1)]
        public float OceanInfluence = 0.5f;
        [Param("Variabilité locale", "Irrégularité du climat à l'échelle des régions.", Min = 0, Max = 1)]
        public float Variation = 0.35f;
    }

    /// <summary>Biome ajouté ou redéfini par l'utilisateur : mêmes champs que la bibliothèque intégrée.</summary>
    [Serializable]
    public class BiomeSettings
    {
        [Param("Variété des biomes", "0 : quelques grands biomes dominants. 1 : mosaïque riche où les biomes secondaires trouvent leur place.", Min = 0, Max = 1, Level = ParamLevel.Simple)]
        public float Variety = 0.5f;
        [Param("Forêts", "Favorise (au-dessus de 1) ou raréfie (en dessous) tous les biomes forestiers.", Min = 0, Max = 3, Level = ParamLevel.Simple)]
        public float ForestAmount = 1f;
        [Param("Largeur des transitions", "Largeur de la zone où deux biomes voisins se mélangent.", Min = 0, Max = 600, Unit = "m")]
        public float TransitionWidth = 90f;
        [Param("Irrégularité des limites", "Découpe organique des frontières entre biomes (0 : limites lisses).", Min = 0, Max = 1)]
        public float EdgeNoise = 0.5f;
        [Param("Taille minimale d'une zone", "Les fragments de biome plus petits que cette surface sont absorbés par leurs voisins.", Min = 0, Max = 50, Unit = "ha")]
        public float MinPatch = 1.5f;
        [Param("Densité de végétation", "Multiplicateur de la carte de densité de végétation fournie aux outils de dispersion.", Min = 0, Max = 2)]
        public float VegetationDensity = 1f;

        /// <summary>Poids par biome (identifiant → multiplicateur). 0 interdit le biome, 2 le favorise fortement.</summary>
        public Dictionary<string, float> Weights = new Dictionary<string, float>();
        /// <summary>Biomes personnalisés (ajout ou remplacement d'un biome de la bibliothèque).</summary>
        public List<BiomeDef> Custom = new List<BiomeDef>();
    }

    [Serializable]
    public class MaterialSettings
    {
        [Param("Pente rocheuse", "Pente à partir de laquelle la roche affleure à la place du sol.", Min = 15, Max = 70, Unit = "°")]
        public float RockSlope = 36f;
        [Param("Neige", "Étendue de la couverture neigeuse (0 : aucune neige).", Min = 0, Max = 2)]
        public float SnowAmount = 1f;
        [Param("Mélange des matériaux", "Irrégularité des limites entre matériaux (taches, langues, mouchetures).", Min = 0, Max = 1)]
        public float Breakup = 0.5f;
        [Param("Largeur des transitions", "Douceur du passage d'un matériau à l'autre.", Min = 0.2f, Max = 3)]
        public float Softness = 1f;
        [Param("Humidité des berges", "Étendue de la boue et des sols humides au bord de l'eau.", Min = 0, Max = 2)]
        public float Wetness = 1f;
        [Param("Couleur du couvert forestier", "Teinte les forêts de la couleur de leur feuillage, vue du ciel (un matériau « couvert » par biome boisé). 0 : le sol nu des sous-bois, à utiliser si tu plantes de vrais arbres.", Min = 0, Max = 1)]
        public float Canopy = 1f;

        /// <summary>Quantité par matériau (identifiant → multiplicateur de couverture). 0 retire le matériau.</summary>
        public Dictionary<string, float> Amounts = new Dictionary<string, float>();
        /// <summary>Matériaux personnalisés (ajout ou remplacement).</summary>
        public List<MaterialDef> Custom = new List<MaterialDef>();
    }

    [Serializable]
    public class DetailSettings
    {
        [Param("Détails de surface", "Amplitude des petites formes du terrain : bancs et fractures de la roche, affleurements, rigoles, bosses du sol.", Min = 0, Max = 2, Level = ParamLevel.Simple)]
        public float Amount = 1f;
        [Param("Taille des détails", "Longueur d'onde des plus grandes irrégularités de surface.", Min = 2, Max = 80, Unit = "m")]
        public float Wavelength = 18f;
        [Param("Détail des roches", "Accentue les strates et fractures sur les pentes rocheuses.", Min = 0, Max = 2)]
        public float RockDetail = 1f;
    }

    [Serializable]
    public class OutputSettings
    {
        [Param("Qualité de génération", "Low : structure géographique, génération rapide. Medium : terrain détaillé (vallées fluviales, ravins, crêtes secondaires, bancs rocheux). Ultra : géomorphologie complète, travaillée jusqu'à la plus petite échelle que la résolution peut représenter.", Level = ParamLevel.Simple)]
        public Quality Quality = Quality.Medium;
        [Param("Résolution", "Nombre de points par côté de la grille du terrain (257, 513, 1025, 2049 ou 4097) : elle fixe la taille du plus petit détail représentable. 0 : choisie automatiquement selon la qualité et la taille de la carte.", Min = 0, Max = 4097, Level = ParamLevel.Simple)]
        public int Resolution = 0;
        [Param("Tuiles par côté", "Découpe le terrain en N × N tuiles Unity raccordées sans fissure (1 : terrain unique).", Min = 1, Max = 8)]
        public int Tiles = 1;
        [Param("Résolution d'une tuile", "Résolution de la heightmap de chaque tuile Unity (0 : identique à la simulation).", Min = 0, Max = 4097)]
        public int TileResolution = 0;
    }

    // ------------------------------------------------------------------------------------------------ Régions

    public enum RegionKind
    {
        Massif, Range, Peak, Hills, Plain, Plateau, Basin, Valley, Dunes, Canyons, Badlands, Wetland, Crater, Volcano, RockField
    }

    /// <summary>
    /// Grande région géographique. Position et taille sont exprimées en fraction de la carte (0..1), de sorte qu'un
    /// profil reste valable quelle que soit la taille choisie. <see cref="Placement"/> laisse le moteur choisir
    /// l'emplacement quand <see cref="X"/>/<see cref="Y"/> ne sont pas imposés.
    /// </summary>
    [Serializable]
    public class RegionSpec
    {
        public string Name = "";
        public RegionKind Kind = RegionKind.Hills;
        /// <summary>auto | center | north | south | east | west | coast | inland | edge, ou « near:Nom » / « around:Nom ».</summary>
        public string Placement = "auto";
        public float X = -1f;          // 0..1, -1 = choisi par le moteur
        public float Y = -1f;
        public float Size = 0.25f;     // demi-longueur, en fraction de la carte
        public float Aspect = 1f;      // largeur / longueur (1 = rond, 0.3 = allongé)
        public float Angle = -1f;      // degrés, -1 = aléatoire
        public float Elevation = 0f;   // m : altitude de base (plaine, plateau) ou hauteur des sommets en fraction de l'altitude maximale (≤ 1) pour les reliefs
        public float Relief = 1f;      // multiplicateur du relief propre à la région
        public float Softness = 0.5f;  // largeur de la zone de transition avec les voisines
        public float Temperature = 0f; // °C ajoutés au climat local
        public float Moisture = 1f;    // multiplicateur des précipitations locales
        public float Rivers = 1f;      // multiplicateur du débit (rivières plus ou moins nombreuses)
        public float Lakes = 1f;       // multiplicateur de la probabilité de lac
        public int Count = 1;          // nombre d'exemplaires (ex. plusieurs sommets isolés)
        /// <summary>Préférences de biomes dans la région (identifiant ou famille → multiplicateur).</summary>
        public Dictionary<string, float> Biomes = new Dictionary<string, float>();
    }

    // ------------------------------------------------------------------------------------------------ Masques, filtres, modificateurs

    [Serializable]
    public class MaskLayer
    {
        /// <summary>altitude | slope | curvature | moisture | temperature | rainfall | oceanDistance | waterDistance | flow |
        /// erosion | deposit | biome | region | noise | shape | painted | image | constant.</summary>
        public string Source = "noise";
        public BlendOp Op = BlendOp.Multiply;
        public float Opacity = 1f;
        public bool Invert = false;
        public float Min = 0f;        // borne basse de la plage sélectionnée (unité de la source)
        public float Max = 1f;        // borne haute
        public float Falloff = 0f;    // largeur de l'adoucissement aux bornes (unité de la source)
        public string Name = "";      // biome, région, masque peint ou image selon la source
        // Bruit
        public NoiseBasis Basis = NoiseBasis.Perlin;
        public FractalKind Fractal = FractalKind.Fbm;
        public float Wavelength = 400f;
        public int Octaves = 4;
        public int SeedOffset = 0;
        // Forme géométrique (fractions de la carte)
        public string Shape = "circle"; // circle | rect | gradient
        public float X = 0.5f, Y = 0.5f, Width = 0.25f, Height = 0.25f, Angle = 0f, Feather = 0.1f;
    }

    /// <summary>Pile de couches combinées dans l'ordre. La première couche part d'un masque plein (1).</summary>
    [Serializable]
    public class MaskStack
    {
        public List<MaskLayer> Layers = new List<MaskLayer>();
    }

    /// <summary>Filtre procédural appliqué à la hauteur, sur toute la carte ou dans la zone d'un masque.</summary>
    [Serializable]
    public class FilterSpec
    {
        /// <summary>terrace | smooth | sharpen | flatten | raise | canyon | ridge | noise | plateau | thermal.</summary>
        public string Type = "terrace";
        public bool Enabled = true;
        public float Strength = 1f;
        /// <summary>relief : avant l'érosion. erosion : après l'érosion, avant l'hydrologie.</summary>
        public string When = "erosion";
        public Dictionary<string, float> Params = new Dictionary<string, float>();
        public MaskStack Mask = null;
    }

    /// <summary>Fait varier un système dans l'espace à l'aide d'un masque.</summary>
    [Serializable]
    public class Modifier
    {
        /// <summary>height | erosion | rainfall | temperature | detail | vegetation | biome:&lt;id&gt; | material:&lt;id&gt;.</summary>
        public string Target = "height";
        public float Amount = 1f;
        public MaskStack Mask = new MaskStack();
    }

    // ------------------------------------------------------------------------------------------------ Modifications manuelles

    [Serializable]
    public class Stroke
    {
        /// <summary>raise | lower | smooth | flatten | mountain | valley | erode (hauteur) ; ou identifiant de biome / matériau / masque.</summary>
        public string Tool = "raise";
        public float X, Y;            // mètres
        public float Radius = 100f;   // mètres
        public float Strength = 1f;   // mètres pour la hauteur, 0..1 pour la peinture
        public float Hardness = 0.5f;
        public bool Erase = false;    // peinture : retire au lieu d'ajouter
    }

    [Serializable]
    public class ManualRiver
    {
        public string Name = "";
        public float Width = 12f;                        // m
        public List<float> Points = new List<float>();   // x0, y0, x1, y1… en mètres, de l'amont vers l'aval
    }

    /// <summary>
    /// Modifications manuelles, enregistrées sous forme vectorielle (coups de pinceau en mètres) : elles sont indépendantes
    /// de la résolution, se rejouent à chaque régénération et tiennent dans le JSON de configuration.
    /// </summary>
    [Serializable]
    public class EditData
    {
        public List<Stroke> Height = new List<Stroke>();
        public List<Stroke> Biomes = new List<Stroke>();
        public List<Stroke> Materials = new List<Stroke>();
        public List<Stroke> Masks = new List<Stroke>();   // Tool = nom du masque peint
        public List<ManualRiver> Rivers = new List<ManualRiver>();
    }

    // ------------------------------------------------------------------------------------------------ Configuration complète

    /// <summary>Configuration complète et reproductible d'une génération : même graine + même configuration = même monde.</summary>
    [Serializable]
    public class WorldConfig
    {
        public string Profile = "mountain_island";
        public int Seed = 1337;

        [Section("Carte")] public MapSettings Map = new MapSettings();
        [Section("Relief")] public ReliefSettings Relief = new ReliefSettings();
        [Section("Érosion")] public ErosionSettings Erosion = new ErosionSettings();
        [Section("Hydrologie")] public HydrologySettings Hydrology = new HydrologySettings();
        [Section("Climat")] public ClimateSettings Climate = new ClimateSettings();
        [Section("Biomes")] public BiomeSettings Biomes = new BiomeSettings();
        [Section("Matériaux")] public MaterialSettings Materials = new MaterialSettings();
        [Section("Détails")] public DetailSettings Detail = new DetailSettings();
        [Section("Sortie")] public OutputSettings Output = new OutputSettings();

        public List<RegionSpec> Regions = new List<RegionSpec>();
        public List<NoiseLayer> Noise = new List<NoiseLayer>();
        public List<FilterSpec> Filters = new List<FilterSpec>();
        public List<Modifier> Modifiers = new List<Modifier>();
        public EditData Edits = new EditData();

        public const int MaxResolution = 4097;

        /// <summary>Résolutions proposées à l'utilisateur (0 = automatique).</summary>
        public static readonly int[] ResolutionChoices = { 0, 257, 513, 1025, 2049, 4097 };

        /// <summary>
        /// Résolution choisie quand l'utilisateur laisse « automatique » : la plus petite grille dont la cellule atteint
        /// la finesse visée par la qualité (10 m, 4 m ou 1,5 m), bornée pour rester rapide (513, 1025 ou 2049).
        /// </summary>
        public static int AutoResolution(Quality quality, float mapSize)
        {
            float target = quality == Quality.Low ? 10f : quality == Quality.Medium ? 4f : 1.5f;
            int cap = quality == Quality.Low ? 513 : quality == Quality.Medium ? 1025 : 2049;
            int p = 257;
            while (p < cap && mapSize / (p - 1) > target) p = (p - 1) * 2 + 1;
            return p;
        }

        public int SimResolution()
        {
            int r = Output.Resolution;
            if (r <= 0) return AutoResolution(Output.Quality, Map.Size);
            // Résolution de la forme 2^n + 1, comme l'attend Unity.
            int p = 33;
            while (p < r && p < MaxResolution) p = (p - 1) * 2 + 1;
            return p;
        }

        public float CellSize() { return Map.Size / (SimResolution() - 1); }
    }
}
