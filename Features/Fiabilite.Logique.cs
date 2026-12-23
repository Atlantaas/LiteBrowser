// Passe « Inégalable », lot L1 : règles pures, testées dans tests/Program.cs (FiabiliteTests).
// - Compte : UNE règle d'arrondi du compte à rebours, la même que home.html (until / minLeft) : minutes entières vers le bas.
// - PrieresCache : horaires du jour et des jours suivants déjà connus, gardés sur le disque (prieres-cache.json) et servis hors ligne.
// - HubPrieres : hub Sanctuary lent ou muet → on garde ses horaires du jour au lieu de passer au calcul.
// - PausePriereClic : un 2e clic à moins de 400 ms est ignoré, et le bouton dit ce qu'il veut (pause / reprise).
// - FermetureRafale : Ctrl+W répété sur le dernier onglet laisse un onglet d'accueil au lieu de fermer la fenêtre.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace LiteCore
{
    public static class Compte
    {
        /// Minutes entières restantes, arrondies vers le bas (jamais en avance sur le compte à rebours à la seconde de l'accueil).
        public static int Minutes(TimeSpan left) => left <= TimeSpan.Zero ? 0 : (int)Math.Floor(left.TotalMinutes);

        /// « maintenant », « dans 31 min », « dans 1 h 05 », « dans 2 jours » : exactement until() de home.html.
        public static string Dans(TimeSpan left)
        {
            int m = Minutes(left);
            if (m < 1) return "maintenant";
            if (m < 60) return $"dans {m} min";
            int h = m / 60, r = m % 60;
            if (h < 24) return $"dans {h} h" + (r > 0 ? $" {r:00}" : "");
            int d = (int)Math.Round(h / 24.0, MidpointRounding.AwayFromZero);
            return $"dans {d} jour" + (d > 1 ? "s" : "");
        }

        /// Fin de la pastille de la tête sous une heure : « 31 min », puis « < 1 min » la dernière minute (même nombre que l'accueil,
        /// qui montre alors « 0:42 » ; « maintenant » reste réservé au recueil, à l'heure exacte).
        public static string Pastille(TimeSpan left) { int m = Minutes(left); return m < 1 ? "< 1 min" : $"{m} min"; }

        /// Délai jusqu'au prochain changement du nombre de minutes affiché (pour remettre la tête à jour pile à ce moment-là).
        public static TimeSpan ProchainChangement(TimeSpan left)
        {
            if (left <= TimeSpan.Zero) return TimeSpan.FromSeconds(60);
            double ms = left.TotalMilliseconds % 60000;
            return TimeSpan.FromMilliseconds(ms < 1 ? 60000 : ms);
        }
    }

    public static class PrieresCache
    {
        public const string Fichier = "prieres-cache.json";
        public const int JoursGardes = 14;
        static readonly (string Key, string Name)[] Noms =
        {
            ("Fajr", "Fajr"), ("Sunrise", "Lever du soleil"), ("Dhuhr", "Dhuhr"), ("Asr", "Asr"), ("Maghrib", "Maghrib"), ("Isha", "Isha"),
        };

        /// Clé d'un calcul : position (4 décimales) et méthode. Une autre ville ou une autre méthode ne lit jamais ces horaires.
        public static string Cle(double lat, double lon, int method) =>
            string.Format(CultureInfo.InvariantCulture, "{0:0.0000},{1:0.0000},{2}", lat, lon, method);

        /// Ajoute (ou remplace) un jour. sorte = « calc » (calcul, avec sa clé) ou « hub » (horaires de Sanctuary).
        /// Les jours d'avant hier sont retirés ; au plus JoursGardes jours par sorte.
        public static string Ajouter(string json, PrayerDay day, string sorte, string cle, DateTime today)
        {
            var jours = Jours(json).Where(j => j.Date >= today.Date.AddDays(-1) && !(j.Date == day.Date.Date && j.Sorte == sorte && j.Cle == (cle ?? ""))).ToList();
            jours.Add((day.Date.Date, sorte, cle ?? "", day));
            jours = jours.GroupBy(j => j.Sorte).SelectMany(g => g.OrderByDescending(j => j.Date).Take(JoursGardes)).OrderBy(j => j.Date).ToList();
            var arr = new JsonArray();
            foreach (var (date, s, c, d) in jours)
            {
                var h = new JsonObject();
                foreach (var t in d.Times) h[t.Key] = t.Time.ToString(@"hh\:mm");
                arr.Add(new JsonObject
                {
                    ["date"] = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ["sorte"] = s, ["cle"] = c,
                    ["ville"] = d.City ?? "", ["source"] = d.Source ?? "", ["hijri"] = d.Hijri ?? "", ["jumua"] = d.Jumua ?? "", ["heures"] = h,
                });
            }
            return new JsonObject { ["v"] = 1, ["jours"] = arr }.ToJsonString();
        }

        /// Jour gardé pour cette date, cette sorte et cette clé ; null s'il n'y en a pas (ou fichier illisible).
        public static PrayerDay Lire(string json, DateTime date, string sorte, string cle) =>
            Jours(json).Where(j => j.Date == date.Date && j.Sorte == sorte && j.Cle == (cle ?? "")).Select(j => j.Day).FirstOrDefault();

        /// L5 : jour du lendemain de <paramref name="now"/> (le 31/12, celui du 01/01 de l'année suivante) ; null s'il n'est pas gardé.
        public static PrayerDay Demain(string json, DateTime now, string sorte, string cle) => Lire(json, now.Date.AddDays(1), sorte, cle);

        static List<(DateTime Date, string Sorte, string Cle, PrayerDay Day)> Jours(string json)
        {
            var list = new List<(DateTime, string, string, PrayerDay)>();
            try
            {
                using var doc = JsonDocument.Parse(json ?? "");
                if (!doc.RootElement.TryGetProperty("jours", out var js) || js.ValueKind != JsonValueKind.Array) return list;
                foreach (var j in js.EnumerateArray())
                {
                    string S(string k) => j.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
                    if (!DateTime.TryParseExact(S("date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) continue;
                    if (!j.TryGetProperty("heures", out var h) || h.ValueKind != JsonValueKind.Object) continue;
                    var day = new PrayerDay { Date = date, City = S("ville"), Source = S("source"), Hijri = S("hijri"), Jumua = S("jumua") };
                    if (day.Jumua.Length == 0) day.Jumua = null;
                    foreach (var (key, name) in Noms)
                    {
                        if (!h.TryGetProperty(key, out var v) || v.ValueKind != JsonValueKind.String) continue;
                        var m = Regex.Match(v.GetString() ?? "", "^(\\d{1,2}):(\\d{2})$");
                        if (m.Success && int.Parse(m.Groups[1].Value) < 24 && int.Parse(m.Groups[2].Value) < 60)
                            day.Times.Add((key, name, new TimeSpan(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), 0)));
                    }
                    // un jour incomplet n'est jamais servi : mieux vaut « hors ligne » que des horaires inventés
                    if (day.Times.Count(t => t.Key != "Sunrise") < 5) continue;
                    list.Add((date, S("sorte"), S("cle"), day));
                }
            }
            catch { }
            return list;
        }
    }

    public static class HubPrieres
    {
        /// Le hub ne répond pas (lent, muet, fermé) : garde-t-on les horaires qu'il a déjà donnés ? Oui s'ils sont ceux d'aujourd'hui.
        public static bool Garder(PrayerDay actuel, DateTime now) =>
            actuel != null && actuel.Date == now.Date && actuel.Source?.StartsWith("Sanctuary") == true && actuel.Times.Count > 0;

        /// Pied de la carte quand on passe au calcul faute de hub : « fermé » seulement si le hub a refusé la connexion.
        public static string Repli(string etat) => etat switch
        {
            "ferme" => "Sanctuary fermé, calcul en attendant · ",
            "perime" => "Sanctuary sans les horaires du jour, calcul en attendant · ",
            _ => "Sanctuary ne répond pas, calcul en attendant · ",
        };
    }

    public static class PausePriereClic
    {
        /// Deux clics plus proches que ça = un double clic : le 2e est ignoré.
        public const int Ecart = 400;

        /// voulu : ce que le bouton affichait (vrai = « Pause prière », faux = « Reprendre le son ») ; null = bascule (ancien message).
        /// Renvoie vrai = lancer la pause, faux = la reprendre, null = ne rien faire.
        public static bool? Decider(bool? voulu, bool enPause, long maintenantMs, long dernierMs)
        {
            if (dernierMs > 0 && maintenantMs - dernierMs < Ecart) return null;
            bool cible = voulu ?? !enPause;
            return cible == enPause ? null : cible;
        }
    }

    public static class FermetureRafale
    {
        /// Un Ctrl+W qui suit le précédent de moins de ça fait partie d'une rafale (touche gardée appuyée, appuis répétés).
        public const int Ecart = 600;

        /// Ctrl+W sur le dernier onglet : vrai = garder la fenêtre (un onglet d'accueil reste) ; faux = fermer comme avant.
        public static bool GarderFenetre(int onglets, bool repetition, long maintenantMs, long dernierCtrlWMs) =>
            onglets <= 1 && (repetition || (dernierCtrlWMs > 0 && maintenantMs - dernierCtrlWMs < Ecart));
    }
}
