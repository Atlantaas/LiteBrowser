// Partage d'activité avec Sanctuary : toutes les 15 s, et dès qu'on change d'onglet ou qu'une lecture démarre / s'arrête,
// LiteBrowser dit au hub Sanctuary de ce PC (127.0.0.1) sur quel site il est. Logique et règles de vie privée :
// Features/Suivi.Logique.cs. Réglage « Partager l'activité avec Sanctuary » (sanctuary.share, actif par défaut).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows.Forms;
using LiteCore;

partial class BrowserForm
{
    bool sanctuaryShare = true;
    System.Windows.Forms.Timer suiviTimer, suiviSoon;
    HttpClient suiviHttp;
    string suiviLastJson, suiviSentJson;
    int suiviFails, suiviPosts;
    DateTime suiviLastTry;
    bool suiviBusy;

    /// Adresse du hub (LITEBROWSER_SUIVI_URL la remplace pour les tests). En mode test sans cette variable : rien n'est envoyé.
    static string SuiviUrl =>
        Environment.GetEnvironmentVariable("LITEBROWSER_SUIVI_URL") is string u && u.Length > 0 ? u
        : SmokeReport != null || ShotsDir != null ? null : SanctuaryShare.Endpoint;

    void StartSuivi()
    {
        if (suiviTimer != null) return;
        suiviTimer = new System.Windows.Forms.Timer { Interval = SanctuaryShare.EverySeconds * 1000 };
        suiviTimer.Tick += (_, _) => _ = SuiviTick(force: true);
        suiviTimer.Start();
        // Changement d'onglet ou de lecture : un court délai regroupe les rafales (fermeture de plusieurs onglets, pub…).
        suiviSoon = new System.Windows.Forms.Timer { Interval = 600 };
        suiviSoon.Tick += (_, _) => { suiviSoon.Stop(); _ = SuiviTick(force: false); };
        FormClosed += (_, _) => { try { suiviTimer.Stop(); suiviSoon.Stop(); suiviHttp?.Dispose(); } catch { } };
    }

    /// À appeler quand l'onglet affiché ou une lecture change.
    void SuiviKick()
    {
        if (suiviSoon == null || !sanctuaryShare) return;
        suiviSoon.Stop(); suiviSoon.Start();
    }

    /// Photo des onglets pour le rapport (la page affichée est sondée : une vidéo avance-t-elle, est-elle en direct ?).
    async Task<List<ShareTab>> SuiviSnapshot()
    {
        var list = new List<ShareTab>();
        for (int i = 0; i < tabs.Count; i++)
        {
            var t = tabs[i];
            var core = t.Lazy || t.Discarded ? null : t.View?.CoreWebView2;
            string src = null;
            try { src = core?.Source; } catch { }
            var s = new ShareTab
            {
                Url = src ?? t.LastUrl ?? "",
                Selected = i == sel,
                Private = t.Private,
                Audio = t.Audio,
                Muted = t.Muted,
                NurLive = src != null && (IsNurLivePage(src) || src.StartsWith(MultiUrl, StringComparison.OrdinalIgnoreCase)),
                Players = t.PlayerFrames.Count,
            };
            if (s.Selected && !s.Private && !s.NurLive && core != null && SanctuaryShare.Site(s.Url) != "")
            {
                try { (s.VideoPlaying, s.Live) = SanctuaryShare.ParseProbe(await core.ExecuteScriptAsync(SanctuaryShare.ProbeScript)); }
                catch { /* page en cours de fermeture : pas de vidéo */ }
            }
            list.Add(s);
        }
        return list;
    }

    /// Un rapport. force : l'envoi des 15 s (même contenu renvoyé, la mémoire du hub dure 60 s) ; sinon seulement si ça a changé.
    async Task SuiviTick(bool force)
    {
        if (suiviBusy || IsDisposed) return;
        if (!sanctuaryShare) { suiviLastJson = null; return; }
        suiviBusy = true;
        try
        {
            var json = SanctuaryShare.Build(await SuiviSnapshot());
            suiviLastJson = json;
            if (json == null) { suiviSentJson = null; return; } // onglet privé : rien n'est envoyé
            if (!force && json == suiviSentJson) return;
            var url = SuiviUrl;
            if (url == null || !SanctuaryShare.ShouldTry(suiviFails, suiviLastTry, DateTime.Now)) return;
            suiviHttp ??= new HttpClient(new SocketsHttpHandler { UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(1) }) { Timeout = TimeSpan.FromSeconds(2) };
            suiviLastTry = DateTime.Now;
            bool ok = await SanctuaryShare.PostAsync(suiviHttp, url, json);
            suiviFails = ok ? 0 : suiviFails + 1; // Sanctuary fermé : silencieux, on réessaiera
            if (ok) { suiviSentJson = json; suiviPosts++; }
        }
        catch { /* jamais d'erreur visible pour un partage facultatif */ }
        finally { suiviBusy = false; }
    }

