// Perf P3 · « L'aiguille rejoint la prière » : calcul pur du mouvement (testé dans tests/Program.cs).
// L'aiguille rose quitte la porte de l'onglet actif, glisse le long du bas de la tête jusqu'à la pastille prière,
// puis la pastille se remplit ; la tête s'atténue en même temps. À la reprise, la pastille se vide et l'aiguille revient.
// Chaque image se calcule à partir du temps écoulé : une seule animation, interruptible, et un rendu « à t » pour les tests.
using System;
using System.Collections.Generic;
using System.Linq;

namespace LiteCore
{
    /// Une image du recueil (longueurs en pixels de la bande des onglets).
    public readonly struct RecueilImage
    {
        /// Aiguille du haut de la porte : opacité (0 à 1), x et largeur (x &lt; 0 = à sa place habituelle).
        public readonly float GateA, GateX, GateW;
        /// Trait qui voyage au seuil, sous la porte (2 px de haut) : x, largeur, opacité.
        public readonly float TrailX, TrailW, TrailA;
        /// Remplissage de la pastille (0 vide, 1 pleine) et atténuation de la tête (0 normale, 1 recueillie).
        public readonly float Pour, Dim;
        public RecueilImage(float gateA, float gateX, float gateW, float trailX, float trailW, float trailA, float pour, float dim)
        { GateA = gateA; GateX = gateX; GateW = gateW; TrailX = trailX; TrailW = trailW; TrailA = trailA; Pour = pour; Dim = dim; }
        /// État immobile du recueil : plus d'aiguille sur la porte, pastille pleine, tête atténuée.
        public static RecueilImage Recueilli => new(0, -1, 0, 0, 0, 0, 1, 1);
        /// État normal : aiguille sur la porte, pastille vide.
        public static RecueilImage Normal => new(1, -1, 0, 0, 0, 0, 0, 0);
    }

    /// Courbes calculées (aucune allocation) : cubic-bezier CSS et courbe de l'aiguille.
    public static class Courbes
    {
        /// cubic-bezier(x1, y1, x2, y2) à t : x(u) = t résolu par Newton, repli par dichotomie.
        public static float Bezier(float x1, float y1, float x2, float y2, float t)
        {
            if (t <= 0) return 0;
            if (t >= 1) return 1;
            float cx = 3 * x1, bx = 3 * (x2 - x1) - cx, ax = 1 - cx - bx;
            float cy = 3 * y1, by = 3 * (y2 - y1) - cy, ay = 1 - cy - by;
            float u = t;
            for (int i = 0; i < 8; i++)
            {
                float x = ((ax * u + bx) * u + cx) * u - t;
                if (MathF.Abs(x) < 1e-5f) return ((ay * u + by) * u + cy) * u;
                float d = (3 * ax * u + 2 * bx) * u + cx;
                if (MathF.Abs(d) < 1e-6f) break;
                u -= x / d;
            }
            float lo = 0, hi = 1; u = t;
            for (int i = 0; i < 30; i++)
            {
                float x = ((ax * u + bx) * u + cx) * u;
                if (MathF.Abs(x - t) < 1e-5f) break;
                if (x < t) lo = u; else hi = u;
                u = (lo + hi) / 2;
            }
            return ((ay * u + by) * u + cy) * u;
        }
        public static float OutCubic(float t) { t = 1 - Math.Clamp(t, 0, 1); return 1 - t * t * t; }
        public static float OutBack(float t, float s) { t = Math.Clamp(t, 0, 1) - 1; return t * t * ((s + 1) * t + s) + 1; }
        /// Aiguille : s = 1,0 jusqu'à 80 px, 0,5 jusqu'à 375 px, OutCubic au-delà ; le dépassement ne passe jamais 3 px.
        public static float Aiguille(float t, float distance)
        {
            float d = MathF.Abs(distance);
            float e = d <= 80 ? OutBack(t, 1f) : d <= 375 ? OutBack(t, .5f) : OutCubic(t);
            if (e > 1 && d > 0) e = 1 + MathF.Min(e - 1, 3 / d);
            return e;
        }
        /// Durée de l'aiguille : 160 ms + 0,08 ms par pixel, bornée à 160–260 ms.
        public static int DureeAiguille(float distance) => (int)Math.Clamp(160 + .08f * MathF.Abs(distance), 160, 260);
    }

