// Logique pure de la Bulle Focus (sans WinForms) : testée par tests/Tests.csproj.
// Pendant une Bulle Focus, ouvrir un site « fuite » (YouTube, Twitch, TikTok…) montre d'abord une page d'intention
// (litebrowser.home/focus.html) : revenir à ce que je faisais, ou « 5 min, pas plus » pour ce site seulement.
// Élan (Sanctuary) repère une fuite APRÈS coup, au titre de la fenêtre ; ici on l'arrête AVANT que la page charge.
// Garde-fous : jamais sur Nur Live ni le multistream (pages litebrowser.home), jamais sur une page déjà ouverte,
// jamais de coupure d'un lecteur en cours : seule une NOUVELLE navigation vers un site de la liste passe par la porte.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace LiteCore
{
    public static class Bulle
    {
        /// Sites « fuite » par défaut (réglage focus.sites pour changer la liste).
        public static readonly string[] DefaultSites =
        {
            "youtube.com", "twitch.tv", "tiktok.com", "instagram.com", "kick.com", "facebook.com", "youtube-nocookie.com",
            "x.com", "twitter.com", "reddit.com", "9gag.com", "netflix.com", "primevideo.com",
        };

        /// Durées proposées (minutes).
        public static readonly int[] Durations = { 25, 50, 90 };

        /// Minutes accordées par « 5 min, pas plus ».
        public const int PassMinutes = 5;

        /// Hôte de l'adresse, si elle est dans la liste (ou un sous-domaine : m.youtube.com, clips.twitch.tv). Sinon null.
        public static string MatchHost(string url, IEnumerable<string> sites)
        {
            var h = SiteList.Host(url);
            if (h == null) return null;
            foreach (var s in sites ?? Array.Empty<string>())
            {
                var site = (s ?? "").Trim().ToLowerInvariant();
                if (site.StartsWith("www.")) site = site[4..];
                if (site.Length == 0) continue;
                if (h == site || h.EndsWith("." + site)) return site;
            }
            return null;
        }

        /// Faut-il montrer la porte pour cette navigation ?
        /// passes : site → fin du passe « 5 min » ; local : page interne de LiteBrowser (Nur Live, accueil…) jamais bloquée.
        public static bool ShouldGate(string url, bool focusOn, IEnumerable<string> sites, IReadOnlyDictionary<string, DateTime> passes, DateTime now, bool local = false)
        {
            if (!focusOn || local) return false;
            var site = MatchHost(url, sites);
            if (site == null) return false;
            return passes == null || !passes.TryGetValue(site, out var until) || until <= now;
        }

        // ================== Porte toute la journée (même sans bulle) ==================

        /// Sites gardés toute la journée par défaut : TikTok et les Shorts de YouTube (adresse + début de chemin).
        public static readonly string[] DefaultAlways = { "tiktok.com", "youtube.com/shorts" };

        /// Durées de passe proposées sur la porte (minutes).
        public static readonly int[] PassChoices = { 5, 15 };

        /// Durée de passe ramenée à un choix proposé (5 par défaut).
        public static int CleanPass(int minutes) => minutes == 15 ? 15 : PassMinutes;

        /// Entrée de la liste « toute la journée » qui correspond à l'adresse (« youtube.com/shorts » : hôte ET début du chemin). Sinon null.
        public static string MatchAlways(string url, IEnumerable<string> entries)
        {
            var h = SiteList.Host(url);
            if (h == null) return null;
            string path = "/";
            try { path = new Uri(url).AbsolutePath.ToLowerInvariant(); } catch { }
            foreach (var raw in entries ?? Array.Empty<string>())
            {
                var e = (raw ?? "").Trim().ToLowerInvariant().TrimEnd('/');
                if (e.StartsWith("https://")) e = e[8..]; else if (e.StartsWith("http://")) e = e[7..];
                if (e.StartsWith("www.")) e = e[4..];
                if (e.Length == 0) continue;
                int slash = e.IndexOf('/');
                string site = slash < 0 ? e : e[..slash], pre = slash < 0 ? "" : e[slash..];
                if (site.Length == 0 || !(h == site || h.EndsWith("." + site))) continue;
                if (pre.Length == 0 || path == pre || path.StartsWith(pre + "/")) return e;
            }
            return null;
        }

        /// Liste « toute la journée » relue depuis le réglage (vide ou illisible → TikTok et Shorts).
        public static List<string> ParseAlways(string s)
        {
            var list = (s ?? "").Split(new[] { ',', ' ', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim().ToLowerInvariant().TrimEnd('/'))
                .Select(x => x.StartsWith("https://") ? x[8..] : x.StartsWith("http://") ? x[7..] : x)
                .Select(x => x.StartsWith("www.") ? x[4..] : x)
                .Where(x => x.Split('/')[0].Contains('.')).Distinct().ToList();
            return list.Count == 0 ? DefaultAlways.ToList() : list;
        }

        /// Décision complète pour une navigation : porte ou pas, quelle clé de passe, et si c'est la porte « toute la journée ».
        /// La Bulle Focus passe d'abord (un passe par site et par bulle) ; sinon la liste « toute la journée » si l'option est active.
        /// Nur Live, le multistream et les pages de LiteBrowser (local) : jamais.
        public static (bool Gate, string Key, bool Always) Decide(string url, bool focusOn, IEnumerable<string> sites, IReadOnlyDictionary<string, DateTime> passes,
            bool alwaysOn, IEnumerable<string> always, IReadOnlyDictionary<string, DateTime> alwaysPasses, DateTime now, bool local = false)
        {
            if (local) return (false, null, false);
            bool Open(IReadOnlyDictionary<string, DateTime> p, string k) => p != null && p.TryGetValue(k, out var until) && until > now;
            if (focusOn && MatchHost(url, sites) is string site)
            {
                if (!Open(passes, site)) return (true, site, false);
                return (false, site, false); // passe de la bulle en cours : il couvre aussi la porte de la journée sur ce site
            }
            if (alwaysOn && MatchAlways(url, always) is string key)
                return Open(alwaysPasses, key) ? (false, key, true) : (true, key, true);
            return (false, null, false);
        }

        /// ShouldGate avec le mode « toujours » : la porte de la journée marche aussi hors bulle.
        public static bool ShouldGate(string url, bool focusOn, IEnumerable<string> sites, IReadOnlyDictionary<string, DateTime> passes, DateTime now,
            bool local, bool alwaysOn, IEnumerable<string> always, IReadOnlyDictionary<string, DateTime> alwaysPasses) =>
            Decide(url, focusOn, sites, passes, alwaysOn, always, alwaysPasses, now, local).Gate;

        /// Nom lisible d'un site : « YouTube », « TikTok », « YouTube Shorts »… sinon l'hôte tel quel.
        public static string Nice(string site) => (site ?? "") switch
        {
            "youtube.com" or "m.youtube.com" or "youtube-nocookie.com" => "YouTube",
            "youtube.com/shorts" => "YouTube Shorts",
            "twitch.tv" => "Twitch", "tiktok.com" => "TikTok", "instagram.com" => "Instagram", "reddit.com" => "Reddit",
            "x.com" => "X", "twitter.com" => "X", "kick.com" => "Kick", "facebook.com" => "Facebook", "netflix.com" => "Netflix",
            "primevideo.com" => "Prime Video", "9gag.com" => "9GAG",
            var s => s,
        };

        // ================== Temps passé aujourd'hui (compté dans LiteBrowser, rien n'est envoyé) ==================

        /// Jour de comptage : il commence à 4 h (une soirée qui déborde après minuit reste « aujourd'hui »).
        public static string DayKey(DateTime now) => now.AddHours(-4).ToString("yyyy-MM-dd");

        /// Faut-il compter ce moment ? L'onglet du site est affiché, la fenêtre n'est pas réduite, et la fenêtre a le focus ou la vidéo avance.
        public static bool ShouldCount(bool shown, bool minimized, bool windowFocused, bool videoPlaying) =>
            shown && !minimized && (windowFocused || videoPlaying);

        /// Secondes à ajouter depuis le dernier relevé (veille du PC, horloge changée : jamais plus de 10 s d'un coup).
        public static int Step(DateTime last, DateTime now)
        {
            var s = (now - last).TotalSeconds;
            return s <= 0 || s > 60 ? 0 : (int)Math.Min(10, Math.Round(s));
        }

        /// Réglage « focus.temps » : « 2026-12-22;youtube.com=2820;twitch.tv=120 ». Un autre jour : tout repart à zéro.
        public static Dictionary<string, int> ParseTime(string s, string day)
        {
            var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var parts = (s ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || parts[0] != day) return d;
            foreach (var p in parts.Skip(1))
            {
                int eq = p.LastIndexOf('=');
                if (eq <= 0 || !int.TryParse(p[(eq + 1)..], out var sec) || sec <= 0) continue;
                d[p[..eq]] = Math.Min(sec, 86400);
            }
            return d;
        }

        public static string FormatTime(string day, IReadOnlyDictionary<string, int> d) =>
            day + string.Concat((d ?? new Dictionary<string, int>()).Where(kv => kv.Value > 0 && !kv.Key.Contains(';') && !kv.Key.Contains('='))
                .OrderByDescending(kv => kv.Value).Select(kv => ";" + kv.Key + "=" + kv.Value));

        /// « moins d'une minute », « 47 min », « 1 h 05 ».
        public static string Duration(int seconds)
        {
            if (seconds < 60) return "moins d’une minute";
            int min = seconds / 60;
            return min < 60 ? $"{min} min" : $"{min / 60} h {min % 60:00}";
        }

        /// Ligne de la porte : « Aujourd'hui : 47 min sur YouTube » (rien compté : « Aujourd'hui : pas encore de temps sur YouTube »).
        public static string TodayLine(int seconds, string site) =>
            seconds < 60 ? $"Aujourd’hui : pas encore de temps compté sur {Nice(site)}" : $"Aujourd’hui : {Duration(seconds)} sur {Nice(site)}";

        /// Temps restant d'un passe pour la pastille : « 4:32 ».
        public static string Clock(DateTime until, DateTime now)
        {
            var s = Math.Max(0, (int)Math.Ceiling((until - now).TotalSeconds));
            return $"{s / 60}:{s % 60:00}";
        }

        /// Adresse de la page d'intention pour une adresse visée.
        public static string GateUrl(string home, string target) =>
            home.TrimEnd('/') + "/focus.html#" + Uri.EscapeDataString(target ?? "");

        /// Adresse visée, relue depuis l'adresse de la page d'intention (null si ce n'en est pas une, ou adresse non web).
        public static string TargetFromGate(string gateUrl)
        {
            if (gateUrl == null) return null;
            int i = gateUrl.IndexOf("/focus.html#", StringComparison.OrdinalIgnoreCase);
            if (i < 0) return null;
            string t;
            try { t = Uri.UnescapeDataString(gateUrl[(i + 12)..]); } catch { return null; }
            return Uri.TryCreate(t, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https") ? t : null;
        }

        /// « encore 18 min » / « encore 1 h 05 » / « terminée ».
        public static string Left(DateTime until, DateTime now)
        {
            var left = until - now;
            return left <= TimeSpan.Zero ? "terminée" : "encore " + Reste(left);
        }

        /// L1 · LE format du temps restant de la bulle, partout (pastille, menu, accueil, porte) : « 1 h 30 », puis « 29 min ».
        /// Arrondi vers le haut : une bulle de 25 min lancée affiche « 25 min ». Même règle dans home.html et focus.html (focusReste).
        public static string Reste(TimeSpan left)
        {
            int min = left <= TimeSpan.Zero ? 0 : (int)Math.Ceiling(left.TotalMinutes);
            return min < 60 ? $"{min} min" : $"{min / 60} h {min % 60:00}";
        }

        /// Durée choisie, ramenée entre 5 min et 4 h (une valeur illisible donne 25 min).
        public static int CleanMinutes(int minutes) => minutes <= 0 ? 25 : Math.Clamp(minutes, 5, 240);

        /// Liste des sites relue depuis le réglage (vide ou illisible → liste par défaut).
        public static List<string> ParseSites(string s)
        {
            // ordre de saisie gardé (les premiers sont ceux qu'on cite sur l'accueil), doublons retirés
            var list = (s ?? "").Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim().ToLowerInvariant())
                .Where(x => x.Contains('.')).Select(x => x.StartsWith("www.") ? x[4..] : x).Distinct().ToList();
            return list.Count == 0 ? DefaultSites.ToList() : list;
        }

        /// Réponse de Sanctuary (GET /api/sanctuary/focus/status) : verrou Focus en cours et sa fin (ms depuis 1970).
        /// Réponse illisible, ok:false ou verrou fini : (false, 0).
        public static (bool on, long endsAtMs) ParseHub(string json, long nowMs)
        {
            try
            {
                using var d = JsonDocument.Parse(json ?? "");
                var r = d.RootElement;
                if (r.ValueKind != JsonValueKind.Object) return (false, 0);
                if (r.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.False) return (false, 0);
                bool on = r.TryGetProperty("focusLock", out var fl) && fl.ValueKind == JsonValueKind.True;
                long ends = r.TryGetProperty("endsAt", out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out var v) ? v : 0;
                if (!on || ends <= nowMs) return (false, 0);
                return (true, ends);
            }
            catch { return (false, 0); }
        }
    }
}
