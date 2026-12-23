// Logique sans interface graphique : testable sur n'importe quel système (voir tests/).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace LiteCore
{
    // ==================================================================
    //  Adresses et recherche
    // ==================================================================
    public static class UrlTools
    {
        public static bool LooksLikeUrl(string s)
        {
            s = (s ?? "").Trim();
            if (s.Length == 0 || s.Contains(' ')) return false;
            if (s.Contains("://") || s.StartsWith("about:") || s.StartsWith("chrome-extension:")) return true;
            var host = s.Split('/', '?', '#')[0].Split(':')[0];
            if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
            if (host.Count(ch => ch == '.') == 3 && IPAddress.TryParse(host, out _)) return true;
            var parts = host.Split('.');
            if (parts.Length < 2 || parts.Any(p => p.Length == 0)) return false;
            var tld = parts[^1];
            return tld.Length >= 2 && tld.All(char.IsLetter) && Uri.CheckHostName(host) == UriHostNameType.Dns;
        }

        /// Transforme ce que tape l'utilisateur en adresse : site direct ou recherche.
        public static string ToUrl(string text, string searchPrefix)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) return null;
            if (text.Contains("://") || text.StartsWith("about:")) return text;
            if (LooksLikeUrl(text))
            {
                var host = text.Split('/', '?', '#')[0].Split(':')[0];
                bool local = host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || IPAddress.TryParse(host, out _);
                return (local ? "http://" : "https://") + text;
            }
            return searchPrefix + Uri.EscapeDataString(text);
        }

        /// Forme courte pour l'autocomplétion : youtube.com/watch?v=…
        public static string ShortForm(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            var s = url;
            int i = s.IndexOf("://", StringComparison.Ordinal);
            if (i >= 0) s = s[(i + 3)..];
            if (s.StartsWith("www.")) s = s[4..];
            if (s.EndsWith("/")) s = s[..^1];
            return s.Length == 0 || s.Length > 120 ? null : s;
        }

        /// Vrai si l'hôte (ou un de ses parents) est dans la liste : ads.example.com ⊂ example.com
        public static bool HostMatches(string host, ISet<string> list)
        {
            while (!string.IsNullOrEmpty(host))
            {
                if (list.Contains(host)) return true;
                int i = host.IndexOf('.');
                if (i < 0) return false;
                host = host[(i + 1)..];
            }
            return false;
        }
    }

    // ==================================================================
    //  Mises à jour
    // ==================================================================
    public static class VersionTools
    {
        public static Version Norm(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

        public static bool IsTrustedDownload(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps &&
            (u.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
             u.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase));

        /// "v2.3.0" → 2.3.0 ; null si le tag n'est pas une version.
        public static Version ParseTag(string tag)
        {
            var t = (tag ?? "").Trim().TrimStart('v', 'V');
            return Version.TryParse(t, out var v) ? Norm(v) : null;
        }

        /// Lit la réponse JSON de GitHub "releases/latest" : version + lien du .exe si plus récente.
        public static (Version Version, string Url)? NewerRelease(string json, Version current)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var v = ParseTag(root.GetProperty("tag_name").GetString());
            if (v == null || v <= Norm(current)) return null;
            foreach (var a in root.GetProperty("assets").EnumerateArray())
            {
                var name = a.GetProperty("name").GetString() ?? "";
                var url = a.GetProperty("browser_download_url").GetString();
                // On ne télécharge un exe que depuis GitHub, jamais depuis une adresse inattendue
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && IsTrustedDownload(url))
                    return (v, url);
            }
            return null;
        }
    }

    // ==================================================================
    //  Extensions Chrome (.crx)
    // ==================================================================
    public static class Crx
    {
        static readonly JsonDocumentOptions JsonOpts = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

        public static string ParseStoreId(string text)
        {
            var m = Regex.Match(text ?? "", "(?<![a-p])[a-p]{32}(?![a-p])");
            return m.Success ? m.Value : null;
        }

        public static string DownloadUrl(string storeId) =>
            "https://clients2.google.com/service/update2/crx?response=redirect&prodversion=131.0" +
            "&acceptformat=crx2,crx3&x=id%3D" + storeId + "%26uc";

        /// Position du zip à l'intérieur d'un fichier .crx (formats 2 et 3).
        public static int ZipOffset(byte[] crx)
        {
            if (crx == null || crx.Length < 16 || crx[0] != 'C' || crx[1] != 'r' || crx[2] != '2' || crx[3] != '4')
                throw new InvalidDataException("Ce n’est pas une extension Chrome valide.");
            int version = BitConverter.ToInt32(crx, 4);
            int offset = version == 3
                ? 12 + BitConverter.ToInt32(crx, 8)
                : 16 + BitConverter.ToInt32(crx, 8) + BitConverter.ToInt32(crx, 12);
            if (offset <= 0 || offset >= crx.Length) throw new InvalidDataException("Extension corrompue.");
            return offset;
        }

        /// Décompresse l'extension dans folder (et retire _metadata, refusé par le moteur).
        public static void Extract(byte[] crx, string folder)
        {
            int start = ZipOffset(crx);
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            Directory.CreateDirectory(folder);
            using (var zip = new ZipArchive(new MemoryStream(crx, start, crx.Length - start)))
                zip.ExtractToDirectory(folder, true);
            var meta = Path.Combine(folder, "_metadata");
            if (Directory.Exists(meta)) Directory.Delete(meta, true);
        }

        public static async Task DownloadAsync(string storeId, string folder)
        {
            using var http = Net.Client(TimeSpan.FromMinutes(3), chromeUa: true);
            var bytes = await http.GetByteArrayAsync(DownloadUrl(storeId));
            Extract(bytes, folder);
        }

        public static string ResolveMessage(string folder, string value, string defaultLocale)
        {
            if (value == null || !value.StartsWith("__MSG_") || !value.EndsWith("__")) return value;
            var key = value[6..^2];
            foreach (var loc in new[] { "fr", defaultLocale, "en" }.Where(x => x != null).Distinct())
            {
                var f = Path.Combine(folder, "_locales", loc, "messages.json");
                if (!File.Exists(f)) continue;
                try
                {
                    using var d = JsonDocument.Parse(File.ReadAllText(f), JsonOpts);
                    foreach (var p in d.RootElement.EnumerateObject())
                        if (p.Name.Equals(key, StringComparison.OrdinalIgnoreCase) && p.Value.TryGetProperty("message", out var msg))
                            return msg.GetString();
                }
                catch { }
            }
            return value;
        }

        public record ManifestInfo(string Name, string Popup, string IconPath);

        public static ManifestInfo ReadManifest(string folder)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "manifest.json")), JsonOpts);
            var root = doc.RootElement;
            var raw = root.TryGetProperty("name", out var n) ? n.GetString() : null;
            var loc = root.TryGetProperty("default_locale", out var dl) ? dl.GetString() : null;
            var name = ResolveMessage(folder, raw, loc);

            string popup = null;
            foreach (var key in new[] { "action", "browser_action", "page_action" })
                if (root.TryGetProperty(key, out var a) && a.ValueKind == JsonValueKind.Object &&
                    a.TryGetProperty("default_popup", out var p) && p.ValueKind == JsonValueKind.String)
                { popup = p.GetString().TrimStart('/'); break; }

            string icon = null;
            if (root.TryGetProperty("icons", out var icons) && icons.ValueKind == JsonValueKind.Object)
            {
                var best = icons.EnumerateObject()
                    .Select(x => (Size: int.TryParse(x.Name, out var s) ? s : 0, Path: x.Value.GetString()))
                    .OrderBy(x => Math.Abs(x.Size - 32)).FirstOrDefault();
                if (best.Path != null)
                {
                    var file = Path.Combine(folder, best.Path.TrimStart('/'));
                    if (File.Exists(file)) icon = file;
                }
            }
            return new ManifestInfo(name, popup, icon);
        }
    }

    // ==================================================================
    //  Réseau
    // ==================================================================
    public static class Net
    {
        public const string Ua = "LiteBrowser/3 (+https://github.com/Atlantaas/LiteBrowser)";
        const string ChromeUa = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

        public static HttpClient Client(TimeSpan timeout, bool chromeUa = false)
        {
            var h = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate })
            { Timeout = timeout };
            h.DefaultRequestHeaders.UserAgent.ParseAdd(chromeUa ? ChromeUa : Ua);
            h.DefaultRequestHeaders.AcceptEncoding.ParseAdd("gzip");
            return h;
        }
    }

    // ==================================================================
    //  Horaires de prière (API Aladhan)
    // ==================================================================
    public class PrayerDay
    {
        public DateTime Date;
        public string City;
        public string Hijri;
        public string Jumua;      // heure de la Jumu'a (mosquée)
        public string Source;     // « calcul » ou nom de la mosquée
        public List<(string Key, string Name, TimeSpan Time)> Times = new();
        /// L5 : horaires du lendemain déjà connus (cache, calendrier de la mosquée gardé) : le Fajr d'après ʿIshāʾ en vient.
        public PrayerDay Lendemain;
        /// L5 : Fajr de demain donné par le hub Sanctuary (« at » lu après ʿIshāʾ), quand le jour entier n'est pas connu.
        public TimeSpan? FajrLendemain;
    }

    /// L5 : prochaine prière. Demain = elle tombe le lendemain ; Estimee = heure du Fajr d'aujourd'hui reportée (lendemain inconnu).
    public readonly record struct Prochaine(string Key, string Name, DateTime At, bool Demain, bool Estimee);

    public static class Prayers
    {
        public static readonly (int Id, string Name)[] Methods =
        {
            (12, "France – UOIF (12°)"),
            (3, "Ligue islamique mondiale"),
            (4, "Umm al-Qura (La Mecque)"),
            (5, "Égypte"),
            (2, "ISNA (Amérique du Nord)"),
        };

        static readonly (string Key, string Name)[] Names =
        {
            ("Fajr", "Fajr"), ("Sunrise", "Lever du soleil"), ("Dhuhr", "Dhuhr"),
            ("Asr", "Asr"), ("Maghrib", "Maghrib"), ("Isha", "Isha"),
        };

        static readonly string[] HijriMonths =
        {
            "Mouharram", "Safar", "Rabi al-Awwal", "Rabi ath-Thani", "Joumada al-Oula", "Joumada ath-Thania",
            "Rajab", "Chaabane", "Ramadan", "Chawwal", "Dhou al-Qi'da", "Dhou al-Hijja",
        };

        /// Date hégirienne en français (calendrier Umm al-Qura, ajustement en jours possible).
        public static string HijriFr(DateTime date, int adjustDays = 0)
        {
            try
            {
                var cal = new UmAlQuraCalendar();
                var d = date.Date.AddDays(adjustDays);
                return $"{cal.GetDayOfMonth(d)} {HijriMonths[cal.GetMonth(d) - 1]} {cal.GetYear(d)}";
            }
            catch { return null; }
        }

        public static string ApiUrl(DateTime date, double lat, double lon, int method) =>
            string.Format(CultureInfo.InvariantCulture,
                "https://api.aladhan.com/v1/timings/{0:dd-MM-yyyy}?latitude={1:0.####}&longitude={2:0.####}&method={3}",
                date, lat, lon, method);

        /// Horaires donnés par Sanctuary (GET 127.0.0.1:3847/api/sanctuary/prayer) : une seule heure partout sur le PC.
        /// null si Sanctuary n'a pas d'horaires (ok:false), réponse illisible, ou moins de 5 prières lisibles.
        public static PrayerDay ParseSanctuary(string json, DateTime date, DateTime? lu = null)
        {
            try
            {
                using var doc = JsonDocument.Parse(json ?? "");
                var r = doc.RootElement;
                if (r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("ok", out var ok) || ok.ValueKind != JsonValueKind.True) return null;
                if (!r.TryGetProperty("times", out var t) || t.ValueKind != JsonValueKind.Object) return null;
                var day = new PrayerDay
                {
                    Date = date.Date,
                    City = r.TryGetProperty("city", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : "",
                    Source = "Sanctuary" + (r.TryGetProperty("method", out var me) && me.ValueKind == JsonValueKind.String && me.GetString().Length > 0 ? " (" + me.GetString() + ")" : ""),
                    Hijri = HijriFr(date), // v5.0.3 : le hub ne donne pas la date hégirienne → calendrier Umm al-Qura local
                };
                foreach (var (key, name) in Names)
                {
                    if (!t.TryGetProperty(key, out var v) || v.ValueKind != JsonValueKind.String) continue;
                    var m = Regex.Match(v.GetString() ?? "", "^(\\d{1,2}):(\\d{2})");
                    if (m.Success && int.Parse(m.Groups[1].Value) < 24 && int.Parse(m.Groups[2].Value) < 60)
                        day.Times.Add((key, name, new TimeSpan(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), 0)));
                }
                if (day.Times.Count(x => x.Key != "Sunrise") < 5) return null;
                // L5 : lu après ʿIshāʾ, le « at » du hub (prochaine = Fajr) est le Fajr de demain de Sanctuary
                var isha = day.Times.Where(x => x.Key == "Isha").Select(x => (TimeSpan?)x.Time).FirstOrDefault();
                if (lu is DateTime l && l.Date == date.Date && isha is TimeSpan ti && l.TimeOfDay > ti
                    && (r.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : "") == "Fajr"
                    && r.TryGetProperty("at", out var at) && at.ValueKind == JsonValueKind.String)
                {
                    var ma = Regex.Match(at.GetString() ?? "", "^(\\d{1,2}):(\\d{2})$");
                    if (ma.Success && int.Parse(ma.Groups[1].Value) < 24 && int.Parse(ma.Groups[2].Value) < 60)
                        day.FajrLendemain = new TimeSpan(int.Parse(ma.Groups[1].Value), int.Parse(ma.Groups[2].Value), 0);
                }
                return day;
            }
            catch { return null; }
        }

        /// Les horaires du hub sont-ils ceux d'aujourd'hui ? Le hub ne garde pas de date : l'appli Sanctuary y pousse
        /// « at » (prochaine prière) et « countdown » (temps restant). Si l'appli est fermée depuis la veille, le compte à rebours
        /// ne colle plus à l'heure qu'il est → données périmées. Un champ « date » (yyyy-MM-dd), s'il existe un jour, est prioritaire.
        /// Sans ces champs, on ne peut pas savoir : on fait confiance.
        public static bool SanctuaryFresh(string json, DateTime now)
        {
            try
            {
                using var doc = JsonDocument.Parse(json ?? "");
                var r = doc.RootElement;
                if (r.ValueKind != JsonValueKind.Object) return false;
                if (r.TryGetProperty("date", out var d) && d.ValueKind == JsonValueKind.String && d.GetString().Length >= 10)
                    return d.GetString()[..10] == now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (!r.TryGetProperty("at", out var at) || at.ValueKind != JsonValueKind.String) return true;
                if (!r.TryGetProperty("countdown", out var cd) || cd.ValueKind != JsonValueKind.String) return true;
                var ma = Regex.Match(at.GetString() ?? "", "^(\\d{1,2}):(\\d{2})");
                var mc = Regex.Match(cd.GetString() ?? "", "^(\\d{1,2}):(\\d{2})(?::(\\d{2}))?$");
                if (!ma.Success || !mc.Success) return true;
                var next = now.Date + new TimeSpan(int.Parse(ma.Groups[1].Value), int.Parse(ma.Groups[2].Value), 0);
                if (next < now.AddMinutes(-1)) next = next.AddDays(1); // Fajr de demain
                var left = new TimeSpan(int.Parse(mc.Groups[1].Value), int.Parse(mc.Groups[2].Value), mc.Groups[3].Success ? int.Parse(mc.Groups[3].Value) : 0);
                return Math.Abs(((next - now) - left).TotalMinutes) <= 3;
            }
            catch { return false; }
        }

        public static PrayerDay Parse(string json, DateTime date, string city)
        {
            using var doc = JsonDocument.Parse(json);
            var data = doc.RootElement.GetProperty("data");
            var t = data.GetProperty("timings");
            var day = new PrayerDay { Date = date.Date, City = city };
            foreach (var (key, name) in Names)
            {
                // Les heures peuvent être "06:10" ou "06:10 (CET)"
                var raw = t.GetProperty(key).GetString() ?? "";
                var m = Regex.Match(raw, "(\\d{1,2}):(\\d{2})");
                if (m.Success)
                    day.Times.Add((key, name, new TimeSpan(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), 0)));
            }
            try
            {
                var h = data.GetProperty("date").GetProperty("hijri");
                int month = h.GetProperty("month").GetProperty("number").GetInt32();
                day.Hijri = $"{int.Parse(h.GetProperty("day").GetString())} {HijriMonths[month - 1]} {h.GetProperty("year").GetString()}";
            }
            catch { }
            return day;
        }

        /// Prochaine prière (hors lever du soleil). Après Isha : Fajr du lendemain.
        /// L1 : les heures sont posées sur AUJOURD'HUI (comme prayerInfo() de l'accueil), jamais sur la date du jour gardé :
        /// un jour d'hier encore en mémoire après minuit ne donne plus une heure déjà passée.
        /// L5 : une seule source pour la tête, sa bulle, l'accueil, le menu, les Réglages et le recueil (la page reçoit le même lendemain).
        public static (string Name, DateTime At) Next(PrayerDay day, DateTime now)
        {
            var s = Suivante(day, now);
            return (s.Name, s.At);
        }

        /// L5 : après ʿIshāʾ, le Fajr du lendemain vient des horaires du lendemain (Lendemain daté de demain, sinon le « at » du hub
        /// lu ce soir) ; sans eux, l'heure d'aujourd'hui est reportée et marquée Estimee (jamais annoncée comme celle de demain).
        public static Prochaine Suivante(PrayerDay day, DateTime now)
        {
            var five = day.Times.Where(x => x.Key != "Sunrise").ToList();
            foreach (var p in five)
            {
                var at = now.Date + p.Time;
                if (at > now) return new Prochaine(p.Key, p.Name, at, false, false);
            }
            var fajr = five.FirstOrDefault();
            var demain = now.Date.AddDays(1);
            if (day.Lendemain is PrayerDay l && l.Date.Date == demain && l.Times.FirstOrDefault(t => t.Key == fajr.Key) is { Name: not null } lf)
                return new Prochaine(lf.Key, lf.Name, demain + lf.Time, true, false);
            if (day.Date.Date == now.Date && day.FajrLendemain is TimeSpan hub)
                return new Prochaine(fajr.Key, fajr.Name, demain + hub, true, false);
            return new Prochaine(fajr.Key, fajr.Name, demain + fajr.Time, true, true);
        }

        /// L5 : minuit passé, le lendemain déjà connu devient le jour (sans attendre la relecture : même heure avant et après minuit).
        public static PrayerDay DuMoment(PrayerDay day, DateTime now) =>
            day != null && day.Date.Date < now.Date && day.Lendemain is PrayerDay l && l.Date.Date == now.Date && l.Times.Count > 0 ? l : day;

        /// L5 : Fajr dont l'heure de demain n'est pas connue (bulle, accueil) : « Fajr ~ 06:58 (heure d’aujourd’hui) ».
        public static string LibelleEstime(string name, DateTime at) => $"{name} ~ {at:HH\\:mm} (heure d’aujourd’hui)";

        /// L5 : forme courte de la pastille : « Fajr ~06:58 ».
        public static string PastilleEstimee(string name, DateTime at) => $"{name} ~{at:HH\\:mm}";

        /// L5 : mêmes cinq prières à la minute (un calendrier gardé n'est pris pour demain que s'il donne aujourd'hui les heures du hub).
        public static bool MemesHeures(PrayerDay a, PrayerDay b)
        {
            if (a == null || b == null) return false;
            var x = a.Times.Where(t => t.Key != "Sunrise").Select(t => (t.Key, t.Time)).ToList();
            var y = b.Times.Where(t => t.Key != "Sunrise").Select(t => (t.Key, t.Time)).ToList();
            return x.Count == 5 && x.SequenceEqual(y);
        }

        /// L1 : horaires d'un jour passé encore en mémoire (pas de réseau ni de hub depuis minuit) : on ne les annonce pas comme du jour.
        public static bool Perime(PrayerDay day, DateTime now) => day != null && day.Date.Date < now.Date;

        /// « horaires d'hier », « horaires du 20/12 ».
        public static string LibelleAncien(PrayerDay day, DateTime now) =>
            day.Date.Date == now.Date.AddDays(-1) ? "horaires d’hier" : "horaires du " + day.Date.ToString("dd/MM", CultureInfo.InvariantCulture);

        /// Localisation approximative par l'adresse IP (aucune autorisation demandée).
        public static async Task<(double Lat, double Lon, string City)?> LocateByIpAsync()
        {
            using var http = Net.Client(TimeSpan.FromSeconds(10));
            var json = await http.GetStringAsync("https://ipwho.is/?fields=success,city,latitude,longitude");
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (r.TryGetProperty("success", out var ok) && ok.ValueKind == JsonValueKind.False) return null;
            return (r.GetProperty("latitude").GetDouble(), r.GetProperty("longitude").GetDouble(), r.GetProperty("city").GetString());
        }

        /// Trouve une ville par son nom (Open-Meteo, gratuit, sans clé).
        public static async Task<(double Lat, double Lon, string City)?> GeocodeAsync(string name)
        {
            using var http = Net.Client(TimeSpan.FromSeconds(10));
            var json = await http.GetStringAsync(
                "https://geocoding-api.open-meteo.com/v1/search?count=1&language=fr&name=" + Uri.EscapeDataString(name));
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("results", out var res) || res.GetArrayLength() == 0) return null;
            var r = res[0];
            var label = r.GetProperty("name").GetString();
            if (r.TryGetProperty("country_code", out var cc)) label += ", " + cc.GetString();
            return (r.GetProperty("latitude").GetDouble(), r.GetProperty("longitude").GetDouble(), label);
        }

        public static async Task<PrayerDay> FetchAsync(DateTime date, double lat, double lon, int method, string city)
        {
            using var http = Net.Client(TimeSpan.FromSeconds(15));
            var json = await http.GetStringAsync(ApiUrl(date, lat, lon, method));
            return Parse(json, date, city);
        }
    }

    // ==================================================================
    //  Horaires de la mosquée (page publique Mawaqit) et ajustements
    // ==================================================================
    public static class Mawaqit
    {
        static readonly string[] Keys = { "Fajr", "Sunrise", "Dhuhr", "Asr", "Maghrib", "Isha" };
        static readonly string[] Names = { "Fajr", "Lever du soleil", "Dhuhr", "Asr", "Maghrib", "Isha" };

        /// « mawaqit.net/fr/ma-mosquee », un lien complet ou juste le nom court → adresse de la page.
        public static string NormalizeUrl(string input)
        {
            var s = (input ?? "").Trim();
            if (s.Length == 0) return null;
            var m = Regex.Match(s, @"mawaqit\.net/(?:[a-z]{2}/)?(?:w/|m/)?([a-z0-9][a-z0-9-]{2,120})", RegexOptions.IgnoreCase);
            string slug = m.Success ? m.Groups[1].Value : Regex.IsMatch(s, "^[a-z0-9][a-z0-9-]{2,120}$", RegexOptions.IgnoreCase) ? s : null;
            if (slug == null || slug is "fr" or "en" or "api" or "mosque" or "search") return null;
            return "https://mawaqit.net/fr/" + slug.ToLowerInvariant();
        }

        /// Extrait l'objet JSON « confData » de la page de la mosquée.
        public static JsonDocument ReadConf(string html)
        {
            var m = Regex.Match(html ?? "", @"(?:var|let|const)\s+confData\s*=\s*\{");
            if (!m.Success) return null;
            int start = m.Index + m.Length - 1, depth = 0;
            bool inStr = false, esc = false;
            for (int i = start; i < html.Length; i++)
            {
                char c = html[i];
                if (inStr)
                {
                    if (esc) esc = false;
                    else if (c == '\\') esc = true;
                    else if (c == '"') inStr = false;
                    continue;
                }
                if (c == '"') inStr = true;
                else if (c == '{') depth++;
                else if (c == '}' && --depth == 0) return JsonDocument.Parse(html.Substring(start, i - start + 1));
            }
            return null;
        }

        static bool TryTime(string s, out TimeSpan t)
        {
            t = default;
            var m = Regex.Match(s ?? "", @"^(\d{1,2}):(\d{2})");
            if (!m.Success) return false;
            t = new TimeSpan(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), 0);
            return true;
        }

        /// Horaires du jour : calendrier annuel de la mosquée, sinon horaires affichés aujourd'hui.
        public static PrayerDay Parse(string html, DateTime date)
        {
            using var conf = ReadConf(html) ?? throw new InvalidDataException("Ce n’est pas une page de mosquée Mawaqit.");
            var r = conf.RootElement;
            string name = r.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : "Ma mosquée";
            var list = new List<string>();
            if (r.TryGetProperty("calendar", out var cal) && cal.ValueKind == JsonValueKind.Array && cal.GetArrayLength() >= date.Month)
            {
                var month = cal[date.Month - 1];
                if (month.ValueKind == JsonValueKind.Object && month.TryGetProperty(date.Day.ToString(CultureInfo.InvariantCulture), out var day) && day.ValueKind == JsonValueKind.Array)
                    foreach (var x in day.EnumerateArray()) list.Add(x.GetString());
            }
            if (list.Count < 6 && r.TryGetProperty("times", out var tm) && tm.ValueKind == JsonValueKind.Array && tm.GetArrayLength() >= 5)
            {
                var five = tm.EnumerateArray().Select(x => x.GetString()).ToList();
                var shuruq = r.TryGetProperty("shuruq", out var sh) ? sh.GetString() : null;
                list = new List<string> { five[0], shuruq, five[1], five[2], five[3], five[4] };
            }
            var dayOut = new PrayerDay { Date = date.Date, City = name, Source = name, Hijri = Prayers.HijriFr(date, r.TryGetProperty("hijriAdjustment", out var adj) && adj.TryGetInt32(out var a) ? a : 0) };
            for (int i = 0; i < Keys.Length && i < list.Count; i++)
                if (TryTime(list[i], out var t)) dayOut.Times.Add((Keys[i], Names[i], t));
            if (dayOut.Times.Count(t => t.Key != "Sunrise") < 5) throw new InvalidDataException("Horaires introuvables sur la page de la mosquée.");
            if (r.TryGetProperty("jumua", out var j) && j.ValueKind == JsonValueKind.String && TryTime(j.GetString(), out _)) dayOut.Jumua = j.GetString();
            return dayOut;
        }

        public static async Task<PrayerDay> FetchAsync(string url, DateTime date) => Parse(await FetchPageAsync(url), date);

        public static async Task<string> FetchPageAsync(string url)
        {
            using var http = Net.Client(TimeSpan.FromSeconds(15), chromeUa: true);
            return await http.GetStringAsync(url);
        }

        /// « https://mawaqit.net/fr/ma-mosquee » → « ma-mosquee » (null si ce n'est pas une mosquée Mawaqit).
        public static string SlugOf(string url)
        {
            var n = NormalizeUrl(url);
            return n == null ? null : n[(n.LastIndexOf('/') + 1)..];
        }

        /// Calendrier annuel de la page (12 mois → { "jour": [fajr, chourouq, dhuhr, ʿaṣr, maghrib, ʿishāʾ] }) mis en JSON
        /// au même format que le fichier de Sanctuary (mosque-calendar.json) ; null si la page n'en a pas.
        public static string CalendarJson(string html, string slug)
        {
            try
            {
                using var conf = ReadConf(html);
                if (conf == null || !conf.RootElement.TryGetProperty("calendar", out var cal) || cal.ValueKind != JsonValueKind.Array || cal.GetArrayLength() != 12) return null;
                var r = conf.RootElement;
                return JsonSerializer.Serialize(new
                {
                    slug,
                    name = r.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : "",
                    fetchedAt = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                    calendar = cal,
                    jumua = r.TryGetProperty("jumua", out var j) && j.ValueKind == JsonValueKind.String ? j.GetString() : null,
                });
            }
            catch { return null; }
        }

        /// Horaires d'un jour lus dans un calendrier Mawaqit gardé sur le disque (celui de Sanctuary ou le nôtre) :
        /// les vrais horaires de la mosquée même quand mawaqit.net est illisible. null si autre mosquée, jour absent ou illisible.
        public static PrayerDay FromCalendar(string json, DateTime date, string wantSlug, string sourceLabel)
        {
            try
            {
                using var doc = JsonDocument.Parse(json ?? "");
                var r = doc.RootElement;
                if (r.ValueKind != JsonValueKind.Object) return null;
                var slug = r.TryGetProperty("slug", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
                if (wantSlug != null && slug != null && !string.Equals(slug, wantSlug, StringComparison.OrdinalIgnoreCase)) return null;
                if (!r.TryGetProperty("calendar", out var cal) || cal.ValueKind != JsonValueKind.Array || cal.GetArrayLength() < date.Month) return null;
                // Perf P2 : le calendrier n'a pas d'année. Il est celui de l'année de sa lecture (fetchedAt) : lu une autre année,
                // un jour peut tomber de l'autre côté d'un changement d'heure (dates différentes d'une année à l'autre).
                if (!r.TryGetProperty("fetchedAt", out var fa) || fa.ValueKind != JsonValueKind.String
                    || !DateTime.TryParse(fa.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var fetched)) return null;
                var times = DayTimes(cal, date.Month, date.Day);
                if (times == null) return null;
                if (fetched.Year != date.Year)
                {
                    int shift = YearShift(cal, fetched.Year, date);
                    if (shift == int.MinValue) return null; // pas sûr : le hub puis le calcul prennent la main
                    for (int i = 0; i < times.Length; i++) if (times[i] is TimeSpan v) times[i] = v + TimeSpan.FromMinutes(shift);
                }
                string name = r.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String && n.GetString().Length > 0 ? n.GetString() : "Ma mosquée";
                var dayOut = new PrayerDay { Date = date.Date, City = name, Source = name + " · " + sourceLabel, Hijri = Prayers.HijriFr(date) };
                for (int i = 0; i < Keys.Length && i < times.Length; i++)
                    if (times[i] is TimeSpan t && t >= TimeSpan.Zero && t < TimeSpan.FromDays(1)) dayOut.Times.Add((Keys[i], Names[i], t));
                if (dayOut.Times.Count(t => t.Key != "Sunrise") < 5) return null;
                if (r.TryGetProperty("jumua", out var j) && j.ValueKind == JsonValueKind.String && TryTime(j.GetString(), out _)) dayOut.Jumua = j.GetString();
                return dayOut;
            }
            catch { return null; }
        }

        /// Les 6 horaires d'un jour du calendrier (null si le jour manque ; une case illisible reste null).
        static TimeSpan?[] DayTimes(JsonElement cal, int month, int day)
        {
            if (cal.GetArrayLength() < month) return null;
            var m = cal[month - 1];
            if (m.ValueKind != JsonValueKind.Object || !m.TryGetProperty(day.ToString(CultureInfo.InvariantCulture), out var d) || d.ValueKind != JsonValueKind.Array) return null;
            return d.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String && TryTime(x.GetString(), out var t) ? t : (TimeSpan?)null).ToArray();
        }

        /// Heure d'été européenne (France) : du dernier dimanche de mars au dernier dimanche d'octobre (jour du changement compris
        /// côté nouvelle heure : il a lieu à 2 h ou 3 h, avant toutes les prières).
        public static bool HeureEte(DateTime d) => d.Date >= LastSunday(d.Year, 3) && d.Date < LastSunday(d.Year, 10);

        public static DateTime LastSunday(int year, int month)
        {
            var d = new DateTime(year, month, DateTime.DaysInMonth(year, month));
            return d.AddDays(-(int)d.DayOfWeek);
        }

        /// Décalage en minutes à appliquer aux horaires du calendrier de l'année <paramref name="calYear"/> lus pour <paramref name="date"/>
        /// (une autre année) : 0, +60 ou -60. int.MinValue si ce n'est pas sûr (on refuse plutôt que d'afficher 1 h d'écart).
        /// Sûr seulement si le calendrier suit l'heure d'été européenne de son année (le lever du soleil saute d'1 h aux deux
        /// changements) ou n'a pas d'heure d'été du tout ; et, pour un jour tombé de l'autre côté, si les 6 horaires sautent
        /// tous d'1 h au changement de l'année du calendrier (une mosquée qui fixe Dhuhr à 13 h l'hiver ne se corrige pas : refus).
        public static int YearShift(JsonElement cal, int calYear, DateTime date)
        {
            if (cal.ValueKind != JsonValueKind.Array || cal.GetArrayLength() != 12) return int.MinValue;
            int? Jump(DateTime day, int col)
            {
                var a = DayTimes(cal, day.AddDays(-1).Month, day.AddDays(-1).Day);
                var b = DayTimes(cal, day.Month, day.Day);
                if (a == null || b == null || a.Length <= col || b.Length <= col || a[col] == null || b[col] == null) return null;
                return (int)Math.Round((b[col].Value - a[col].Value).TotalMinutes);
            }
            static bool Near(int? v, int want) => v != null && Math.Abs(v.Value - want) <= 5;
            var spring = LastSunday(calYear, 3);
            var autumn = LastSunday(calYear, 10);
            if (!(Near(Jump(spring, 1), 60) && Near(Jump(autumn, 1), -60)))
            {
                // pas d'heure d'été du tout : le lever du soleil ne saute jamais de plus de 10 min d'un jour à l'autre
                var start = new DateTime(calYear, 1, 2);
                for (var d = start; d.Year == calYear; d = d.AddDays(1))
                {
                    var j = Jump(d, 1);
                    if (j == null || Math.Abs(j.Value) > 10) return int.MinValue;
                }
                return 0;
            }
            if (date.Month == 2 && date.Day == 29 && !DateTime.IsLeapYear(calYear)) return int.MinValue;
            bool eteCal = HeureEte(new DateTime(calYear, date.Month, date.Day));
            bool eteDate = HeureEte(date);
            if (eteCal == eteDate) return 0;
            int shift = eteDate ? 60 : -60;
            // le changement de l'année du calendrier qui sépare ce jour : tous les horaires doivent y sauter d'1 h
            var change = date.Month <= 6 ? spring : autumn;
            int want = change == spring ? 60 : -60;
            for (int col = 0; col < Keys.Length; col++)
                if (!Near(Jump(change, col), want)) return int.MinValue;
            return shift;
        }
    }

    public static class PrayerAdjust
    {
        /// « Fajr:5,Isha:-3 » → décalages en minutes.
        public static Dictionary<string, int> ParseOffsets(string s)
        {
            var d = new Dictionary<string, int>();
            foreach (var part in (s ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Split(':');
                if (kv.Length == 2 && int.TryParse(kv[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v != 0)
                    d[kv[0].Trim()] = Math.Clamp(v, -120, 120);
            }
            return d;
        }

        public static string Format(Dictionary<string, int> d) =>
            string.Join(",", d.Where(kv => kv.Value != 0).Select(kv => kv.Key + ":" + kv.Value.ToString(CultureInfo.InvariantCulture)));

        /// Applique les décalages (le lever du soleil n'est jamais décalé).
        public static PrayerDay Apply(PrayerDay day, Dictionary<string, int> offsets)
        {
            if (day == null || offsets == null || offsets.Count == 0) return day;
            for (int i = 0; i < day.Times.Count; i++)
            {
                var (key, name, time) = day.Times[i];
                if (offsets.TryGetValue(key, out var m) && key != "Sunrise")
                {
                    var t = time.Add(TimeSpan.FromMinutes(m));
                    if (t < TimeSpan.Zero) t = TimeSpan.Zero;
                    if (t >= TimeSpan.FromDays(1)) t = new TimeSpan(23, 59, 0);
                    day.Times[i] = (key, name, t);
                }
            }
            return day;
        }
    }

    // ==================================================================
    //  Sites sans bloqueur (exceptions choisies depuis le bouclier)
    // ==================================================================
    public static class SiteList
    {
        /// Hôte « lisible » d'une adresse : www. retiré, minuscules. null si ce n'est pas une page web.
        public static string Host(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) return null;
            var h = u.Host.ToLowerInvariant();
            return h.StartsWith("www.") ? h[4..] : h;
        }

        public static HashSet<string> Parse(string s) =>
            new((s ?? "").Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim().ToLowerInvariant()).Where(x => x.Contains('.')), StringComparer.OrdinalIgnoreCase);

        public static string Format(IEnumerable<string> hosts) => string.Join(",", hosts.OrderBy(x => x, StringComparer.Ordinal));

        /// Vrai si la page (ou un de ses domaines parents) est dans la liste.
        public static bool Contains(ISet<string> list, string pageUrl)
        {
            var h = Host(pageUrl);
            return h != null && UrlTools.HostMatches(h, list);
        }
    }

    // ==================================================================
    //  Réglages par site : zoom retenu et autorisations (caméra, micro…)
    // ==================================================================
    public sealed class SitePrefs
    {
        /// Niveaux de zoom (les mêmes que Chrome et Edge).
        public static readonly double[] ZoomSteps = { 0.25, 0.33, 0.5, 0.67, 0.75, 0.8, 0.9, 1, 1.1, 1.25, 1.5, 1.75, 2, 2.5, 3, 4, 5 };

        /// Zoom par site (www. retiré) ; un site à 100 % n'est pas noté.
        public readonly SortedDictionary<string, double> Zoom = new(StringComparer.OrdinalIgnoreCase);
        /// Autorisations retenues : site → (autorisation → autorisé ?).
        public readonly SortedDictionary<string, SortedDictionary<string, bool>> Perms = new(StringComparer.OrdinalIgnoreCase);

        public static bool IsDefaultZoom(double z) => Math.Abs(z - 1) < 0.005;

        /// Niveau suivant (dir = +1) ou précédent (dir = -1), même depuis un zoom « hors liste » (Ctrl+molette).
        public static double NextZoom(double cur, int dir)
        {
            if (dir == 0) return 1;
            if (dir > 0) { foreach (var s in ZoomSteps) if (s > cur + 0.005) return s; return ZoomSteps[^1]; }
            for (int i = ZoomSteps.Length - 1; i >= 0; i--) if (ZoomSteps[i] < cur - 0.005) return ZoomSteps[i];
            return ZoomSteps[0];
        }

        /// « 125 % » (espace fine insécable, comme en typographie française).
        public static string ZoomLabel(double z) => Math.Round(z * 100).ToString(CultureInfo.InvariantCulture) + " %";

        public double ZoomFor(string url)
        {
            var h = SiteList.Host(url);
            return h != null && Zoom.TryGetValue(h, out var z) ? z : 1;
        }

        /// Retient le zoom d'un site. true si quelque chose a changé (à enregistrer).
        public bool SetZoom(string url, double z)
        {
            var h = SiteList.Host(url);
            if (h == null || double.IsNaN(z) || z <= 0) return false;
            z = Math.Round(Math.Clamp(z, 0.25, 5), 3);
            if (IsDefaultZoom(z)) return Zoom.Remove(h);
            if (Zoom.TryGetValue(h, out var old) && Math.Abs(old - z) < 0.0005) return false;
            Zoom[h] = z;
            return true;
        }

        /// Décision retenue pour ce site : true autorisé, false bloqué, null pas encore choisi.
        public bool? PermFor(string url, string kind)
        {
            var h = SiteList.Host(url);
            return h != null && kind != null && Perms.TryGetValue(h, out var d) && d.TryGetValue(kind, out var v) ? v : null;
        }

        public bool SetPerm(string url, string kind, bool allow)
        {
            var h = SiteList.Host(url);
            if (h == null || string.IsNullOrEmpty(kind)) return false;
            if (!Perms.TryGetValue(h, out var d)) Perms[h] = d = new SortedDictionary<string, bool>(StringComparer.Ordinal);
            if (d.TryGetValue(kind, out var old) && old == allow) return false;
            d[kind] = allow;
            return true;
        }

        /// Retire un choix (host tel qu'affiché dans les réglages).
        public bool RemovePerm(string host, string kind)
        {
            if (host == null || !Perms.TryGetValue(host, out var d) || !d.Remove(kind ?? "")) return false;
            if (d.Count == 0) Perms.Remove(host);
            return true;
        }

        public string Serialize() => JsonSerializer.Serialize(new { zoom = Zoom, perms = Perms }, new JsonSerializerOptions { WriteIndented = true });

        public static SitePrefs Parse(string json)
        {
            var p = new SitePrefs();
            if (string.IsNullOrWhiteSpace(json)) return p;
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.TryGetProperty("zoom", out var z) && z.ValueKind == JsonValueKind.Object)
                    foreach (var kv in z.EnumerateObject())
                        if (kv.Value.ValueKind == JsonValueKind.Number && kv.Value.TryGetDouble(out var v) && v >= 0.25 && v <= 5 && !IsDefaultZoom(v) && kv.Name.Contains('.'))
                            p.Zoom[kv.Name.ToLowerInvariant()] = v;
                if (root.TryGetProperty("perms", out var ps) && ps.ValueKind == JsonValueKind.Object)
                    foreach (var site in ps.EnumerateObject())
                    {
                        if (site.Value.ValueKind != JsonValueKind.Object) continue;
                        var d = new SortedDictionary<string, bool>(StringComparer.Ordinal);
                        foreach (var k in site.Value.EnumerateObject())
                            if (k.Value.ValueKind is JsonValueKind.True or JsonValueKind.False && PermKinds.ContainsKey(k.Name)) d[k.Name] = k.Value.GetBoolean();
                        if (d.Count > 0) p.Perms[site.Name.ToLowerInvariant()] = d;
                    }
            }
            catch (JsonException) { }
            return p;
        }

        /// Autorisations connues : (nom court pour les réglages, fin de phrase « site veut … »).
        public static readonly Dictionary<string, (string Short, string Ask)> PermKinds = new()
        {
            ["camera"] = ("Caméra", "veut utiliser ta caméra"),
            ["microphone"] = ("Micro", "veut utiliser ton micro"),
            ["geolocation"] = ("Position", "veut connaître ta position"),
            ["notifications"] = ("Notifications", "veut t’envoyer des notifications"),
            ["clipboard"] = ("Presse-papiers", "veut lire ton presse-papiers"),
            ["sensors"] = ("Capteurs", "veut utiliser les capteurs de ton appareil"),
            ["downloads"] = ("Téléchargements multiples", "veut télécharger plusieurs fichiers"),
            ["files"] = ("Fichiers", "veut modifier des fichiers sur ton PC"),
            ["fonts"] = ("Polices", "veut voir les polices installées"),
            ["midi"] = ("Appareils MIDI", "veut contrôler tes appareils MIDI"),
            ["windows"] = ("Fenêtres et écrans", "veut gérer tes fenêtres sur tous tes écrans"),
        };

        public static string PermShort(string kind) => PermKinds.TryGetValue(kind ?? "", out var k) ? k.Short : kind;
        public static string PermAsk(string kind) => PermKinds.TryGetValue(kind ?? "", out var k) ? k.Ask : "veut une autorisation";
    }

    // ==================================================================
    //  Session : onglets rouverts au démarrage
    // ==================================================================
    public sealed record SessionTab(string Url, string Title, bool Pinned);

    public static class Session
    {
        /// Une ligne par onglet : épinglé (0/1), adresse, titre séparés par une tabulation. Première ligne : « selected=N ».
        public static string Serialize(IEnumerable<SessionTab> tabs, int selected) => Serialize(tabs, selected, null);

        /// L1 : + les onglets fermés récents (« closed=adresse », du plus ancien au plus récent, au plus MaxFermes), pour que
        /// Ctrl+Maj+T les rende après une relance. Une ancienne version ignore ces lignes (pas de tabulation).
        public static string Serialize(IEnumerable<SessionTab> tabs, int selected, IEnumerable<string> closed)
        {
            var sb = new StringBuilder("selected=" + selected + "\n");
            foreach (var t in tabs)
                sb.Append(t.Pinned ? "1" : "0").Append('\t').Append(Clean(t.Url)).Append('\t').Append(Clean(t.Title)).Append('\n');
            foreach (var u in (closed ?? Enumerable.Empty<string>()).Where(Web).TakeLast(MaxFermes))
                sb.Append("closed=").Append(Clean(u)).Append('\n');
            return sb.ToString();
        }

        public const int MaxFermes = 25;
        static bool Web(string u) => u != null && (u.StartsWith("https://") || u.StartsWith("http://"));

        /// Onglets fermés gardés dans la session (seulement des pages web).
        public static List<string> ParseClosed(string text) =>
            (text ?? "").Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.StartsWith("closed=")).Select(l => l[7..]).Where(Web).TakeLast(MaxFermes).ToList();

        public static (List<SessionTab> Tabs, int Selected) Parse(string text)
        {
            var list = new List<SessionTab>();
            int selected = 0;
            foreach (var raw in (text ?? "").Split('\n'))
            {
                var l = raw.TrimEnd('\r');
                if (l.StartsWith("selected=")) { int.TryParse(l[9..], out selected); continue; }
                var p = l.Split('\t');
                if (p.Length < 2) continue;
                var url = p[1];
                // seulement des pages web ou la page d'accueil (vide) : jamais de script ni de fichier local
                if (url.Length > 0 && !url.StartsWith("https://") && !url.StartsWith("http://")) continue;
                list.Add(new SessionTab(url, p.Length > 2 ? p[2] : "", p[0] == "1"));
            }
            if (list.Count > 50) list = list.Take(50).ToList();
            return (list, Math.Clamp(selected, 0, Math.Max(0, list.Count - 1)));
        }

        static string Clean(string s) => (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
    }

    // ==================================================================
    //  Bloqueur de pubs YouTube (script injecté dans youtube.com)
    // ==================================================================
    public static class YouTubeAdblock
    {
        /// 1) retire les pubs des données du lecteur avant qu'il ne les lise,
        /// 2) passe automatiquement une pub qui arriverait quand même,
        /// 3) masque les encarts publicitaires de la page.
        public const string Script = @"(function () {
  if (!/(^|\.)youtube\.com$/.test(location.hostname) || window.__lbYtAdblock) return;
  // repère invisible (non énumérable) : rien ne trahit le bloqueur dans la liste des propriétés de la page
  try { Object.defineProperty(window, '__lbYtAdblock', { value: true, enumerable: false }); } catch (e) { return; }

  // Les fonctions remplacées se présentent exactement comme celles du navigateur (texte « [native code] », nom, nombre de paramètres)
  var fnToString = Function.prototype.toString;
  var disguised = new WeakMap();
  function disguise(fake, real) { disguised.set(fake, fnToString.call(real)); return fake; }
  var toString = { toString: function toString() { return disguised.has(this) ? disguised.get(this) : fnToString.call(this); } }.toString;
  disguise(toString, fnToString);
  try { Object.defineProperty(Function.prototype, 'toString', { value: toString, writable: true, configurable: true, enumerable: false }); } catch (e) {}

  // 1) les pubs sont retirées des données du lecteur avant qu'il ne les lise : il n'en demande donc aucune
  var AD_KEYS = ['adPlacements', 'adSlots', 'playerAds', 'adBreakHeartbeatParams'];
  function prune(o) {
    if (!o || typeof o !== 'object') return o;
    try {
      for (var i = 0; i < AD_KEYS.length; i++) if (AD_KEYS[i] in o) delete o[AD_KEYS[i]];
      var mr = o.auxiliaryUi && o.auxiliaryUi.messageRenderers;
      if (mr && mr.enforcementMessageViewModel) delete mr.enforcementMessageViewModel;
      if (o.playerResponse) prune(o.playerResponse);
      if (o.response) prune(o.response);
      if (Array.isArray(o)) for (var j = 0; j < o.length; j++) prune(o[j]);
    } catch (e) {}
    return o;
  }

  var parse0 = JSON.parse;
  var parse = { parse: function parse(text, reviver) { return prune(parse0.apply(this, arguments)); } }.parse;
  JSON.parse = disguise(parse, parse0);

  ['ytInitialPlayerResponse', 'ytInitialData'].forEach(function (name) {
    var value;
    try {
      Object.defineProperty(window, name, { configurable: true, enumerable: true,
        get: function () { return value; }, set: function (v) { value = prune(v); } });
    } catch (e) {}
  });

  var fetch0 = window.fetch;
  if (fetch0) {
    var fetch = { fetch: function fetch(input) {
      var url = typeof input === 'string' ? input : (input && input.url) || '';
      var p = fetch0.apply(this, arguments);
      if (!/\/youtubei\/v1\/(player|next|reel)/.test(url)) return p;
      return p.then(function (res) {
        return res.clone().json().then(function (j) {
          return new Response(JSON.stringify(prune(j)), { status: res.status, statusText: res.statusText, headers: res.headers });
        }).catch(function () { return res; });
      });
    } }.fetch;
    window.fetch = disguise(fetch, fetch0);
  }

  // 2) encarts publicitaires de la page masqués (rien n'est bloqué au réseau sur YouTube : c'est ce qu'il surveille)
  var css = 'ytd-ad-slot-renderer,ytd-in-feed-ad-layout-renderer,ytd-banner-promo-renderer,ytd-promoted-sparkles-web-renderer,' +
            'ytd-display-ad-renderer,ytd-statement-banner-renderer,ytd-companion-slot-renderer,ytd-player-legacy-desktop-watch-ads-renderer,' +
            '#masthead-ad,#player-ads,.ytp-ad-overlay-container,.ytp-ad-message-container,ytd-merch-shelf-renderer,' +
            'ytd-rich-item-renderer:has(ytd-ad-slot-renderer),ytd-reel-video-renderer:has(.ytd-ad-slot-renderer),' +
            'tp-yt-paper-dialog:has(ytd-enforcement-message-view-model),ytd-enforcement-message-view-model{display:none!important}';
  function addStyle() {
    if (document.getElementById('lb-yt-adblock')) return;
    var s = document.createElement('style'); s.id = 'lb-yt-adblock'; s.textContent = css;
    (document.head || document.documentElement).appendChild(s);
  }
  if (document.documentElement) addStyle(); else document.addEventListener('DOMContentLoaded', addStyle);

  // 3) filet de sécurité : la fenêtre « bloqueurs non autorisés » est retirée et la vidéo repart ;
  //    une pub qui passerait quand même est passée avec le bouton « Ignorer » (jamais en sautant dans la vidéo)
  var wasPlaying = false;
  setInterval(function () {
    var v = document.querySelector('video.html5-main-video, #movie_player video');
    var gate = document.querySelector('ytd-enforcement-message-view-model');
    if (gate) {
      var dlg = gate.closest('tp-yt-paper-dialog'); if (dlg) dlg.remove(); else gate.remove();
      var bd = document.querySelector('tp-yt-iron-overlay-backdrop.opened'); if (bd) bd.remove();
      document.body && (document.body.style.overflow = '');
      if (v && v.paused && wasPlaying) v.play().catch(function () {});
    }
    if (v) wasPlaying = !v.paused || wasPlaying && !!gate;
    var player = document.querySelector('.html5-video-player.ad-showing');
    if (player) {
      var b = document.querySelector('.ytp-skip-ad-button, .ytp-ad-skip-button, .ytp-ad-skip-button-modern');
      if (b) b.click();
    }
  }, 500);
})();";
    }

    // ==================================================================
    //  Barre d'adresse façon Brave : propositions, saisie semi-automatique, raccourcis
    // ==================================================================
    public static class Omni
    {
        public sealed record Entry(string Title, string Url);
        public sealed record Hit(string Kind, string Title, string Url, int Score);

        /// Raccourcis tapés au début de la barre : « :yt lofi » cherche « lofi » sur YouTube.
        public static readonly (string Key, string Name, string Url)[] Keywords =
        {
            ("g", "Google", "https://www.google.com/search?q="),
            ("d", "DuckDuckGo", "https://duckduckgo.com/?q="),
            ("b", "Bing", "https://www.bing.com/search?q="),
            ("q", "Qwant", "https://www.qwant.com/?q="),
            ("e", "Ecosia", "https://www.ecosia.org/search?q="),
            ("yt", "YouTube", "https://www.youtube.com/results?search_query="),
            ("w", "Wikipédia", "https://fr.wikipedia.org/w/index.php?search="),
            ("tw", "Twitch", "https://www.twitch.tv/search?term="),
            ("a", "Amazon", "https://www.amazon.fr/s?k="),
        };

        /// « :yt lofi » → (YouTube, adresse de recherche, « lofi ») ; null si ce n'est pas un raccourci.
        public static (string Name, string Prefix, string Query)? Keyword(string text)
        {
            text = (text ?? "").TrimStart();
            if (!text.StartsWith(":")) return null;
            int sp = text.IndexOf(' ');
            var key = (sp < 0 ? text[1..] : text[1..sp]).ToLowerInvariant();
            foreach (var k in Keywords)
                if (k.Key == key) return (k.Name, k.Url, sp < 0 ? "" : text[(sp + 1)..].Trim());
            return null;
        }

        public static bool IsWeb(string url) =>
            url != null && (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            && !url.Contains("://litebrowser.home/", StringComparison.OrdinalIgnoreCase);

        public static string Host(string url)
        {
            try
            {
                var h = new Uri(url).Host.ToLowerInvariant();
                return h.StartsWith("www.") ? h[4..] : h;
            }
            catch { return ""; }
        }

        /// Adresse affichée quand la barre n'est pas active : sans « https:// » ni « www. » (comme Brave).
        /// Les sites non sécurisés gardent « http:// » pour que ça se voie.
        public static string Display(string url)
        {
            if (string.IsNullOrEmpty(url) || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return url ?? "";
            var s = url[8..];
            if (s.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) s = s[4..];
            if (s.EndsWith("/") && s.IndexOf('/') == s.Length - 1) s = s[..^1];
            return s;
        }

        /// Pages de l'historique et des favoris qui correspondent à ce qui est tapé, les plus probables d'abord.
        public static List<Hit> Rank(string typed, IEnumerable<Entry> favs, IEnumerable<Entry> history, int max = 6)
        {
            var t = (typed ?? "").Trim().ToLowerInvariant();
            if (t.Length == 0) return new();
            var visits = new Dictionary<string, int>();
            var titles = new Dictionary<string, string>();
            foreach (var h in history ?? Enumerable.Empty<Entry>())
            {
                if (!IsWeb(h?.Url)) continue;
                visits[h.Url] = visits.GetValueOrDefault(h.Url) + 1;
                if (!string.IsNullOrWhiteSpace(h.Title)) titles[h.Url] = h.Title;
            }
            var favSet = new HashSet<string>();
            foreach (var f in favs ?? Enumerable.Empty<Entry>())
            {
                if (!IsWeb(f?.Url)) continue;
                favSet.Add(f.Url);
                if (!string.IsNullOrWhiteSpace(f.Title)) titles[f.Url] = f.Title;
            }
            var hits = new List<Hit>();
            foreach (var url in visits.Keys.Union(favSet))
            {
                var title = titles.GetValueOrDefault(url);
                int s = Score(t, url, title);
                if (s <= 0) continue;
                bool fav = favSet.Contains(url);
                s += Math.Min(visits.GetValueOrDefault(url), 20) * 2 + (fav ? 25 : 0);
                hits.Add(new Hit(fav ? "fav" : "history", string.IsNullOrWhiteSpace(title) ? Display(url) : title, url, s));
            }
            return hits.OrderByDescending(h => h.Score).ThenBy(h => h.Url.Length).Take(max).ToList();
        }

        static int Score(string t, string url, string title)
        {
            var low = url.ToLowerInvariant();
            var host = Host(url);
            var shortForm = (UrlTools.ShortForm(url) ?? low).ToLowerInvariant();
            if (host.Length > 0 && host.StartsWith(t)) return 100 - Math.Min(Math.Max(shortForm.Length - host.Length, 0), 30) / 3; // l'accueil du site d'abord
            if (low.StartsWith(t) || shortForm.StartsWith(t)) return 85;
            if (host.Split('.', '-').Any(p => p.Length > 0 && p.StartsWith(t))) return 70;
            var words = t.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var tl = (title ?? "").ToLowerInvariant();
            if (words.Length > 0 && words.All(w => tl.Contains(w) || shortForm.Contains(w)))
                return tl.Split(' ', '-', '|', '·', ':').Any(x => x.StartsWith(words[0])) ? 50 : 35;
            return 0;
        }

        /// Saisie semi-automatique : « you » → « youtube.com » (la suite est sélectionnée dans la barre).
        public static string InlineCompletion(string typed, IEnumerable<Hit> hits)
        {
            if (string.IsNullOrEmpty(typed) || typed.Contains(' ') || typed.StartsWith(":")) return null;
            var t = typed.ToLowerInvariant();
            foreach (var h in hits ?? Enumerable.Empty<Hit>())
            {
                var host = Host(h.Url);
                if (host.Length == 0) continue;
                foreach (var c in new[] { host, "www." + host })
                    if (c.Length > t.Length && c.StartsWith(t)) return typed + c[t.Length..];
            }
            return null;
        }

        /// Adresse des suggestions de recherche (Google pour Google, DuckDuckGo pour les autres moteurs).
        public static string SuggestUrl(string engineId, string query) =>
            (engineId == "google"
                ? "https://suggestqueries.google.com/complete/search?client=firefox&hl=fr&ie=utf-8&oe=utf-8&q="
                : "https://duckduckgo.com/ac/?kl=fr-fr&q=") + Uri.EscapeDataString(query ?? "");

        /// Lit les suggestions : format Google ["q",["a","b"]] ou DuckDuckGo [{"phrase":"a"}].
        public static List<string> ParseSuggest(string json, int max = 5)
        {
            var r = new List<string>();
            try
            {
                using var d = JsonDocument.Parse(json ?? "");
                var root = d.RootElement;
                if (root.ValueKind != JsonValueKind.Array) return r;
                if (root.GetArrayLength() > 1 && root[1].ValueKind == JsonValueKind.Array)
                {
                    foreach (var x in root[1].EnumerateArray())
                        if (x.ValueKind == JsonValueKind.String) r.Add(x.GetString());
                }
                else
                {
                    foreach (var x in root.EnumerateArray())
                        if (x.ValueKind == JsonValueKind.Object && x.TryGetProperty("phrase", out var p) && p.ValueKind == JsonValueKind.String)
                            r.Add(p.GetString());
                }
            }
            catch { }
            return r.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(max).ToList();
        }
    }

    /// Lien reçu au lancement (navigateur par défaut) : adresse web ou fichier ouvert depuis l'Explorateur.
    public static class Launch
    {
        public static string UrlFromArgs(IEnumerable<string> args)
        {
            foreach (var raw in args ?? Enumerable.Empty<string>())
            {
                var a = (raw ?? "").Trim().Trim('"');
                if (a.Length == 0 || a.StartsWith("--")) continue;
                if (Allowed(a)) return a;
                try
                {
                    if (Path.IsPathRooted(a) && File.Exists(a)) return new Uri(Path.GetFullPath(a)).AbsoluteUri;
                }
                catch { }
            }
            return null;
        }

        /// Seules ces adresses peuvent être ouvertes par un autre programme.
        public static bool Allowed(string url) =>
            url != null && (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                            || url.StartsWith("file:", StringComparison.OrdinalIgnoreCase));
    }

    /// Import des favoris de Brave, Chrome ou Edge (fichier « Bookmarks » au format JSON).
    public static class Bookmarks
    {
        public static List<(string Title, string Url)> ParseChromium(string json)
        {
            var r = new List<(string, string)>();
            try
            {
                using var d = JsonDocument.Parse(json ?? "");
                if (d.RootElement.TryGetProperty("roots", out var roots) && roots.ValueKind == JsonValueKind.Object)
                    foreach (var root in roots.EnumerateObject()) Walk(root.Value, r);
            }
            catch { }
            return r;
        }

        static void Walk(JsonElement n, List<(string, string)> r)
        {
            if (n.ValueKind != JsonValueKind.Object) return;
            if (n.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String && t.GetString() == "url"
                && n.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String && Omni.IsWeb(u.GetString()))
            {
                var url = u.GetString();
                var name = n.TryGetProperty("name", out var nm) && nm.ValueKind == JsonValueKind.String ? nm.GetString() : null;
                r.Add((string.IsNullOrWhiteSpace(name) ? Omni.Display(url) : name.Trim(), url));
            }
            if (n.TryGetProperty("children", out var ch) && ch.ValueKind == JsonValueKind.Array)
                foreach (var c in ch.EnumerateArray()) Walk(c, r);
        }

        /// Ne garde que les favoris absents (même adresse), sans doublons.
        public static List<(string Title, string Url)> NewOnes(IEnumerable<(string Title, string Url)> existing, IEnumerable<(string Title, string Url)> incoming)
        {
            var seen = new HashSet<string>((existing ?? Enumerable.Empty<(string, string)>()).Select(x => x.Item2), StringComparer.OrdinalIgnoreCase);
            return (incoming ?? Enumerable.Empty<(string, string)>()).Where(x => seen.Add(x.Url)).ToList();
        }
    }

    // ==================================================================
    //  Onglets : recherche dans les onglets ouverts, onglets en double
    // ==================================================================
    public static class TabTools
    {
        /// Minuscules sans accents (« Électricité » → « electricite ») : la recherche ne dépend ni des majuscules ni des accents.
        public static string Fold(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            foreach (var ch in s.ToLowerInvariant())
            {
                switch (ch)
                {
                    case 'à': case 'â': case 'ä': case 'á': case 'ã': case 'å': sb.Append('a'); break;
                    case 'ç': sb.Append('c'); break;
                    case 'é': case 'è': case 'ê': case 'ë': sb.Append('e'); break;
                    case 'î': case 'ï': case 'í': case 'ì': sb.Append('i'); break;
                    case 'ô': case 'ö': case 'ó': case 'ò': case 'õ': sb.Append('o'); break;
                    case 'ù': case 'û': case 'ü': case 'ú': sb.Append('u'); break;
                    case 'ÿ': case 'ý': sb.Append('y'); break;
                    case 'ñ': sb.Append('n'); break;
                    case 'œ': sb.Append("oe"); break;
                    case 'æ': sb.Append("ae"); break;
                    case '’': sb.Append('\''); break;
                    default: sb.Append(ch); break;
                }
            }
            return sb.ToString();
        }

        /// Chaque mot tapé doit se trouver dans le titre ou dans l'adresse (sans https:// ni www.).
        public static bool Matches(string query, string title, string url)
        {
            var words = Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return true;
            var hay = Fold(title) + " " + Fold(Omni.Display(url ?? ""));
            return words.All(w => hay.Contains(w));
        }

        /// Adresse comparée pour repérer les doublons (null : page qui n'est pas un site, jamais considérée en double).
        public static string DuplicateKey(string url)
        {
            if (!Omni.IsWeb(url)) return null;
            try
            {
                var s = new Uri(url.Trim()).AbsoluteUri; // hôte en minuscules, port par défaut retiré
                return s.EndsWith("#") ? s[..^1] : s;
            }
            catch { return url.Trim(); }
        }

        /// Onglets à fermer pour ne garder qu'un exemplaire de chaque adresse. On garde l'onglet affiché s'il est concerné,
        /// sinon un épinglé, sinon le premier. Un onglet épinglé n'est jamais fermé ; un onglet privé n'est le double que d'un autre onglet privé.
        public static List<int> DuplicatesToClose(IReadOnlyList<(string Url, bool Pinned, bool Private)> tabs, int current)
        {
            var close = new List<int>();
            if (tabs == null) return close;
            var groups = new Dictionary<string, List<int>>();
            for (int i = 0; i < tabs.Count; i++)
            {
                var key = DuplicateKey(tabs[i].Url);
                if (key == null) continue;
                key = (tabs[i].Private ? "p|" : "n|") + key;
                if (!groups.TryGetValue(key, out var list)) groups[key] = list = new List<int>();
                list.Add(i);
            }
            foreach (var g in groups.Values)
            {
                if (g.Count < 2) continue;
                int keep = g.Contains(current) ? current : g.FirstOrDefault(i => tabs[i].Pinned, g[0]);
                close.AddRange(g.Where(i => i != keep && !tabs[i].Pinned));
            }
            close.Sort();
            return close;
        }
    }

    // ==================================================================
    //  Outils de page : captures, recherche dans la page, image dans l'image
    // ==================================================================
    public static class PageTools
    {
        static readonly string[] Reserved = { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
                                              "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };

        /// Texte utilisable dans un nom de fichier Windows (caractères interdits retirés, espaces resserrés).
        public static string CleanFileName(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "";
            var sb = new StringBuilder(s.Length);
            foreach (var c in s)
                sb.Append(c < 32 || "<>:\"/\\|?*".IndexOf(c) >= 0 ? ' ' : c);
            var r = Regex.Replace(sb.ToString(), @"\s+", " ").Trim().Trim('.', ' ');
            return r;
        }

        /// « Titre de la page – 2026-11-15 à 10.42.07.png » (ou le site si la page n’a pas de titre).
        public static string ShotFileName(string title, string url, DateTime when, bool full)
        {
            var name = CleanFileName(title);
            if (name.Length == 0 && Uri.TryCreate(url ?? "", UriKind.Absolute, out var u) && !string.IsNullOrEmpty(u.Host))
                name = CleanFileName(u.Host.StartsWith("www.") ? u.Host[4..] : u.Host);
            if (name.Length == 0) name = "Page";
            if (name.Length > 70) name = name[..70].TrimEnd(' ', '.', '-', '–', ',');
            if (Reserved.Contains(name.ToUpperInvariant())) name = "_" + name;
            return $"{name} – {when:yyyy-MM-dd} à {when:HH.mm.ss}{(full ? " (page entière)" : "")}.png";
        }

        /// Nom libre dans le dossier : « x.png », sinon « x (2).png », « x (3).png »…
        public static string UniqueName(string file, Func<string, bool> taken)
        {
            if (!taken(file)) return file;
            var ext = Path.GetExtension(file);
            var stem = file[..^ext.Length];
            for (int i = 2; i < 1000; i++)
            {
                var f = $"{stem} ({i}){ext}";
                if (!taken(f)) return f;
            }
            return $"{stem} ({Guid.NewGuid():N}){ext}";
        }

        /// Compteur de la barre de recherche : « 3 / 12 », « Aucun résultat », ou rien tant qu’on n’a rien tapé.
        public static string FindCounter(int active, int count, string term)
        {
            if (string.IsNullOrEmpty(term)) return "";
            if (count <= 0) return "Aucun résultat";
            return $"{Math.Clamp(active, 0, count)} / {count}";
        }

        /// Zone de la page entière à capturer (pixels CSS) et clip.scale de Page.captureScreenshot.
        /// Le moteur multiplie DÉJÀ par devicePixelRatio : Scale vaut donc 1 (netteté de l’écran) et ne descend
        /// que si l’image réelle (CSS × dpr × Scale) dépasserait maxPx de haut ou de large (limite du moteur)
        /// ou environ 150 millions de pixels (mémoire). PixelWidth/PixelHeight = taille réelle de l’image.
        public static (double Width, double Height, double Scale, bool Cut, double PixelWidth, double PixelHeight) FullPageClip(double cssW, double cssH, double dpr, int maxPx = 16384)
        {
            double w = Math.Max(1, Math.Ceiling(double.IsFinite(cssW) ? cssW : 1));
            double h = Math.Max(1, Math.Ceiling(double.IsFinite(cssH) ? cssH : 1));
            double d = double.IsFinite(dpr) && dpr > 0 ? Math.Clamp(dpr, 0.25, 5) : 1;
            double e = d;                       // pixels réels par pixel CSS
            double minE = Math.Min(1, d);       // on accepte de descendre jusqu’à 1 pixel par pixel CSS avant de couper
            bool cut = false;
            if (w * minE > maxPx) w = Math.Floor(maxPx / minE);
            if (w * e > maxPx) e = maxPx / w;
            if (h * e > maxPx) e = Math.Max(Math.Min(minE, e), maxPx / h);
            if (h * e > maxPx) { h = Math.Floor(maxPx / e); cut = true; }
            const double maxArea = 150_000_000;
            if (w * h * e * e > maxArea) e = Math.Max(Math.Sqrt(maxArea / (w * h)), Math.Min(0.5, e));
            if (w * h * e * e > maxArea) { h = Math.Floor(maxArea / (w * e * e)); cut = true; }
            double s = e >= d ? 1 : Math.Floor(e / d * 1000) / 1000; // arrondi vers le bas : on reste sous les limites
            return (w, h, s, cut, w * d * s, h * d * s);
        }

        /// Message pour le résultat du script « image dans l’image » (null = tout s’est bien passé, rien à dire).
        public static (string Title, string Text)? PipMessage(string code)
        {
            code ??= "";
            if (code == "ok" || code == "okpaused" || code == "closed" || code.StartsWith("ok:")) return null;
            if (code == "none") return ("Aucune vidéo sur cette page", "Lance une vidéo, puis réessaie.");
            if (code == "noneframes") return ("Vidéo impossible à détacher", "La vidéo vient d’un autre site intégré à la page : ouvre-la directement sur son site pour la détacher.");
            if (code == "notready") return ("La vidéo n’est pas encore prête", "Attends qu’elle démarre, puis réessaie.");
            if (code == "refused") return ("Ce site refuse l’image dans l’image", "Le site a désactivé cette fonction pour sa vidéo.");
            if (code == "disabled") return ("Image dans l’image indisponible", "Cette page ne permet pas de détacher une vidéo.");
            if (code.StartsWith("error:"))
            {
                var parts = code.Split(':', 3);
                var why = parts.Length > 1 && parts[1] == "NotAllowedError" ? "La page a refusé la demande. Clique dans la vidéo, puis réessaie."
                        : parts.Length > 2 && parts[2].Length > 0 ? parts[2] : "Erreur inconnue.";
                return ("Impossible de détacher la vidéo", why);
            }
            return ("Impossible de détacher la vidéo", "La page n’a pas répondu.");
        }
    }

    // ==================================================================
    //  Palette de commandes (F2, ou « > » dans la barre d'adresse) : on tape ce qu'on veut faire
    // ==================================================================
    public static class Palette
    {
        public sealed record Cmd(string Id, string Title, string Keys, string Words);

        /// Toutes les actions. Words : autres mots qui la retrouvent (synonymes, anglais courant).
        public static readonly Cmd[] All =
        {
            new("prayerPause", "Pause prière : couper le son de tout", "", "priere salat silence muet son couper"),
            new("prayerResume", "Reprendre le son après la prière", "", "priere son remettre reprendre"),
            new("prayers", "Horaires des prières", "", "priere salat horaires mosquee"),
            new("focusStart", "Lancer une Bulle Focus", "", "focus concentration travail bloquer distraction procrastination mission"),
            new("focusStop", "Arrêter la Bulle Focus", "", "focus concentration fin stop"),
            new("newTab", "Nouvel onglet", "Ctrl+T", "tab ouvrir"),
            new("privateTab", "Nouvel onglet privé", "Ctrl+Maj+N", "incognito prive navigation privee"),
            new("reopen", "Rouvrir l’onglet fermé", "Ctrl+Maj+T", "restaurer annuler fermeture"),
            new("closeTab", "Fermer l’onglet", "Ctrl+W", "quitter tab"),
            new("duplicate", "Dupliquer l’onglet", "", "copie double"),
            new("pin", "Épingler ou détacher l’onglet", "", "epingle pin"),
            new("detach", "Ouvrir l’onglet dans une nouvelle fenêtre", "", "fenetre ecran sortir detacher"),
            new("closeDupes", "Fermer les onglets en double", "", "doublons"),
            new("tidy", "Ranger les onglets oubliés (rouvrables depuis l’Historique)", "", "ranger tidy trier archiver onglets oublies menage"), // Zaki B
            new("tabSearch", "Rechercher dans les onglets ouverts", "Ctrl+Maj+A", "liste onglets trouver"),
            new("mute", "Couper ou remettre le son de l’onglet", "Ctrl+M", "muet silence audio"),
            new("reload", "Actualiser la page", "F5", "recharger refresh"),
            new("find", "Rechercher dans la page", "Ctrl+F", "trouver mot texte"),
            new("print", "Imprimer", "Ctrl+P", "pdf papier"),
            new("shot", "Capture de la partie visible", "Ctrl+Maj+X", "screenshot image ecran"),
            new("shotFull", "Capture de la page entière", "Ctrl+Maj+S", "screenshot image longue"),
            new("pip", "Image dans l’image (vidéo flottante)", "Alt+P", "pip video flottante"),
            new("reader", "Mode lecture (article propre, sans pubs)", "Alt+L", "lecture lire article texte reader propre"),
            new("lens", "Lens : copier le texte d’une image ou d’une vidéo", "Ctrl+Maj+L", "ocr texte google lens"),
            new("split", "Vue partagée (deux pages côte à côte)", "Ctrl+Maj+D", "diviser cote a cote split"),
            new("fullscreen", "Plein écran", "F11", "ecran entier"),
            new("zoomIn", "Zoom avant", "Ctrl++", "agrandir plus gros"),
            new("zoomOut", "Zoom arrière", "Ctrl+-", "reduire plus petit"),
            new("zoomReset", "Zoom normal (100 %)", "Ctrl+0", "taille normale"),
            new("favorite", "Ajouter ou retirer des favoris", "Ctrl+D", "favori marque page bookmark etoile"),
            new("favBar", "Afficher ou masquer la barre de favoris", "Ctrl+Maj+B", "favoris barre"),
            new("history", "Historique", "Ctrl+H", "pages visitees"),
            new("downloads", "Téléchargements", "Ctrl+J", "fichiers download"),
            new("settings", "Réglages", "Ctrl+,", "parametres options preferences"),
            new("clearData", "Effacer les données de navigation", "Ctrl+Maj+Suppr", "cookies cache vider"),
            new("adblock", "Bloqueur de pubs : activer ou couper", "", "pub publicite youtube bouclier"),
            new("multi", "Ouvrir Nur Live (multistream)", "Ctrl+Maj+M", "twitch live stream lives m8 gentle mates"),
            new("free", "Libérer la mémoire des onglets inactifs", "", "ram memoire leger performance"),
            // Zaki A : QR code, minuteur de sommeil, couvre-feu
            new("qr", "Continuer sur le téléphone (QR code de la page)", "", "telephone portable mobile qr code scanner partager lien"),
            new("sleep15", "Minuteur de sommeil : 15 min", "", "dodo sommeil dormir nuit coucher couper son minuteur"),
            new("sleep30", "Minuteur de sommeil : 30 min", "", "dodo sommeil dormir nuit coucher couper son minuteur"),
            new("sleep60", "Minuteur de sommeil : 1 h", "", "dodo sommeil dormir nuit coucher couper son minuteur heure"),
            new("sleepCancel", "Annuler le minuteur de sommeil", "", "dodo sommeil dormir minuteur arreter stop"),
            new("curfew", "Couvre-feu et soirée (réglages)", "", "couvre feu coucher nuit soiree dormir heure"),
        };

        /// Jury J1 · icône de chaque action (Segoe Fluent Icons / MDL2) : on reconnaît l'action d'un coup d'œil.
        public static string Glyph(string id) => id switch
        {
            "prayerPause" => "\uE74F",   // muet
            "prayerResume" => "\uE768",  // lecture
            "prayers" => "\uE823",       // horloge
            "focusStart" => "\uE916",    // chronomètre
            "focusStop" => "\uE71A",     // stop
            "newTab" => "\uE710",        // plus
            "privateTab" => "\uE727",    // onglet privé
            "reopen" => "\uE7A7",        // annuler
            "closeTab" => "\uE8BB",      // croix
            "duplicate" => "\uE8C8",     // copier
            "pin" => "\uE718",           // punaise
            "detach" => "\uE8A7",        // nouvelle fenêtre
            "closeDupes" => "\uE71C",    // filtre
            "tidy" => "\uE8B7",          // dossier
            "tabSearch" => "\uE8FD",     // liste
            "mute" => "\uE767",          // volume
            "reload" => "\uE72C",        // actualiser
            "find" => "\uE721",          // loupe
            "print" => "\uE749",         // imprimante
            "shot" => "\uE722",          // appareil photo
            "shotFull" => "\uE91B",      // photo
            "pip" => "\uE714",           // vidéo
            "reader" => "\uE736",        // lecture
            "lens" => "\uE890",          // œil
            "split" => "\uE8A9",         // deux volets
            "fullscreen" => "\uE740",    // plein écran
            "zoomIn" => "\uE8A3",        // zoom +
            "zoomOut" => "\uE71F",       // zoom −
            "zoomReset" => "\uE71E",     // zoom
            "favorite" => "\uE734",      // étoile
            "favBar" => "\uE728",        // liste de favoris
            "history" => "\uE81C",       // historique
            "downloads" => "\uE896",     // téléchargement
            "settings" => "\uE713",      // engrenage
            "clearData" => "\uE74D",     // corbeille
            "adblock" => "\uEA18",       // bouclier
            "multi" => "\uE7F4",         // écran
            "free" => "\uE945",          // éclair
            "qr" => "\uED14",            // QR code
            "sleep15" or "sleep30" or "sleep60" => "\uE708", // lune (heures calmes)
            "sleepCancel" => "\uE711",   // annuler
            "curfew" => "\uE72E",        // cadenas (la porte du soir)
            _ => "\uE945",
        };

        /// Alias en langage SMS : un mot tapé seul qui désigne d'abord ces actions (dans cet ordre).
        public static readonly IReadOnlyDictionary<string, string[]> Aliases = new Dictionary<string, string[]>
        {
            ["pri"] = new[] { "prayerPause", "prayerResume", "prayers" },
            ["priere"] = new[] { "prayerPause", "prayerResume", "prayers" },
            ["dodo"] = new[] { "sleep30", "sleep15", "sleep60", "sleepCancel" },
            ["sommeil"] = new[] { "sleep30", "sleep15", "sleep60", "sleepCancel" },
            ["qr"] = new[] { "qr" },
            ["tel"] = new[] { "qr" },
            ["couvre"] = new[] { "curfew" },
        };

        /// Nombre d'actions « souvent utilisées » qui remontent en tête.
        public const int TopCount = 5;

        /// Les actions les plus utilisées (au moins une fois), de la plus fréquente à la moins fréquente ; à égalité, l'ordre habituel.
        public static List<string> Top(IReadOnlyDictionary<string, int> usage, int count = TopCount)
        {
            if (usage == null || usage.Count == 0) return new List<string>();
            return All.Select((c, i) => (c.Id, i, n: usage.TryGetValue(c.Id, out var n) ? n : 0))
                .Where(x => x.n > 0).OrderByDescending(x => x.n).ThenBy(x => x.i)
                .Take(count).Select(x => x.Id).ToList();
        }

        /// Actions qui correspondent à ce qui est tapé (chaque mot doit être retrouvé, sans accents ni majuscules) ;
        /// un alias SMS (« pri », « dodo », « tel »…) passe ses actions devant ; puis les titres qui commencent par le texte ;
        /// à égalité, les 5 actions les plus utilisées d'abord. Rien de tapé : les 5 plus utilisées, puis tout dans l'ordre.
        /// hide : actions à ne pas proposer maintenant (ex. « Reprendre le son » hors pause), retirées avant de couper à max.
        public static List<Cmd> Find(string query, int max = 9, IReadOnlyDictionary<string, int> usage = null, Func<string, bool> hide = null)
        {
            var top = Top(usage);
            int TopRank(string id) { int k = top.IndexOf(id); return k < 0 ? TopCount : k; }
            var pool = All.Select((c, i) => (c, i)).Where(x => hide == null || !hide(x.c.Id));
            var folded = TabTools.Fold(query ?? "").Trim();
            var words = folded.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return pool.OrderBy(x => TopRank(x.c.Id)).ThenBy(x => x.i).Take(max).Select(x => x.c).ToList();
            Aliases.TryGetValue(folded, out var alias);
            int AliasRank(string id) { int k = alias == null ? -1 : Array.IndexOf(alias, id); return k < 0 ? int.MaxValue : k; }
            return pool
                .Select(x => (x.c, x.i, title: TabTools.Fold(x.c.Title), all: TabTools.Fold(x.c.Title + " " + x.c.Words)))
                .Where(x => AliasRank(x.c.Id) != int.MaxValue || words.All(w => x.all.Split(' ', '(', ')', ':', ',').Any(t => t.StartsWith(w)) || x.all.Contains(w)))
                .OrderBy(x => AliasRank(x.c.Id))
                .ThenBy(x => x.title.StartsWith(words[0]) ? 0 : x.title.Split(' ').Any(t => t.StartsWith(words[0])) ? 1 : 2)
                .ThenBy(x => TopRank(x.c.Id))
                .ThenBy(x => x.i)
                .Take(max).Select(x => x.c).ToList();
        }

        /// Compte d'une action de plus (compteur local, plafonné).
        public static void Record(IDictionary<string, int> usage, string id)
        {
            if (usage == null || id == null || !All.Any(c => c.Id == id)) return;
            usage[id] = Math.Min(usage.TryGetValue(id, out var n) ? n + 1 : 1, 100000);
        }

        /// Réglage « palette.usage » : « shot:12,qr:3 ». Les actions inconnues et les nombres faux sont ignorés.
        public static Dictionary<string, int> ParseUsage(string s)
        {
            var d = new Dictionary<string, int>();
            foreach (var part in (s ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Split(':');
                if (kv.Length == 2 && All.Any(c => c.Id == kv[0].Trim()) && int.TryParse(kv[1], out var n) && n > 0)
                    d[kv[0].Trim()] = Math.Min(n, 100000);
            }
            return d;
        }

        public static string FormatUsage(IReadOnlyDictionary<string, int> usage) =>
            usage == null ? "" : string.Join(",", All.Where(c => usage.TryGetValue(c.Id, out var n) && n > 0).Select(c => c.Id + ":" + usage[c.Id]));
    }
}