    public static class Recueil
    {
        // Durées (ms) : fiche de Yasmine, courbes reprises des références (Chromium, Fluent 2, Material 3, Kowalski)
        public const int Porte = 140, Relais = 300, RelaisTrait = 120, DebutAtten = 160, Atten = 500, SurPlace = 240, Vide = 200, Retour = 300;
        /// Jury J1 : remplissage de la pastille (OutCubic, 280 ms) ; au retour, l'aiguille repart à 100 ms (pendant le vidage),
        /// bord avant en (0.4, 0, 0.2, 1) sur Glisse(d), bord arrière avec la même courbe 80 ms plus tard (elle s'allonge au lieu de sauter).
        public const int Remplit = 280, DebutWind = 100, Traine = 80;
        /// Fondus gardés avec « réduire les animations » : pastille 120 ms, libellés 150 ms.
        public const int FonduPastille = 120, FonduTete = 150;
        /// Fin automatique du recueil sans pause : 10 min après l'heure.
        public static readonly TimeSpan Duree = TimeSpan.FromMinutes(10);

        static float C01(float v) => v < 0 ? 0 : v > 1 ? 1 : v;
        public static float OutCubic(float t) => Courbes.OutCubic(t);
        public static float InOutCubic(float t) { t = C01(t); return t < .5f ? 4 * t * t * t : 1 - MathF.Pow(-2 * t + 2, 3) / 2; }
        /// Opacité qui part (temps 1) : accélère, cubic-bezier(0.3, 0, 0.8, 0.15).
        public static float Sortie(float t) => Courbes.Bezier(.3f, 0, .8f, .15f, t);
        /// Déplacement (temps 2) : cubic-bezier(0.45, 0, 0.2, 1) (jury J1 : départ moins sec que (0.77, 0, 0.175, 1)).
        public static float Trajet(float t) => Courbes.Bezier(.45f, 0, .2f, 1, t);
        /// Le trait arrive au seuil (temps 1) : cubic-bezier(0.2, 0, 0, 1).
        public static float Apparait(float t) => Courbes.Bezier(.2f, 0, 0, 1, t);
        /// Aiguille élastique du retour : cubic-bezier(0.4, 0, 0.2, 1).
        public static float Elastique(float t) => Courbes.Bezier(.4f, 0, .2f, 1, t);

        /// Bords (gauche, droite) de l'aiguille élastique à t ms : du segment [fromX, fromX + fromW] au segment [toX, toX + toW].
        /// Le bord avant (côté où elle va) suit la courbe sur d ms ; le bord arrière suit la même courbe Traine ms plus tard.
        public static (float L, float R) Elastique(float ms, float fromX, float fromW, float toX, float toW, int d)
        {
            float lead = Elastique(ms / d), tail = Elastique((ms - Traine) / d);
            bool versGauche = toX + toW / 2 < fromX + fromW / 2;
            float kl = versGauche ? lead : tail, kr = versGauche ? tail : lead;
            float l = Lerp(fromX, toX, kl), r = Lerp(fromX + fromW, toX + toW, kr);
            return r >= l ? (l, r) : (r, l);
        }
        /// Durée totale de l'aiguille élastique.
        public static int DureeElastique(float distance) => Glisse(distance) + Traine;
        /// Arrivée (temps 3) : cubic-bezier(0.05, 0.7, 0.1, 1).
        public static float Arrivee(float t) => Courbes.Bezier(.05f, .7f, .1f, 1, t);
        /// Atténuation de la tête : cubic-bezier(0.2, 0, 0, 1).
        public static float Attenue(float t) => Courbes.Bezier(.2f, 0, 0, 1, t);
        static float Lerp(float a, float b, float t) => a + (b - a) * t;

