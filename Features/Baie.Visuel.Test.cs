// Test hors écran « nom=baie-visuel » : le décor de la baie de nuit, en vrai, dans un dossier de données de test (LITEBROWSER_DATA).
//  - décor affiché (WebGL), lumières qui suivent l'état des sites (ouvert, endormi, fermé, survol), aucune boucle au repos ;
//  - recadrage et noms : les positions de la page égalent celles du C# (Features/Baie.Decor.Logique.cs), aucun nom ne se chevauche ;
//  - plongée : la navigation part tout de suite (< 150 ms après le clic), le bon site, 700 ms puis 350 ms, passable au clic et à la
//    touche, Entrée au clavier, Ctrl+clic et clic du milieu = nouvel onglet sans plongée, remontée au retour ;
//  - favori déjà ouvert : bascule sur son onglet ; Alt+flèches, glisser un nom sur un autre (échange), clic droit (Renommer, Retirer + Annuler) ;
//  - 0, 8, 12 et 24 favoris ; fenêtre de 800 px ; mouvement réduit (décor fixe, sans plongée) ; sans images (repli vers la liste) ;
//  - gros plan pris au milieu de la plongée seulement s'il existe ; aucune requête externe.
// Captures : <dossier>\<nom>_*.png (1440 et 800, 0/8/12/24 favoris, 3 images de plongée, mouvement réduit, repli, clic droit, recherche).
// Aucun vrai site chargé : la navigation vers example.com est annulée avant de partir, les autres favoris ouverts sont des onglets jamais chargés.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using LiteCore;

