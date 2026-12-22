using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;

namespace Prefably.UI
{
    /// <summary>
    /// Les icônes des maquettes (PluginC0 à PluginC5 pour celles du rendu C) (viewBox 24×24, trait 1,7, extrémités et jointures arrondies), dessinées en vectoriel avec
    /// Painter2D : nettes à toutes les tailles, sans package Vector Graphics ni PNG.
    /// </summary>
    public static class PrefablyIconData
    {
        public static readonly Dictionary<string, string> Paths = new Dictionary<string, string>
        {
            { "link", "M10 14a4 4 0 0 0 5.66 0l3-3a4 4 0 0 0-5.66-5.66l-1 1M14 10a4 4 0 0 0-5.66 0l-3 3a4 4 0 0 0 5.66 5.66l1-1" },
            { "search", "M4 11a7 7 0 1 0 14 0a7 7 0 1 0-14 0M16 16l4 4" },
            { "pin", "M12 21s-6-6-6-11a6 6 0 0 1 12 0c0 5-6 11-6 11z" },
            { "cube-solid", "M12 3l8 4.5v9L12 21l-8-4.5v-9z" },
            { "cube", "M12 3l8 4.5v9L12 21l-8-4.5v-9zM4 7.5 12 12l8-4.5M12 12v9" },
            { "plus", "M12 5v14M5 12h14" },
            { "back", "M15 6l-6 6 6 6" },
            { "terrain", "M3 18l6-9 3.5 5 2.5-3 6 7H3zM3 21l6-9 3.5 5 2.5-3 6 7" },
            { "texture", "M4 4h6v6H4zM14 4h6v6h-6zM4 14h6v6H4zM14 14h6v6h-6zM10 7h4M7 10v4M17 10v4M10 17h4" },
            { "grid", "M5 4h4a1 1 0 0 1 1 1v4a1 1 0 0 1-1 1h-4a1 1 0 0 1-1-1v-4a1 1 0 0 1 1-1zM15 4h4a1 1 0 0 1 1 1v4a1 1 0 0 1-1 1h-4a1 1 0 0 1-1-1v-4a1 1 0 0 1 1-1zM5 14h4a1 1 0 0 1 1 1v4a1 1 0 0 1-1 1h-4a1 1 0 0 1-1-1v-4a1 1 0 0 1 1-1zM15 14h4a1 1 0 0 1 1 1v4a1 1 0 0 1-1 1h-4a1 1 0 0 1-1-1v-4a1 1 0 0 1 1-1z" },
            { "folder", "M3 6h6l2 2h10v11H3z" },
            { "pencil", "M4 20l4-1 11-11-3-3L5 16z" },
            { "icon", "M5 4h14a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2h-14a2 2 0 0 1-2-2v-12a2 2 0 0 1 2-2zM7.0 9a1.5 1.5 0 1 0 3.0 0a1.5 1.5 0 1 0-3.0 0M4 17l5-5 4 4 2.5-2.5L20 18" },
            { "variants", "M4 4h7v7H4zM13 13h7v7h-7zM13 4h7v7h-7z" },
            { "collider", "M4 8V4h4M16 4h4v4M20 16v4h-4M8 20H4v-4" },
            { "more", "M4 12a1 1 0 1 0 2 0a1 1 0 1 0-2 0M11 12a1 1 0 1 0 2 0a1 1 0 1 0-2 0M18 12a1 1 0 1 0 2 0a1 1 0 1 0-2 0" },
            { "cursor", "M5 3l14 7-6 2-2 6z" },
            { "lock", "M6 11h12v9H6zM9 11V8a3 3 0 0 1 6 0v3" },
            { "close", "M6 6l12 12M18 6 6 18" },
            { "chevron", "M6 9l6 6 6-6" },
            { "list", "M9 6h11M9 12h11M9 18h11M4 6a1 1 0 1 0 2 0a1 1 0 1 0-2 0M4 12a1 1 0 1 0 2 0a1 1 0 1 0-2 0M4 18a1 1 0 1 0 2 0a1 1 0 1 0-2 0" },
            { "code", "M7 3h7l4 4v14H7zM14 3v5h4M10 12l-2 2 2 2M14 12l2 2-2 2" },
            { "menu", "M6 4h12a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2h-12a2 2 0 0 1-2-2v-12a2 2 0 0 1 2-2zM8 9h8M8 13h8M8 17h5" },
            { "music", "M9 18V5l12-2v13M9 18a3 3 0 1 1-6 0 3 3 0 0 1 6 0zM21 16a3 3 0 1 1-6 0 3 3 0 0 1 6 0z" },
            { "sound", "M11 5L6 9H3v6h3l5 4zM15.5 8.5a5 5 0 0 1 0 7M18.5 5.5a9 9 0 0 1 0 13" },
            { "voice", "M12 3a3 3 0 0 0-3 3v6a3 3 0 0 0 6 0V6a3 3 0 0 0-3-3zM5 11a7 7 0 0 0 14 0M12 18v3" },
            { "external", "M14 4h6v6M20 4l-9 9M18 14v6H4V6h6" },
            { "refresh", "M20 12a8 8 0 1 1-2.34-5.66M20 4v5h-5" },
            { "right", "M9 6l6 6-6 6" },
            { "unity", "M12 3l7.5 4.3v9.4L12 21l-7.5-4.3V7.3L12 3zM12 3l.2 8.7 7.3-4.4M4.5 7.3l7.7 4.4 7.3 5M4.5 16.7l7.7-5V21" },
        };
    }