        /// Durée du glissement : 280 ms + 0,25 ms par pixel, bornée à 360–560 ms.
        public static int Glisse(float distance) => (int)Math.Clamp(280 + .25f * Math.Abs(distance), 360, 560);

        /// Durée totale de l'aller. pastille = false : pastille masquée (fenêtre étroite, pas d'horaires) → effacement sur place.
        public static int DureeAller(float distance, bool pastille) => Math.Max(pastille ? Porte + Glisse(distance) + Relais : SurPlace, DebutAtten + Atten);

        /// Durée d'une animation qui en interrompt une autre : temps restant × 0,8 (au moins 120 ms), en OutCubic.
        public static int DureeReprise(float restant) => (int)Math.Max(120, restant * .8f);

        /// Jury J1 · recueil relancé pendant un retour interrompu : le trait part d'où il est (ou de l'aiguille, fromX) et glisse
        /// jusqu'à la pastille (toX) au lieu de s'effacer sur place ; il se résorbe dans le dernier quart, la pastille se remplit en même temps.
        public static RecueilImage MixVers(RecueilImage a, float fromX, float toX, float seg, float k, float gateX = -1, float gateW = 0)
        {
            float x0 = a.TrailA > 0 && a.TrailW > 0 ? a.TrailX : fromX, w0 = a.TrailA > 0 && a.TrailW > 0 ? a.TrailW : seg;
            float kt = Trajet(k), fin = C01((k - .75f) / .25f);
            float wb = Lerp(w0, seg, kt), w = wb * (1 - fin);
            float x = Lerp(x0, toX, kt) + (wb - w) / 2; // se résorbe vers son centre
            float ta = MathF.Min(1, MathF.Max(a.TrailA, C01(k * 4))) * (1 - fin);
            return new RecueilImage(a.GateA * (1 - C01(k * 4)), gateX, gateX >= 0 ? gateW : 0, x, w, ta, Lerp(a.Pour, 1, OutCubic(k)), Lerp(a.Dim, 1, OutCubic(k)));
        }

        /// Mélange de deux images (k de 0 à 1) : pour repartir de l'image courante après une interruption.
        public static RecueilImage Mix(RecueilImage a, RecueilImage b, float k)
        {
            bool gx = a.GateX >= 0 && b.GateX >= 0;
            return new RecueilImage(Lerp(a.GateA, b.GateA, k), gx ? Lerp(a.GateX, b.GateX, k) : -1, gx ? Lerp(a.GateW, b.GateW, k) : 0,
                a.TrailA > 0 ? a.TrailX : b.TrailX, a.TrailA > 0 ? a.TrailW : b.TrailW, Lerp(a.TrailA, b.TrailA, k), Lerp(a.Pour, b.Pour, k), Lerp(a.Dim, b.Dim, k));
        }

        /// Durée d'une image à 60 i/s (ms) : sert à étirer le trait de ce qu'il parcourt d'une image à l'autre.
        public const float Image = 1000f / 60;

