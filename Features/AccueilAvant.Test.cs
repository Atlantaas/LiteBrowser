// Tests hors écran de la phase finale (refonte de l'accueil) : état « avant », pour comparer après la refonte.
//  « nom=accueil-captures »  : l'accueil à 1440×900 et 800×900, de jour et de nuit (horloge de la page seulement),
//                              avec 0, 8 et 24 favoris, thèmes M8, clair et Sanctuary ; plus une capture pleine page par largeur.
//  « nom=accueil-lancement » : première image de l'accueil au lancement (depuis le départ du processus), puis 30 s de repos
//                              sur l'accueil : mémoire de travail et processeur de l'appli ET de tous les processus du moteur.
// Rien ne change dans l'appli : favoris et thème du dossier de test seulement (LITEBROWSER_DATA), son jamais joué.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

partial class BrowserForm
{
    static readonly (string Title, string Url)[] AccueilFavorisTest =
    {
        ("YouTube", "https://www.youtube.com/"), ("Twitch", "https://www.twitch.tv/"), ("Gentle Mates", "https://gentlemates.com/"),
        ("Mawaqit", "https://mawaqit.net/"), ("Wikipédia", "https://fr.wikipedia.org/"), ("Météo-France", "https://meteofrance.com/"),
        ("Le Monde", "https://www.lemonde.fr/"), ("GitHub", "https://github.com/"), ("Gmail", "https://mail.google.com/"),
        ("Amazon", "https://www.amazon.fr/"), ("Leboncoin", "https://www.leboncoin.fr/"), ("Doctolib", "https://www.doctolib.fr/"),
        ("SNCF Connect", "https://www.sncf-connect.com/"), ("Ameli", "https://www.ameli.fr/"), ("Impots.gouv", "https://www.impots.gouv.fr/"),
        ("Quran.com", "https://quran.com/"), ("Discord", "https://discord.com/app"), ("Reddit", "https://www.reddit.com/"),
        ("Netflix", "https://www.netflix.com/"), ("Spotify", "https://open.spotify.com/"), ("Liquipedia", "https://liquipedia.net/"),
        ("Légifrance", "https://www.legifrance.gouv.fr/"), ("La Poste", "https://www.laposte.fr/"), ("Deezer", "https://www.deezer.com/"),
    };

    async Task<string> AccueilJs(CoreWebView2 c, string s)
    {
        if (c == null) return "";
        var p = c.ExecuteScriptAsync(s);
        var v = await Task.WhenAny(p, Task.Delay(5000)) == p ? p.Result : "\"(pas de réponse)\"";
        try { return JsonSerializer.Deserialize<string>(v) ?? ""; } catch { return v; }
    }

