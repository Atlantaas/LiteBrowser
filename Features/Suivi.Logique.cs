// Logique pure du partage d'activité avec Sanctuary (sans WinForms) : testée par tests/Tests.csproj.
// Sanctuary (le « hub » de Ryan, sur ce PC) tient une frise de la journée, mais ne sait pas lire l'adresse de LiteBrowser.
// LiteBrowser lui dit donc lui-même, en local seulement, sur quel SITE il est et si une vidéo ou un live y joue.
// Vie privée : le nom du site et rien d'autre. Jamais l'adresse complète, le titre, le nom de la chaîne ;
// un onglet privé n'est jamais compté, et si l'onglet affiché est privé rien n'est envoyé du tout.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace LiteCore
{
    /// Ce que LiteBrowser sait d'un onglet au moment du rapport (rien de tout cela n'est envoyé tel quel).
    public sealed class ShareTab
    {
        public string Url;
        public bool Selected, Private;
        /// L'onglet joue du son ; il a été rendu muet à la main.
        public bool Audio, Muted;
        /// Une vidéo de la page avance ; elle est en direct (sonde de la page, onglet affiché seulement).
        public bool VideoPlaying, Live;
        /// Nur Live ou le multistream intégré, et le nombre de lecteurs ouverts dedans.
        public bool NurLive;
        public int Players;
    }

    public static class SanctuaryShare
    {
        /// Le hub Sanctuary de ce PC. Adresse locale : rien ne sort de la machine.
        public const string Endpoint = "http://127.0.0.1:3847/api/activity/browser";
        public const int EverySeconds = 15;

        /// Ce que la page affichée répond : 1 = une vidéo avance, 2 = elle est en direct (les deux : 3).
        public const string ProbeScript =
            "(()=>{try{const v=[...document.querySelectorAll('video')];" +
            "const p=v.some(x=>!x.paused&&!x.ended&&x.readyState>2);" +
            "const l=v.some(x=>!x.paused&&x.duration===Infinity)||!!document.querySelector('.ytp-live,.ytp-live-badge-is-livehead');" +
            "return (p?1:0)+(l?2:0)}catch(e){return 0}})()";

        /// Réponse de la sonde → (une vidéo avance, en direct). Tout ce qui n'est pas 0 à 3 = rien.
        public static (bool Playing, bool Live) ParseProbe(string result)
        {
            return int.TryParse((result ?? "").Trim().Trim('"'), out var n) && n >= 0 && n <= 3 ? ((n & 1) != 0, (n & 2) != 0) : (false, false);
        }

        /// Nom du site : hôte en minuscules sans « www. ». Vide pour une page de LiteBrowser, un fichier, une adresse IP ou locale.
        public static string Site(string url)
        {
            if (!Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out var u)) return "";
            if (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps) return "";
            if (u.HostNameType != UriHostNameType.Dns) return "";
            var h = u.IdnHost.ToLowerInvariant().TrimEnd('.');
            if (h.StartsWith("www.")) h = h.Substring(4);
            if (!h.Contains('.') || h.EndsWith(".home") || h.EndsWith(".local") || h.EndsWith(".localhost") || h.Length > 60) return "";
            return h;
        }

        static bool Is(string site, string domain) => site == domain || site.EndsWith("." + domain);

        static string PathOf(string url) => Uri.TryCreate(url ?? "", UriKind.Absolute, out var u) ? u.AbsolutePath.ToLowerInvariant() : "";

        /// stream (direct), video ou page, d'après le site et ce qui joue. Le chemin sert ici seulement : il n'est jamais envoyé.
        public static (string Kind, bool Live) Classify(string url, bool playing, bool live)
        {
            var site = Site(url);
            if (site == "") return ("page", false);
            var path = PathOf(url);
            if (Is(site, "twitch.tv") || Is(site, "kick.com"))
            {
                bool replay = path.StartsWith("/videos") || path.Contains("/clip") || path.Contains("/video/");
                bool lobby = path == "/" || path.StartsWith("/directory") || path.StartsWith("/settings") || path.StartsWith("/browse");
                if (replay) return (playing ? "video" : "page", false);
                if (lobby && !playing) return ("page", false);
                return ("stream", playing);
            }
            if (Is(site, "youtube.com") || site == "youtu.be")
            {
                bool watch = path.StartsWith("/watch") || path.StartsWith("/shorts") || path.StartsWith("/live") || path.StartsWith("/embed") || site == "youtu.be";
                if (playing && live) return ("stream", true);
                return (playing || watch ? "video" : "page", false);
            }
            if (playing) return (live ? "stream" : "video", live);
            return ("page", false);
        }

        /// Le rapport JSON à envoyer, ou null quand il ne faut RIEN envoyer (aucun onglet affiché, ou onglet affiché privé).
        public static string Build(IEnumerable<ShareTab> tabs)
        {
            ShareTab cur = null;
            var list = new List<ShareTab>();
            foreach (var t in tabs ?? Array.Empty<ShareTab>())
            {
                if (t == null) continue;
                if (t.Selected && cur == null) cur = t; else list.Add(t);
            }
            if (cur == null || cur.Private) return null;

            string site, kind; bool playing, live; int count = 0;
            Describe(cur, true, out site, out kind, out playing, out live, ref count);

            var others = new List<(string Site, string Kind)>();
            foreach (var t in list)
            {
                if (t.Private || !t.Audio || t.Muted) continue; // onglet privé : jamais ; onglet silencieux : rien à dire
                int n = 0;
                Describe(t, false, out var s, out var k, out _, out _, ref n);
                if (s != "" && others.Count < 5 && !others.Exists(o => o.Site == s)) others.Add((s, k));
            }

            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms))
            {
                w.WriteStartObject();
                w.WriteString("app", "litebrowser");
                w.WriteString("site", site);
                w.WriteString("kind", kind);
                w.WriteBoolean("playing", playing);
                w.WriteBoolean("live", live);
                w.WriteStartObject("nurLive"); w.WriteNumber("count", count); w.WriteEndObject();
                w.WriteStartArray("others");
                foreach (var o in others) { w.WriteStartObject(); w.WriteString("site", o.Site); w.WriteString("kind", o.Kind); w.WriteEndObject(); }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        static void Describe(ShareTab t, bool shown, out string site, out string kind, out bool playing, out bool live, ref int count)
        {
            if (t.NurLive)
            {
                // Nur Live = plusieurs lives Twitch à la fois : le site est Twitch, les chaînes ne sont jamais dites.
                count = Math.Max(0, Math.Min(12, t.Players));
                bool on = count > 0;
                site = on ? "twitch.tv" : ""; kind = on ? "stream" : "page"; playing = on; live = on;
                return;
            }
            site = Site(t.Url);
            bool p = t.VideoPlaying || t.Audio || !shown; // un onglet de fond n'est listé que s'il joue du son
            var c = Classify(t.Url, p, t.Live);
            kind = c.Kind; live = c.Live; playing = site != "" && p;
            if (site == "") { kind = "page"; live = false; }
        }

        /// Envoi silencieux : true si Sanctuary a répondu oui. Hub fermé, trop lent ou ancien : false, jamais d'erreur.
        public static async Task<bool> PostAsync(HttpClient http, string url, string json)
        {
            if (http == null || string.IsNullOrEmpty(json)) return false;
            try
            {
                using var body = new StringContent(json, Encoding.UTF8, "application/json");
                using var res = await http.PostAsync(url ?? Endpoint, body).ConfigureAwait(false);
                return res.IsSuccessStatusCode;
            }
            catch { return false; }
        }

        /// Sanctuary fermé : après 3 échecs de suite, un seul essai par minute (aucun bruit, presque aucun travail).
        public static bool ShouldTry(int failures, DateTime lastTry, DateTime now) =>
            failures < 3 || now - lastTry >= TimeSpan.FromSeconds(60);
    }
}