        /// Image de l'aller à t ms. needleX / needleW : l'aiguille sur la porte au départ ; toX : x d'arrivée du trait
        /// (centre de la pastille − seg / 2) ; seg : largeur du trait au repos (32 px à l'échelle), + jusqu'à 3 × seg d'étirement en route
        /// (plus sur un très grand écran : chaque image touche toujours la précédente).
        public static RecueilImage Aller(float ms, float needleX, float needleW, float toX, float seg, bool pastille)
        {
            float dim = Attenue((ms - DebutAtten) / Atten); // en parallèle du glissement, jamais linéaire
            if (!pastille)
            {
                // pas de pastille où se poser : l'aiguille s'efface sur place, la tête s'atténue quand même
                return new RecueilImage(1 - OutCubic(ms / SurPlace), -1, 0, 0, 0, 0, 0, dim);
            }
            float c = needleX + needleW / 2, fromX = c - seg / 2;
            int glisse = Glisse(toX - fromX);
            if (ms < Porte)
            {
                // 1 · elle passe la porte : fondu croisé sur 140 ms (aiguille et trait à 50 % vers 70 ms) ; l'aiguille du haut
                // se resserre, le trait du seuil s'ouvre depuis le centre de la porte en (0.2, 0, 0, 1)
                float t1 = ms / Porte, k = InOutCubic(t1), w = Lerp(needleW, seg, InOutCubic(t1)), wt = seg * Apparait(t1);
                return new RecueilImage(1 - k, c - w / 2, w, c - wt / 2, wt, k, 0, dim);
            }
            if (ms < Porte + glisse)
            {
                // 2 · elle glisse le long du bas de la tête ; le trait s'étire derrière elle de ce qu'elle a parcouru en une image
                float u2 = ms - Porte, x = Lerp(fromX, toX, Trajet(u2 / glisse));
                float dx = x - Lerp(fromX, toX, Trajet(MathF.Max(0, u2 - Image) / glisse));
                // DA K2 : étirement jusqu'à 3 × seg (avant 1,5 × seg : trait de 80 px pour 90 à 108 px par image, trous de 1 à 29 px) ;
                // au-delà (très grand écran), juste ce qu'il faut pour toucher l'image d'avant : jamais de trou à 60 i/s
                float adx = MathF.Abs(dx), e = MathF.Min(adx, MathF.Max(seg * 3f, adx - seg));
                return new RecueilImage(0, -1, 0, dx >= 0 ? x - e : x, seg + e, 1, 0, dim);
            }
            // 3 · le relais : le trait se résorbe (120 ms), la pastille se remplit de haut en bas (OutCubic, 280 ms)
            float u = ms - Porte - glisse, kt = Arrivee(u / RelaisTrait), w3 = seg * (1 - kt);
            return new RecueilImage(0, -1, 0, toX + (seg - w3) / 2, w3, 1 - kt, OutCubic(u / Remplit), dim);
        }

        /// Image du retour à t ms (pastille visible : elle se vide de bas en haut en 200 ms ; masquée : l'aiguille
        /// réapparaît sur place en 240 ms). Jury J1 : l'aiguille (élastique) repart à DebutWind = 100 ms, pendant le vidage :
        /// GateA = 1 dès ce moment (elle est dessinée par la bande, à sa position animée), la tête revient en même temps.
        public static RecueilImage RetourImage(float ms, bool pastille)
        {
            if (!pastille) return new RecueilImage(OutCubic(ms / SurPlace), -1, 0, 0, 0, 0, 0, 1 - Attenue(ms / Retour));
            float pour = ms < Vide ? 1 - InOutCubic(ms / Vide) : 0;
            if (ms < DebutWind) return new RecueilImage(0, -1, 0, 0, 0, 0, pour, 1);
            return new RecueilImage(1, -1, 0, 0, 0, 0, pour, 1 - Attenue((ms - DebutWind) / Retour));
        }
        public static int DureeRetour(bool pastille) => pastille ? DebutWind + Retour : Math.Max(SurPlace, Retour);

        /// Trait des 15 dernières minutes sous la pastille : −1 = pas de trait ; sinon part faite (0 à 14/15).
        public static float Progres(double minutesRestantes)
        {
            if (minutesRestantes > 15 || minutesRestantes <= 0) return -1;
            int m = (int)Math.Ceiling(minutesRestantes - 1e-9);
            return Math.Clamp((15 - m) / 15f, 0, 1);
        }
        /// Largeur faite du trait, arrondie au pixel.
        public static int LargeurFaite(float rail, float progres) => progres <= 0 ? 0 : (int)Math.Round(rail * progres);

        /// Dernière prière passée (Lever exclu) dont l'heure est atteinte depuis moins de 10 min, sinon null.
        public static (string Key, string Name, DateTime At)? Atteinte(PrayerDay day, DateTime now)
        {
            if (day == null) return null;
            foreach (var (key, name, time) in day.Times)
            {
                if (key == "Sunrise") continue;
                var at = day.Date + time;
                if (now >= at && now - at < Duree) return (key, name, at);
            }
            return null;
        }

