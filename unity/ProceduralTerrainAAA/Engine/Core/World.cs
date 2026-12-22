using System;
using System.Collections.Generic;

namespace TerrainEngine
{
    /// <summary>Région géographique résolue : la spécification du profil, plus une position et une forme concrètes en mètres.</summary>
    public sealed class Region
    {
        public RegionSpec Spec;
        public string Name;
        public RegionKind Kind;
        public float X, Y;            // centre, en mètres
        public float Rx, Ry;          // demi-axes, en mètres (Rx le long de l'axe principal)
        public float Cos, Sin;        // orientation de l'axe principal
        public float Height;          // hauteur des sommets (m) pour les reliefs, altitude de base (m) pour les autres
        public List<float[]> Spines = new List<float[]>();   // polylignes [x0,y0,x1,y1…] : lignes de crête (chaînes, contreforts)
        public List<float> SpineHeight = new List<float>();  // hauteur relative de chaque ligne de crête
        public List<float> SpineWidth = new List<float>();   // demi-largeur de chaque ligne de crête (m)
        public int Seed;

        public bool IsMountain { get { return Kind == RegionKind.Massif || Kind == RegionKind.Range || Kind == RegionKind.Peak || Kind == RegionKind.Volcano; } }

        /// <summary>Distance normalisée au cœur de la région : 0 au centre (ou sur la crête), 1 à la limite de l'emprise.</summary>
        public float NormDist(float px, float py)
        {
            float dx = px - X, dy = py - Y;
            float qx = dx * Cos + dy * Sin, qy = -dx * Sin + dy * Cos;
            float u = qx / Rx, v = qy / Ry;
            float d = (float)Math.Sqrt(u * u + v * v);
            // Contour lobé : une région n'est jamais une ellipse parfaite.
            float a = (float)Math.Atan2(v, u), p = (Seed & 1023) * 0.0061f;
            float lobes = 0.15f * (float)Math.Sin(3f * a + p) + 0.1f * (float)Math.Sin(5f * a + p * 2.7f) + 0.06f * (float)Math.Sin(8f * a + p * 4.1f);
            return d * (1f + lobes * MathU.Clamp01(d * 1.6f));
        }

        /// <summary>Influence 0..1 de la région en un point (1 au cœur, transition douce vers 0 au-delà de l'emprise).</summary>
        public float Influence(float px, float py)
        {
            float soft = MathU.Clamp(Spec.Softness, 0.05f, 1f);
            if (Spines.Count > 0)
            {
                float best = 0f;
                for (int s = 0; s < Spines.Count; s++)
                {
                    float t;
                    float d = SpineDistance(Spines[s], px, py, out t) / (SpineWidth[s] * 1.7f);
                    float inf = 1f - MathU.Smooth(1f - soft, 1f + soft * 0.6f, d);
                    if (inf > best) best = inf;
                }
                return best;
            }
            return 1f - MathU.Smooth(1f - soft, 1f + soft * 0.6f, NormDist(px, py));
        }

        public static float SpineDistance(float[] pts, float px, float py, out float along)
        {
            float best = float.MaxValue;
            along = 0f;
            int segs = pts.Length / 2 - 1;
            for (int i = 0; i < segs; i++)
            {
                float t;
                float d = MathU.SegmentDistance(px, py, pts[i * 2], pts[i * 2 + 1], pts[i * 2 + 2], pts[i * 2 + 3], out t);
                if (d < best)
                {
                    best = d;
                    along = (i + t) / segs;
                }
            }
            return best;
        }
    }

    public sealed class River
    {
        public int Id;
        public bool Manual;
        public float[] Points;      // x0, y0, x1, y1… en mètres, de l'amont vers l'aval
        public float[] Bed;         // altitude du lit en chaque point (m)
        public float[] Surface;     // altitude de la surface de l'eau en chaque point (m)
        public float[] Width;       // largeur en chaque point (m)
        public float Discharge;     // débit relatif à l'embouchure (fraction du débit de référence de la carte)
        public float Length;        // m
        public int Order;           // 1 = ruisseau de tête, croît aux confluences
        public string Mouth;        // ocean | lake | river | edge
        public float SourceElevation;
    }

    public sealed class Lake
    {
        public int Id;
        public float X, Y;          // centre (m)
        public float Level;         // altitude de la surface (m)
        public float Area;          // m²
        public float MaxDepth;      // m
        public float Volume;        // m³
        public float OutletX, OutletY;
        public bool HasOutlet;
    }

    public enum Severity { Info, Warning, Error }

    public sealed class Diagnostic
    {
        public Severity Level;
        public int Stage;     // étape qui l'a émis : il est effacé quand cette étape est recalculée
        public string Code;
        public string Message;
        public override string ToString() { return "[" + Level + "] " + Code + " : " + Message; }
    }

    /// <summary>
    /// Toutes les données produites par une génération. Chaque étape du pipeline écrit ses propres champs et ne modifie
    /// jamais ceux des étapes précédentes : c'est ce qui permet de ne recalculer que ce qui a changé.
    /// </summary>
    public sealed class World
    {
        public WorldConfig Config;
        public int N;                 // résolution de simulation (grille N × N)
        public float Cell;            // taille d'une cellule (m)
        public float Size;            // côté de la carte (m)

        // --- Étape « Régions »
        public List<Region> Regions = new List<Region>();
        public Field[] Influence;     // influence 0..1 de chaque région (basse résolution)
        public Field CoastDist;       // distance signée à la côte (m) : positive à terre, négative en mer
        public Field Cliffness;       // 0 : côte basse (plage), 1 : côte à falaises
        public bool HasSea;

