// Pause prière qui garde vraiment ta place (Zaki B4, Perf P1) : scripts injectés dans la page (et dans ses cadres) et
// décision « vidéo à durée finie → vraie pause » / « direct → seulement muet ». La décision est prise ici, en C# testé :
// les scripts ne font que relever les lecteurs qui jouent, puis mettre en pause ceux qu'on leur désigne.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace LiteCore
{
    public static class PausePriere
    {
        /// Durée que certains lecteurs donnent à un direct au lieu de l'infini (Twitch : 2^30 s).
        public const double DureeDirect = 1073741824;
        /// Au-delà d'un jour, ce n'est pas une vidéo qu'on regarde : c'est un direct.
        public const double DureeMax = 86400;
        /// Écart entre les deux relevés (la fin de la plage lisible d'un direct avance avec le temps réel).
        public const int EcartReleveMs = 700;

        /// Un lecteur qui joue, relevé dans la page : identifiant posé par le script (data-lb-pp), durée
        /// (-1 = infinie, -2 = inconnue) et fin de la plage lisible (-1 = aucune).
        public readonly record struct Lecteur(int Id, double Duree, double FinLisible);

        /// Relevé d'un document : son hôte, son chemin, le badge « en direct » de YouTube et les lecteurs qui jouent.
        public sealed record Releve(string Hote, string Chemin, bool BadgeDirect, IReadOnlyList<Lecteur> Lecteurs)
        {
            public static readonly Releve Vide = new("", "", false, Array.Empty<Lecteur>());
        }

        /// Relève les lecteurs qui jouent sans rien changer à la lecture (pose seulement data-lb-pp sur chacun).
        public const string ReleveScript =
            "(()=>{try{const o={h:location.hostname,p:location.pathname,yl:!!document.querySelector('.ytp-live,.ytp-live-badge-is-livehead'),v:[]};" +
            "window.__lbPp=window.__lbPp||0;document.querySelectorAll('video,audio').forEach(v=>{if(v.paused||v.ended)return;" +
            "if(!v.dataset.lbPp)v.dataset.lbPp=String(++window.__lbPp);const d=v.duration,s=v.seekable;let e=-1;" +
            "try{if(s&&s.length){const x=s.end(s.length-1);if(isFinite(x))e=x}}catch(z){}" +
            "o.v.push([+v.dataset.lbPp,d===Infinity?-1:(isNaN(d)?-2:d),e])});return o}catch(e){return {v:[]}}})()";

        /// Compte les lecteurs qui jouent (lecteur Twitch / Kick intégré : on n'y touche jamais, on le compte comme direct).
        public const string CompteScript =
            "(()=>{try{let n=0;document.querySelectorAll('video,audio').forEach(v=>{if(!v.paused&&!v.ended)n++});return n}catch(e){return 0}})()";

        /// Met en pause les lecteurs désignés (moment retenu dans data-lb-prayer) et marque les directs (data-lb-live).
        public static string GardeScript(IEnumerable<int> pause, IEnumerable<int> directs) =>
            "(()=>{try{const P=[" + string.Join(",", pause) + "],L=[" + string.Join(",", directs) + "];let n=0;" +
            "document.querySelectorAll('video,audio').forEach(v=>{const i=+v.dataset.lbPp;if(!i)return;" +
            "if(L.includes(i)){v.dataset.lbLive='1';return}if(!P.includes(i)||v.paused||v.ended)return;" +
            "delete v.dataset.lbLive;v.dataset.lbPrayer=String(v.currentTime);v.pause();n++});return n}catch(e){return 0}})()";

        /// Relance au moment retenu les vidéos mises en pause par la prière. Une vidéo relancée à la main entre-temps
        /// n'est pas ramenée en arrière. Réponse : le nombre de vidéos relancées.
        public const string ResumeScript =
            "(()=>{try{let n=0;document.querySelectorAll('video,audio').forEach(v=>{const t=v.dataset.lbPrayer;" +
            "if(t===undefined)return;delete v.dataset.lbPrayer;if(!v.paused)return;const at=+t;" +
            "if(isFinite(at)&&Math.abs(v.currentTime-at)>0.5)v.currentTime=at;const p=v.play();if(p&&p.catch)p.catch(()=>{});n++});" +
            "return n}catch(e){return 0}})()";

        /// « Revenir au direct » : saute au bord du direct (fin de la plage lisible) et relance la lecture. Un direct se
        /// reconnaît comme dans EstDirect : marqué à la pause, durée infinie / 2^30 / plus d'un jour, badge YouTube, Twitch, Kick.
        public const string LiveEdgeScript =
            "(()=>{try{let n=0;const h=location.hostname,p=location.pathname;" +
            "const site=(/(^|\\.)twitch\\.tv$/.test(h)&&!p.startsWith('/videos/'))||(/(^|\\.)kick\\.com$/.test(h)&&!p.includes('/videos/'));" +
            "const yl=!!document.querySelector('.ytp-live,.ytp-live-badge-is-livehead');document.querySelectorAll('video').forEach(v=>{" +
            "const d=v.duration,live=v.dataset.lbLive==='1'||!isFinite(d)||d>=1073741824||d>86400||yl||site;delete v.dataset.lbLive;if(!live)return;" +
            "const s=v.seekable;if(s&&s.length){const e=s.end(s.length-1);if(isFinite(e)&&e-v.currentTime>2)v.currentTime=Math.max(0,e-1)}" +
            "if(v.paused){const q=v.play();if(q&&q.catch)q.catch(()=>{})}n++});return n}catch(e){return 0}})()";

        static bool Twitch(string h) => h == "twitch.tv" || h.EndsWith(".twitch.tv");
        static bool Kick(string h) => h == "kick.com" || h.EndsWith(".kick.com");

        /// Hôte d'un site de directs (twitch.tv, kick.com et leurs sous-domaines, lecteurs intégrés compris).
        public static bool HoteDirect(string host)
        {
            var h = (host ?? "").Trim().ToLowerInvariant();
            return Twitch(h) || Kick(h);
        }

        /// Cadre (iframe) d'un lecteur Twitch / Kick : la pause prière ne le fige jamais, il est seulement muet.
        public static bool CadreDirect(string url) => Uri.TryCreate(url ?? "", UriKind.Absolute, out var u) && HoteDirect(u.Host);

        /// Vrai si ce lecteur est un direct (seulement muet, jamais mis en pause). finAvant : fin de la plage lisible au
        /// premier relevé (-1 = inconnue), ecart : secondes entre les deux relevés.
        public static bool EstDirect(Lecteur l, double finAvant, double ecart, string host, string chemin, bool badgeDirect)
        {
            if (badgeDirect) return true;
            var p = chemin ?? "";
            var h = (host ?? "").Trim().ToLowerInvariant();
            // twitch.tv / kick.com : direct, sauf une rediffusion (/videos/…)
            if (Twitch(h) && !p.StartsWith("/videos/")) return true;
            if (Kick(h) && !p.Contains("/videos/")) return true;
            var d = l.Duree;
            if (double.IsNaN(d) || d <= 0) return true;              // infinie (-1) ou inconnue (-2) : on n'y touche pas
            if (d >= DureeDirect || d > DureeMax) return true;       // 2^30 de Twitch, ou plus d'un jour
            // la fin de la plage lisible suit le temps réel : c'est un direct (même avec une durée finie)
            if (finAvant >= 0 && l.FinLisible >= 0 && ecart > 0.2 && l.FinLisible - finAvant >= ecart * 0.5) return true;
            return false;
        }

        /// À partir des deux relevés d'un document : identifiants à mettre en pause, et identifiants des directs.
        public static (List<int> Pause, List<int> Directs) Decide(Releve avant, Releve apres, double ecart)
        {
            var pause = new List<int>(); var directs = new List<int>();
            if (apres == null) return (pause, directs);
            foreach (var l in apres.Lecteurs)
            {
                double fin = -1;
                if (avant != null) foreach (var a in avant.Lecteurs) if (a.Id == l.Id) { fin = a.FinLisible; break; }
                if (EstDirect(l, fin, ecart, apres.Hote, apres.Chemin, apres.BadgeDirect)) directs.Add(l.Id); else pause.Add(l.Id);
            }
            return (pause, directs);
        }

        /// Réponse JSON de ReleveScript → relevé. Illisible = relevé vide.
        public static Releve ParseReleve(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "null" : json);
                var o = doc.RootElement;
                if (o.ValueKind != JsonValueKind.Object) return Releve.Vide;
                string Str(string k) => o.TryGetProperty(k, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : "";
                var list = new List<Lecteur>();
                if (o.TryGetProperty("v", out var v) && v.ValueKind == JsonValueKind.Array)
                    foreach (var x in v.EnumerateArray())
                    {
                        if (x.ValueKind != JsonValueKind.Array || x.GetArrayLength() != 3) continue;
                        double N(int i, double sinon) => x[i].ValueKind == JsonValueKind.Number ? x[i].GetDouble() : sinon;
                        var id = (int)N(0, 0);
                        if (id > 0) list.Add(new Lecteur(id, N(1, -2), N(2, -1)));
                    }
                return new Releve(Str("h"), Str("p"), o.TryGetProperty("yl", out var yl) && yl.ValueKind == JsonValueKind.True, list);
            }
            catch { return Releve.Vide; }
        }

        /// Réponse numérique d'un script (« 3 ») → entier, illisible = 0.
        public static int ParseCount(string json) => int.TryParse((json ?? "").Trim().Trim('"'), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : 0;

        /// Message de la pause : onglets muets, vidéos en pause à leur place, directs qui continuent sans le son.
        /// Ce qui se lance pendant la pause est seulement muet (jamais mis en pause) : le texte le dit tel quel.
        public static string PauseText(int muted, int held, int lives, int minutes)
        {
            string t = muted == 0 ? "Rien ne jouait. Ce qui se lance maintenant reste muet."
                : muted == 1 ? "1 onglet est muet." : $"{muted} onglets sont muets.";
            if (held > 0) t += held == 1 ? " 1 vidéo est en pause à sa place : elle reprendra au même moment."
                : $" {held} vidéos sont en pause à leur place : elles reprendront au même moment.";
            if (lives > 0) t += lives == 1 ? " Le direct continue, sans le son." : $" Les {lives} directs continuent, sans le son.";
            if (muted > 0) t += " Ce qui se lance maintenant sera muet aussi.";
            if (minutes >= 1) t = $"Depuis {minutes} min. " + t;
            return t;
        }

        /// Message de reprise : son remis, vidéos reprises au même moment, directs.
        public static string ResumeText(int sound, int videos, int lives)
        {
            var parts = new List<string>();
            if (sound > 0) parts.Add(sound == 1 ? "1 onglet a retrouvé son son" : $"{sound} onglets ont retrouvé leur son");
            if (videos > 0) parts.Add(videos == 1 ? "1 vidéo reprend là où tu l’avais laissée" : $"{videos} vidéos reprennent là où tu les avais laissées");
            if (lives > 0) parts.Add(lives == 1 ? "le direct a continué sans toi" : $"{lives} directs ont continué sans toi");
            if (parts.Count == 0) return "Aucun onglet n’avait besoin de son.";
            var t = string.Join(", ", parts) + ".";
            return char.ToUpperInvariant(t[0]) + t[1..];
        }
    }
}
