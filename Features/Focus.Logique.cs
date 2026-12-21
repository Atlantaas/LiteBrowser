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
            if (left <= TimeSpan.Zero) return "terminée";
            int min = (int)Math.Ceiling(left.TotalMinutes);
            return min < 60 ? $"encore {min} min" : $"encore {min / 60} h {min % 60:00}";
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