    /// <summary>Convertit un chemin SVG en sous-chemins de courbes de Bézier (les arcs deviennent des Bézier).</summary>
    public static class SvgPath
    {
        public struct Seg
        {
            public bool Move;     // true : MoveTo ; false : courbe
            public bool Close;    // fermeture du sous-chemin
            public Vector2 P0, C1, C2, P1; // courbe cubique (ligne : C1 = P0, C2 = P1)
        }

        public static List<Seg> Parse(string d)
        {
            var segs = new List<Seg>();
            var t = Tokenize(d);
            int i = 0;
            Vector2 cur = Vector2.zero, start = Vector2.zero, lastC2 = Vector2.zero;
            bool prevCubic = false;
            char cmd = ' ';
            while (i < t.Count)
            {
                if (t[i].Length == 1 && char.IsLetter(t[i][0])) { cmd = t[i][0]; i++; if (cmd == 'z' || cmd == 'Z') { Close(segs, ref cur, start); prevCubic = false; continue; } }
                bool rel = char.IsLower(cmd);
                char c = char.ToUpperInvariant(cmd);
                bool cubic = false;
                switch (c)
                {
                    case 'M':
                    {
                        var p = Pt(t, ref i, rel, cur);
                        segs.Add(new Seg { Move = true, P1 = p }); cur = start = p;
                        cmd = rel ? 'l' : 'L';
                        break;
                    }
                    case 'L': { var p = Pt(t, ref i, rel, cur); Line(segs, cur, p); cur = p; break; }
                    case 'H': { float x = Num(t, ref i); var p = new Vector2(rel ? cur.x + x : x, cur.y); Line(segs, cur, p); cur = p; break; }
                    case 'V': { float y = Num(t, ref i); var p = new Vector2(cur.x, rel ? cur.y + y : y); Line(segs, cur, p); cur = p; break; }
                    case 'C':
                    {
                        var c1 = Pt(t, ref i, rel, cur); var c2 = Pt(t, ref i, rel, cur); var p = Pt(t, ref i, rel, cur);
                        segs.Add(new Seg { P0 = cur, C1 = c1, C2 = c2, P1 = p }); lastC2 = c2; cur = p; cubic = true; break;
                    }
                    case 'S':
                    {
                        var c1 = prevCubic ? 2 * cur - lastC2 : cur; var c2 = Pt(t, ref i, rel, cur); var p = Pt(t, ref i, rel, cur);
                        segs.Add(new Seg { P0 = cur, C1 = c1, C2 = c2, P1 = p }); lastC2 = c2; cur = p; cubic = true; break;
                    }
                    case 'A':
                    {
                        float rx = Num(t, ref i), ry = Num(t, ref i), rot = Num(t, ref i);
                        bool large = Num(t, ref i) != 0, sweep = Num(t, ref i) != 0;
                        var p = Pt(t, ref i, rel, cur);
                        Arc(segs, cur, rx, ry, rot, large, sweep, p); cur = p; break;
                    }
                    default: i = t.Count; break;
                }
                prevCubic = cubic;
            }
            return segs;
        }

