// Logique pure du décor de « la baie de nuit » (lot visuel), sans WinForms : testée par tests/Tests.csproj.
// baie.html refait les mêmes calculs en JavaScript (objet Calc) ; le test hors écran « baie-visuel » compare les deux.
//  - decor.json : ce que la page lit, tiré de lieux.json (rendu Blender) et des images présentes. On remplace les images
//    et lieux.json par une nouvelle version sans changer une ligne : positions, boîtes des lumières, gros plans, champ de recherche.
//  - le recadrage (couvrir la fenêtre en gardant les 12 lieux visibles, colonne des cartes à droite ou dessous) ;
//  - la place des noms près de chaque lumière (jamais sur la recherche, la colonne ni un autre nom) ;
//  - la force de chaque lumière, la durée de la plongée, le choix entre la baie, le décor fixe et la liste.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace LiteCore
{
    public static class BaieDecor
    {
        // ---------- decor.json ----------

        public sealed record Lieu(int I, string Nom, string Sorte, double U, double V, double R, double Gain, double[] Boite, string GrosBase, string GrosLum, double[] Teinte = null);
        public sealed record Decor(int W, int H, double K, double Max, List<Lieu> Lieux, double RechU, double RechV, double RechL, bool Village, bool Prof, double[] VillageTeinte = null);

        static double Num(JsonElement e, string n, double def)
            => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : def;
        static double[] Arr(JsonElement e, string n)
            => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number).Select(x => x.GetDouble()).ToArray() : null;

        /// Projette un point du monde (mètres) sur l'image, comme la caméra de Blender (matrice monde de la caméra, objectif, capteur).
        /// Null si la caméra manque ou si le point est derrière elle.
        public static double[] Projeter(double[][] cam, double lens, double capteur, int w, int h, double[] p)
        {
            if (cam == null || cam.Length < 3 || cam.Any(r => r == null || r.Length < 4) || p == null || p.Length < 3 || capteur <= 0) return null;
            // caméra rigide : inverse = transposée de la rotation, translation ramenée
            var d = new[] { p[0] - cam[0][3], p[1] - cam[1][3], p[2] - cam[2][3] };
            double qx = cam[0][0] * d[0] + cam[1][0] * d[1] + cam[2][0] * d[2];
            double qy = cam[0][1] * d[0] + cam[1][1] * d[1] + cam[2][1] * d[2];
            double qz = cam[0][2] * d[0] + cam[1][2] * d[1] + cam[2][2] * d[2];
            double z = -qz; if (z <= 1e-6) return null;
            double f = lens / capteur;
            return new[] { (.5 + qx / z * f) * w, (.5 - qy / z * f * w / h) * h };
        }

        /// Lit lieux.json. existe("gros/base_g0.webp") dit si une image est là (gros plans facultatifs). Null si illisible.
        public static Decor Lire(string lieuxJson, Func<string, bool> existe)
        {
            if (string.IsNullOrWhiteSpace(lieuxJson)) return null;
            JsonDocument doc;
            try { doc = JsonDocument.Parse(lieuxJson); } catch { return null; }
            using (doc)
            {
                var j = doc.RootElement;
                if (j.ValueKind != JsonValueKind.Object || !j.TryGetProperty("lieux", out var ls) || ls.ValueKind != JsonValueKind.Array) return null;
                int W = (int)Num(j, "largeur", 0), H = (int)Num(j, "hauteur", 0);
                if (W <= 0 || H <= 0) return null;
                double K = 64, MAX = 8;
                bool gris = false; // v5 : lumières et village en luminance seule (R=G=B), colorés par leur teinte
                if (j.TryGetProperty("codage", out var cod) && cod.ValueKind == JsonValueKind.Object)
                {
                    K = Num(cod, "K", 64); MAX = Num(cod, "MAX", 8);
                    gris = cod.TryGetProperty("niveaux_gris", out var ng) && ng.ValueKind == JsonValueKind.True;
                }
                if (!(K > 0) || !(MAX > 0)) return null;
                double[] Teinte(double[] t) => gris && t is { Length: >= 3 } ? t.Take(3).Select(c => Math.Clamp(c, 0, 4)).ToArray() : null;
                existe ??= _ => false;
                var lieux = new List<Lieu>();
                foreach (var l in ls.EnumerateArray())
                {
                    if (lieux.Count >= 12) break;
                    int i = (int)Num(l, "i", lieux.Count);
                    var px = Arr(l, "lumiere_px"); var uv = Arr(l, "lumiere_uv");
                    double x, y;
                    if (px != null && px.Length >= 2) { x = px[0]; y = px[1]; }
                    else if (uv != null && uv.Length >= 2) { x = uv[0] * W; y = uv[1] * H; }
                    else continue;
                    double rpx = Num(l, "rayon_px", Num(l, "rayon_rel", .02) * W);
                    // boîte de la lumière seule (lueur et reflet compris) : donnée par le rendu, sinon ± 3,5 rayons (96 px au moins)
                    var bx = Arr(l, "boite_px");
                    double x0, y0, x1, y1;
                    if (bx != null && bx.Length >= 4) { x0 = bx[0]; y0 = bx[1]; x1 = bx[2]; y1 = bx[3]; }
                    else { double m = Math.Max(96, 3.5 * rpx); x0 = x - m; y0 = y - m; x1 = x + m; y1 = y + m; }
                    x0 = Math.Clamp(x0, 0, W); x1 = Math.Clamp(x1, 0, W); y0 = Math.Clamp(y0, 0, H); y1 = Math.Clamp(y1, 0, H);
                    if (x1 - x0 < 2 || y1 - y0 < 2) continue;
                    string gb = null, gl = null;
                    if (existe($"gros/base_g{i}.webp")) { gb = $"gros/base_g{i}.webp"; if (existe($"gros/l{i}_g{i}.webp")) gl = $"gros/l{i}_g{i}.webp"; }
                    else if (existe($"gros/g{i}.webp")) gb = $"gros/g{i}.webp";
                    else if (existe($"gros/{i}.webp")) gb = $"gros/{i}.webp";
                    lieux.Add(new Lieu(i, l.TryGetProperty("nom", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : "Lieu " + (i + 1),
                        l.TryGetProperty("sorte", out var so) && so.ValueKind == JsonValueKind.String ? so.GetString() : "",
                        x / W, y / H, rpx / W, Math.Clamp(Num(l, "gain_conseille", 1), .05, 8), // v7 : le reflet est rendu pour la vraie caméra, le gain conseillé suffit (plus de bonus de reflet)
                        new[] { x0 / W, y0 / H, (x1 - x0) / W, (y1 - y0) / H }, gb, gl,
                        Teinte(Arr(l, "teinte")) ?? (gris ? new[] { 1, .6, .3 } : null))); // v5 : lumière en gris × teinte du lieu ; avant : lumière déjà colorée (teinte chaude commune)
                }
                if (lieux.Count == 0) return null;
                // champ de recherche : en pixels / uv s'ils sont donnés, sinon projeté depuis le monde (centre et largeur en mètres)
                double ru = .5, rv = .5, rl = .2;
                if (j.TryGetProperty("recherche", out var re) && re.ValueKind == JsonValueKind.Object)
                {
                    var rpx2 = Arr(re, "px"); var ruv = Arr(re, "uv") ?? Arr(re, "ecran_uv"); var e1440 = Arr(re, "ecran_px_1440");
                    if (rpx2 != null && rpx2.Length >= 2) { ru = rpx2[0] / W; rv = rpx2[1] / H; rl = Num(re, "larg_px", rl * W) / W; }
                    else if (ruv != null && ruv.Length >= 2) { ru = ruv[0]; rv = ruv[1]; rl = e1440 != null && e1440.Length >= 1 ? e1440[0] / 1440 : Num(re, "larg_rel", rl); } // v3 : point de l'écran + largeur dans une vue de 1440 px
                    else
                    {
                        var c = Arr(re, "centre"); double larg = Num(re, "larg", 0), z = Num(re, "z", .8);
                        double[][] cam = null;
                        if (j.TryGetProperty("cam", out var cm) && cm.ValueKind == JsonValueKind.Array)
                            cam = cm.EnumerateArray().Select(r => r.ValueKind == JsonValueKind.Array ? r.EnumerateArray().Select(v => v.GetDouble()).ToArray() : null).ToArray();
                        double lens = Num(j, "lens", 32), capt = Num(j, "capteur", 36);
                        if (c != null && c.Length >= 2)
                        {
                            var pc = Projeter(cam, lens, capt, W, H, new[] { c[0], c[1], z });
                            var pa = Projeter(cam, lens, capt, W, H, new[] { c[0] - larg / 2, c[1], z });
                            var pb = Projeter(cam, lens, capt, W, H, new[] { c[0] + larg / 2, c[1], z });
                            if (pc != null) { ru = pc[0] / W; rv = pc[1] / H; }
                            if (pa != null && pb != null && larg > 0) rl = Math.Abs(pb[0] - pa[0]) / W;
                        }
                    }
                }
                return new Decor(W, H, K, MAX, lieux, Math.Clamp(ru, .05, .95), Math.Clamp(rv, .05, .95), Math.Clamp(rl, .05, .6),
                    existe("village.webp"), existe("prof.webp"), Teinte(Arr(j, "village_teinte")) ?? (gris ? new[] { 1, .6, .3 } : null));
            }
        }

        /// decor.json lu par baie.html (noms courts, nombres arrondis). version = empreinte des images, pour ne jamais garder une vieille image en cache.
        public static string Json(Decor d, string version)
        {
            string R(double x) => Math.Round(x, 5).ToString(CultureInfo.InvariantCulture);
            var lieux = d.Lieux.Select(l => new Dictionary<string, object>
            {
                ["i"] = l.I, ["nom"] = l.Nom, ["sorte"] = l.Sorte, ["u"] = Math.Round(l.U, 5), ["v"] = Math.Round(l.V, 5), ["r"] = Math.Round(l.R, 5),
                ["g"] = Math.Round(l.Gain, 3), ["b"] = l.Boite.Select(x => Math.Round(x, 5)).ToArray(),
                ["gros"] = l.GrosBase == null ? null : new Dictionary<string, string> { ["base"] = l.GrosBase, ["lum"] = l.GrosLum },
                ["t"] = l.Teinte?.Select(x => Math.Round(x, 4)).ToArray(),
            }).ToList();
            return JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["version"] = version ?? "", ["W"] = d.W, ["H"] = d.H, ["K"] = d.K, ["MAX"] = d.Max, ["village"] = d.Village, ["prof"] = d.Prof, ["vt"] = d.VillageTeinte?.Select(x => Math.Round(x, 4)).ToArray(),
                ["recherche"] = new Dictionary<string, double> { ["u"] = Math.Round(d.RechU, 5), ["v"] = Math.Round(d.RechV, 5), ["l"] = Math.Round(d.RechL, 5) },
                ["lieux"] = lieux,
            });
        }

        // ---------- Recadrage ----------

        public const int LargeMinW = 1000, LargeMinH = 560;
        public const double ColW = 344, Marge = 16, HautEntete = 76, ColHaut = 88, HautMilieu = 40, EnteteG = 360;
        /// La ligne repliée « prochaine prière · tâche du jour » (en haut à droite en grand ; elle s'ouvre en tiroir au clic).
        public const double LigneW = 360, LigneH = 36, EtroitMin = .5, NomBEtroit = 28;
        // place laissée autour des lumières pour leur nom (à droite surtout)
        public const double NomG = 28, NomD = 150, NomH = 24, NomB = 48;

        /// Comme clamp en JavaScript (max(a, min(b, v))) : jamais d'exception si a > b, mêmes résultats que la page.
        static double Bornee(double v, double a, double b) => Math.Max(a, Math.Min(b, v));

        /// Large : décor plein écran ; la ligne repliée des cartes occupe ColX..ColX+LigneW, ColHaut..ColBas (aucune lumière dessous).
        /// Étroit : bande de décor en haut (hauteur SceneH), la ligne et les cartes dessous (ColX = largeur : rien sur le décor).
        public sealed record Cadre(bool Large, double S, double Ox, double Oy, double SceneH, double ColX, double ColHaut, double ColBas);

        /// Comme object-fit: cover, mais en gardant les lumières (u, v) dans la fenêtre, sous l'en-tête et hors de la ligne des cartes.
        public static Cadre Recadrer(double vw, double vh, int W, int H, IList<(double U, double V)> pts, double basH = 0, double enteteH = 0)
        {
            if (vw <= 0 || vh <= 0 || W <= 0 || H <= 0 || pts == null || pts.Count == 0) return new Cadre(false, 1, 0, 0, Math.Max(vh, 0), vw, 0, 0);
            double x0 = pts.Min(p => p.U) * W, x1 = pts.Max(p => p.U) * W, y0 = pts.Min(p => p.V) * H, y1 = pts.Max(p => p.V) * H;
            if (vw >= LargeMinW && vh >= LargeMinH)
            {
                double s = Math.Max(vw / W, vh / H);
                double colX = vw - Marge - LigneW, colBas = ColHaut + LigneH;
                double ox = Bornee(vw / 2 - (x0 + x1) / 2 * s, Math.Min(0, vw - W * s), 0);
                double oy = Bornee((vh + HautEntete / 2) / 2 - (y0 + y1) / 2 * s, Math.Min(0, vh - H * s), 0);
                // la plus haute lumière passe sous l'en-tête (bonjour, date) : on descend le décor tant que la plus basse reste dans la fenêtre
                if (y0 * s + oy < HautEntete + 12) oy = Bornee(Math.Min(HautEntete + 12 - y0 * s, vh - 8 - y1 * s), Math.Min(0, vh - H * s), 0);
                bool dedans = true;
                foreach (var p in pts)
                {
                    double x = p.U * W * s + ox, y = p.V * H * s + oy;
                    if (x < NomG / 2 || x > vw - 8 || y > vh - 8 || (y < HautEntete && !(y >= HautMilieu && x >= EnteteG && x + NomD <= colX - 12))) dedans = false; // au milieu de l'en-tête (ni bonjour ni boutons), une lumière peut monter : fenêtre 1920×1080 agrandie (≈ 1904×920-950) en plein écran
                    if (x >= colX - 12 && y <= colBas + 12) dedans = false; // une lumière sous la ligne des cartes : on passe en bande
                }
                if (dedans) return new Cadre(true, s, ox, oy, vh, colX, ColHaut, colBas);
            }
            {
                // en bande : la ligne des cartes sous l'en-tête ; fenêtre basse (« Et aussi » de hauteur basH en dessous) : la scène tient
                // dans la hauteur, quitte à ne plus couvrir toute la largeur (bords fondus dans la nuit), jamais moins de EtroitMin de la largeur
                double colHaut = Math.Max(HautEntete, enteteH) + 4, haut = colHaut + LigneH + 8; // en-tête sur deux rangs en fenêtre étroite : la ligne passe dessous
                double sW = Math.Max(vw / W, (vw - NomG - NomD) / Math.Max(1, x1 - x0)), sV = (vh - basH - haut - NomBEtroit) / Math.Max(1, y1 - y0);
                double s = sV < sW ? Math.Max(sV, EtroitMin * vw / W) : sW;
                double sceneH = (y1 - y0) * s + haut + NomBEtroit; // l'image peut ne pas aller jusqu'en bas : bord fondu
                double ox = Bornee(NomG - x0 * s + ((vw - NomG - NomD) - (x1 - x0) * s) / 2, Math.Min(0, vw - W * s), Math.Max(0, vw - W * s));
                double oy = Bornee(haut - y0 * s + ((sceneH - haut - NomBEtroit) - (y1 - y0) * s) / 2, Math.Min(0, sceneH - H * s), Math.Max(Math.Max(0, sceneH - H * s), haut - y0 * s)); // au besoin l'image descend sous la ligne (bord haut fondu)
                return new Cadre(false, s, ox, oy, sceneH, vw, colHaut, colHaut + LigneH);
            }
        }

        /// Point de l'image (uv) → point de la page (px CSS).
        public static (double X, double Y) Ecran(Cadre c, int W, int H, double u, double v) => (u * W * c.S + c.Ox, v * H * c.S + c.Oy);

        /// Champ de recherche posé sur l'eau : centré sur son point, largeur tirée du rendu (300 à 520 px), toujours dans la scène,
        /// jamais sous la colonne ni sous l'en-tête. (x, y, largeur, hauteur) en px CSS.
        public static (double X, double Y, double L, double Ht) Recherche(Cadre c, int W, int H, double u, double v, double l, double vw, IList<(double X, double Y)> lum = null)
        {
            const double ht = 48;
            double larg = Bornee(l * W * c.S * 1.15, 300, 520);
            larg = Math.Min(larg, Math.Max(200, vw - 2 * Marge));
            var (cx, cy) = Ecran(c, W, H, u, v);
            double maxX = vw - Marge - larg;
            double x = Bornee(cx - larg / 2, Marge, Math.Max(Marge, maxX));
            double yMin = c.Large ? HautEntete + 8 : c.ColBas + 8; // en bande, jamais sous la ligne des cartes
            double yMax = Math.Max(yMin, c.SceneH - ht - 64), y = Bornee(cy - ht / 2, yMin, yMax);
            bool Libre(double yy) => lum == null || !lum.Any(q => q.X > x - 8 && q.X < x + larg + 8 && q.Y > yy - 8 && q.Y < yy + ht + 8);
            if (!Libre(y)) for (double d = 4; d <= 240; d += 4) // une lumière de favori dessous (petite fenêtre) : le champ glisse au plus près, jamais dessus
            {
                if (y + d <= yMax && Libre(y + d)) { y += d; break; }
                if (y - d >= yMin && Libre(y - d)) { y -= d; break; }
            }
            return (x, y, larg, ht);
        }

        // ---------- Noms des sites ----------

        public readonly record struct Rect(double X, double Y, double W, double H)
        {
            public bool Touche(Rect o, double ecart = 4) => X < o.X + o.W + ecart && o.X < X + W + ecart && Y < o.Y + o.H + ecart && o.Y < Y + H + ecart;
            public bool Dans(Rect b) => X >= b.X && Y >= b.Y && X + W <= b.X + b.W && Y + H <= b.Y + b.H;
        }

        /// Place de chaque nom : à droite de sa lumière, sinon à gauche, dessous, dessus, puis en biais ; jamais sur un obstacle (recherche,
        /// colonne, en-tête) ni sur un nom déjà posé ; toujours dans les bornes. Sans place libre : celle qui recouvre le moins. Côté : 'd', 'g', 'b', 'h'.
        public static List<(Rect Ou, char Cote)> PlacerNoms(IList<(double X, double Y, double R)> pts, IList<(double W, double H)> tailles, IList<Rect> obstacles, Rect bornes)
        {
            var res = new List<(Rect, char)>();
            var pris = new List<Rect>(obstacles ?? Array.Empty<Rect>());
            for (int i = 0; i < pts.Count; i++)
            {
                var (x, y, r) = pts[i]; var (w, h) = tailles[i];
                double e = Math.Max(r * .35, 6) + 8; // rayon du lieu (bâtiment) : le nom se pose contre la lampe, pas au bord du lieu
                double yb = y + e - 2, yh = y - e + 2 - h;
                var cands = new (Rect, char)[]
                {
                    (new Rect(x + e, y - h / 2, w, h), 'd'), (new Rect(x - e - w, y - h / 2, w, h), 'g'),
                    (new Rect(x - w / 2, yb, w, h), 'b'), (new Rect(x - w / 2, yh, w, h), 'h'),
                    (new Rect(x + e, yb, w, h), 'd'), (new Rect(x - e - w, yb, w, h), 'g'), (new Rect(x + e, yh, w, h), 'd'), (new Rect(x - e - w, yh, w, h), 'g'),
                };
                (Rect, char)? choix = null;
                foreach (var c in cands) if (c.Item1.Dans(bornes) && !pris.Any(p => p.Touche(c.Item1))) { choix = c; break; }
                if (choix == null) // aucune place libre : la place (ramenée dans les bornes) qui recouvre le moins
                {
                    double mieux = double.PositiveInfinity;
                    foreach (var (r0, cote) in cands)
                    {
                        var q = new Rect(Bornee(r0.X, bornes.X, Math.Max(bornes.X, bornes.X + bornes.W - w)), Bornee(r0.Y, bornes.Y, Math.Max(bornes.Y, bornes.Y + bornes.H - h)), w, h);
                        double g = 0;
                        foreach (var o in pris) g += Math.Max(0, Math.Min(q.X + w, o.X + o.W) - Math.Max(q.X, o.X)) * Math.Max(0, Math.Min(q.Y + h, o.Y + o.H) - Math.Max(q.Y, o.Y));
                        if (g < mieux) { mieux = g; choix = (q, cote); }
                    }
                }
                res.Add(choix.Value); pris.Add(choix.Value.Item1);
            }
            return res;
        }

        // ---------- Lumières ----------

        public const double LumOuvert = 22, LumVeille = 6, Survol = 1.35, LumVeilleSurvol = 9, LumBraise = 7; // fermé : franchement allumé (se voit avant son nom) ; endormi : braise

        /// Force d'un lieu (multiplie sa lumière seule) : 0 sans favori (état 0), veilleuse si le site est fermé (1), pleine s'il est
        /// ouvert (2), moitié s'il est ouvert mais endormi (3) ; un peu plus au survol ou au focus clavier.

        public static double Intensite(int etat, bool survol, double gain) => etat switch
        {
            2 => LumOuvert * gain * (survol ? Survol : 1),
            3 => LumBraise * gain * (survol ? Survol : 1),
            1 => (survol ? LumVeilleSurvol : LumVeille) * gain,
            _ => 0,
        };

        // ---------- Plongée ----------

        /// Durée de la plongée : 700 ms les 3 premières fois, puis 350 ms ; 0 en mouvement réduit (pas de plongée).
        public static int DureePlongee(int dejaFaites, bool reduit) => reduit ? 0 : dejaFaites < 3 ? 700 : 350;
        public static int DureeRemontee(bool reduit) => reduit ? 0 : 300;

        static double Lisse(double a, double b, double x) { var t = Math.Clamp((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t); }

        public const double ChaudMax = .85, RespireMs = 4800, RespirePeriode = 2400, RespireAmp = .07;

        /// Où en est la plongée après « ms » : avancée (ease-out) et zoom vers la lumière ; le gros plan du lieu arrive net (15 → 45 % du temps),
        /// puis sa lumière grandit en lueur chaude (45 → 100 %) jusqu'à ChaudMax : la page s'ouvre dans cette lumière, jamais dans le noir.
        public static (double E, double Zoom, double Eclat, double Gros, double Chaud) Plongee(double ms, double duree)
        {
            double t = duree <= 0 ? 1 : Math.Clamp(ms / duree, 0, 1);
            double e = 1 - Math.Pow(1 - t, 3);
            return (e, 1 + 4 * e, 1 + e, Lisse(.15, .45, t), ChaudMax * Lisse(.5, 1, t)); // la lueur ne part qu'une fois le gros plan entier et vu
        }

        /// Après la plongée, si la page tarde : la lueur respire très doucement (facteur sur Chaud, 1 = repos), puis s'arrête (RespireMs).
        public static double Respire(double msApresFin)
        {
            if (msApresFin <= 0 || msApresFin >= RespireMs) return 1;
            double s = Math.Sin(Math.PI * msApresFin / RespirePeriode);
            return 1 - RespireAmp * s * s * (1 - msApresFin / RespireMs);
        }

        /// Remontée au retour sur l'accueil : part du gros plan (×4, lueur douce) et revient à la baie ; jamais de noir.
        public static (double E, double Zoom, double Eclat, double Gros, double Chaud) Remontee(double ms, double duree)
        {
            double t = duree <= 0 ? 1 : Math.Clamp(ms / duree, 0, 1), e = .75 * Math.Pow(1 - t, 3);
            return (e, 1 + 4 * e, 1 + e, 1 - Lisse(0, .5, t), .45 * (1 - Lisse(0, .45, t)));
        }

        // ---------- Repli ----------

        /// « baie » (décor et plongée), « fixe » (décor sans plongée : mouvement réduit) ou « liste » (la version de B1, toutes ses fonctions).
        /// premiereImageMs : temps de la 1re image composée (0 si pas encore mesuré) ; au-delà de 150 ms, la machine est trop lente.
        public static string Vue(bool choixListe, bool reduit, bool webgl, bool imagesOk, double premiereImageMs)
        {
            if (choixListe || !webgl || !imagesOk) return "liste";
            if (premiereImageMs > 150) return "liste";
            return reduit ? "fixe" : "baie";
        }

        // ---------- Lisibilité ----------

        static double Lin(double c) { c /= 255; return c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4); }
        public static double Luminance((int R, int G, int B) c) => .2126 * Lin(c.R) + .7152 * Lin(c.G) + .0722 * Lin(c.B);
        public static double Contraste((int R, int G, int B) a, (int R, int G, int B) b)
        {
            double la = Luminance(a), lb = Luminance(b);
            return (Math.Max(la, lb) + .05) / (Math.Min(la, lb) + .05);
        }
        /// Couleur vue à travers un voile (alpha 0..1) posé sur un fond.
        public static (int R, int G, int B) Voile((int R, int G, int B) voile, double alpha, (int R, int G, int B) fond) =>
            ((int)Math.Round(voile.R * alpha + fond.R * (1 - alpha)), (int)Math.Round(voile.G * alpha + fond.G * (1 - alpha)), (int)Math.Round(voile.B * alpha + fond.B * (1 - alpha)));
    }
}