        /// Texte et infobulle de la pastille (fiche P3 1b). null = garder le texte habituel (prochaine prière).
        /// recueillie : l'aiguille est sur la pastille (à l'heure ou en pause) ; sinon la pastille garde son texte habituel.
        public static (string Text, string Tip)? Pastille(PrayerDay day, DateTime now, bool recueillie, bool pause, DateTime pauseDepuis)
        {
            if (!recueillie && !pause) return null;
            var hit = Atteinte(day, now);
            if (hit is { } h)
                return ($"{Icone(h.Key)}{h.Name} · maintenant", pause ? "Clique pour remettre le son."
                    : $"C’est l’heure de {h.Name}. Clique pour la pause prière : le son de tes onglets est coupé.");
            if (!pause) return null;
            // pause lancée avant l'heure (aucune prière atteinte depuis, ni dans les 10 min avant la pause) :
            // on garde la prochaine, marquée « en pause » ; sinon c'est la pause de cette prière, on compte le temps écoulé
            bool passeeDepuis = day != null && day.Times.Any(t => t.Key != "Sunrise" && day.Date + t.Time > pauseDepuis - Duree && day.Date + t.Time <= now);
            if (day != null && day.Times.Count > 0 && !passeeDepuis)
            {
                var pro = Prayers.Suivante(day, now); // L5 : Fajr de demain connu, sinon « Fajr ~06:58 » (heure d'aujourd'hui)
                return ($"{Icone(day, pro.Name)}{(pro.Estimee ? Prayers.PastilleEstimee(pro.Name, pro.At) : $"{pro.Name} {pro.At:HH\\:mm}")} · en pause", "Clique pour remettre le son.");
            }
            int min = Math.Max(1, (int)(now - pauseDepuis).TotalMinutes);
            var der = day?.Times.Where(t => t.Key != "Sunrise" && day.Date + t.Time <= now).Select(t => t.Key).LastOrDefault();
            return ($"{(der != null ? Icone(der) : "")}Pause prière · {min} min", "Clique pour remettre le son.");
        }

        /// Jury J1 · icône de la pastille : lune pour Fajr, Maghrib et ʿIshāʾ (la nuit), soleil sobre pour Dhuhr et ʿAṣr.
        public static string Icone(string key) => key switch
        {
            "Fajr" or "Maghrib" or "Isha" => "\u263E  ",
            "Dhuhr" or "Asr" or "Jumua" => "\u263C  ",
            _ => "",
        };
        /// Icône d'une prière d'après son nom affiché (la journée donne la clé).
        public static string Icone(PrayerDay day, string name)
        {
            if (day != null) foreach (var (key, n, _) in day.Times) if (n == name) return Icone(key);
            return "";
        }

        /// Jury J1 · textes les plus longs que la pastille peut prendre ce jour-là : sa largeur minimale est mesurée dessus,
        /// pour que la barre d'adresse ne saute plus quand le texte change (compte à rebours, recueil, pause).
        public static List<string> Echantillons(PrayerDay day)
        {
            var l = new List<string> { "\u263E  Pause prière · 99 min", "\u263C  Pause prière · 99 min" };
            if (day == null) return l;
            foreach (var (key, name, _) in day.Times)
            {
                if (key == "Sunrise") continue;
                var i = Icone(key);
                l.Add($"{i}{name} 00:00 · 59 min");
                l.Add($"{i}{name} 00:00 · < 1 min"); // L1 : dernière minute avant l'heure (Compte.Pastille)
                l.Add($"{i}{name} · maintenant");
                l.Add($"{i}{name} 00:00 · en pause");
            }
            return l;
        }

        /// Clé du recueil automatique d'une prière (une seule fois par prière et par jour).
        public static string Cle(DateTime at, string key) => $"{at:yyyyMMdd}-{key}";
    }
}