        private static List<string> Tokenize(string d)
        {
            var list = new List<string>();
            int i = 0;
            while (i < d.Length)
            {
                char ch = d[i];
                if (char.IsLetter(ch)) { list.Add(ch.ToString()); i++; }
                else if (ch == '-' || ch == '.' || char.IsDigit(ch))
                {
                    int s = i; i++;
                    bool dot = ch == '.';
                    while (i < d.Length && (char.IsDigit(d[i]) || (d[i] == '.' && !dot)))
                    {
                        if (d[i] == '.') dot = true;
                        i++;
                    }
                    list.Add(d.Substring(s, i - s));
                }
                else i++;
            }
            return list;
        }

        private static float Num(List<string> t, ref int i)
        {
            return float.Parse(t[i++], CultureInfo.InvariantCulture);
        }

        private static Vector2 Pt(List<string> t, ref int i, bool rel, Vector2 cur)
        {
            float x = Num(t, ref i), y = Num(t, ref i);
            return rel ? new Vector2(cur.x + x, cur.y + y) : new Vector2(x, y);
        }

        private static void Line(List<Seg> segs, Vector2 a, Vector2 b)
        {
            segs.Add(new Seg { P0 = a, C1 = a, C2 = b, P1 = b });
        }

        private static void Close(List<Seg> segs, ref Vector2 cur, Vector2 start)
        {
            if ((cur - start).sqrMagnitude > 1e-6f) Line(segs, cur, start);
            segs.Add(new Seg { Close = true });
            cur = start;
        }

        // Arc SVG (paramétrage par les extrémités) -> segments de Bézier cubiques (norme SVG, annexe F.6).
        private static void Arc(List<Seg> segs, Vector2 p0, float rx, float ry, float rotDeg, bool large, bool sweep, Vector2 p1)
        {
            if (rx == 0 || ry == 0 || p0 == p1) { Line(segs, p0, p1); return; }
            rx = Mathf.Abs(rx); ry = Mathf.Abs(ry);
            double phi = rotDeg * Math.PI / 180.0, cp = Math.Cos(phi), sp = Math.Sin(phi);
            double dx = (p0.x - p1.x) / 2.0, dy = (p0.y - p1.y) / 2.0;
            double x1 = cp * dx + sp * dy, y1 = -sp * dx + cp * dy;
            double lam = (x1 * x1) / (rx * rx) + (y1 * y1) / (ry * ry);
            double rxd = rx, ryd = ry;
            if (lam > 1) { double s = Math.Sqrt(lam); rxd *= s; ryd *= s; }
            double num = rxd * rxd * ryd * ryd - rxd * rxd * y1 * y1 - ryd * ryd * x1 * x1;
            double den = rxd * rxd * y1 * y1 + ryd * ryd * x1 * x1;
            double co = den == 0 ? 0 : Math.Sqrt(Math.Max(0, num / den));
            if (large == sweep) co = -co;
            double cxp = co * rxd * y1 / ryd, cyp = -co * ryd * x1 / rxd;
            double cx = cp * cxp - sp * cyp + (p0.x + p1.x) / 2.0, cy = sp * cxp + cp * cyp + (p0.y + p1.y) / 2.0;
            double th1 = Math.Atan2((y1 - cyp) / ryd, (x1 - cxp) / rxd);
            double th2 = Math.Atan2((-y1 - cyp) / ryd, (-x1 - cxp) / rxd);
            double dth = th2 - th1;
            if (sweep && dth < 0) dth += 2 * Math.PI;
            else if (!sweep && dth > 0) dth -= 2 * Math.PI;
            int n = (int)Math.Ceiling(Math.Abs(dth) / (Math.PI / 2) - 1e-9);
            if (n < 1) n = 1;
            double step = dth / n, k = 4.0 / 3.0 * Math.Tan(step / 4);
            Vector2 prev = p0;
            for (int s = 0; s < n; s++)
            {
                double a1 = th1 + s * step, a2 = a1 + step;
                double c1x = Math.Cos(a1) - k * Math.Sin(a1), c1y = Math.Sin(a1) + k * Math.Cos(a1);
                double c2x = Math.Cos(a2) + k * Math.Sin(a2), c2y = Math.Sin(a2) - k * Math.Cos(a2);
                Vector2 Map(double ux, double uy) =>
                    new Vector2((float)(cx + cp * rxd * ux - sp * ryd * uy), (float)(cy + sp * rxd * ux + cp * ryd * uy));
                var end = s == n - 1 ? p1 : Map(Math.Cos(a2), Math.Sin(a2));
                segs.Add(new Seg { P0 = prev, C1 = Map(c1x, c1y), C2 = Map(c2x, c2y), P1 = end });
                prev = end;
            }
        }
    }