    /// Test réel hors écran : LITEBROWSER_SHOTS_PAGES=suivi=suivi (+ LITEBROWSER_SUIVI_URL pour vérifier l'envoi).
    async Task SuiviTest(string name)
    {
        var r = new List<string>();
        void C(string what, bool ok, string d = "") => r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : ""));
        async Task<string> Report() { for (int i = 0; i < 50 && suiviBusy; i++) await Task.Delay(100); await SuiviTick(force: true); return suiviLastJson; }
        try
        {
            C("réglage actif par défaut", sanctuaryShare);
            await NewTab("https://example.org/une/page?secret=1");
            for (int i = 0; i < 100 && (Cur.Loading || !(Cur.View.CoreWebView2?.Source ?? "").Contains("example.org")); i++) await Task.Delay(100);
            var a = await Report() ?? "";
            C("page ordinaire : le site seul, type « page »", a.Contains("\"site\":\"example.org\"") && a.Contains("\"kind\":\"page\"") && a.Contains("\"playing\":false"), a);
            C("… ni adresse complète, ni chemin, ni titre", !a.Contains("http") && !a.Contains("secret") && !a.Contains("une/page") && !a.Contains("Example Domain"), a);

            // Une vraie vidéo en direct dans la page (flux d'un canvas : durée infinie, comme un live)
            await Cur.View.CoreWebView2.ExecuteScriptAsync(
                "(()=>{const c=document.createElement('canvas');c.width=64;c.height=36;const g=c.getContext('2d');let n=0;" +
                "setInterval(()=>{g.fillStyle=(n++%2)?'#D669D2':'#111';g.fillRect(0,0,64,36)},50);" +
                "const v=document.createElement('video');v.muted=true;v.srcObject=c.captureStream(20);document.body.append(v);v.play();})()");
            string b = "";
            for (int i = 0; i < 30 && !b.Contains("\"playing\":true"); i++) { await Task.Delay(300); b = await Report() ?? ""; }
            var diag = await Cur.View.CoreWebView2.ExecuteScriptAsync("(()=>{const v=document.querySelector('video');return v?[v.paused,v.readyState,v.duration,document.visibilityState,v.error&&v.error.message].join('/'):'pas de video'})()");
            C("vidéo en direct qui joue : type « stream », playing et live", b.Contains("\"kind\":\"stream\"") && b.Contains("\"playing\":true") && b.Contains("\"live\":true"), b + " · " + diag);
            await Cur.View.CoreWebView2.ExecuteScriptAsync("document.querySelector('video').pause()");
            await Task.Delay(400);
            var p = await Report() ?? "";
            C("vidéo en pause : playing repasse à faux", p.Contains("\"playing\":false") && p.Contains("\"kind\":\"page\""), p);
            int posts = suiviPosts;
            if (SuiviUrl != null) C("rapport reçu par le hub de test", posts > 0, posts + " envoi(s), échecs " + suiviFails);
            else C("mode test sans adresse : rien n'est envoyé au vrai Sanctuary", posts == 0 && suiviHttp == null);

            // Onglet de fond qui joue du son + page de LiteBrowser affichée
            var first = Cur; first.Audio = true;
            await NewTab("https://litebrowser.home/settings.html");
            for (int i = 0; i < 80 && Cur.Loading; i++) await Task.Delay(100);
            var s = await Report() ?? "";
            C("page de LiteBrowser affichée : pas de site", s.Contains("\"site\":\"\"") && s.Contains("\"kind\":\"page\""), s);
            C("… l'onglet de fond qui joue du son est listé (site seul)", s.Contains("\"others\":[{\"site\":\"example.org\""), s);
            first.Audio = false;

            // Navigation privée : rien
            int before = suiviPosts;
            await NewTab("https://example.com/", priv: true);
            for (int i = 0; i < 80 && Cur.Loading; i++) await Task.Delay(100);
            C("onglet privé affiché : aucun rapport", await Report() == null && suiviPosts == before, suiviLastJson ?? "rien");
            var privTab = Cur; privTab.Audio = true;
            SelectTab(tabs.IndexOf(first)); await Task.Delay(300);
            var o = await Report() ?? "";
            C("onglet privé en fond qui joue : jamais listé", o.Contains("\"site\":\"example.org\"") && !o.Contains("example.com"), o);
            privTab.Audio = false;

            // Réglage coupé : plus rien
            sanctuaryShare = false; before = suiviPosts;
            C("réglage coupé : aucun rapport", await Report() == null && suiviPosts == before);
            sanctuaryShare = true;
            await NewTab("https://litebrowser.home/settings.html");
            for (int i = 0; i < 80 && Cur.Loading; i++) await Task.Delay(100);
            await Task.Delay(600);
            var row = await Cur.View.CoreWebView2.ExecuteScriptAsync("(()=>{const i=document.querySelector('input[data-set=\"sanctuaryShare\"]');return i?(i.checked?'on':'off')+'|'+i.closest('.row').innerText.replace(/\\s+/g,' '):'absent'})()");
            C("Réglages : la ligne « Partager l'activité avec Sanctuary » est là, cochée", row.Contains("on|") && row.Contains("Sanctuary"), row);
            await ShotAsync(name + "_reglage");
        }
        catch (Exception ex) { C("le test a planté", false, ex.Message); }
        System.IO.File.WriteAllLines(System.IO.Path.Combine(ShotsDir, name + ".txt"), r);
    }
}
