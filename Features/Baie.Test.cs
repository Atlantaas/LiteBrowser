// Tests hors écran du lot B1 (branchements de « la baie de nuit »). Dossier de données de test seulement (LITEBROWSER_DATA) :
//  « nom=baie-donnees » : réglage éteint (index.html, 8 tuiles comme avant) puis allumé (baie.html, 24 favoris, onglets exacts,
//                         jamais l'onglet privé ni une page de connexion), openFav sur un site déjà ouvert, favMove 0 → 5 dans
//                         favoris.txt, favAdd / favRename / favRemove (messages et vrais gestes de la page : menu, glisser),
//                         icônes locales sans aucune requête externe, envois groupés (20 onglets d'un coup = 3 envois au plus).
//  « nom=baie-mesures » : la mesure onglets-mesures (Ctrl+T → accueil rempli) avec le réglage allumé.
// Aucun son, aucun site réel chargé (onglets « endormis » ou example.com), la barre de favoris est cachée pendant le test
// (elle téléchargerait les icônes manquantes).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using LiteCore;

partial class BrowserForm
{
    async Task BaieTest(string name, string which)
    {
        if (which == "baie-visuel") { await BaieVisuelTest(name); return; } // le décor (Features/Baie.Visuel.Test.cs)
        if (which == "baie-mesures")
        {
            ApplySetting("accueilBaie", JsonDocument.Parse("true").RootElement.Clone());
            try { await OngletsMesuresTest(name); }
            finally { ApplySetting("accueilBaie", JsonDocument.Parse("false").RootElement.Clone()); }
            return;
        }
        if (which == "baie-videos") { await BaieVideosTest(name); return; } // vidéos de contrôle de la plongée (Features/Baie.Video.Test.cs)
        if (which == "baie-premiere") { await BaiePremiereTest(name); return; } // diagnostic de la première image (Features/Baie.Premiere.Test.cs)
        if (which == "baie-arrivee-survol") { await BaieArriveeMesure(name, true); return; } // variante réaliste : survol du lieu, 300 ms, puis clic
        if (which == "baie-arrivee") { await BaieArriveeMesure(name); return; } // la page arrive aussi vite depuis la baie (Features/Baie.Arrivee.Test.cs)
        if (which != "baie-donnees") return;

        var r = new List<string>();
        void Save() { try { File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r); } catch { } }
        void C(string what, bool ok, string d = "") { r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : "")); Save(); }
        void I(string what) { r.Add("INFO  " + what); Save(); }
        async Task<bool> Until(Func<bool> f, int ms) { var w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { if (f()) return true; await Task.Delay(25); } return f(); }
        async Task<bool> UntilJs(CoreWebView2 c, string js, int ms) { var w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { if (await AccueilJs(c, js) == "true") return true; await Task.Delay(50); } return false; }
        async Task<string> Js(CoreWebView2 c, string js) => await AccueilJs(c, "String((() => { " + js + " })())");
        JsonElement V(string json) => JsonDocument.Parse(json).RootElement.Clone();
        string[] Fichier() => File.Exists(favPath) ? File.ReadAllLines(favPath) : Array.Empty<string>();
        async Task Post(CoreWebView2 c, object m) => await AccueilJs(c, "chrome.webview.postMessage(" + JsonSerializer.Serialize(m) + "); 'ok'");

        var favAvant = favorites.ToList();
        bool barreAvant = showFavBar;
        var crees = new List<BrowserTab>();
        BrowserTab Paresseux(string url, string title, bool prive = false)
        {
            var t = CreateTab(false, priv: prive);
            t.Lazy = true; t.PendingUrl = url; t.LastUrl = url; t.Title = title;
            tabs.Add(t); crees.Add(t); strip.Invalidate();
            return t;
        }
        CoreWebView2 surveille = null; var externes = new List<string>();
        void Requete(object s, CoreWebView2WebResourceRequestedEventArgs e)
        {
            var u = e.Request.Uri;
            if (!u.StartsWith("https://" + HomeHost + "/", StringComparison.OrdinalIgnoreCase) && !u.StartsWith("data:")) lock (externes) externes.Add(u);
        }
        try
        {
            if (FocusOn) StopFocus();
            showFavBar = false; RefreshFavBar(); // sinon elle téléchargerait les icônes manquantes
            // 23 favoris du test d'avant + un site d'exemple (qu'on peut ouvrir sans charger un vrai site)
            List<(string Title, string Url)> liste = AccueilFavorisTest.Take(23).Append(("Exemple", "https://example.com/")).ToList();
            // icônes de la barre de favoris pour 20 sites ; les 4 derniers n'en ont pas (initiale attendue)
            var icones = Path.Combine(dataDir, "icones"); Directory.CreateDirectory(icones);
            foreach (var (_, u) in liste.Take(20))
            {
                using var bmp = new Bitmap(16, 16); using (var g = Graphics.FromImage(bmp)) g.Clear(Color.FromArgb(214, 105, 210));
                bmp.Save(Path.Combine(icones, new Uri(u).Host + ".png"), ImageFormat.Png);
            }
            foreach (var (_, u) in liste.Skip(20)) try { File.Delete(Path.Combine(icones, new Uri(u).Host + ".png")); } catch { }
            favorites.Clear(); favorites.AddRange(liste); SaveList(favPath, favorites); RefreshFavBar();

            // ---------- 1. réglage éteint : l'accueil classique, inchangé ----------
            C("réglage éteint par défaut (accueil.baie absent du dossier de test)", !baieOn && HomeUrl == AccueilUrl, HomeUrl);
            await NewTab();
            await Until(() => homeReadyFor(Cur), 8000); await Task.Delay(800);
            var old = Cur.View.CoreWebView2;
            C("éteint : Ctrl+T ouvre index.html", old?.Source?.StartsWith(AccueilUrl) == true && IsHome(old.Source) && !IsBaie(old.Source), old?.Source ?? "");
            var tuiles = await Js(old, "return document.querySelectorAll('#tiles .tile').length");
            C("éteint : 8 tuiles comme avant (24 favoris)", tuiles == "8", tuiles);
            var ignore = await Js(old, "return (state.favs || []).length + '/' + (state.tabs ? 'tabs' : '-') + '/' + document.querySelectorAll('#tiles .tile').length");
            C("éteint : l'ancienne page reçoit favs et tabs et les ignore (tuiles intactes)", ignore == "24/tabs/8", ignore);
            await ShotAsync(name + "_eteint_index");

            // ---------- 2. réglage allumé : baie.html ----------
            await Js(old, "localStorage.setItem('baie.vue', 'liste'); return 'ok'"); // ce test garde la vue liste de B1 (le décor : baie-visuel)
            ApplySetting("accueilBaie", V("true"));
            C("allumé : HomeUrl = baie.html, réglage écrit dans reglages.txt", HomeUrl == BaieUrl && File.ReadAllText(settingsPath).Contains("accueil.baie=1"), HomeUrl);
            await UntilJs(old, "location.pathname === '/baie.html' && !!document.querySelector('#favs .fv')", 6000);
            C("allumé : l'accueil déjà ouvert passe à la baie", IsBaie(old.Source), old.Source);
            await NewTab();
            await Until(() => homeReadyFor(Cur), 8000);
            var baie = Cur.View.CoreWebView2; var baieTab = Cur;
            C("allumé : Ctrl+T ouvre baie.html (reconnue comme accueil)", IsBaie(baie?.Source) && IsHome(baie.Source) && Cur.IsHome, baie?.Source ?? "");
            await UntilJs(baie, "document.querySelectorAll('#favs .fv').length === 24 && !!document.querySelector('#now .nt, #now .ns')", 6000);
            var commun = await Js(baie, "return [window.BAIE_COMMUN, typeof prayerInfo, typeof renderNow, typeof renderFocus, typeof renderDtask, typeof renderOmni, document.getElementById('berr').hidden].join(',')");
            C("baie : code de home.html repris (prières, Maintenant, Focus, tâche, recherche), pas d'erreur", commun == "true,function,function,function,function,function,true", commun);
            var noms = await Js(baie, "return [...document.querySelectorAll('#favs .nm')].map(x => x.textContent).join('|')");
            C("baie : les 24 favoris, dans l'ordre", noms == string.Join("|", liste.Select(x => x.Title)), noms.Length > 160 ? noms[..160] + "…" : noms);
            var maint = await Js(baie, "return (document.querySelector('#now .nt') || document.querySelector('#now .ns') || {}).textContent || ''");
            I("carte « Maintenant » sur la baie : " + maint);
            var pr = await Js(baie, "return document.querySelectorAll('#prayers .prow').length");
            C("baie : liste des prières (code repris)", int.TryParse(pr, out var npr) && npr >= 5, pr);
            await ShotAsync(name + "_allume_24fav");

            // ---------- 3. onglets ouverts exacts ----------
            var ex = Paresseux("https://example.com/", "Exemple ouvert"); // la même page que le favori : un clic y bascule (une autre page du site ne suffit plus)
            Paresseux("https://example.org/page?jeton=secret#a", "Page org");
            Paresseux("https://example.net/prive", "Onglet privé du test", prive: true);
            Paresseux("https://accounts.example.com/login?next=1", "Connexion");
            Paresseux("https://example.net/checkout/paiement", "Paiement");
            Paresseux(SettingsUrl, "Réglages");
            await UntilJs(baie, "document.querySelectorAll('#tabs [data-tab]').length === 2", 3000);
            var json = JsonSerializer.Serialize(BaieOnglets());
            using (var doc = JsonDocument.Parse(json))
            {
                var urls = doc.RootElement.EnumerateArray().Select(x => x.GetProperty("url").GetString()).ToList();
                C("tabs : exactement les 2 onglets montrables, adresse sans paramètres", urls.SequenceEqual(new[] { "https://example.com/", "https://example.org/page" }), string.Join(" ", urls));
                C("tabs : endormi, id stable, titre et hôte", doc.RootElement[0].GetProperty("asleep").GetBoolean() && doc.RootElement[0].GetProperty("id").GetInt32() == BaieId(ex)
                    && doc.RootElement[0].GetProperty("title").GetString() == "Exemple ouvert" && doc.RootElement[0].GetProperty("host").GetString() == "example.com", json.Length > 200 ? json[..200] : json);
                C("tabs : ni onglet privé, ni connexion, ni paiement, ni page interne", !json.Contains("prive") && !json.Contains("accounts.") && !json.Contains("checkout") && !json.Contains("settings") && !json.Contains("secret"));
            }
            var dom = await Js(baie, "return [...document.querySelectorAll('#tabs .nm')].map(x => x.textContent).join('|')");
            C("baie : liste « Onglets ouverts » à l'écran", dom == "Exemple ouvert|Page org", dom);
            var op = await Js(baie, "return [...document.querySelectorAll('#favs .fv')].filter(x => x.querySelector('.op')).map(x => x.querySelector('.nm').textContent).join('|')");
            C("baie : repère « ouvert » sur le favori Exemple seulement", op == "Exemple", op);

            // ---------- 4. openFav sur un site déjà ouvert : bascule, pas de doublon ----------
            int avant = tabs.Count;
            await Post(baie, new { type = "openFav", index = 23, url = "https://example.com/", nouvelOnglet = false });
            await Until(() => Cur == ex, 3000);
            C("openFav (déjà ouvert) : bascule sur son onglet, aucun nouvel onglet", Cur == ex && tabs.Count == avant && IsBaie(baie.Source), $"{tabs.Count} onglets (avant {avant}), affiché « {Cur?.Title} »");
            SelectTab(tabs.IndexOf(baieTab)); await Task.Delay(300);
            await Post(baie, new { type = "openFav", index = 23, url = "https://example.com/", nouvelOnglet = true });
            await Until(() => Cur == ex, 3000);
            C("openFav « nouvel onglet » (déjà ouvert) : bascule aussi, pas de doublon", Cur == ex && tabs.Count == avant, $"{tabs.Count}");
            SelectTab(tabs.IndexOf(baieTab)); await Task.Delay(300);
            await Post(baie, new { type = "switchTab", id = BaieId(tabs.First(t => t.Title == "Page org")) });
            await Until(() => Cur?.Title == "Page org", 3000);
            C("switchTab {id} : va à l'onglet", Cur?.Title == "Page org" && tabs.Count == avant, Cur?.Title ?? "");
            SelectTab(tabs.IndexOf(baieTab)); await Task.Delay(300);
            var priv = crees.First(t => t.Private);
            await Post(baie, new { type = "switchTab", id = BaieId(priv) });
            await Task.Delay(500);
            C("switchTab vers l'onglet privé : refusé", Cur == baieTab);
            await Post(baie, new { type = "openFav", index = 99, url = "https://nulle-part.example/" });
            C("openFav d'un favori disparu : avis d'erreur, rien d'ouvert", await UntilJs(baie, "!document.getElementById('avis').hidden && /n’existe plus/.test(document.getElementById('avis').textContent)", 2000) && tabs.Count == avant);

            // ---------- 5. favMove 0 → 5 ----------
            var f0 = favorites.Select(f => f.Title + "\t" + f.Url).ToList();
            await Post(baie, new { type = "favMove", from = 0, to = 5, url = liste[0].Url });
            await Until(() => Fichier().FirstOrDefault() == f0[1], 2000);
            var attendu = f0.Skip(1).Take(5).Append(f0[0]).Concat(f0.Skip(6)).ToList();
            C("favMove 0 → 5 : ordre exact dans favoris.txt", Fichier().SequenceEqual(attendu), string.Join(" | ", Fichier().Take(7).Select(l => l.Split('\t')[0])));
            await UntilJs(baie, "document.querySelectorAll('#favs .nm')[5].textContent === " + JsonSerializer.Serialize(liste[0].Title), 2000);
            var place5 = await Js(baie, "return document.querySelectorAll('#favs .nm')[5].textContent");
            C("favMove : la page suit (YouTube 6e)", place5 == liste[0].Title, place5);
            // le vrai geste : glisser le 6e (YouTube) sur la moitié gauche du 1er → il revient en tête
            var glisse = await Js(baie, @"const li = document.querySelectorAll('#favs .fv'), dt = new DataTransfer(), a = li[5], b = li[0], r = b.getBoundingClientRect();
              a.dispatchEvent(new DragEvent('dragstart', { bubbles: true, dataTransfer: dt }));
              b.dispatchEvent(new DragEvent('dragover', { bubbles: true, cancelable: true, dataTransfer: dt, clientX: r.left + 4, clientY: r.top + 4 }));
              b.dispatchEvent(new DragEvent('drop', { bubbles: true, cancelable: true, dataTransfer: dt, clientX: r.left + 4, clientY: r.top + 4 }));
              a.dispatchEvent(new DragEvent('dragend', { bubbles: true, dataTransfer: dt })); return 'ok'");
            await Until(() => Fichier().SequenceEqual(f0), 2000);
            C("glisser-déposer dans la page (6e → 1er) : favoris.txt revient à l'ordre de départ", Fichier().SequenceEqual(f0), glisse + " · " + string.Join(" | ", Fichier().Take(3).Select(l => l.Split('\t')[0])));
            await Post(baie, new { type = "favMove", from = 3, to = 99, url = liste[3].Url });
            await Until(() => Fichier().LastOrDefault() == f0[3], 2000);
            C("favMove au-delà de la fin : posé en dernier", Fichier().LastOrDefault() == f0[3] && Fichier().Length == 24);
            favorites.Clear(); favorites.AddRange(liste); SaveList(favPath, favorites); RefreshLocalPages(); await Task.Delay(400);

            // ---------- 6. favAdd, favRename, favRemove (messages, puis gestes de la page) ----------
            await Post(baie, new { type = "favAdd", titre = "Essai baie", url = "exemple-baie.fr/page" });
            await Until(() => Fichier().Contains("Essai baie\thttps://exemple-baie.fr/page"), 2000);
            C("favAdd {titre, url} : ajouté à la fin de favoris.txt, https ajouté", Fichier().LastOrDefault() == "Essai baie\thttps://exemple-baie.fr/page" && Fichier().Length == 25, Fichier().LastOrDefault() ?? "");
            C("favAdd : la page montre 25 favoris", await UntilJs(baie, "document.querySelectorAll('#favs .fv').length === 25", 2000));
            await Post(baie, new { type = "favAdd", titre = "", url = "pas une adresse" });
            C("favAdd d'un texte qui n'est pas une adresse : refusé avec un avis", await UntilJs(baie, "/pas une adresse de site/.test(document.getElementById('avis').textContent)", 2000) && Fichier().Length == 25);
            await Post(baie, new { type = "favAdd", titre = "Doublon", url = "https://exemple-baie.fr/page" });
            await Task.Delay(400);
            C("favAdd d'un favori déjà là : pas de doublon", Fichier().Length == 25 && !Fichier().Any(l => l.StartsWith("Doublon")));
            await Post(baie, new { type = "favRename", url = "https://exemple-baie.fr/page", title = "Renommé" });
            await Until(() => Fichier().Contains("Renommé\thttps://exemple-baie.fr/page"), 2000);
            C("favRename {url, title} depuis baie.html", Fichier().LastOrDefault() == "Renommé\thttps://exemple-baie.fr/page", Fichier().LastOrDefault() ?? "");
            await Post(baie, new { type = "favRemove", url = "https://exemple-baie.fr/page" });
            await Until(() => Fichier().Length == 24, 2000);
            C("favRemove {url} depuis baie.html", Fichier().Length == 24 && !Fichier().Any(l => l.Contains("exemple-baie")));
            // gestes : clic droit → Renommer → Entrée ; puis clic droit → Retirer → Annuler (revient à sa place)
            await Js(baie, @"const li = document.querySelectorAll('#favs .fv')[2], r = li.getBoundingClientRect();
              li.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: r.left + 20, clientY: r.top + 10 }));
              document.querySelector('#menu [data-m=""rename""]').click();
              const i = document.querySelector('#favs input.ren'); i.value = 'Gentle Mates (renommé)';
              i.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true })); return 'ok'");
            await Until(() => Fichier().ElementAtOrDefault(2) == "Gentle Mates (renommé)\t" + liste[2].Url, 2000);
            var l2 = Fichier().ElementAtOrDefault(2) ?? "";
            C("page : clic droit → Renommer → Entrée", l2 == "Gentle Mates (renommé)\t" + liste[2].Url, l2);
            var menuTxt = await Js(baie, @"const li = document.querySelectorAll('#favs .fv')[4], r = li.getBoundingClientRect();
              li.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: r.left + 20, clientY: r.top + 10 }));
              const t = [...document.querySelectorAll('#menu [data-m]')].map(b => b.lastChild.textContent).join('|');
              document.querySelector('#menu [data-m=""remove""]').click(); return t");
            C("page : menu clic droit (Ouvrir, Nouvel onglet, Renommer, Retirer)", menuTxt == "Ouvrir|Ouvrir dans un nouvel onglet|Renommer…|Retirer des favoris", menuTxt);
            var retire = liste[4].Title + "\t" + liste[4].Url;
            await Until(() => !Fichier().Contains(retire), 2000);
            C("page : Retirer", !Fichier().Contains(retire) && Fichier().Length == 23);
            await Js(baie, "document.querySelector('#avis [data-avis-act]').click(); return 'ok'");
            await Until(() => Fichier().ElementAtOrDefault(4) == retire, 2000);
            C("page : « Annuler » remet le favori à sa place (favAdd avec index)", Fichier().ElementAtOrDefault(4) == retire && Fichier().Length == 24, Fichier().ElementAtOrDefault(4) ?? "");
            // « Ajouter aux favoris » depuis la recherche
            var bouton = await Js(baie, @"const q = document.getElementById('q'); q.focus(); q.value = 'youtube'; q.dispatchEvent(new Event('input'));
              const a = document.getElementById('qadd').hidden; q.value = 'exemple-recherche.fr'; q.dispatchEvent(new Event('input'));
              const b = document.getElementById('qadd').hidden; document.getElementById('qadd').click(); return a + '/' + b");
            await Until(() => Fichier().Any(l => l.EndsWith("\thttps://exemple-recherche.fr/")), 2000);
            C("recherche : « Ajouter aux favoris » seulement pour une adresse, ajoute le site", bouton == "true/false" && Fichier().LastOrDefault() == "Exemple-recherche.fr\thttps://exemple-recherche.fr/", bouton + " · " + (Fichier().LastOrDefault() ?? ""));
            favorites.Clear(); favorites.AddRange(liste); SaveList(favPath, favorites); RefreshLocalPages(); await Task.Delay(400);

            // ---------- 7. icônes locales, aucune requête externe ----------
            surveille = baie;
            baie.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            baie.WebResourceRequested += Requete;
            baie.Reload();
            await Task.Delay(400);
            await Until(() => homeReadyFor(baieTab), 6000);
            await UntilJs(baie, "document.querySelectorAll('#favs .fv').length === 24", 5000);
            await Task.Delay(1500);
            var ic = await Js(baie, "return document.querySelectorAll('#favs .ico img[src^=\"data:image/png;base64,\"]').length + '/' + [...document.querySelectorAll('#favs .ico')].filter(x => !x.querySelector('img')).map(x => x.textContent).join('')");
            C("icônes : 20 icônes locales (data:), initiale pour les 4 sans icône", ic == "20/LLLE", ic); // liste d'exemple neutre : « Légifrance » donne L
            int ext; lock (externes) ext = externes.Count;
            C("icônes : aucune requête externe de la baie (rechargement complet surveillé)", ext == 0, ext == 0 ? "0" : string.Join(" ", externes.Take(4)));
            var src = File.ReadAllText(Path.Combine(homeDir, "baie.html")) + File.ReadAllText(Path.Combine(homeDir, "baie-commun.js"));
            C("baie.html + baie-commun.js : aucune adresse d'icônes externe (duckduckgo, google)", !src.Contains("duckduckgo") && !src.Contains("s2/favicons"));
            baie.WebResourceRequested -= Requete; surveille = null;
            baie.RemoveWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);

            // ---------- 8. envois groupés ----------
            await Task.Delay(1500);
            int n0 = baieEnvois; var sw = Stopwatch.StartNew();
            var un = Paresseux("https://example.net/un", "Un seul");
            bool vu = await UntilJs(baie, "[...document.querySelectorAll('#tabs .nm')].some(x => x.textContent === 'Un seul')", 3000);
            long delai = sw.ElapsedMilliseconds;
            C("un onglet ouvert : la baie le montre vite (250 ms de calme)", vu && delai < 1000 && baieEnvois - n0 >= 1, $"{delai} ms, {baieEnvois - n0} envoi");
            await Task.Delay(800);
            int n1 = baieEnvois; int deja = int.TryParse(await Js(baie, "return document.querySelectorAll('#tabs [data-tab]').length"), out var dj) ? dj : -1;
            for (int i = 0; i < 20; i++) { Paresseux($"https://example.net/rafale-{i + 1}", $"Rafale {i + 1}"); await Task.Delay(15); }
            await UntilJs(baie, $"document.querySelectorAll('#tabs [data-tab]').length === {deja + 20}", 4000);
            await Task.Delay(1500);
            int envois = baieEnvois - n1;
            var nb = await Js(baie, "return document.querySelectorAll('#tabs [data-tab]').length");
            C("20 onglets ouverts d'un coup : 3 envois au plus, liste complète", envois >= 1 && envois <= 3 && nb == (deja + 20).ToString(), $"{envois} envoi(s), {nb} onglets à l'écran");
            int n2 = baieEnvois;
            foreach (var t in crees.Where(t => t.Title.StartsWith("Rafale")).ToList()) { CloseTab(tabs.IndexOf(t)); crees.Remove(t); }
            await UntilJs(baie, $"document.querySelectorAll('#tabs [data-tab]').length === {deja}", 4000);
            await Task.Delay(1500);
            C("20 onglets fermés d'un coup : 3 envois au plus", baieEnvois - n2 is >= 1 and <= 3, $"{baieEnvois - n2} envoi(s)");
            int n3 = baieEnvois; await Task.Delay(2000);
            C("rien ne change : aucun envoi", baieEnvois == n3);
            await ShotAsync(name + "_allume_onglets");
            SelectTab(tabs.IndexOf(baieTab)); Size = new Size(800, 900); await Task.Delay(1200);
            await ShotAsync(name + "_allume_800");
            Size = new Size(1440, 900); await Task.Delay(800);

            // ---------- 9. retour à l'accueil classique ----------
            favorites.Clear(); RefreshLocalPages();
            C("0 favori : état vide en français", await UntilJs(baie, "/Aucun favori pour l’instant/.test(document.getElementById('favs').textContent)", 2000));
            await ShotAsync(name + "_allume_0fav");
            favorites.AddRange(liste); SaveList(favPath, favorites);
            await Js(baie, "localStorage.removeItem('baie.vue'); return 'ok'");
            ApplySetting("accueilBaie", V("false"));
            await UntilJs(baie, "location.pathname === '/index.html' && document.querySelectorAll('#tiles .tile').length === 8", 6000);
            C("éteint de nouveau : les accueils ouverts reviennent à index.html, 8 tuiles", baie.Source.StartsWith(AccueilUrl) && await Js(baie, "return document.querySelectorAll('#tiles .tile').length") == "8" && File.ReadAllText(settingsPath).Contains("accueil.baie=0"), baie.Source);
        }
        catch (Exception ex) { C("baie sans exception", false, ex.ToString().Split('\n')[0]); }
        finally
        {
            if (surveille != null) try { surveille.WebResourceRequested -= Requete; } catch { }
            if (baieOn) ApplySetting("accueilBaie", V("false"));
            foreach (var t in crees.ToList()) { int i = tabs.IndexOf(t); if (i >= 0) CloseTab(i); }
            favorites.Clear(); favorites.AddRange(favAvant); SaveList(favPath, favorites); RefreshFavBar();
            showFavBar = barreAvant; RefreshFavBar(); SaveSettings(); // les suites suivantes retrouvent le dossier de test comme avant
        }
        Save();
    }
}