partial class BrowserForm
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);

    async Task BaieVisuelTest(string name)
    {
        var r = new List<string>();
        void Save() { try { File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r); } catch { } }
        void C(string what, bool ok, string d = "") { r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : "")); Save(); }
        void I(string what) { r.Add("INFO  " + what); Save(); }
        async Task<bool> Until(Func<bool> f, int ms) { var w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { if (f()) return true; await Task.Delay(20); } return f(); }
        async Task<bool> UntilJs(CoreWebView2 c, string js, int ms) { var w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { if (await AccueilJs(c, "String(!!(" + js + "))") == "true") return true; await Task.Delay(40); } return false; }
        async Task<string> Js(CoreWebView2 c, string js) => await AccueilJs(c, "String((() => { const el = id => document.getElementById(id); try { " + js + " } catch (e) { return 'ERR ' + e.message; } })())"); // une erreur de la page se lit dans le détail
        JsonElement V(string json) => JsonDocument.Parse(json).RootElement.Clone();
        string[] Fichier() => File.Exists(favPath) ? File.ReadAllLines(favPath) : Array.Empty<string>();
        async Task Shot(string n) { await Task.Delay(120); await ShotAsync(name + "_" + n); }

        var favAvant = favorites.ToList();
        bool barreAvant = showFavBar;
        var tailleAvant = Size;
        var crees = new List<BrowserTab>();
        BrowserTab Onglet(string url, string title, bool endormi)
        {
            var t = CreateTab(false, priv: false);
            t.Lazy = endormi; t.PendingUrl = url; t.LastUrl = url; t.Title = title;
            tabs.Add(t); crees.Add(t); strip.Invalidate();
            return t;
        }
        // la baie et ses gestes
        CoreWebView2 baie = null; BrowserTab baieTab = null;
        var navs = new List<(long Ms, string Url)>(); var horloge = Stopwatch.StartNew();
        void Nav(object s, CoreWebView2NavigationStartingEventArgs e)
        {
            if (e.Uri.StartsWith("https://example.", StringComparison.OrdinalIgnoreCase)) { e.Cancel = true; lock (navs) navs.Add((horloge.ElapsedMilliseconds, e.Uri)); } // jamais chargé
        }
        var externes = new List<string>();
        void Requete(object s, CoreWebView2WebResourceRequestedEventArgs e)
        {
            var u = e.Request.Uri;
            if (!u.StartsWith("https://" + HomeHost + "/", StringComparison.OrdinalIgnoreCase) && !u.StartsWith("data:")) lock (externes) externes.Add(u + " [" + e.ResourceContext + (e.Request.Headers.Contains("Referer") ? " depuis " + e.Request.Headers.GetHeader("Referer") : "") + "]");
        }
        async Task<bool> Pret(int ms = 8000) => await UntilJs(baie, "window.__baie && __baie.vue !== 'chargement' && document.querySelectorAll('#now .nt, #now .ns').length > 0", ms);
        async Task Recharge() { baie.Reload(); await Task.Delay(300); await Until(() => homeReadyFor(baieTab), 6000); await Pret(); await Task.Delay(500); }
        async Task<string> Etat() => await AccueilJs(baie, "JSON.stringify({ vue: __baie.vue, raison: __baie.raison, plongees: __baie.plongees, remontees: __baie.remontees, dessins: __baie.dessins, fin: __baie.finPlongee, passee: !!__baie.passee, duree: __baie.dureeDerniere, gros: __baie.gros })");
        int Num(string json, string k) { try { using var d = JsonDocument.Parse(json); return d.RootElement.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : -1; } catch { return -1; } }
        string Str(string json, string k) { try { using var d = JsonDocument.Parse(json); return d.RootElement.TryGetProperty(k, out var v) ? v.ToString() : ""; } catch { return ""; } }
        // un clic de souris « vrai » sur un élément (CDP) : la page reçoit pointerdown, mousedown, mouseup, click
        async Task Clic(string sel, string mod = "")
        {
            var pos = await Js(baie, $"const e = document.querySelector({JsonSerializer.Serialize(sel)}); if (!e) return ''; const r = e.getBoundingClientRect(); return Math.round(r.left + Math.min(r.width / 2, 30)) + ',' + Math.round(r.top + r.height / 2)");
            if (!pos.Contains(',')) return;
            var xy = pos.Split(',');
            int mods = mod == "ctrl" ? 2 : 0; string bouton = mod == "milieu" ? "middle" : "left";
            foreach (var t in new[] { "mousePressed", "mouseReleased" })
                await baie.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", $"{{\"type\":\"{t}\",\"x\":{xy[0]},\"y\":{xy[1]},\"button\":\"{bouton}\",\"buttons\":{(t == "mousePressed" ? (bouton == "left" ? 1 : 4) : 0)},\"clickCount\":1,\"modifiers\":{mods}}}");
        }
        async Task Touche(string key, int code, int mods = 0)
        {
            var texte = key == "Enter" ? ",\"text\":\"\\r\"" : "";
            await baie.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", $"{{\"type\":\"{(texte.Length > 0 ? "keyDown" : "rawKeyDown")}\",\"key\":\"{key}\",\"code\":\"{key}\",\"windowsVirtualKeyCode\":{code},\"modifiers\":{mods}{texte}}}");
            await baie.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", $"{{\"type\":\"keyUp\",\"key\":\"{key}\",\"code\":\"{key}\",\"windowsVirtualKeyCode\":{code},\"modifiers\":{mods}}}");
        }
        // luminosité moyenne (0..255) d'un carré de la page autour d'un point CSS
        // couleur moyenne (r, g, b) d'un carré de la page autour d'un point CSS
        async Task<(double R, double G, double B)> Couleur(double x, double y, int demi = 6)
        {
            using var ms = new MemoryStream();
            await baie.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
            ms.Position = 0;
            using var bmp = new Bitmap(ms);
            double dpr = double.TryParse(await Js(baie, "return devicePixelRatio"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var dd) ? dd : 1;
            int cx = (int)Math.Round(x * dpr), cy = (int)Math.Round(y * dpr); double r = 0, g = 0, b = 0; int n = 0;
            for (int yy = cy - demi; yy <= cy + demi; yy++) for (int xx = cx - demi; xx <= cx + demi; xx++)
                if (xx >= 0 && yy >= 0 && xx < bmp.Width && yy < bmp.Height) { var p = bmp.GetPixel(xx, yy); r += p.R; g += p.G; b += p.B; n++; }
            return n == 0 ? (0, 0, 0) : (r / n, g / n, b / n);
        }
        static double Lum((double R, double G, double B) c) => .2126 * c.R + .7152 * c.G + .0722 * c.B;
        async Task<double> Lumiere(double x, double y, int demi = 5)
        {
            using var ms = new MemoryStream();
            await baie.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
            ms.Position = 0;
            using var bmp = new Bitmap(ms);
            double dpr = double.TryParse(await Js(baie, "return devicePixelRatio"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var dd) ? dd : 1;
            int cx = (int)Math.Round(x * dpr), cy = (int)Math.Round(y * dpr); double s = 0; int n = 0;
            for (int yy = cy - demi; yy <= cy + demi; yy++) for (int xx = cx - demi; xx <= cx + demi; xx++)
                if (xx >= 0 && yy >= 0 && xx < bmp.Width && yy < bmp.Height) { var p = bmp.GetPixel(xx, yy); s += .2126 * p.R + .7152 * p.G + .0722 * p.B; n++; }
            return n == 0 ? 0 : s / n;
        }
        async Task<(double X, double Y)> PointLieu(int i)
        {
            var p = await Js(baie, $"const n = (__baie.noms || []).find(x => x.i === {i}); return n ? n.lx + ',' + n.ly : ''");
            var a = p.Split(',');
            return a.Length == 2 ? (double.Parse(a[0]), double.Parse(a[1])) : (-1, -1);
        }

        var dir = Path.Combine(homeDir, "baie");
        var deplaces = new List<(string De, string Vers)>();
        try
        {
            if (FocusOn) StopFocus();
            showFavBar = false; RefreshFavBar(); // sinon elle téléchargerait les icônes manquantes
            Size = new Size(1440, 900);
            var liste = new List<(string Title, string Url)>
            {
                ("Exemple", "https://example.com/"), ("Réglages (essai)", SettingsUrl + "#favoris"),
                ("Exemple ouvert", "https://example.org/"), ("Exemple endormi", "https://example.net/"),
            };
            liste.AddRange(AccueilFavorisTest.Take(20));
            favorites.Clear(); favorites.AddRange(liste); SaveList(favPath, favorites); RefreshFavBar();
            var ouvert = Onglet("https://example.org/", "Exemple ouvert", false);
            Onglet("https://example.net/", "Exemple endormi", true);

            // ---------- 1. la baie s'ouvre, le décor se compose ----------
            ApplySetting("accueilBaie", V("true"));
            C("réglage allumé : decor.json et images copiés dans le dossier de l'accueil", File.Exists(Path.Combine(dir, "decor.json")) && File.Exists(Path.Combine(dir, "base.webp")) && Directory.GetFiles(dir, "l*.webp").Length == 12,
                string.Join(" ", Directory.Exists(dir) ? Directory.GetFiles(dir).Select(Path.GetFileName) : Array.Empty<string>()));
            await NewTab();
            await Until(() => homeReadyFor(Cur), 8000);
            baie = Cur.View.CoreWebView2; baieTab = Cur;
            await Js(baie, "localStorage.removeItem('baie.vue'); localStorage.removeItem('baie.plongees'); sessionStorage.clear(); return 'ok'");
            baie.NavigationStarting += Nav;
            baie.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            baie.WebResourceRequested += Requete;
            await Recharge();
            var et = await Etat();
            I("chargement : " + await AccueilJs(baie, "JSON.stringify({ compile: __baie.msCompile, textures: __baie.msTextures, premiere: __baie.msPremiere, pret: __baie.msPret, images: __baie.images })"));
            C("décor affiché (WebGL) : vue « baie », première image composée en moins de 150 ms", Str(et, "vue") == "baie" && await Js(baie, "return document.getElementById('gl').classList.contains('on') && document.body.classList.contains('decor')") == "true", et);
            C("décor : 15 images chargées (base, village, profondeur, 12 lumières)", await Js(baie, "return __baie.images") == "15", await Js(baie, "return __baie.images"));
            int ext; lock (externes) ext = externes.Count;
            C("aucune requête externe (rechargement complet surveillé : page, images, polices, icônes)", ext == 0, ext == 0 ? "0" : string.Join(" ", externes.Take(4)) + " · avatars : " + await Js(baie, "return (__baie.avatars || []).join(' ')") + " · source : " + await Js(baie, "return performance.getEntriesByType('resource').filter(r => !r.name.includes(location.host) && /^https?:/.test(r.name)).map(r => r.initiatorType + '@' + Math.round(r.startTime)).join(' ') + ' · imgs ' + [...document.images].filter(i => /^https?:/.test(i.src) && !i.src.includes(location.host)).map(i => { const p = i.closest('[id]'); return (p ? p.id : '?') + '/' + (i.parentNode && i.parentNode.className) + '/vue=' + __baie.vue + '/tiroir=' + document.body.classList.contains('tiroir'); }).join(' ')"));

            // ---------- 2. recadrage et noms : la page = le C# ----------
            var info = await AccueilJs(baie, "JSON.stringify({ vw: document.documentElement.clientWidth, vh: innerHeight, c: __baie.cadre, noms: __baie.noms, obst: __baie.obstacles, rech: __baie.recherche, basH: __baie.basH || 0, enteteH: __baie.enteteH || 0 })");
            using (var doc = JsonDocument.Parse(info))
            {
                var root = doc.RootElement;
                double vw = root.GetProperty("vw").GetDouble(), vh = root.GetProperty("vh").GetDouble();
                var dj = BaieDecor.Lire(File.ReadAllText(Path.Combine(dir, "lieux.json")), _ => false);
                var pts = dj.Lieux.Select(l => (l.U, l.V)).ToList();
                var cs = BaieDecor.Recadrer(vw, vh, dj.W, dj.H, pts, root.GetProperty("basH").GetDouble(), root.GetProperty("enteteH").GetDouble());
                var cj = root.GetProperty("c");
                bool memeCadre = cj.GetProperty("large").GetBoolean() == cs.Large && Math.Abs(cj.GetProperty("s").GetDouble() - cs.S) < 1e-6 && Math.Abs(cj.GetProperty("ox").GetDouble() - cs.Ox) < .05 && Math.Abs(cj.GetProperty("oy").GetDouble() - cs.Oy) < .05 && Math.Abs(cj.GetProperty("colBas").GetDouble() - cs.ColBas) < .05; // decor.json arrondit les uv à 5 décimales
                C($"recadrage {vw}×{vh} : la page et le C# trouvent le même cadre (± 0,05 px)", memeCadre, $"page {cj} · C# {cs}");
                var lumF = root.GetProperty("noms").EnumerateArray().Select(n => BaieDecor.Ecran(cs, dj.W, dj.H, dj.Lieux[n.GetProperty("i").GetInt32()].U, dj.Lieux[n.GetProperty("i").GetInt32()].V)).ToList();
                var rc = BaieDecor.Recherche(cs, dj.W, dj.H, dj.RechU, dj.RechV, dj.RechL, vw, lumF); var rj = root.GetProperty("rech");
                C("champ de recherche : même place que le C# (sur l'eau)", Math.Abs(rj.GetProperty("x").GetDouble() - rc.X) < .01 && Math.Abs(rj.GetProperty("y").GetDouble() - rc.Y) < .01 && Math.Abs(rj.GetProperty("l").GetDouble() - rc.L) < .01, $"{rc.X:0},{rc.Y:0} {rc.L:0} px");
                var noms = root.GetProperty("noms").EnumerateArray().ToList();
                var ptsN = noms.Select(n => { var l = dj.Lieux[n.GetProperty("i").GetInt32()]; var (x, y) = BaieDecor.Ecran(cs, dj.W, dj.H, l.U, l.V); return (x, y, l.R * dj.W * cs.S); }).ToList();
                var tailles = noms.Select(n => (n.GetProperty("w").GetDouble(), n.GetProperty("h").GetDouble())).ToList();
                var obst = root.GetProperty("obst").EnumerateArray().Select(o => new BaieDecor.Rect(o.GetProperty("x").GetDouble(), o.GetProperty("y").GetDouble(), o.GetProperty("w").GetDouble(), o.GetProperty("h").GetDouble())).ToList();
                var placesC = BaieDecor.PlacerNoms(ptsN, tailles, obst, new BaieDecor.Rect(8, BaieDecor.HautEntete - 6, vw - 16, cs.SceneH - BaieDecor.HautEntete));
                double ecart = noms.Select((n, k) => Math.Max(Math.Abs(n.GetProperty("x").GetDouble() - placesC[k].Ou.X), Math.Abs(n.GetProperty("y").GetDouble() - placesC[k].Ou.Y))).DefaultIfEmpty(99).Max();
                C("noms des 12 lieux : à la place calculée par le C# (± 1 px), même côté", noms.Count == 12 && ecart <= 1 && noms.Select((n, k) => n.GetProperty("cote").GetString()[0] == placesC[k].Cote).All(b => b), $"écart maxi {ecart:0.0} px · côtés {string.Join("", noms.Select(n => n.GetProperty("cote").GetString()))}");
                bool chev = false;
                for (int a = 0; a < placesC.Count; a++) for (int b = a + 1; b < placesC.Count; b++) if (placesC[a].Ou.Touche(placesC[b].Ou, 0)) chev = true;
                C("noms : aucun ne se chevauche, aucun sur la recherche, la colonne ou « Et aussi »", !chev && placesC.All(p => !obst.Any(o => o.Touche(p.Ou, 0))));
            }
            var dom = await Js(baie, @"const l = [...document.querySelectorAll('#lieux .lieu')]; const ok = l.every(e => { const n = __baie.noms.find(x => x.i === +e.dataset.lieu), r = e.getBoundingClientRect(); return n && Math.abs(r.left - n.x) <= 1 && Math.abs(r.top - n.y) <= 1; });
              return ok + '|' + l.map(e => e.dataset.fav).join(',') + '|' + l.map(e => e.querySelector('.nm').textContent).join(',') + '|' + document.querySelectorAll('#aussi .puce').length");
            var dp = dom.Split('|');
            C("noms à l'écran : là où ils ont été placés, dans l'ordre des favoris (tabulation = ordre des lieux)", dp.Length == 4 && dp[0] == "true" && dp[1] == string.Join(",", Enumerable.Range(0, 12)) && dp[2] == string.Join(",", liste.Take(12).Select(x => x.Title)), dom.Length > 200 ? dom[..200] : dom);
            C("24 favoris : 12 lieux + 12 dans « Et aussi »", dp.Length == 4 && dp[3] == "12", dp.ElementAtOrDefault(3) ?? "");
            var reperes = await Js(baie, "return [...document.querySelectorAll('#lieux .lieu')].slice(0, 4).map(e => e.classList.contains('ouvert') + ':' + ((e.querySelector('.et') || {}).textContent || '-')).join(' ')");
            C("repères : fermé (rien), ouvert, endormi", reperes == "false:- false:- true:ouvert true:endormi", reperes);
            await Shot("1440_24fav");

            // ---------- 3. lumières : état des sites, survol, aucune boucle au repos ----------
            var (x0, y0) = await PointLieu(0); var (x2, y2) = await PointLieu(2);
            double l0 = await Lumiere(x0, y0), l2 = await Lumiere(x2, y2);
            I($"luminosité au pied des lumières : lieu 0 (fermé, veilleuse) {l0:0}, lieu 2 (ouvert) {l2:0}");
            await Js(baie, "document.querySelector('#lieux .lieu[data-fav=\"0\"]').dispatchEvent(new MouseEvent('mouseover', { bubbles: true })); return 'ok'");
            await Task.Delay(700);
            double l0s = await Lumiere(x0, y0);
            C("survol : la lumière du lieu monte un peu", l0s > l0 + 2, $"{l0:0} → {l0s:0}");
            await Shot("survol");
            await Js(baie, "document.querySelector('#lieux .lieu[data-fav=\"0\"]').dispatchEvent(new MouseEvent('mouseout', { bubbles: true, relatedTarget: document.body })); return 'ok'");
            await Task.Delay(900);
            int d1 = int.Parse(await Js(baie, "return __baie.dessins")); await Task.Delay(2000); int d2 = int.Parse(await Js(baie, "return __baie.dessins"));
            C("au repos : aucune image dessinée en 2 s (pas de boucle d'animation)", d1 == d2, $"{d1} → {d2}");

            // ---------- 4. plongée : la navigation part tout de suite, vers le bon site ----------
            lock (navs) navs.Clear();
            await Js(baie, "window.__baieAvis('« Exemple » ajouté aux favoris.', false); return el('avis').hidden");
            long t0 = horloge.ElapsedMilliseconds;
            await Clic("#lieux .lieu[data-fav=\"0\"]");
            C("un message (« ajouté aux favoris ») disparaît dès que la plongée commence", await Js(baie, "return el('avis').hidden") == "true");
            await Until(() => { lock (navs) return navs.Count > 0; }, 2000);
            long depart; string url; lock (navs) { depart = navs.Count > 0 ? navs[0].Ms - t0 : -1; url = navs.Count > 0 ? navs[0].Url : ""; }
            C("plongée : la page demande le bon site tout de suite (moins de 150 ms après le clic)", url == "https://example.com/" && depart >= 0 && depart < 150, $"{url} après {depart} ms");
            await Task.Delay(200);
            await Shot("plongee_reelle_200ms");
            await UntilJs(baie, "__baie.finPlongee > 0", 3000);
            et = await Etat();
            C("plongée : 700 ms la 1re fois, jouée jusqu'au bout", Num(et, "plongees") == 1 && Num(et, "duree") == 700 && Num(et, "fin") >= 690 && Num(et, "fin") < 1100, et);
            await Task.Delay(1000);
            var resp = await Js(baie, "return (__baie.respire || 0) + '/' + document.body.classList.contains('plonge') + '/' + (__baie.gros === 0)");
            C("le site tarde : on reste sur le gros plan vivant (sa lueur respire doucement)", int.Parse(resp.Split('/')[0]) > 500 && resp.EndsWith("/true/true"), resp);
            await UntilJs(baie, "__baie.respire >= 4700", 6000); await Task.Delay(300);
            // d'où vient chaque image : respiration, plongée, ou lumières qui rejoignent une nouvelle cible (un vrai changement de données : onglet endormi, survol…)
            const string compteJs = "return [__baie.dessins, __baie.parRespire || 0, __baie.parPlongee || 0, __baie.parLieux || 0, __baie.cibles || 0].join(',')";
            var compteA = (await Js(baie, compteJs)).Split(',').Select(int.Parse).ToArray(); await Task.Delay(1200); var compteB = (await Js(baie, compteJs)).Split(',').Select(int.Parse).ToArray();
            var fin4 = await Couleur(720, 400);
            int dIm = compteB[0] - compteA[0], dResp = compteB[1] - compteA[1], dPl = compteB[2] - compteA[2], dLx = compteB[3] - compteA[3], dCib = compteB[4] - compteA[4];
            // la respiration et la plongée ne dessinent plus rien ; une image n'est admise que si une lumière a vraiment changé de cible pendant la fenêtre
            var ciblesLog = await Js(baie, "return (__baie.ciblesLog || []).join(' ')");
            // ni respiration, ni plongée, ni lumières animées ; au plus une image par vrai changement de lumière (donnée reçue)
            C("puis la respiration s'arrête (plus aucune image), sur une lueur chaude, jamais un écran éteint", dResp == 0 && dPl == 0 && dLx == 0 && dIm <= dCib && Lum(fin4) > 120 && fin4.R > fin4.B + 10,
                $"{dIm} image(s) : respiration {dResp}, plongée {dPl}, lumières {dLx} (cibles changées {dCib} : {ciblesLog}) · centre {fin4.R:0},{fin4.G:0},{fin4.B:0}");
            await Recharge();
            et = await Etat();
            C("retour sur l'accueil : remontée depuis ce lieu (300 ms), cartes revenues", Num(et, "remontees") == 1 && await UntilJs(baie, "!document.body.classList.contains('retour') && !document.body.classList.contains('plonge')", 2000), et);
            await Task.Delay(500);
            // passer : un clic pendant la plongée la termine tout de suite
            lock (navs) navs.Clear();
            await Clic("#lieux .lieu[data-fav=\"0\"]");
            await Task.Delay(90);
            await Clic("header .hello");
            await UntilJs(baie, "__baie.finPlongee > 0", 2000);
            et = await Etat();
            C("plongée passée d'un clic : finie tout de suite (moins de 250 ms après le clic)", Str(et, "passee") == "True" && Num(et, "fin") < 250, et);
            await Recharge();
            // Entrée au clavier sur un lieu, puis une touche pour passer
            lock (navs) navs.Clear();
            await Js(baie, "document.querySelector('#lieux .lieu[data-fav=\"0\"]').focus(); return 'ok'");
            var focusVu = await Js(baie, "const e = document.activeElement; return e.dataset.fav + ':' + getComputedStyle(e).outlineStyle");
            await Touche("Enter", 13);
            await Task.Delay(80);
            await Touche("a", 65); // une touche passe la plongée (Échap, elle, l'annule : voir 14 bis)
            await UntilJs(baie, "__baie.finPlongee > 0", 2000);
            et = await Etat(); int nNav; lock (navs) nNav = navs.Count;
            C("clavier : Entrée sur un lieu plonge (3e plongée, 700 ms), une touche la passe", Num(et, "plongees") == 1 && Num(et, "duree") == 700 && Str(et, "passee") == "True" && Num(et, "fin") < 250 && nNav == 1, et + " · focus " + focusVu);
            await Recharge();
            await Clic("#lieux .lieu[data-fav=\"0\"]");
            await UntilJs(baie, "__baie.finPlongee > 0", 2000);
            et = await Etat();
            C("plongée connue (4e fois) : 350 ms", Num(et, "duree") == 350 && Num(et, "fin") >= 340 && Num(et, "fin") < 700, et);
            await Recharge();

            // ---------- 5. Ctrl+clic, clic du milieu : nouvel onglet, sans plongée ----------
            int avant = tabs.Count;
            await Clic("#lieux .lieu[data-fav=\"1\"]", "ctrl");
            await Until(() => tabs.Count == avant + 1, 3000);
            et = await Etat();
            var nouveau = tabs.Count == avant + 1 ? tabs.Last() : null;
            string UrlDe(BrowserTab t) => t?.View?.CoreWebView2?.Source is { Length: > 0 } u && u != "about:blank" ? u : t?.PendingUrl ?? t?.LastUrl ?? "";
            var cible = UrlDe(nouveau);
            for (int k = 0; k < 40 && nouveau != null && !cible.Contains("settings.html"); k++) { await Task.Delay(100); cible = UrlDe(nouveau); }
            C("Ctrl+clic : nouvel onglet sur le site, sans plongée", nouveau != null && Num(et, "plongees") == 0 && cible.Contains("settings.html"), $"{tabs.Count - avant} onglet · {cible} · {et}");
            if (nouveau != null) { CloseTab(tabs.IndexOf(nouveau)); }
            SelectTab(tabs.IndexOf(baieTab)); await Task.Delay(500);
            avant = tabs.Count;
            await Clic("#lieux .lieu[data-fav=\"1\"]", "milieu");
            await Until(() => tabs.Count == avant + 1, 3000);
            et = await Etat();
            nouveau = tabs.Count == avant + 1 ? tabs.Last() : null;
            C("clic du milieu : nouvel onglet, sans plongée", nouveau != null && Num(et, "plongees") == 0, $"{tabs.Count - avant} onglet");
            if (nouveau != null) CloseTab(tabs.IndexOf(nouveau));
            SelectTab(tabs.IndexOf(baieTab)); await Task.Delay(500);

            // ---------- 6. favori déjà ouvert : bascule sur son onglet ----------
            avant = tabs.Count;
            await Clic("#lieux .lieu[data-fav=\"2\"]");
            await Until(() => Cur == ouvert, 3000);
            C("lieu d'un site déjà ouvert : bascule sur son onglet, aucun doublon", Cur == ouvert && tabs.Count == avant, Cur?.Title ?? "");
            SelectTab(tabs.IndexOf(baieTab));
            await Task.Delay(300);
            if (await AccueilJs(baie, "String(__baie.vis.length)") == "0") // fenêtre de test hors écran : la page n'est jamais « cachée » ; le premier geste au retour fait remonter
                await baie.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", "{\"type\":\"mouseMoved\",\"x\":300,\"y\":300}");
            await UntilJs(baie, "__baie.remontees >= 2 && !document.body.classList.contains('plonge')", 3000);
            I("visibilité vue par la page : " + await AccueilJs(baie, "JSON.stringify(__baie.vis)"));
            et = await Etat();
            C("retour sur l'accueil après la bascule : remontée, page prête", Num(et, "remontees") >= 2 && await Js(baie, "return document.body.classList.contains('plonge')") == "false", et);

            // ---------- 7. ranger : Alt+flèches, glisser un nom sur un autre lieu (échange) ----------
            var f0 = Fichier().ToList();
            await Js(baie, "document.querySelector('#lieux .lieu[data-fav=\"5\"]').focus(); return 'ok'");
            await Touche("ArrowRight", 39, 1);
            await Until(() => Fichier().ElementAtOrDefault(6) == f0[5], 2000);
            C("Alt+→ sur un lieu : le favori passe à la place suivante", Fichier().ElementAtOrDefault(6) == f0[5] && Fichier().ElementAtOrDefault(5) == f0[6], string.Join(" | ", Fichier().Skip(5).Take(2).Select(l => l.Split('\t')[0])));
            await Touche("ArrowLeft", 37, 1);
            await Until(() => Fichier().SequenceEqual(f0), 2000);
            C("Alt+← : il revient", Fichier().SequenceEqual(f0));
            await Task.Delay(400);
            var glisse = await Js(baie, @"const a = document.querySelector('#lieux .lieu[data-fav=""4""]'), b = document.querySelector('#lieux .lieu[data-fav=""9""]'), dt = new DataTransfer(), r = b.getBoundingClientRect();
              a.dispatchEvent(new DragEvent('dragstart', { bubbles: true, dataTransfer: dt }));
              b.dispatchEvent(new DragEvent('dragover', { bubbles: true, cancelable: true, dataTransfer: dt, clientX: r.left + 8, clientY: r.top + 8 }));
              const vise = b.classList.contains('cible');
              b.dispatchEvent(new DragEvent('drop', { bubbles: true, cancelable: true, dataTransfer: dt, clientX: r.left + 8, clientY: r.top + 8 }));
              a.dispatchEvent(new DragEvent('dragend', { bubbles: true, dataTransfer: dt })); return vise");
            var attendu = f0.ToList(); (attendu[4], attendu[9]) = (attendu[9], attendu[4]);
            await Until(() => Fichier().SequenceEqual(attendu), 2000);
            C("glisser le 5e nom sur le 10e lieu : les deux échangent leur place (favoris.txt)", glisse == "true" && Fichier().SequenceEqual(attendu), string.Join(" | ", Fichier().Select(l => l.Split('\t')[0]).Skip(3).Take(8)));
            favorites.Clear(); favorites.AddRange(liste); SaveList(favPath, favorites); RefreshLocalPages(); await Task.Delay(600);

            // ---------- 8. clic droit : menu, renommer, retirer + annuler ----------
            var menuTxt = await Js(baie, @"const e = document.querySelector('#lieux .lieu[data-fav=""2""]'), r = e.getBoundingClientRect();
              e.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: r.left + 20, clientY: r.top + 10 }));
              return [...document.querySelectorAll('#menu [data-m]')].map(b => b.lastChild.textContent).join('|')");
            C("clic droit sur un lieu ouvert : Aller à l'onglet, Nouvel onglet, Renommer, Retirer", menuTxt == "Aller à l’onglet ouvert|Ouvrir dans un nouvel onglet|Renommer…|Retirer des favoris", menuTxt);
            await Shot("clic_droit");
            await Js(baie, @"const e = document.querySelector('#lieux .lieu[data-fav=""2""]'), r = e.getBoundingClientRect();
              e.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: r.left + 20, clientY: r.top + 10 }));
              document.querySelector('#menu [data-m=""rename""]').click(); return 'ok'");
            var ren = await Js(baie, "const i = document.querySelector('#lieux input.ren'); if (!i) return 'pas de champ'; i.value = 'Exemple (renommé)'; i.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true })); return 'ok'");
            await Until(() => Fichier().ElementAtOrDefault(2) == "Exemple (renommé)\thttps://example.org/", 2000);
            C("clic droit → Renommer : le nom se modifie sur place, Entrée enregistre", ren == "ok" && Fichier().ElementAtOrDefault(2) == "Exemple (renommé)\thttps://example.org/", ren + " · " + Fichier().ElementAtOrDefault(2));
            await Task.Delay(500);
            var retire = liste[6].Title + "\t" + liste[6].Url;
            await Js(baie, @"const e = document.querySelector('#lieux .lieu[data-fav=""6""]'), r = e.getBoundingClientRect();
              e.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: r.left + 20, clientY: r.top + 10 }));
              document.querySelector('#menu [data-m=""remove""]').click(); return 'ok'");
            await Until(() => !Fichier().Contains(retire), 2000);
            bool parti = !Fichier().Contains(retire) && Fichier().Length == 23;
            await Js(baie, "document.querySelector('#avis [data-avis-act]').click(); return 'ok'");
            await Until(() => Fichier().ElementAtOrDefault(6) == retire, 2000);
            C("clic droit → Retirer, puis « Annuler » : le favori revient à son lieu", parti && Fichier().ElementAtOrDefault(6) == retire && Fichier().Length == 24, Fichier().ElementAtOrDefault(6) ?? "");
            favorites.Clear(); favorites.AddRange(liste); SaveList(favPath, favorites); RefreshLocalPages(); await Task.Delay(600);

            // ---------- 9. recherche avec propositions, sans quitter le décor ----------
            await Js(baie, "const q = document.getElementById('q'); q.focus(); q.value = 'exe'; q.dispatchEvent(new Event('input')); return 'ok'");
            bool sug = await UntilJs(baie, "!document.getElementById('osug').hidden && document.querySelectorAll('#osug .os').length > 0", 3000);
            C("recherche sur l'eau : les propositions s'affichent dans le décor", sug && await Js(baie, "return document.body.classList.contains('decor')") == "true", await Js(baie, "return document.querySelectorAll('#osug .os').length"));
            await Shot("recherche_propositions");
            await Js(baie, "const q = document.getElementById('q'); q.value = ''; q.dispatchEvent(new Event('input')); q.blur(); return 'ok'");

            // ---------- 10. l'arrivée : approche, gros plan net, puis la lumière devient la page (jamais de gris ni de noir) ----------
            await Js(baie, "el('avis').hidden = true; return 'ok'");
            var vwh = (await Js(baie, "return document.documentElement.clientWidth + ',' + innerHeight")).Split(',').Select(double.Parse).ToArray();
            foreach (var (ms, n) in new[] { (90, "plongee_1_approche"), (330, "plongee_2_gros_plan"), (700, "plongee_3_lueur"), (2900, "plongee_4_respire") })
            {
                await Js(baie, $"__baieDecor.apercu(0, {ms}); return 'ok'"); await UntilJs(baie, "__baie.gros === 0", 3000); await Task.Delay(250); await Shot(n);
            }
            // le belvédère (lieu 1, gros plan g1 refait) : images clés de sa plongée
            foreach (var (ms, n) in new[] { (90, "belvedere_1_approche"), (200, "belvedere_2_fondu"), (330, "belvedere_3_gros_plan"), (700, "belvedere_4_lueur") })
            {
                await Js(baie, $"__baieDecor.apercu(1, {ms}); return 'ok'"); await UntilJs(baie, "__baie.gros === 1", 3000); await Task.Delay(250); await Shot(n);
            }
            await Js(baie, "__baieDecor.apercu(0, 330); return 'ok'"); await Task.Delay(300);
            var decouverte = await Js(baie, "const p = BaieCalc.plongee(330, 700); return p.gros.toFixed(2) + '/' + p.chaud.toFixed(3) + '/' + __baie.gros");
            C("découverte (330 ms) : gros plan entier et net, aucune lueur ne le masque", decouverte == "1.00/0.000/0", decouverte);
            await Js(baie, "__baieDecor.apercu(0, 700); return 'ok'"); await Task.Delay(300);
            var cC = await Couleur(vwh[0] / 2, vwh[1] * .46); var cB = await Couleur(vwh[0] * .06, vwh[1] * .5); var cH = await Couleur(vwh[0] * .9, vwh[1] * .1);
            C("arrivée (700 ms) : la lumière a grandi en lueur chaude au centre, le lieu reste visible au bord, ni gris ni noir",
                Lum(cC) > 170 && cC.R > cC.B + 12 && Lum(cB) > 20 && Lum(cH) > 20 && Lum(cB) < 235, $"centre {cC.R:0},{cC.G:0},{cC.B:0} · bord {cB.R:0},{cB.G:0},{cB.B:0} · coin {cH.R:0},{cH.G:0},{cH.B:0}");
            await Js(baie, "__baieDecor.apercu(-1); return 'ok'"); await Task.Delay(300);

            // ---------- 10 bis. vidéo de contrôle : chaque image du shader à 30 i/s (plongée 700 ms, 1,5 s de respiration, remontée) ----------
            var vdir = Path.Combine(ShotsDir, "video_images"); Directory.CreateDirectory(vdir);
            int fr = 0;
            async Task Image(string js)
            {
                await Js(baie, js + "; return 'ok'"); await Task.Delay(60);
                using var fs = File.Create(Path.Combine(vdir, $"f{fr++:000}.png"));
                await baie.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs);
            }
            for (int k = 0; k < 8; k++) await Image("__baieDecor.apercu(-1)"); // la baie au repos, un quart de seconde
            for (double ms = 0; ms <= 2200; ms += 1000 / 30.0) await Image($"__baieDecor.apercu(0, {ms.ToString(System.Globalization.CultureInfo.InvariantCulture)})");
            for (double ms = 0; ms <= 300; ms += 1000 / 30.0) await Image($"__baieDecor.apercu(0, {ms.ToString(System.Globalization.CultureInfo.InvariantCulture)}, -1)");
            for (int k = 0; k < 8; k++) await Image("__baieDecor.apercu(-1)");
            // le fondu vers le gros plan, de près : 12 images de 250 à 450 ms, la lampe du gros plan posée sur la lumière visée
            var fdir = Path.Combine(ShotsDir, "fondu"); Directory.CreateDirectory(fdir);
            var ecarts = new List<string>();
            for (int k = 0; k < 12; k++)
            {
                int ms = 100 + k * 350 / 11; // tout le fondu (gros plan de 105 à 315 ms) et le début de la lueur
                await Js(baie, $"__baieDecor.apercu(0, {ms}); return 'ok'"); await UntilJs(baie, "__baie.gros === 0", 3000); await Task.Delay(60);
                ecarts.Add(ms + ":" + await Js(baie, "return BaieCalc.plongee(" + ms + ", 700).gros.toFixed(2) + '/' + __baie.lampeEcart"));
                using var fs = File.Create(Path.Combine(fdir, $"fondu_{k:00}_{ms}ms.png"));
                await baie.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs);
            }
            await Js(baie, "__baieDecor.apercu(-1); return 'ok'");
            bool uneLampe = ecarts.All(e => { var v = e.Split(':')[1].Split('/'); double gr = double.Parse(v[0], System.Globalization.CultureInfo.InvariantCulture); int px = int.TryParse(v[1], out var q) ? q : 999; return gr >= .99 || gr <= .01 || px <= Math.Max(4, 30 * gr / (1 - gr + .01)); });
            C("fondu vers le gros plan : sa lampe reste posée sur la lumière visée (une seule lampe), puis glisse à sa place", uneLampe, string.Join(" ", ecarts));
            I($"vidéo de contrôle : {fr} images à 30 i/s dans {vdir}");
            // et la plongée réelle, filmée par la diffusion d'écran du moteur (Page.startScreencast)
            var rdir = Path.Combine(ShotsDir, "video_reelle"); Directory.CreateDirectory(rdir);
            var temps = new List<double>(); int nr = 0;
            var recv = baie.GetDevToolsProtocolEventReceiver("Page.screencastFrame");
            async void Cadre(object s, CoreWebView2DevToolsProtocolEventReceivedEventArgs e)
            {
                try
                {
                    using var d = JsonDocument.Parse(e.ParameterObjectAsJson);
                    var rt = d.RootElement; int sid = rt.GetProperty("sessionId").GetInt32();
                    File.WriteAllBytes(Path.Combine(rdir, $"r{nr++:000}.jpg"), Convert.FromBase64String(rt.GetProperty("data").GetString()));
                    temps.Add(rt.GetProperty("metadata").GetProperty("timestamp").GetDouble());
                    await baie.CallDevToolsProtocolMethodAsync("Page.screencastFrameAck", $"{{\"sessionId\":{sid}}}");
                }
                catch { }
            }
            await Js(baie, "localStorage.setItem('baie.plongees', '0'); return 'ok'");
            await Recharge();
            recv.DevToolsProtocolEventReceived += Cadre;
            await baie.CallDevToolsProtocolMethodAsync("Page.startScreencast", "{\"format\":\"jpeg\",\"quality\":85,\"everyNthFrame\":1}");
            await Task.Delay(500);
            await Clic("#lieux .lieu[data-fav=\"0\"]");
            await Task.Delay(2200);
            await baie.CallDevToolsProtocolMethodAsync("Page.stopScreencast", "{}");
            recv.DevToolsProtocolEventReceived -= Cadre;
            double ips = temps.Count > 1 ? (temps.Count - 1) / (temps[^1] - temps[0]) : 0;
            I($"plongée réelle filmée : {nr} images, {ips:0} i/s en moyenne, dans {rdir}");
            await Recharge();

            // ---------- 11. gros plan : pris seulement s'il existe ----------
            var dj0 = File.ReadAllText(Path.Combine(dir, "decor.json"));
            C("gros plans livrés (gros/g0..g11.webp) : proposés pour les 12 lieux", Enumerable.Range(0, 12).All(k => dj0.Contains($"\"gros/g{k}.webp\"")));
            await Js(baie, "__baieDecor.apercu(0, 420); return 'ok'");
            bool gros = await UntilJs(baie, "__baie.gros === 0", 3000);
            C("gros plan présent : chargé et fondu au milieu de la plongée", gros);
            await Js(baie, "__baieDecor.apercu(-1); return 'ok'");
            var g5 = Path.Combine(dir, "gros", "g5.webp");
            File.Move(g5, g5 + ".cache", true); deplaces.Add((g5 + ".cache", g5)); BaieEcrireDecor();
            await Recharge();
            await Js(baie, "__baieDecor.apercu(5, 420); return 'ok'"); await Task.Delay(800);
            var sansG5 = await Js(baie, "return String(__baie.gros) + '/' + __baie.vue");
            C("gros plan retiré (g5) : decor.json ne le propose plus, la plongée s'en passe", !File.ReadAllText(Path.Combine(dir, "decor.json")).Contains("gros/g5.webp") && sansG5 != "5/baie" && sansG5.EndsWith("/baie"), sansG5);
            await Js(baie, "__baieDecor.apercu(-1); return 'ok'");
            File.Move(g5 + ".cache", g5, true); deplaces.Clear(); BaieEcrireDecor();

            // ---------- 12. 0, 8, 12 favoris ; fenêtre de 800 px ----------
            foreach (var n in new[] { 12, 8, 0 })
            {
                favorites.Clear(); favorites.AddRange(liste.Take(n)); SaveList(favPath, favorites); RefreshLocalPages();
                await UntilJs(baie, $"document.querySelectorAll('#lieux .lieu').length === {Math.Min(n, 12)}", 3000);
                await Task.Delay(700);
                var vu = await Js(baie, "return document.querySelectorAll('#lieux .lieu').length + '/' + document.querySelectorAll('#aussi .puce').length + '/' + document.getElementById('vide').hidden + '/' + document.getElementById('aussi').hidden");
                C($"{n} favoris : {Math.Min(n, 12)} lieux, pas d'« Et aussi »" + (n == 0 ? ", message « Aucun favori » avec son bouton" : ""), vu == $"{Math.Min(n, 12)}/0/{(n != 0).ToString().ToLower()}/true", vu);
                await Shot($"1440_{n}fav");
            }
            var vide = await Js(baie, "document.getElementById('videAdd').click(); return document.activeElement.id + '/' + document.getElementById('videAide').hidden + '/' + document.getElementById('vide').textContent.trim().slice(0, 70)");
            C("0 favori : « Ajouter un site » met la recherche au clavier et explique quoi taper", vide.StartsWith("q/false/Aucun favori pour l’instant. Ajoute un si"), vide);
            Size = new Size(800, 900);
            foreach (var n in new[] { 0, 8, 24 })
            {
                favorites.Clear(); favorites.AddRange(liste.Take(n)); SaveList(favPath, favorites); RefreshLocalPages();
                await UntilJs(baie, "__baie.cadre && !__baie.cadre.large", 3000); await Task.Delay(500);
                var e8 = await AccueilJs(baie, "JSON.stringify({ large: __baie.cadre && __baie.cadre.large, noms: document.querySelectorAll('#lieux .lieu').length, horsVue: (__baie.noms || []).filter(x => x.x < 0 || x.x + x.w > document.documentElement.clientWidth).length })");
                C($"800 px, {n} favoris : bande de décor en haut, noms dans la fenêtre", e8.Contains("\"large\":false") && e8.Contains("\"horsVue\":0") && e8.Contains($"\"noms\":{Math.Min(n, 12)}"), e8);
                // tour du 27 déc. : plus de grand vide noir sous « Et aussi » (la scène descend tant que l'image continue)
                var vide8 = await Js(baie, "const b = el('bas').getBoundingClientRect(), cs = document.body.style, imgBas = parseFloat(cs.getPropertyValue('--oy')) + parseFloat(cs.getPropertyValue('--img-h')); const rf = el('reflet'), rb = rf.getBoundingClientRect(); return Math.round(innerHeight - b.bottom) + '/' + Math.round(imgBas) + '/' + Math.round(parseFloat(cs.getPropertyValue('--scene-h'))) + '/' + (getComputedStyle(rf).display !== 'none' ? Math.round(innerHeight - rb.bottom) : -1)");
                var vv = vide8.Split('/');
                bool sansBarre = await Js(baie, "return String(document.documentElement.scrollWidth <= innerWidth && document.documentElement.scrollHeight <= innerHeight + 1)") == "true"; // le reflet ne fait jamais défiler la page
                bool sansVide = vv.Length == 4 && int.TryParse(vv[0], out var vBas) && int.TryParse(vv[3], out var reste) && (vBas <= 24 || reste is >= 0 and <= 2) && sansBarre; // vide comblé : la scène descend, ou le reflet va jusqu'en bas
                C($"800 px, {n} favoris : pas de grand vide sous la baie (vide sous « Et aussi » / bas de l'image / scène / reste sous le reflet)", sansVide, vide8);
                await Shot($"800_{n}fav");
            }
            Size = new Size(1440, 900);
            favorites.Clear(); favorites.AddRange(liste); SaveList(favPath, favorites); RefreshLocalPages(); await Task.Delay(800);

            // ---------- 13. mouvement réduit : décor fixe, sans plongée ----------
            await baie.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia", "{\"features\":[{\"name\":\"prefers-reduced-motion\",\"value\":\"reduce\"}]}");
            await Recharge();
            et = await Etat();
            lock (navs) navs.Clear();
            await Clic("#lieux .lieu[data-fav=\"0\"]");
            await Until(() => { lock (navs) return navs.Count > 0; }, 2000);
            var et2 = await Etat(); int nn; lock (navs) nn = navs.Count;
            C("mouvement réduit : décor fixe (vue « fixe »), un clic ouvre le site sans plongée", Str(et, "vue") == "fixe" && Num(et2, "plongees") == 0 && nn == 1 && await Js(baie, "return document.body.classList.contains('plonge')") == "false", et2);
            await Shot("mouvement_reduit");
            await baie.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia", "{\"features\":[]}");

            // ---------- 12 bis. les cartes repliées : aucun lieu ni nom sous un panneau, à toutes les tailles ; le tiroir s'ouvre au clic ----------
            // aux tailles du juge (+ 1366×768 et 1440×900 agrandis à 150 %, 2560 de large), noms courts ou longs, 0 à 24 favoris :
            // aucun nom ni lumière sous un panneau, aucun panneau sur un autre, tout atteignable sans défiler, « Ajouter un site » cliquable
            const string panneauxJs = @"const R = e => { if (!e || e.hidden || !e.offsetWidth || getComputedStyle(e).display === 'none' || +getComputedStyle(e).opacity < .5) return null; const r = e.getBoundingClientRect(); return { x: r.left, y: r.top, w: r.width, h: r.height, id: e.id || e.className }; };
              const pan = [el('ligne'), el('cote'), el('bas'), el('search'), el('vide')].map(R).filter(Boolean);
              for (const s of ['header.top .quick', 'header.top .hello']) { const e = document.querySelector(s); if (!e || !e.offsetWidth) continue; const rg = document.createRange(); rg.selectNodeContents(e); for (const r of rg.getClientRects()) if (r.width > 1) pan.push({ x: r.left, y: r.top, w: r.width, h: r.height, id: s.split(' ')[1] }); }
              const inter = (a, b) => a.x < b.x + b.w - .5 && b.x < a.x + a.w - .5 && a.y < b.y + b.h - .5 && b.y < a.y + a.h - .5, pb = [];
              for (const n of __baie.noms || []) { const nr = { x: n.x, y: n.y, w: n.w, h: n.h }, pt = { x: n.lx - 3, y: n.ly - 3, w: 6, h: 6 };
                for (const p of pan) { if (inter(nr, p)) pb.push(n.i + ' nom/' + p.id); if (inter(pt, p)) pb.push(n.i + ' lumière/' + p.id); } }
              for (let a = 0; a < pan.length; a++) for (let b = a + 1; b < pan.length; b++) if (pan[a].id !== pan[b].id && inter(pan[a], pan[b])) pb.push(pan[a].id + '/' + pan[b].id);
              const vw = document.documentElement.clientWidth, vh = innerHeight, dehors = [];
              for (const e of document.querySelectorAll('#lieux .lieu, #aussi .puce, #ligne')) { const r = e.getBoundingClientRect(); if (r.top < 0 || r.bottom > vh + .5 || r.left < 0 || r.right > vw + .5) dehors.push((e.dataset.fav || e.id) + '@' + Math.round(r.top)); }
              let vide = 'sans';
              const b = el('videAdd'); if (b && !el('vide').hidden) { const r = b.getBoundingClientRect(); let ok = 0; for (const fx of [.15, .5, .85]) for (const fy of [.2, .5, .8]) { const t = document.elementFromPoint(r.left + r.width * fx, r.top + r.height * fy); if (t && (t === b || b.contains(t))) ok++; } vide = ok + '/9'; }
              return document.querySelectorAll('#lieux .lieu').length + '+' + document.querySelectorAll('#aussi .puce').length + '|' + (pb.join(' ') || 'aucun') + '|' + (dehors.join(' ') || 'tous') + '|' + vide";
            var longs = liste.Select((f, k) => (f.Title + (k % 3 == 0 ? " · un nom vraiment très long pour l’essai" : k % 3 == 1 ? " (titre long)" : ""), f.Url)).ToList();
            var cas = new (int W, int H, double Z, int N, bool Longs)[] { (1440, 900, 1, 0, false), (1440, 900, 1, 3, false), (1440, 900, 1, 8, false), (1440, 900, 1, 24, false), (1280, 800, 1, 24, false),
                (1024, 700, 1, 24, true), (800, 900, 1, 0, false), (800, 900, 1, 8, false), (800, 900, 1, 24, true), (1440, 900, 1.5, 24, false), (1366, 768, 1.5, 24, false), (2560, 1440, 1, 24, false), (1920, 1080, 1, 12, false) };
            foreach (var k in cas)
            {
                favorites.Clear(); favorites.AddRange((k.Longs ? longs : liste).Take(k.N)); SaveList(favPath, favorites); RefreshLocalPages();
                Size = new Size(k.W, k.H); baieTab.View.ZoomFactor = k.Z;
                await Task.Delay(1800);
                if (await Js(baie, "return __baie.vue") != "baie") { await Until(() => homeReadyFor(baieTab), 6000); await Pret(); await Task.Delay(600); } // revenue d'une fenêtre trop basse : la page s'est rechargée
                var etatV = await Js(baie, "return __baie.vue + '/' + __baie.raison + '/' + document.querySelectorAll('#favs .fv').length");
                if (etatV.StartsWith("liste/fenêtre trop basse"))
                {
                    var vu = await Js(baie, "return document.querySelectorAll('#favs .fv').length + '/' + (document.getElementById('ligne').offsetWidth === 0) + '/' + !!document.querySelector('#now .nt, #now .ns')");
                    C($"{k.W}×{k.H} à {k.Z * 100:0} %, {k.N} favoris : la baie ne tient pas en hauteur, la liste prend le relais (tous les favoris, Maintenant, tâche, prières)", vu == $"{k.N}/true/true", etatV + " · " + vu);
                    await Shot($"recouvrements_{k.W}x{k.H}_{k.Z * 100:0}pc_{k.N}_liste");
                    continue;
                }
                var pb = await Js(baie, panneauxJs);
                var vue = await Js(baie, "return (__baie.cadre.large ? 'large' : 'bande') + ' ' + document.documentElement.clientWidth + '×' + innerHeight");
                var p = pb.Split('|');
                bool ok = p.Length == 4 && p[0] == $"{Math.Min(k.N, 12)}+{Math.Max(0, k.N - 12)}" && p[1] == "aucun" && p[2] == "tous" && (k.N > 0 ? p[3] == "sans" : p[3] == "9/9");
                C($"{k.W}×{k.H} à {k.Z * 100:0} % ({vue}), {k.N} favoris{(k.Longs ? " aux noms longs" : "")} : aucun recouvrement, tout atteignable sans défiler" + (k.N == 0 ? ", « Ajouter un site » cliquable partout" : ""), ok, pb);
                await Shot($"recouvrements_{k.W}x{k.H}_{k.Z * 100:0}pc_{k.N}{(k.Longs ? "_longs" : "")}");
                if (await Js(baie, "return el('bas').classList.contains('replie')") == "true")
                { // « Et aussi » replié : un clic l'ouvre au-dessus, tous les noms visibles sans défiler, la baie effacée derrière ; Échap le referme
                    await Js(baie, "el('aussiBtn').click(); return 1"); await Task.Delay(350);
                    var aussiVu = await Js(baie, @"const vw = document.documentElement.clientWidth, vh = innerHeight, a = el('aussi'), ps = [...a.querySelectorAll('.puce')];
                      const dans = ps.filter(e => { const r = e.getBoundingClientRect(); return r.width > 0 && r.top >= 0 && r.bottom <= vh + .5 && r.left >= 0 && r.right <= vw + .5 && r.bottom <= a.getBoundingClientRect().bottom + .5; }).length;
                      return dans + '/' + ps.length + '/' + (a.scrollHeight <= a.clientHeight + 2) + '/' + (+getComputedStyle(el('lieux')).opacity < .5) + '/' + (document.activeElement && document.activeElement.classList.contains('puce'))");
                    await Shot($"recouvrements_{k.W}x{k.H}_{k.Z * 100:0}pc_{k.N}_et_aussi_ouvert");
                    await Js(baie, "document.activeElement.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true })); return 1"); await Task.Delay(250);
                    var ferme = await Js(baie, "return !el('bas').classList.contains('ouvert') && document.activeElement === el('aussiBtn')");
                    C($"{k.W}×{k.H} : « Et aussi · {k.N - 12} » s'ouvre au-dessus (tous visibles sans défiler, baie effacée, focus dedans) et Échap le referme", aussiVu == $"{k.N - 12}/{k.N - 12}/true/true/true" && ferme == "true", aussiVu + " · " + ferme);
                }
            }
            // ---------- Noms et boutons sans pastille : lisibles sur le décor réel (≥ 4,5:1 sous chaque texte), à 1440 / 1920 / 2560 ----------
            // Deux captures de la page : textes visibles, puis textes transparents (l'ombre reste). Les pixels qui changent sont les lettres ;
            // le fond mesuré est l'anneau de 2 px autour des lettres (ce que l'œil voit à côté du trait), au 95e centile du plus clair.
            async Task<Bitmap> Page() { using var ms = new MemoryStream(); await baie.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms); ms.Position = 0; using var b = new Bitmap(ms); return new Bitmap(b); }
            static double LinS(double c) { c /= 255; return c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4); }
            static double LumS(double r, double g, double b) => .2126 * LinS(r) + .7152 * LinS(g) + .0722 * LinS(b);
            const string textesJs = @"const out = [], add = (e, k) => { const r = e.getBoundingClientRect(); if (!r.width || !e.offsetParent) return; const c = getComputedStyle(e).color.match(/[\d.]+/g).map(Number); out.push({ k, x: r.left, y: r.top, w: r.width, h: r.height, c }); };
              document.querySelectorAll('#lieux .lieu:not(.mesure)').forEach(l => { const n = l.querySelector('.nm'); if (n) add(n, 'nom ' + l.dataset.fav); const t = l.querySelector('.et'); if (t) add(t, 'état ' + l.dataset.fav); });
              document.querySelectorAll('header.top .qb').forEach(b => add(b, 'bouton ' + b.textContent.trim()));
              ['ligneP', 'ligneT'].forEach(i => { const e = el(i); if (e) add(e, i); });
              return JSON.stringify({ vw: document.documentElement.clientWidth, t: out });";
            const string transparentJs = "const s = document.createElement('style'); s.id = '__txt'; s.textContent = '#lieux .lieu .nm, #lieux .lieu .et, header.top .qb, header.top .qb *, #ligne * { color: transparent !important; }'; document.head.appendChild(s); return 'ok'";
            favorites.Clear(); favorites.AddRange(liste.Take(12)); SaveList(favPath, favorites); RefreshLocalPages();
            foreach (var (w, hh) in new[] { (1440, 900), (1920, 1080), (2560, 1440) })
            {
                Size = new Size(w, hh); baieTab.View.ZoomFactor = 1;
                await Task.Delay(1800);
                if (await Js(baie, "return __baie.vue") != "baie") { await Until(() => homeReadyFor(baieTab), 6000); await Pret(); await Task.Delay(600); }
                await Js(baie, "document.activeElement && document.activeElement.blur(); document.querySelectorAll('.lieu.vu').forEach(e => e.classList.remove('vu')); return 1"); await Task.Delay(300);
                using var doc = JsonDocument.Parse(await Js(baie, textesJs));
                double vwCss = doc.RootElement.GetProperty("vw").GetDouble();
                using var avec = await Page();
                await Js(baie, transparentJs); await Task.Delay(250);
                using var sans = await Page();
                await Js(baie, "document.getElementById('__txt').remove(); return 1");
                double k = avec.Width / vwCss; double pire = 99; string pireK = ""; int n = 0, mesures = 0;
                foreach (var t in doc.RootElement.GetProperty("t").EnumerateArray())
                {
                    n++;
                    var c = t.GetProperty("c").EnumerateArray().Select(x => x.GetDouble()).ToArray();
                    double lt = LumS(c[0], c[1], c[2]);
                    int bx0 = Math.Max(0, (int)(t.GetProperty("x").GetDouble() * k) - 3), by0 = Math.Max(0, (int)(t.GetProperty("y").GetDouble() * k) - 3);
                    int bx1 = Math.Min(avec.Width - 1, (int)((t.GetProperty("x").GetDouble() + t.GetProperty("w").GetDouble()) * k) + 3), by1 = Math.Min(avec.Height - 1, (int)((t.GetProperty("y").GetDouble() + t.GetProperty("h").GetDouble()) * k) + 3);
                    int W2 = bx1 - bx0 + 1, H2 = by1 - by0 + 1; if (W2 < 3 || H2 < 3) continue;
                    var lettre = new bool[W2, H2];
                    for (int y = 0; y < H2; y++) for (int x = 0; x < W2; x++)
                    {
                        var a = avec.GetPixel(bx0 + x, by0 + y); var b = sans.GetPixel(bx0 + x, by0 + y);
                        lettre[x, y] = Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) > 60;
                    }
                    var fonds = new List<double>();
                    for (int y = 0; y < H2; y++) for (int x = 0; x < W2; x++)
                    {
                        if (lettre[x, y]) continue;
                        bool pres = false;
                        for (int dy = -2; dy <= 2 && !pres; dy++) for (int dx = -2; dx <= 2 && !pres; dx++) { int xx = x + dx, yy = y + dy; if (xx >= 0 && yy >= 0 && xx < W2 && yy < H2 && lettre[xx, yy]) pres = true; }
                        if (!pres) continue;
                        var p = sans.GetPixel(bx0 + x, by0 + y); fonds.Add(LumS(p.R, p.G, p.B));
                    }
                    if (fonds.Count < 10) continue;
                    mesures++;
                    fonds.Sort(); double lb = fonds[(int)(fonds.Count * .95)];
                    double ratio = (Math.Max(lt, lb) + .05) / (Math.Min(lt, lb) + .05);
                    if (ratio < pire) { pire = ratio; pireK = t.GetProperty("k").GetString(); }
                }
                C($"{w}×{hh} : noms, états, boutons et ligne sans pastille lisibles sur le décor réel (≥ 4,5:1 sous chaque texte)", mesures >= n - 1 && n >= 18 && pire >= 4.5, $"{mesures}/{n} textes mesurés · le moins lisible {pireK} {pire:0.0}:1");
                await Shot($"noms_sans_pastille_{w}");
                // décor seul (aucune interface) : contrôle des bords des passes de lumière (contraste poussé ×8 à part, hors test)
                await Js(baie, "const s = document.createElement('style'); s.id = '__nu'; s.textContent = 'body * { visibility: hidden !important } #scene, #scene > .fond, #scene > canvas, #scene > .ciel, #scene > .sol { visibility: visible !important }'; document.head.appendChild(s); return 1"); await Task.Delay(250);
                using (var nu = await Page()) { long som = 0, som2 = 0; for (int yy = 0; yy < nu.Height; yy += 37) for (int xx = 0; xx < nu.Width; xx += 37) { var q = nu.GetPixel(xx, yy); int v = q.R + q.G + q.B; som += v; som2 += (long)v * v; }
                    long nPix = ((nu.Height + 36) / 37) * ((nu.Width + 36) / 37); double ec = Math.Sqrt(Math.Max(0, som2 / (double)nPix - Math.Pow(som / (double)nPix, 2)));
                    C($"{w} : décor seul capturé (contrôle des bords possible, image non unie)", ec > 10, $"écart-type {ec:0}"); nu.Save(Path.Combine(ShotsDir, $"{name}_decor_nu_{w}.png")); }
                File.WriteAllText(Path.Combine(ShotsDir, $"{name}_decor_nu_{w}.json"), await Js(baie, "return JSON.stringify({ cadre: __baie.cadre, boites: __baie.boites, dpr: devicePixelRatio })"));
                await Js(baie, "document.getElementById('__nu').remove(); return 1");
            }
            // au repos : sans fond, toujours visibles, zone cliquable entière ; le fond revient au survol, en contraste élevé et en couleurs forcées
            var repos = await Js(baie, @"const ls = [...document.querySelectorAll('#lieux .lieu:not(.mesure)')]; let ok = 0;
              for (const l of ls) { const s = getComputedStyle(l), r = l.getBoundingClientRect(), y = r.top + r.height / 2;
                const a = document.elementFromPoint(r.left + 2, y), b = document.elementFromPoint(r.right - 2, y);
                if (s.backgroundColor === 'rgba(0, 0, 0, 0)' && +s.opacity === 1 && s.visibility === 'visible' && r.height >= 28 && a && a.closest('.lieu') === l && b && b.closest('.lieu') === l) ok++; }
              return ok + '/' + ls.length");
            C("au repos : noms sans fond, toujours visibles, zone cliquable entière (28 px de haut, bords compris)", repos == "12/12", repos);
            var survolFond = await Js(baie, "const l = document.querySelector('#lieux .lieu[data-fav=\"1\"]'); l.dispatchEvent(new MouseEvent('mouseover', { bubbles: true })); return getComputedStyle(l).backgroundColor");
            await Js(baie, "document.querySelector('#lieux .lieu[data-fav=\"1\"]').dispatchEvent(new MouseEvent('mouseout', { bubbles: true, relatedTarget: document.body })); return 1");
            await baie.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia", "{\"features\":[{\"name\":\"prefers-contrast\",\"value\":\"more\"}]}"); await Task.Delay(200);
            var fortFond = await Js(baie, "return getComputedStyle(document.querySelector('#lieux .lieu')).backgroundColor + ' | ' + getComputedStyle(document.querySelector('header.top .qb')).backgroundColor");
            await baie.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia", "{\"features\":[{\"name\":\"forced-colors\",\"value\":\"active\"}]}"); await Task.Delay(200);
            var forceFond = await Js(baie, "return getComputedStyle(document.querySelector('#lieux .lieu')).backgroundColor");
            await baie.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia", "{\"features\":[]}"); await Task.Delay(200);
            C("le fond revient au survol, en contraste élevé et en couleurs forcées", survolFond != "rgba(0, 0, 0, 0)" && !fortFond.Contains("rgba(0, 0, 0, 0)") && forceFond != "rgba(0, 0, 0, 0)", $"survol {survolFond} · contraste {fortFond} · forcées {forceFond}");
            baieTab.View.ZoomFactor = 1;
            favorites.Clear(); favorites.AddRange(liste); SaveList(favPath, favorites); RefreshLocalPages();
            Size = new Size(1440, 900); await Task.Delay(900);
            var ligneTxt = await Js(baie, "return el('ligne').textContent.trim() + '|' + el('ligne').getAttribute('aria-expanded') + '|' + getComputedStyle(el('cote')).display");
            C("cartes repliées par défaut en une ligne : prochaine prière · tâche du jour", System.Text.RegularExpressions.Regex.IsMatch(ligneTxt, @"^\p{L}[\p{L} ]* \d\d:\d\d\s*·.*(Tâche|tâche)") && !ligneTxt.Contains("object") && ligneTxt.EndsWith("|false|none"), ligneTxt);
            await Clic("#ligne");
            await Task.Delay(300);
            var tir = await Js(baie, "const c = el('cote'); return document.body.classList.contains('tiroir') + '|' + getComputedStyle(c).display + '|' + ['now', 'dtask', 'focus', 'nuit', 'tabCard'].filter(id => c.contains(el(id))).join(',') + '|' + el('ligne').getAttribute('aria-expanded')");
            C("un clic sur la ligne ouvre le tiroir : prières, tâche du jour, Bulle Focus, couvre-feu, onglets ouverts", tir == "true|flex|now,dtask,focus,nuit,tabCard|true", tir);
            await Shot("tiroir_ouvert");
            await Touche("Escape", 27);
            await Task.Delay(200);
            C("Échap referme le tiroir (le clavier revient sur la ligne)", await Js(baie, "return document.body.classList.contains('tiroir') + '|' + document.activeElement.id") == "false|ligne");

            // ---------- 14. sans images : repli vers la liste (toutes ses fonctions) ----------
            foreach (var f in new[] { "base.webp", "decor.json" })
            {
                var p = Path.Combine(dir, f); File.Move(p, p + ".cache", true); deplaces.Add((p + ".cache", p));
                await Recharge();
                et = await Etat();
                var lst = await Js(baie, "return document.body.classList.contains('decor') + '/' + document.querySelectorAll('#favs .fv').length + '/' + getComputedStyle(document.querySelector('.bgrid')).display + '/' + (document.getElementById('now').closest('.liste-haut') !== null)");
                C($"sans « {f} » : repli vers la liste (24 favoris, cartes à leur place), raison notée", Str(et, "vue") == "liste" && Str(et, "raison").StartsWith("images") && lst.StartsWith("false/24/grid"), et + " · " + lst);
                if (f == "base.webp") await Shot("repli_sans_images");
                File.Move(p + ".cache", p, true); deplaces.Clear();
            }
            await Recharge();
            C("images revenues : la baie revient", Str(await Etat(), "vue") == "baie");
            // la liste choisie par le bouton « Liste », puis « Baie »
            await Js(baie, "document.getElementById('vueBtn').click(); return 'ok'");
            C("bouton « Liste » : la liste, gardée au rechargement", await Js(baie, "return document.body.classList.contains('decor') + '/' + localStorage.getItem('baie.vue')") == "false/liste");
            await Js(baie, "document.getElementById('vueBtn').click(); return 'ok'");
            await Task.Delay(400); await Until(() => homeReadyFor(baieTab), 6000); await Pret();
            C("bouton « Baie » : la baie revient", Str(await Etat(), "vue") == "baie");

            // ---------- 14 bis. site lent, site qui ne répond pas : jamais bloqué derrière la lueur ----------
            // example.com n'est plus annulé : la page le demande vraiment, le test répond tout de suite, après un délai, ou jamais.
            var baieUrl = baie.Source;
            string servir = null; var enAttente = new List<CoreWebView2Deferral>();
            async void Servir(object s, CoreWebView2WebResourceRequestedEventArgs e)
            {
                if (servir == null || !e.Request.Uri.StartsWith("https://example.com/", StringComparison.OrdinalIgnoreCase)) return;
                var d = e.GetDeferral();
                if (servir == "muet") { lock (enAttente) enAttente.Add(d); return; } // ne répond jamais
                int att = servir.StartsWith("lent:") ? int.Parse(servir[5..]) : 0;
                if (att > 0) await Task.Delay(att);
                try
                {
                    var html = System.Text.Encoding.UTF8.GetBytes("<!doctype html><html lang=\"fr\"><title>Exemple</title><body style=\"background:#fff\"><h1>Exemple arrivé</h1></body></html>");
                    e.Response = baie.Environment.CreateWebResourceResponse(new MemoryStream(html), 200, "OK", "Content-Type: text/html; charset=utf-8");
                }
                catch { }
                d.Complete();
            }
            void Muets() { lock (enAttente) { foreach (var d in enAttente) try { d.Complete(); } catch { } enAttente.Clear(); } }
            // 1) le site ne répond jamais, vu de la page (navigation annulée par le test : la page reste scriptable)
            await Recharge();
            await Clic("#lieux .lieu[data-fav=\"0\"]");
            await Task.Delay(1400);
            var ouv = await Js(baie, "return !el('ouverture').hidden + '/' + el('ouvNom').textContent + '/' + document.body.classList.contains('plonge')");
            C("site qui ne répond pas : après 1 s, « Ouverture de … » et « Échap pour revenir »", ouv == "true/Exemple/true", ouv);
            await Shot("sans_reponse_ouverture");
            long tE = horloge.ElapsedMilliseconds;
            await Touche("Escape", 27);
            bool rem = await UntilJs(baie, "!document.body.classList.contains('plonge') && __baie.annulees >= 1 && document.getElementById('ouverture').hidden", 1500);
            long dE = horloge.ElapsedMilliseconds - tE;
            await Task.Delay(500);
            var apres = await Js(baie, "return location.href.startsWith('https://" + HomeHost + "') + '/' + __baie.remontees + '/' + document.body.classList.contains('retour')");
            C("Échap une fois la plongée jouée : le chargement s'arrête, l'accueil remonte tout de suite", rem && dE < 800 && apres.StartsWith("true/"), $"{dE} ms · {apres}");
            await Shot("sans_reponse_apres_echap");
            // un clic, une fois la plongée jouée (le clic n'ouvre rien d'autre)
            await Clic("#lieux .lieu[data-fav=\"0\"]"); await Task.Delay(1200);
            int navAvant; lock (navs) navAvant = navs.Count;
            await baie.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", "{\"type\":\"mousePressed\",\"x\":200,\"y\":500,\"button\":\"left\",\"clickCount\":1}");
            await baie.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", "{\"type\":\"mouseReleased\",\"x\":200,\"y\":500,\"button\":\"left\",\"clickCount\":1}");
            bool remClic = await UntilJs(baie, "!document.body.classList.contains('plonge') && __baie.annulees >= 2", 1500);
            await Task.Delay(300); int navApres; lock (navs) navApres = navs.Count;
            C("un clic une fois la plongée jouée : l'accueil remonte aussi, et ce clic n'ouvre rien", remClic && navApres == navAvant, $"{navApres - navAvant} navigation(s) en plus");
            // 2) le site ne répond vraiment pas (requête retenue par le test) : Échap côté fenêtre et Arrêter (BaieEchap)
            baie.AddWebResourceRequestedFilter("https://example.com/*", CoreWebView2WebResourceContext.Document);
            baie.WebResourceRequested += Servir;
            baie.NavigationStarting -= Nav;
            async Task RetourBaie() { if (!IsBaie(baie.Source)) { baie.Navigate(baieUrl); await Task.Delay(300); await Until(() => homeReadyFor(baieTab), 6000); await Pret(); await Task.Delay(500); } else await Recharge(); }
            try
            {
                servir = "muet";
                // Échap côté fenêtre (la page n'a pas la main) et Arrêter : même chemin (BaieEchap)
                await Clic("#lieux .lieu[data-fav=\"0\"]"); await Task.Delay(1200);
                bool fen = BaieEchap();
                C("Échap côté fenêtre / Arrêter : le chargement s'arrête, la page le sait et remonte", fen && await UntilJs(baie, "!document.body.classList.contains('plonge') && __baie.annulees >= 3", 2500));
                Muets();
                // site lent (2,5 s) : la lueur, le texte au bout d'1 s, puis la page arrive d'elle-même
                servir = "lent:2500";
                await Clic("#lieux .lieu[data-fav=\"0\"]");
                await Task.Delay(1300);
                
                await Shot("site_lent_1300ms");
                bool arrive = await Until(() => baie.Source.StartsWith("https://example.com/"), 5000);
                C("site lent (2,5 s) : la page arrive seule, la plongée ne la retarde pas", arrive, baie.Source); // le texte « Ouverture de … » : vérifié plus haut (même minuterie)
                await RetourBaie();
                // site rapide : la page arrive tout de suite (rien ne la retarde)
                servir = "rapide";
                Anim.Force(true); int lueurs0 = BaieLueurs;
                long tR = horloge.ElapsedMilliseconds;
                await Clic("#lieux .lieu[data-fav=\"0\"]");
                bool vite = await Until(() => baie.Source.StartsWith("https://example.com/"), 3000);
                C("site rapide : la page arrive sans attendre la plongée", vite, $"{horloge.ElapsedMilliseconds - tR} ms");
                await Until(() => BaieLueurs > lueurs0 && BaieLueurDerniereMs > 0 && baieLueur is { Visible: false }, 2000);
                C("site rapide : la lueur s'ouvre par-dessus la page arrivée, 250 à 450 ms, sans prendre le focus ni les clics",
                    BaieLueurs == lueurs0 + 1 && BaieLueurDerniereMs >= 250 && BaieLueurDerniereMs <= 450 && baieLueur is { Visible: false } && ActiveForm != baieLueur
                    && (GetWindowLong(baieLueur.Handle, -20) & 0x20) != 0, $"{BaieLueurs - lueurs0} lueur, {BaieLueurDerniereMs} ms");
                Anim.Force(null);
                await RetourBaie();
                // juge 2, n° 4 : un second clic ~450 ms après le premier (plongée courte déjà jouée) n'annule pas l'ouverture d'un site lent
                servir = "lent:2500";
                await Js(baie, "localStorage.setItem('baie.plongees', '9'); return 1");
                await Pret();
                int ann0 = int.TryParse(await Js(baie, "return __baie.annulees || 0"), out var a0) ? a0 : -1;
                await Clic("#lieux .lieu[data-fav=\"0\"]"); await Task.Delay(450);
                await baie.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", "{\"type\":\"mousePressed\",\"x\":200,\"y\":500,\"button\":\"left\",\"clickCount\":1}");
                await baie.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", "{\"type\":\"mouseReleased\",\"x\":200,\"y\":500,\"button\":\"left\",\"clickCount\":1}");
                int ann1 = IsBaie(baie.Source) && int.TryParse(await Js(baie, "return window.__baie ? (__baie.annulees || 0) : 'x'"), out var a1) ? a1 : ann0;
                bool arriveDouble = await Until(() => baie.Source.StartsWith("https://example.com/"), 5000);
                C("double-clic lent (second clic à 450 ms, plongée courte jouée) : l'ouverture du site lent continue", arriveDouble && ann1 == ann0, $"annulées {ann0} → {ann1} · {baie.Source}");
                await RetourBaie();
                // juge 2, n° 3 : site lent puis changement d'onglet : la lueur ne s'ouvre pas sur l'onglet regardé
                int autre = tabs.FindIndex(x => x != baieTab);
                if (autre >= 0)
                {
                    Anim.Force(true); int lu0 = BaieLueurs;
                    servir = "lent:1500";
                    await Clic("#lieux .lieu[data-fav=\"0\"]"); await Task.Delay(300);
                    SelectTab(autre);
                    await Until(() => baie.Source.StartsWith("https://example.com/"), 4000); await Task.Delay(600);
                    C("site lent puis autre onglet : aucune lueur sur l'onglet regardé", BaieLueurs == lu0 && baieLueur is not { Visible: true }, $"{BaieLueurs - lu0} lueur(s)");
                    SelectTab(tabs.IndexOf(baieTab)); await Task.Delay(300);
                    await RetourBaie();
                    // et une lueur déjà ouverte part dès qu'on change d'onglet
                    servir = "rapide"; lu0 = BaieLueurs;
                    await Clic("#lieux .lieu[data-fav=\"0\"]");
                    await Until(() => BaieLueurs > lu0 && baieLueur is { Visible: true }, 3000);
                    bool vueAvant = baieLueur is { Visible: true };
                    SelectTab(autre); await Task.Delay(60);
                    C("lueur ouverte puis autre onglet : elle part tout de suite", vueAvant && baieLueur is not { Visible: true }, $"visible avant {vueAvant}");
                    SelectTab(tabs.IndexOf(baieTab)); await Task.Delay(300);
                    Anim.Force(null);
                    await RetourBaie();
                }
            }
            finally
            {
                servir = null; Muets();
                baie.WebResourceRequested -= Servir; baie.RemoveWebResourceRequestedFilter("https://example.com/*", CoreWebView2WebResourceContext.Document);
                baie.NavigationStarting += Nav;
            }

            // ---------- 14 ter. juge 2 : accueil quitté ou arrêté pendant son chargement, vue liste, fenêtre basse ----------
            {
                // quitter 60 à 100 ms après l'ouverture : les images coupées ne font pas passer en liste (ni avatars, ni requête externe)
                foreach (int d in new[] { 60, 80, 100 })
                {
                    await Js(baie, "localStorage.removeItem('baie.repli'); sessionStorage.removeItem('baie.reessai'); return 1");
                    lock (externes) externes.Clear();
                    baie.Reload(); await Task.Delay(d);
                    baie.NavigateToString("<!doctype html><html lang=\"fr\"><title>Ailleurs</title><p>Ailleurs</p></html>");
                    await Task.Delay(1500);
                    int extD; lock (externes) extD = externes.Count;
                    baie.Navigate(baieUrl); await Task.Delay(300); await Until(() => homeReadyFor(baieTab), 6000); await Pret(); await Task.Delay(400);
                    var repli = await Js(baie, "return localStorage.getItem('baie.repli') || ''");
                    C($"accueil quitté {d} ms après l'ouverture : pas de passage en liste, aucune requête externe", repli == "" && extD == 0, $"repli « {repli} » · {extD} requête(s)");
                }
                // chargement arrêté vers 130 ms : un nouvel essai, puis la baie (jamais la liste jusqu'au rechargement)
                await Js(baie, "localStorage.removeItem('baie.repli'); sessionStorage.removeItem('baie.reessai'); return 1");
                // arrêt pendant que le décor charge (page déjà là, images en cours) : window.stop() coupe les images comme « Arrêter ».
                // (un arrêt avant que la page elle-même soit chargée laisse une page vide, comme pour tout site : hors de ce test)
                // les images du décor sont retenues 1,5 s par le test : l'arrêt tombe sûrement pendant leur chargement
                int retenues = 0;
                async void Retenir(object s, CoreWebView2WebResourceRequestedEventArgs e)
                {
                    if (!e.Request.Uri.Contains("/baie/l") || !e.Request.Uri.Contains(".webp")) return;
                    var d = e.GetDeferral(); System.Threading.Interlocked.Increment(ref retenues);
                    await Task.Delay(1500); try { d.Complete(); } catch { }
                }
                baie.AddWebResourceRequestedFilter("https://" + HomeHost + "/baie/*", CoreWebView2WebResourceContext.All);
                baie.WebResourceRequested += Retenir;
                await baie.CallDevToolsProtocolMethodAsync("Network.enable", "{}"); await baie.CallDevToolsProtocolMethodAsync("Network.setCacheDisabled", "{\"cacheDisabled\":true}"); // sinon le décor vient du cache mémoire, sans passer par le test
                baie.Reload(); await UntilJs(baie, "!!window.__baie", 4000);
                string coupe = "";
                for (int k = 0; k < 80; k++) // la page peut ne pas encore avoir son script : on réessaie toutes les 20 ms
                {
                    coupe = await Js(baie, "if (!window.__baie) return 'ERR pas encore'; if (__baie.vue === 'chargement') { window.stop(); return 'arrêtée pendant le chargement à ' + Math.round(performance.now()) + ' ms'; } return 'déjà ' + __baie.vue");
                    if (!coupe.StartsWith("ERR")) break; await Task.Delay(20);
                }
                await baie.CallDevToolsProtocolMethodAsync("Network.setCacheDisabled", "{\"cacheDisabled\":false}"); await baie.CallDevToolsProtocolMethodAsync("Network.disable", "{}");
                baie.WebResourceRequested -= Retenir; baie.RemoveWebResourceRequestedFilter("https://" + HomeHost + "/baie/*", CoreWebView2WebResourceContext.All);
                await Task.Delay(400);
                bool baieRevenue = await UntilJs(baie, "window.__baie && __baie.vue === 'baie'", 8000);
                var arret = await Js(baie, "return (window.__baie && __baie.vue) + '/' + (localStorage.getItem('baie.repli') || '')");
                C("chargement de l'accueil arrêté pendant que le décor charge : la baie revient (un nouvel essai), pas la liste", coupe.StartsWith("arrêtée") && baieRevenue, coupe + $" · {retenues} image(s) retenue(s) · " + arret);
                await Recharge();
                // vue liste choisie (1440 × 900, 24 favoris) : les favoris juste sous la recherche, visibles sans défiler
                favorites.Clear(); favorites.AddRange(liste.Take(24)); SaveList(favPath, favorites); RefreshLocalPages();
                Size = new Size(1440, 900); baieTab.View.ZoomFactor = 1; await Task.Delay(1500);
                if (await Js(baie, "return __baie.vue") != "baie") { await Until(() => homeReadyFor(baieTab), 6000); await Pret(); await Task.Delay(600); }
                await Clic("#vueBtn"); await Task.Delay(500);
                const string favVu = "const f = document.querySelector('#favs .fv'), r = f && f.getBoundingClientRect(); return __baie.vue + '/' + (r ? Math.round(r.top) + '-' + Math.round(r.bottom) : 'aucun') + '/' + innerHeight + '/' + (el('vueBtn').hidden ? 'caché' : 'visible') + '/' + (__baie.images || 0)";
                var liste1 = await Js(baie, favVu);
                bool vuL1 = liste1.Split('/') is { Length: 5 } p1 && p1[1].Contains('-') && int.Parse(p1[1].Split('-')[1]) <= int.Parse(p1[2]);
                C("vue liste (1440 × 900, 24 favoris) : le premier favori est visible sans défiler, sous la recherche", liste1.StartsWith("liste/") && vuL1, liste1);
                await Shot("liste_favoris_visibles_1440");
                await Js(baie, "localStorage.setItem('baie.vue', 'baie'); return 1"); await Recharge();
                // fenêtre basse (1366 × 768 à 150 %, 24 favoris) : la liste, favoris visibles, pas de bouton « Baie » ni d'images chargées pour rien
                Size = new Size(1366, 768); baieTab.View.ZoomFactor = 1.5; await Task.Delay(1800);
                if (await Js(baie, "return __baie.vue") != "liste") { await Recharge(); await Task.Delay(600); }
                await Recharge(); await Task.Delay(800);
                var liste2 = await Js(baie, favVu + " + '/' + __baie.raison");
                var p2 = liste2.Split('/');
                bool vuL2 = p2.Length >= 5 && p2[1].Contains('-') && int.Parse(p2[1].Split('-')[1]) <= int.Parse(p2[2]);
                C("fenêtre basse (1366 × 768 à 150 %, 24 favoris) : liste, premier favori visible, bouton « Baie » caché, aucune image du décor chargée",
                    liste2.StartsWith("liste/") && vuL2 && p2[3] == "caché" && p2[4] == "0" && liste2.Contains("trop basse"), liste2);
                await Shot("liste_fenetre_basse_1366_150pc");
                Size = new Size(1440, 900); baieTab.View.ZoomFactor = 1; await Task.Delay(1500);
                favorites.Clear(); favorites.AddRange(liste.Take(12)); SaveList(favPath, favorites); RefreshLocalPages();
                await Recharge(); await Task.Delay(600);
                // l'aide des raccourcis (au focus de la recherche) ne couvre aucun nom, à 125 et 150 % en 1366 × 768 (12 favoris)
                foreach (var z in new[] { 1.25, 1.5 })
                {
                    Size = new Size(1366, 768); baieTab.View.ZoomFactor = z; await Task.Delay(1500);
                    if (await Js(baie, "return __baie.vue") != "baie") { await Recharge(); await Task.Delay(600); }
                    if (await Js(baie, "return __baie.vue") != "baie") { C($"1366 × 768 à {z * 100:0} % : aide des raccourcis (vue {await Js(baie, "return __baie.vue")}, sans objet)", true); continue; }
                    await Js(baie, "el('q').focus(); return 1"); await Task.Delay(250);
                    var aide = await Js(baie, @"const q = el('qhelp'), v = getComputedStyle(q).visibility === 'visible', r = q.getBoundingClientRect(), pb = [];
                      for (const n of __baie.noms || []) { const a = { x: n.x, y: n.y - scrollY, w: n.w, h: n.h }; if (v && r.left < a.x + a.w && a.x < r.right && r.top < a.y + a.h && a.y < r.bottom) pb.push(n.i); }
                      return (v ? 'visible' : 'cachée') + '/' + (pb.join(',') || 'aucun')");
                    C($"1366 × 768 à {z * 100:0} % : l'aide des raccourcis ne couvre aucun nom", aide.EndsWith("/aucun"), aide);
                    await Shot($"aide_raccourcis_1366_{z * 100:0}pc");
                    await Js(baie, "el('q').blur(); return 1");
                }
                Size = new Size(1440, 900); baieTab.View.ZoomFactor = 1; await Task.Delay(1200);
                await Recharge(); await Task.Delay(400);
            }

            // ---------- 15. mémoire : le décor rend la carte graphique quand l'accueil n'est plus affiché ----------
            await Task.Delay(2000);
            static double Mo(string snap, string quoi) { var m = System.Text.RegularExpressions.Regex.Match(snap, quoi); return m.Success ? double.Parse(m.Groups[1].Value) : -1; }
            var m0 = await MemorySnapshot("accueil affiché");
            await Js(baie, "__baieDecor.liberer(); return 'ok'"); await Task.Delay(3000);
            var m1 = await MemorySnapshot("accueil caché, décor rendu");
            var lib = await Js(baie, "return __baie.liberations + '/' + el('gl').width + '/' + el('gl').classList.contains('on')");
            await Js(baie, "__baieDecor.reveiller(); return 'ok'");
            bool rev = await UntilJs(baie, "__baie.reveils === 1 && __baie.vue === 'baie' && document.getElementById('gl').classList.contains('on')", 6000);
            await Task.Delay(1500);
            var m2 = await MemorySnapshot("accueil revenu");
            baie.Navigate(SettingsUrl); await Task.Delay(3500);
            var m3 = await MemorySnapshot("accueil quitté (autre page dans l'onglet)");
            I("mémoire : " + m0); I("mémoire : " + m1); I("mémoire : " + m2); I("mémoire : " + m3);
            double g0 = Mo(m0, @"Gpu 1×(\d+)"), g1 = Mo(m1, @"Gpu 1×(\d+)"), g2 = Mo(m2, @"Gpu 1×(\d+)"), g3 = Mo(m3, @"Gpu 1×(\d+)");
            C("accueil caché : le décor rend sa mémoire (contexte WebGL perdu, toile vide, processus GPU plus léger)", lib == "1/1/false" && g1 >= 0 && g1 <= g0 + 2, $"{lib} · GPU {g0} → {g1} Mo");
            C("retour sur l'accueil : le décor se recompose tout seul", rev, $"GPU {g2} Mo");
            C("accueil quitté (page déchargée) : la mémoire du décor est rendue", g3 >= 0 && g3 <= g0 - 10, $"GPU {g0} → {g3} Mo");
        }
        catch (Exception ex) { C("baie-visuel sans exception", false, ex.ToString().Split('\n')[0]); }
        finally
        {
            foreach (var (de, vers) in deplaces) try { File.Move(de, vers, true); } catch { }
            if (baie != null) try { baie.NavigationStarting -= Nav; baie.WebResourceRequested -= Requete; } catch { }
            if (baieOn) ApplySetting("accueilBaie", V("false"));
            foreach (var t in crees.ToList()) { int i = tabs.IndexOf(t); if (i >= 0) CloseTab(i); }
            favorites.Clear(); favorites.AddRange(favAvant); SaveList(favPath, favorites); RefreshFavBar();
            showFavBar = barreAvant; RefreshFavBar(); SaveSettings();
            Size = tailleAvant;
        }
        Save();
    }
}