    /// <summary>Une icône vectorielle ; sa couleur est la propriété USS <c>color</c> de l'élément (héritée).</summary>
    public class PIcon : VisualElement
    {
        private static readonly Dictionary<string, List<SvgPath.Seg>> Cache = new Dictionary<string, List<SvgPath.Seg>>();
        private List<SvgPath.Seg> _segs;
        private string _name;

        public PIcon() : this(null, 16) { }

        public PIcon(string name, float size)
        {
            AddToClassList("pi");
            pickingMode = PickingMode.Ignore;
            style.width = size;
            style.height = size;
            generateVisualContent += Draw;
            RegisterCallback<CustomStyleResolvedEvent>(_ => MarkDirtyRepaint());
            Set(name);
        }

        public void Set(string name)
        {
            if (_name == name) return;
            _name = name;
            _segs = null;
            if (!string.IsNullOrEmpty(name))
            {
                if (!Cache.TryGetValue(name, out _segs))
                {
                    string d;
                    _segs = PrefablyIconData.Paths.TryGetValue(name, out d) ? SvgPath.Parse(d) : new List<SvgPath.Seg>();
                    Cache[name] = _segs;
                }
            }
            MarkDirtyRepaint();
        }

        private void Draw(MeshGenerationContext mgc)
        {
            if (_segs == null || _segs.Count == 0) return;
            var r = contentRect;
            if (r.width <= 0 || r.height <= 0) return;
            float scale = Mathf.Min(r.width, r.height) / 24f;
            Vector2 Map(Vector2 p) => new Vector2(r.x + p.x * scale, r.y + p.y * scale);
            var p2d = mgc.painter2D;
            p2d.lineWidth = 1.7f * scale;
            p2d.lineCap = LineCap.Round;
            p2d.lineJoin = LineJoin.Round;
            p2d.strokeColor = resolvedStyle.color;
            p2d.BeginPath();
            bool open = false;
            foreach (var s in _segs)
            {
                if (s.Move)
                {
                    p2d.MoveTo(Map(s.P1));
                    open = true;
                }
                else if (s.Close) { p2d.ClosePath(); open = false; }
                else
                {
                    if (!open) { p2d.MoveTo(Map(s.P0)); open = true; }
                    if (s.C1 == s.P0 && s.C2 == s.P1) p2d.LineTo(Map(s.P1));
                    else p2d.BezierCurveTo(Map(s.C1), Map(s.C2), Map(s.P1));
                }
            }
            p2d.Stroke();
        }
    }
}
