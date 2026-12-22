// Logique pure du tri des onglets du soir (façon Arc), sans WinForms : testée par tests/Tests.csproj.
// Un onglet non épinglé que tu n'as pas regardé depuis 24 h (réglable : 12 h, 24 h, 3 jours, jamais) passe tout seul dans
// « Rangés aujourd'hui » (page Historique, Ctrl+H), d'où il se rouvre en un clic.
// DA K2 : désactivé par défaut (« jamais ») ; proposé une seule fois, la première fois qu'au moins 15 onglets n'ont pas été
// regardés depuis plus d'un jour (Offer*). « Ranger maintenant » marche toujours. Jamais rangés : l'onglet affiché, un onglet
// épinglé, privé, qui joue du son, Nur Live / multistream, ou une page avec du texte tapé (HasTypedText).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace LiteCore
{
    public static class Rangement
    {
        /// Délais proposés dans les Réglages (heures ; 0 = jamais).
        public static readonly int[] Choices = { 12, 24, 72, 0 };
        /// DA K2 : « jamais » par défaut (des onglets qui disparaissent seuls après une mise à jour passeraient pour un bug).
        public const int DefaultHours = 0;
        /// Proposition unique : à partir de 15 onglets pas regardés depuis 24 h, « Activer » règle le délai sur 24 h.
        public const int OfferMin = 15, OfferHours = 24;
        /// La liste garde 14 jours et 200 onglets au plus.
        public const int KeepDays = 14, MaxItems = 200;

        /// Ce que le navigateur sait d'un onglet au moment du tri.
        public sealed record TabInfo(string Url, bool Shown, bool Pinned, bool Private, bool Audio, bool NurLive, bool HasInput, DateTime LastSeen);

        /// Un onglet rangé : adresse, titre, heure du rangement (ms depuis 1970).
        public sealed record Item(string Url, string Title, long At);

        /// Délai ramené à un choix connu (valeur illisible : jamais).
        public static int CleanHours(int h) => Choices.Contains(h) ? h : DefaultHours;

        /// Faut-il ranger cet onglet maintenant ? delay <= 0 : jamais (réglage « jamais »).
        public static bool ShouldTidy(TabInfo t, DateTime now, TimeSpan delay)
        {
            if (t == null || delay <= TimeSpan.Zero) return false;
            if (t.Shown || t.Pinned || t.Private || t.Audio || t.NurLive || t.HasInput) return false;
            if (!IsWeb(t.Url)) return false; // accueil, Réglages, Nur Live, about:blank : rien à ranger
            return now - t.LastSeen >= delay;
        }

        /// Page web ordinaire (http/https, hors pages intégrées de LiteBrowser).
        public static bool IsWeb(string url)
        {
            if (!Uri.TryCreate(url ?? "", UriKind.Absolute, out var u)) return false;
            if (u.Scheme != "http" && u.Scheme != "https") return false;
            return !u.Host.Equals("litebrowser.home", StringComparison.OrdinalIgnoreCase);
        }

        /// Ajoute des onglets rangés en tête (le plus récent d'abord), sans doublon d'adresse, puis élague.
        public static List<Item> Add(IEnumerable<Item> list, IEnumerable<Item> added, DateTime now)
        {
            var fresh = (added ?? Enumerable.Empty<Item>()).Where(i => i != null && IsWeb(i.Url)).ToList();
            var urls = new HashSet<string>(fresh.Select(i => i.Url), StringComparer.Ordinal);
            return Prune(fresh.Concat((list ?? Enumerable.Empty<Item>()).Where(i => i != null && !urls.Contains(i.Url))), now);
        }

        /// Garde les 14 derniers jours et 200 onglets au plus, du plus récent au plus ancien.
        public static List<Item> Prune(IEnumerable<Item> list, DateTime now)
        {
            long min = new DateTimeOffset(now.AddDays(-KeepDays)).ToUnixTimeMilliseconds();
            return (list ?? Enumerable.Empty<Item>()).Where(i => i != null && i.At >= min && IsWeb(i.Url))
                .GroupBy(i => i.Url).Select(g => g.OrderByDescending(i => i.At).First())
                .OrderByDescending(i => i.At).Take(MaxItems).ToList();
        }

        /// Faut-il proposer le rangement automatique ? Seulement s'il est désactivé, jamais proposé, et qu'au moins 15 onglets
        /// n'ont pas été regardés depuis plus d'un jour (forgotten : onglets que ShouldTidy rangerait avec un délai de 24 h).
        public static bool ShouldOffer(int hours, bool offered, int forgotten) => hours <= 0 && !offered && forgotten >= OfferMin;

        public const string OfferTitle = "Ranger les onglets oubliés ?";
        public const string OfferYes = "Activer (24 h)", OfferNo = "Non merci";
        /// Texte de la proposition (N ≥ 15).
        public static string OfferText(int n) =>
            $"Tu as {n} onglets que tu n’as pas regardés depuis plus d’un jour. Les ranger tout seuls ? Ils restent rouvrables dans l’Historique.";

        /// « 1 onglet rangé » / « 4 onglets rangés ».
        public static string Notice(int n) => n <= 1 ? "1 onglet rangé" : $"{n} onglets rangés";

        /// Texte du réglage : « après 24 h sans y aller », « jamais ».
        public static string Label(int hours) => hours switch
        {
            0 => "jamais",
            72 => "après 3 jours sans y aller",
            _ => $"après {hours} h sans y aller",
        };

        /// Fichier « rangement.json » : délai choisi, onglets rangés, dernier regard sur les onglets ouverts (adresse → ms),
        /// proposition déjà faite (offered). v = 2 depuis que le défaut est « jamais ».
        public static string Save(int hours, IEnumerable<Item> items, IReadOnlyDictionary<string, long> seen, bool offered = false) =>
            JsonSerializer.Serialize(new
            {
                v = 2,
                hours,
                offered,
                items = (items ?? Enumerable.Empty<Item>()).Select(i => new { url = i.Url, title = i.Title ?? "", at = i.At }).ToArray(),
                seen = seen ?? new Dictionary<string, long>(),
            });

        /// Relit le fichier ; illisible ou absent : jamais, liste vide, pas encore proposé.
        /// Fichier v1 (défaut 24 h, enregistré même sans choix) : 24 h y est lu comme le défaut, donc « jamais » ;
        /// 12 h et 3 jours, forcément choisis, sont gardés (et valent réponse à la proposition).
        public static (int hours, List<Item> items, Dictionary<string, long> seen, bool offered) Load(string json)
        {
            var items = new List<Item>();
            var seen = new Dictionary<string, long>(StringComparer.Ordinal);
            int hours = DefaultHours;
            bool offered = false;
            try
            {
                using var d = JsonDocument.Parse(json ?? "");
                var r = d.RootElement;
                if (r.ValueKind != JsonValueKind.Object) return (hours, items, seen, offered);
                int v = r.TryGetProperty("v", out var ve) && ve.TryGetInt32(out var vv) ? vv : 1;
                if (r.TryGetProperty("hours", out var h) && h.TryGetInt32(out var hv)) hours = CleanHours(hv);
                if (v < 2 && hours == 24) hours = DefaultHours;
                offered = r.TryGetProperty("offered", out var o) && o.ValueKind == JsonValueKind.True;
                if (v < 2 && hours > 0) offered = true;
                if (r.TryGetProperty("items", out var its) && its.ValueKind == JsonValueKind.Array)
                    foreach (var i in its.EnumerateArray())
                    {
                        if (i.ValueKind != JsonValueKind.Object) continue;
                        var url = i.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
                        var title = i.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : "";
                        long at = i.TryGetProperty("at", out var a) && a.TryGetInt64(out var av) ? av : 0;
                        if (IsWeb(url) && at > 0) items.Add(new Item(url, title, at));
                    }
                if (r.TryGetProperty("seen", out var s) && s.ValueKind == JsonValueKind.Object)
                    foreach (var p in s.EnumerateObject())
                        if (p.Value.TryGetInt64(out var ms) && ms > 0) seen[p.Name] = ms;
            }
            catch { /* fichier abîmé : on repart d'une liste vide */ }
            return (hours, items, seen, offered);
        }
    }
}
