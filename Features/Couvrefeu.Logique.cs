// Logique pure du couvre-feu, du minuteur de sommeil et de la tâche du jour (sans WinForms) : testée par tests/Tests.csproj.
// Couvre-feu : pour ceux qui se lèvent tôt. Désactivé par défaut. À l'heure du coucher (21:30 par défaut), les sites
// qui distraient passent par la porte de la Bulle Focus (focus.html) avec un texte de couvre-feu, jusqu'à 4 h du matin.
// Jamais sur Nur Live ni sur les pages intégrées. Une notification douce, une seule, 30 min avant.
// Tâche du jour : une seule ligne, gardée pour la journée (effacée le lendemain, proposée « Reprendre » si pas faite).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace LiteCore
{
    public static class Couvrefeu
    {
        /// Heure du coucher par défaut (départ 5 h moins 7 h 30 de sommeil).
        public static readonly TimeSpan DefaultBed = new(21, 30, 0);
        /// Heure de départ par défaut (texte seulement).
        public static readonly TimeSpan DefaultDepart = new(5, 0, 0);
        /// Fin du couvre-feu : tout seul, à 4 h du matin.
        public static readonly TimeSpan End = new(4, 0, 0);
        /// Notification douce, une seule, tant de minutes avant.
        public const int WarnMinutes = 30;
        /// Durées proposées pour le minuteur de sommeil (minutes).
        public static readonly int[] SleepChoices = { 15, 30, 60 };
        /// Minutes accordées par « 5 min, pas plus » pendant le couvre-feu.
        public const int PassMinutes = 5;

        /// « 21:30 » → 21 h 30. Coucher accepté de 18:00 à 03:00 (sinon la fenêtre jusqu'à 4 h n'a pas de sens) ; illisible → défaut.
        public static TimeSpan ParseBed(string s)
        {
            if (!TryParseHm(s, out var t)) return DefaultBed;
            return t >= new TimeSpan(18, 0, 0) || t <= new TimeSpan(3, 0, 0) ? t : DefaultBed;
        }

        /// « 05:00 » → 5 h. Départ accepté de 03:00 à 11:00 ; illisible → défaut.
        public static TimeSpan ParseDepart(string s)
        {
            if (!TryParseHm(s, out var t)) return DefaultDepart;
            return t >= new TimeSpan(3, 0, 0) && t <= new TimeSpan(11, 0, 0) ? t : DefaultDepart;
        }

        static bool TryParseHm(string s, out TimeSpan t)
        {
            t = default;
            var p = (s ?? "").Trim().Replace('h', ':').Replace('H', ':').Split(':');
            if (p.Length < 1 || p.Length > 2) return false;
            if (!int.TryParse(p[0].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var h)) return false;
            int m = 0;
            if (p.Length == 2 && p[1].Trim().Length > 0 && !int.TryParse(p[1].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out m)) return false;
            if (h < 0 || h > 23 || m < 0 || m > 59) return false;
            t = new TimeSpan(h, m, 0);
            return true;
        }

        /// « 21:30 » (format des réglages et du champ heure).
        public static string Hm(TimeSpan t) => $"{t.Hours:00}:{t.Minutes:00}";

        /// Début de la nuit de couvre-feu en cours (null si on n'est pas dedans). Fenêtre : [coucher ; 4 h suivant[.
        public static DateTime? ActiveStart(DateTime now, TimeSpan bed)
        {
            foreach (var day in new[] { now.Date, now.Date.AddDays(-1) })
            {
                var start = day + bed;
                var end = EndAfter(start);
                if (now >= start && now < end) return start;
            }
            return null;
        }

        /// 4 h du matin qui suit un début de couvre-feu (le jour même si le coucher est après minuit).
        public static DateTime EndAfter(DateTime start)
        {
            var end = start.Date + End;
            return end > start ? end : end.AddDays(1);
        }

        public static bool IsActive(DateTime now, TimeSpan bed) => ActiveStart(now, bed) != null;

        /// Prochain coucher à venir (strictement après maintenant ; celui de demain si on est déjà dedans ou passé).
        public static DateTime NextStart(DateTime now, TimeSpan bed)
        {
            var start = now.Date + bed;
            // coucher après minuit (ex. 00:30) vu depuis la soirée : c'est celui du lendemain
            while (start <= now) start = start.AddDays(1);
            return start;
        }

        /// Clé de la nuit (date du début) : sert à « une seule notification » et à « pas ce soir ».
        public static string NightKey(DateTime start) => start.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

        /// Clé de la nuit qui concerne maintenant : celle en cours, sinon la prochaine.
        public static string CurrentOrNextKey(DateTime now, TimeSpan bed) => NightKey(ActiveStart(now, bed) ?? NextStart(now, bed));

        /// Faut-il envoyer la notification douce ? Une seule par nuit, dans les 30 min qui précèdent le coucher.
        public static bool ShouldWarn(DateTime now, TimeSpan bed, bool enabled, string warnedKey, string skippedKey)
        {
            if (!enabled) return false;
            var next = NextStart(now, bed);
            var key = NightKey(next);
            if (key == warnedKey || key == skippedKey) return false;
            return now >= next.AddMinutes(-WarnMinutes) && now < next;
        }

        /// Couvre-feu appliqué maintenant ? (activé, dans la fenêtre, pas levé pour cette nuit).
        public static bool Applies(DateTime now, TimeSpan bed, bool enabled, string skippedKey)
        {
            if (!enabled) return false;
            var s = ActiveStart(now, bed);
            return s != null && NightKey(s.Value) != skippedKey;
        }

        /// Cette navigation passe-t-elle par la porte du couvre-feu ? Jamais une page intégrée (Nur Live, accueil…),
        /// jamais un site hors liste, jamais un site qui a son passe « 5 min » en cours.
        public static bool ShouldGate(string url, bool applies, IEnumerable<string> sites, IReadOnlyDictionary<string, DateTime> passes, DateTime now, bool local = false)
        {
            if (!applies || local) return false;
            var site = Bulle.MatchHost(url, sites);
            if (site == null) return false;
            return passes == null || !passes.TryGetValue(site, out var until) || until <= now;
        }

        /// Site dont le passe « 5 min » est en cours pour cette adresse (null sinon). Sert à retenir les onglets qui y vont
        /// PENDANT le passe : eux seuls retrouvent la porte à la fin (une page ouverte avant le couvre-feu ne bouge pas).
        public static string PassSiteFor(string url, IReadOnlyDictionary<string, DateTime> passes, DateTime now)
        {
            if (passes == null || passes.Count == 0) return null;
            var site = Bulle.MatchHost(url, passes.Keys);
            return site != null && passes.TryGetValue(site, out var until) && until > now ? site : null;
        }

        /// Perf P2 : navigation INTERNE d'une page (history.pushState de YouTube, Twitch… : pas de NavigationStarting) vers une
        /// autre page du même site : autre chemin, ou autre vidéo (« v= » de YouTube). Un simple ancre (#…), un paramètre
        /// ajouté par la page sur la même vidéo, ou un changement de site ne comptent pas ici.
        public static bool InternalJump(string from, string to)
        {
            if (!Uri.TryCreate(from ?? "", UriKind.Absolute, out var a) || !Uri.TryCreate(to ?? "", UriKind.Absolute, out var b)) return false;
            if (a.Scheme != Uri.UriSchemeHttps && a.Scheme != Uri.UriSchemeHttp || b.Scheme != a.Scheme) return false;
            if (!string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase)) return false;
            static string P(Uri u) { var p = u.AbsolutePath.TrimEnd('/'); return p.Length == 0 ? "/" : p; }
            if (!string.Equals(P(a), P(b), StringComparison.OrdinalIgnoreCase)) return true;
            return QueryValue(a.Query, "v") != QueryValue(b.Query, "v");
        }

        static string QueryValue(string query, string key)
        {
            foreach (var part in (query ?? "").TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                int i = part.IndexOf('=');
                var k = i < 0 ? part : part[..i];
                if (k == key) return i < 0 ? "" : Uri.UnescapeDataString(part[(i + 1)..]);
            }
            return null;
        }

        /// Cette navigation interne passe-t-elle par la porte ? Même règle que <see cref="ShouldGate"/> (liste, passe, pages
        /// intégrées), et seulement pour un vrai saut de page dans un site de la liste.
        public static bool ShouldGateInternal(string from, string to, bool applies, IEnumerable<string> sites, IReadOnlyDictionary<string, DateTime> passes, DateTime now, bool local = false)
            => InternalJump(from, to) && ShouldGate(to, applies, sites, passes, now, local);

        /// Nom affiché d'un site de la liste (« youtube.com » → « YouTube »).
        public static string SiteName(string site) => (site ?? "").Trim().ToLowerInvariant() switch
        {
            "youtube.com" => "YouTube", "twitch.tv" => "Twitch", "tiktok.com" => "TikTok", "instagram.com" => "Instagram",
            "reddit.com" => "Reddit", "x.com" => "X", "twitter.com" => "X", "kick.com" => "Kick", "facebook.com" => "Facebook",
            "netflix.com" => "Netflix", "primevideo.com" => "Prime Video", "disneyplus.com" => "Disney+",
            var s => s,
        };

        /// Sujet du préavis, accordé au verbe : « YouTube, Twitch et les autres sites qui distraient passent », « Reddit passe »,
        /// « les sites qui distraient passent » (liste vide). Les 2 premiers sites de la vraie liste de la Bulle Focus.
        public static string WarnSubject(IEnumerable<string> sites)
        {
            var names = (sites ?? Array.Empty<string>()).Select(SiteName).Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return names.Count switch
            {
                0 => "les sites qui distraient passent",
                1 => names[0] + " passe",
                2 => names[0] + " et " + names[1] + " passent",
                _ => names[0] + ", " + names[1] + " et les autres sites qui distraient passent",
            };
        }

        /// « 21 h 30 », « 5 h », « 0 h 05 ».
        public static string Spoken(TimeSpan t) => t.Minutes == 0 ? $"{t.Hours} h" : $"{t.Hours} h {t.Minutes:00}";

        /// « Couvre-feu : il est 21 h 30, demain départ à 5 h. » (après minuit : « départ à 5 h ce matin »).
        public static string GateText(DateTime now, TimeSpan depart)
        {
            var at = Spoken(new TimeSpan(now.Hour, now.Minute, 0));
            return now.Hour < 12
                ? $"Couvre-feu : il est {at}, départ à {Spoken(depart)} ce matin."
                : $"Couvre-feu : il est {at}, demain départ à {Spoken(depart)}.";
        }

        /// Durée du minuteur de sommeil ramenée à un choix proposé (0 = pas de minuteur).
        public static int CleanSleep(int minutes) => Array.IndexOf(SleepChoices, minutes) >= 0 ? minutes : 0;
    }

    /// Alertes mises de côté pendant une Bulle Focus ou une prière (Features/AlertesCalmes.cs) : texte de l'UNIQUE notification
    /// de fin (Notify n'a qu'un gestionnaire de clic). La nuit, rien n'est gardé : le couvre-feu les jette.
    public static class AlertesRetenues
    {
        public const string Focus = "focus", Priere = "priere";

        /// « pendant ta Bulle Focus », « pendant ta prière », ou "" si la raison est inconnue ou mélangée.
        public static string During(IEnumerable<string> reasons)
        {
            var r = (reasons ?? Enumerable.Empty<string>()).Where(x => !string.IsNullOrEmpty(x)).Distinct().ToList();
            if (r.Count != 1) return "";
            return r[0] == Focus ? "pendant ta Bulle Focus" : r[0] == Priere ? "pendant ta prière" : "";
        }

        /// Titre d'un match retenu, relu au moment de sortir : pas commencé → « dans N min » recalculé (titre gardé si l'heure
        /// n'est plus connue) ; commencé → « a commencé à HH:mm » ; fini ou introuvable → null (rien à dire).
        public static string MatchTitle(M8Match m, string heldTitle, long nowMs, TimeZoneInfo tz)
        {
            if (m == null || m.Status == "finished") return null;
            if (m.Status == "upcoming")
            {
                if (m.TimeUnknown) return heldTitle;
                var mins = (int)Math.Max(1, Math.Round((m.Ts * 1000 - nowMs) / 60000.0));
                return $"M8 vs {m.OpponentShort} dans {mins} min";
            }
            var at = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(m.Ts), tz ?? TimeZoneInfo.Local);
            return $"M8 vs {m.OpponentShort} a commencé à {at:HH\\:mm}";
        }

        /// « Valorant · VCT · Finale » (jeu, tournoi, étape).
        public static string MatchInfo(M8Match m) =>
            $"{M8.Info(m.Game).Label} · {m.Tournament}{(string.IsNullOrEmpty(m.Stage) ? "" : " · " + m.Stage)}";

        /// La notification unique : le match d'abord (avec les lives en plus dans le texte), sinon les lives. (null, null) = rien.
        public static (string Title, string Body) Compose(string matchTitle, string matchInfo, IReadOnlyList<string> liveNames, string during)
        {
            var names = liveNames ?? Array.Empty<string>();
            string Few() => string.Join(", ", names.Take(3)) + (names.Count > 3 ? "…" : "");
            string sp = string.IsNullOrEmpty(during) ? "" : " " + during;
            if (matchTitle != null)
            {
                var body = (string.IsNullOrEmpty(matchInfo) ? "" : matchInfo + " · ")
                    + (names.Count > 0 ? $"en live aussi : {Few()} · " : "")
                    + (sp.Length > 0 ? $"gardé{sp} — " : "")
                    + "clique pour regarder le match.";
                return (matchTitle, body);
            }
            if (names.Count == 0) return (null, null);
            if (names.Count == 1) return ($"{names[0]} est en live", $"Passé en direct{sp}. Clique pour regarder.");
            return ($"{names.Count} chaînes en live{sp}", Few() + " · clique pour les regarder ensemble.");
        }
    }

    public static class TacheDuJour
    {
        public const int MaxLength = 140;

        /// Une seule ligne, sans espaces en trop, coupée à 140 caractères. Vide → "".
        public static string Clean(string s)
        {
            var one = string.Join(" ", (s ?? "").Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
            return one.Length <= MaxLength ? one : one[..MaxLength].TrimEnd();
        }

        public static string DayKey(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        /// État lu dans les réglages pour aujourd'hui : la tâche d'un autre jour est effacée, et proposée « Reprendre »
        /// seulement si elle n'était pas faite et date d'hier.
        public static (string task, bool done, string previous) ForToday(string task, string date, bool done, DateTime today)
        {
            task = Clean(task);
            if (task.Length == 0) return ("", false, "");
            if (date == DayKey(today)) return (task, done, "");
            return ("", false, !done && date == DayKey(today.AddDays(-1)) ? task : "");
        }
    }
}