        // --- Étape « Relief »
        public Field Relief0;         // relief brut (m, 0 = niveau de la mer)
        public Field MountainEnv;     // 0..1 : emprise des massifs (sert aux falaises, à la roche dure, aux biomes)
        public bool[] Ocean;          // cellules de mer (sous le niveau 0 et reliées au bord de la carte)
        public Field SeaDist;         // distance signée au rivage réel (m) : positive à terre, négative en mer

        // --- Étape « Érosion »
        public Field Relief1;         // relief érodé, filtré et sculpté
        public Field ErosionMap;      // matière enlevée (m)
        public Field DepositMap;      // matière déposée (m)
        public Geology Geology;       // dureté de la roche et strates (sert aussi au détail des pentes rocheuses)

        // --- Étape « Climat »
        public Field Temperature;     // °C
        public Field Rainfall;        // mm/an
        public Field Snow;            // 0..1
        public Field Ice;             // 0..1 (glaciers)
        public Field Relief2;         // relief après modelé glaciaire

        // --- Étape « Hydrologie »
        public Field Height;          // relief avec lits de rivières et cuvettes de lacs
        public Field Flow;            // débit relatif (fraction du débit de référence)
        public int[] Receiver;        // cellule aval de chaque cellule (-1 : exutoire)
        public Field RiverMask;       // 0..1 : emprise des cours d'eau
        public Field LakeDepth;       // profondeur des lacs (m), 0 hors lac
        public int[] LakeId;          // identifiant du lac de chaque cellule, -1 hors lac
        public Field WaterLevel;      // altitude de la surface de l'eau douce là où il y en a (m)
        public Field WaterDist;       // distance à l'eau douce la plus proche (m)
        public Field DeltaMask;       // 0..1 : deltas et estuaires
        public bool[] Sea;            // mer effective après l'hydrologie (les bancs des deltas sont devenus des terres)
        public List<River> Rivers = new List<River>();
        public List<Lake> Lakes = new List<Lake>();

        // --- Étape « Biomes »
        public Field Slope;           // degrés
        public Field Curvature;       // > 0 convexe, < 0 concave
        public Field Moisture;        // humidité du sol 0..1
        public List<BiomeDef> BiomeTable = new List<BiomeDef>();   // biomes zonaux, dans l'ordre des identifiants de BiomeMap
        public byte[] BiomeMap;       // indice dans BiomeTable
        public Field[] BiomeWeights;  // poids 0..1 par biome (null si le biome est absent), transitions comprises
        public List<BiomeDef> FeatureTable = new List<BiomeDef>(); // caractéristiques locales (plage, falaise…) ; l'indice 0 signifie « aucune »
        public byte[] FeatureMap;     // indice + 1 dans FeatureTable, 0 = aucune
        public Field[] FeatureWeights;
        public Field Vegetation;      // densité de végétation 0..1
        public Field Forest;          // densité d'arbres 0..1

        // --- Étape « Détail »
        public Field Final;           // relief final (m)
        public Field DetailAmp;       // amplitude du micro-relief (m), pour le suréchantillonnage des tuiles

        // --- Étape « Matériaux »
        public List<MaterialDef> MaterialTable = new List<MaterialDef>();
        public Field[] MaterialWeights; // poids 0..1 par matériau (somme = 1 par cellule)

        // --- Entrées externes et suivi
        public Dictionary<string, Field> Inputs = new Dictionary<string, Field>(); // masques importés (images), par nom
        public Dictionary<string, Field> PaintedMasks = new Dictionary<string, Field>();
        public List<Diagnostic> Diagnostics = new List<Diagnostic>();
        public Dictionary<string, double> Timings = new Dictionary<string, double>();
        public Dictionary<string, object> Stats = new Dictionary<string, object>();

        public float MaxElevation { get { return Config.Map.MaxElevation; } }

        public int CurrentStage;

        /// <summary>Renseigné par le pipeline : reçoit l'avancement à l'intérieur de l'étape en cours (détail, fraction 0..1).</summary>
        public Action<string, float> StageProgress;
        /// <summary>Renseigné par le pipeline : renvoie true quand l'utilisateur a demandé l'arrêt de la génération.</summary>
        public Func<bool> CancelRequested;

        /// <summary>
        /// À appeler entre deux passes d'un calcul long : publie l'avancement et interrompt la génération si l'arrêt a
        /// été demandé. Une étape n'écrit ses résultats dans le monde qu'à la fin : l'interrompre ne laisse rien d'incohérent.
        /// </summary>
        public void Step(string detail, float fraction)
        {
            if (CancelRequested != null && CancelRequested()) throw new OperationCanceledException("Génération annulée.");
            if (StageProgress != null) StageProgress(detail, fraction);
        }

        /// <summary>Signale un problème. Un même code n'est signalé qu'une fois.</summary>
        public void Report(Severity level, string code, string message)
        {
            lock (Diagnostics)
            {
                foreach (Diagnostic d in Diagnostics) if (d.Code == code) return;
                Diagnostics.Add(new Diagnostic { Level = level, Stage = CurrentStage, Code = code, Message = message });
            }
        }

        public int RegionIndex(string name)
        {
            for (int i = 0; i < Regions.Count; i++)
                if (string.Equals(Regions[i].Name, name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        /// <summary>Influence d'une région en une cellule de la grille de simulation.</summary>
        public float RegionInfluence(int region, int x, int y)
        {
            Field f = Influence[region];
            return f.SampleGrid(x * (f.W - 1f) / (N - 1f), y * (f.H - 1f) / (N - 1f));
        }
    }
}