    async Task AccueilCapturesTest(string name)
    {
        var r = new List<string>();
        void Save() { try { File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r); } catch { } }
        void C(string what, bool ok, string d = "") { r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : "")); Save(); }
        void I(string what) { r.Add("INFO  " + what); Save(); }
        async Task Wait(Func<bool> cond, int ms) { for (int i = 0; i < ms / 100 && !cond(); i++) await Task.Delay(100); }
        // horloge de la page seulement (comme le test accueilnuit) : l'accueil lit Date ; rien ne change côté LiteBrowser
        string Clock(DateTime at) => "(() => { const R = window.__R || Date; window.__R = R; const off = " +
            (long)(at - DateTime.Now).TotalMilliseconds + "; class D extends R { constructor(...a) { if (a.length) super(...a); else super(R.now() + off); } static now() { return R.now() + off; } }" +
            " window.Date = D; nowDrawn = true; arcIntroAt = 0; tick(); return 'ok'; })()";
        var themeAvant = themeName;
        var favAvant = favorites.ToList();
        var tailleAvant = Size;
        try
        {
            if (FocusOn) StopFocus();
            await Wait(() => prayerDay != null, 15000);
            C("horaires chargés (hub de test)", prayerDay != null, prayerDay?.Source ?? "aucun");
            await NewTab(HomeUrl);
            await Wait(() => homeReadyFor(Cur), 8000);
            await Task.Delay(1500);
            var home = Cur.View.CoreWebView2;
            C("accueil ouvert", home != null && IsHome(home.Source), home?.Source ?? "");
            // matchs et chaînes : lus sur Internet, on leur laisse le temps (sinon la capture montre le squelette)
            for (int i = 0; i < 60 && (await AccueilJs(home, "document.querySelector('#matches .state')?.textContent || ''")).StartsWith("Chargement"); i++) await Task.Delay(250);

            async Task Favoris(int n)
            {
                favorites.Clear();
                favorites.AddRange(AccueilFavorisTest.Take(n));
                RefreshFavBar(); PerformLayout(); RefreshLocalPages();
                await Task.Delay(500);
            }
            async Task Moment(string quand)
            {
                var at = DateTime.Today + (quand == "nuit" ? new TimeSpan(22, 40, 0) : new TimeSpan(14, 10, 0));
                await AccueilJs(home, Clock(at));
                await Task.Delay(700);
            }
            async Task Taille(int w)
            {
                if (Size.Width != w || Size.Height != 900) { Size = new Size(w, 900); await Task.Delay(1200); }
            }
            async Task Shot(string label)
            {
                await AccueilJs(home, "document.activeElement && document.activeElement.blur(); scrollTo(0, 0); 'ok'");
                await Task.Delay(400);
                await ShotAsync(name + "_" + label);
                var tuiles = await AccueilJs(home, "String(document.querySelectorAll('#tiles .tile').length)");
                var h = await AccueilJs(home, "String(document.documentElement.scrollHeight)");
                var hello = await AccueilJs(home, "document.getElementById('hello').textContent");
                I($"{label} : {tuiles} tuiles, page {h} px de haut, salut « {hello} », barre de favoris {(favBar.Visible ? "visible" : "cachée")}");
            }
            async Task PleinePage(string label)
            {
                var h = int.TryParse(await AccueilJs(home, "String(document.documentElement.scrollHeight)"), out var hh) ? hh : 0;
                var w = int.TryParse(await AccueilJs(home, "String(document.documentElement.clientWidth)"), out var ww) ? ww : 0;
                if (h <= 0 || w <= 0) { C("pleine page " + label, false, "taille de page inconnue"); return; }
                var res = await home.CallDevToolsProtocolMethodAsync("Page.captureScreenshot",
                    JsonSerializer.Serialize(new { format = "png", captureBeyondViewport = true, clip = new { x = 0, y = 0, width = w, height = h, scale = 1 } }));
                using var doc = JsonDocument.Parse(res);
                File.WriteAllBytes(Path.Combine(ShotsDir, name + "_" + label + ".png"), Convert.FromBase64String(doc.RootElement.GetProperty("data").GetString()));
                I($"{label} : pleine page {w}×{h} px");
            }

            foreach (var th in new[] { "m8", "light", "sanctuary" })
            {
                SetTheme(th);
                await Task.Delay(800);
                foreach (var w in new[] { 1440, 800 })
                {
                    await Taille(w);
                    foreach (var n in th == "m8" ? new[] { 0, 8, 24 } : new[] { 8 })
                    {
                        await Favoris(n);
                        foreach (var quand in th == "m8" && n == 8 ? new[] { "jour", "nuit" } : new[] { "jour" })
                        {
                            await Moment(quand);
                            await Shot($"{th}_{w}_{n}fav_{quand}");
                        }
                    }
                    if (th == "m8") { await Favoris(8); await Moment("jour"); await PleinePage($"{th}_{w}_8fav_jour_pleinepage"); }
                }
                await Taille(1440);
            }
            var tuiles24 = await AccueilJs(home, "String(document.querySelectorAll('#tiles .tile').length)");
            C("24 favoris : l'accueil n'en montre que 8 (Take(8) de SendHomeData)", tuiles24 == "8", tuiles24);
        }
        catch (Exception ex) { C("captures sans exception", false, ex.ToString().Split('\n')[0]); }
        finally
        {
            favorites.Clear(); favorites.AddRange(favAvant); RefreshFavBar();
            if (themeName != themeAvant) SetTheme(themeAvant);
            Size = tailleAvant;
        }
        Save();
    }

    async Task AccueilLancementTest(string name)
    {
        var r = new List<string>();
        void Save() { try { File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r); } catch { } }
        void C(string what, bool ok, string d = "") { r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : "")); Save(); }
        void I(string what) { r.Add("INFO  " + what); Save(); }
        try
        {
            var app = Process.GetCurrentProcess();
            double depart = new DateTimeOffset(app.StartTime.ToUniversalTime()).ToUnixTimeMilliseconds();
            var t0 = tabs.FirstOrDefault(t => IsHome(t.View.CoreWebView2?.Source));
            var home = t0?.View.CoreWebView2;
            C("1er onglet = accueil", home != null, home?.Source ?? "aucun");
            if (home == null) return;
            // performance.timeOrigin + startTime = heure absolue (ms) : comparée au départ du processus
            var js = "JSON.stringify((() => { const o = performance.timeOrigin, n = performance.getEntriesByType('navigation')[0] || {}," +
                     " p = Object.fromEntries(performance.getEntriesByType('paint').map(e => [e.name, e.startTime]));" +
                     " return { origine: o, fcp: o + (p['first-contentful-paint'] ?? NaN), fp: o + (p['first-paint'] ?? NaN), dcl: o + (n.domContentLoadedEventEnd ?? NaN) }; })())";
            using (var doc = JsonDocument.Parse(await AccueilJs(home, js)))
            {
                double V(string k) => doc.RootElement.GetProperty(k).ValueKind == JsonValueKind.Number ? doc.RootElement.GetProperty(k).GetDouble() : double.NaN;
                I($"lancement : départ du processus → début du chargement de l'accueil {V("origine") - depart:0} ms");
                I($"lancement : départ du processus → première image de l'accueil (first-contentful-paint) {V("fcp") - depart:0} ms");
                I($"lancement : départ du processus → DOMContentLoaded de l'accueil {V("dcl") - depart:0} ms");
                C("première image mesurée", !double.IsNaN(V("fcp")), $"{V("fcp") - depart:0} ms");
            }
            // détail de la première image : tâches longues (tampon du navigateur), ressources chargées avant, premier rendu
            await AccueilJs(home, "window.__lt = []; try { new PerformanceObserver(l => { for (const e of l.getEntries()) __lt.push(Math.round(e.startTime) + '+' + Math.round(e.duration)); }).observe({ type: 'longtask', buffered: true }); } catch { } 'ok'");
            await Task.Delay(300);
            var detail = await AccueilJs(home, @"JSON.stringify((() => { const out = { longues: window.__lt || [] }, p = Object.fromEntries(performance.getEntriesByType('paint').map(e => [e.name, Math.round(e.startTime)])), n = performance.getEntriesByType('navigation')[0] || {};
    out.fp = p['first-paint']; out.fcp = p['first-contentful-paint']; out.dcl = Math.round(n.domContentLoadedEventEnd || 0); out.reponse = Math.round(n.responseEnd || 0);
    out.res = performance.getEntriesByType('resource').filter(e => e.startTime < (out.fcp || 1e9)).map(e => e.name.split('/').pop().split('?')[0] + ' ' + Math.round(e.startTime) + '→' + Math.round(e.responseEnd)).join(', ');
    return out; })())");
            var animsAvant = await AccueilJs(home, "String((window.__baie && __baie.dessins) || 0)");
            await Task.Delay(2000);
            var animsRepos = await AccueilJs(home, "JSON.stringify({ anims: document.getAnimations().map(a => (a.animationName || a.constructor.name) + '@' + ((a.effect && a.effect.target && (a.effect.target.id || a.effect.target.className)) || '?') + ':' + a.playState), dessins: (window.__baie && __baie.dessins) || 0, cache: document.hidden })");
            I($"repos : animations en cours et images WebGL dessinées en 2 s · {animsRepos} (avant : {animsAvant} images)");
            I("lancement : détail de la première image (ms depuis le début du chargement) · " + detail);
            var rempli = await AccueilJs(home, "String(!!document.querySelector('#now .nt, #now .ns'))");
            C("accueil rempli (carte « Maintenant »)", rempli == "true", rempli);
            if (sel != tabs.IndexOf(t0)) SelectTab(tabs.IndexOf(t0));
            await Task.Delay(3000);

            // ---- repos 30 s sur l'accueil : appli + moteur (tous les processus WebView2 de cette fenêtre)
            List<Process> Procs()
            {
                var l = new List<Process> { Process.GetCurrentProcess() };
                foreach (var pi in env.GetProcessInfos()) { try { l.Add(Process.GetProcessById(pi.ProcessId)); } catch { } }
                return l;
            }
            (double cpuMs, long ws, long priv, int n) Mesure()
            {
                double cpu = 0; long ws = 0, priv = 0; int n = 0;
                foreach (var p in Procs()) { try { p.Refresh(); cpu += p.TotalProcessorTime.TotalMilliseconds; ws += p.WorkingSet64; priv += p.PrivateMemorySize64; n++; } catch { } finally { p.Dispose(); } }
                return (cpu, ws, priv, n);
            }
            double appCpu0 = app.TotalProcessorTime.TotalMilliseconds;
            var a = Mesure(); var w = Stopwatch.StartNew();
            long wsMax = a.ws;
            for (int i = 0; i < 30; i++) { await Task.Delay(1000); if (i % 5 == 4) wsMax = Math.Max(wsMax, Mesure().ws); }
            var b = Mesure(); app.Refresh();
            double ms = w.ElapsedMilliseconds;
            long Mo(long x) => x / (1024 * 1024);
            I($"repos 30 s sur l'accueil : processeur appli {(app.TotalProcessorTime.TotalMilliseconds - appCpu0) / ms * 100:0.00} % d'un cœur · appli + moteur {(b.cpuMs - a.cpuMs) / ms * 100:0.00} % d'un cœur ({b.n} processus)");
            I($"repos 30 s sur l'accueil : mémoire de travail appli + moteur début {Mo(a.ws)} Mo, fin {Mo(b.ws)} Mo, max {Mo(wsMax)} Mo · privée fin {Mo(b.priv)} Mo");
            I("détail : " + await MemorySnapshot("accueil au repos"));
            var anims = await AccueilJs(home, "JSON.stringify(document.getAnimations().filter(x => x.playState === 'running').map(x => (x.animationName || 'transition') + ':' + x.effect.getComputedTiming().iterations))");
            I("animations CSS en cours sur l'accueil après 30 s : " + anims);
            C("repos mesuré", b.n > 1, $"{b.n} processus");
        }
        catch (Exception ex) { C("lancement sans exception", false, ex.ToString().Split('\n')[0]); }
        Save();
    }
}
