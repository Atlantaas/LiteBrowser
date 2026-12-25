// Nouvel accueil « la baie de nuit » (lot B1 : les branchements). Réglage « accueil.baie », éteint par défaut :
// éteint, l'accueil classique (home.html → index.html) reste exactement le même. Allumé, les nouveaux onglets ouvrent baie.html.
//  - baie.html (ressource) est copiée dans <données>\accueil à chaque démarrage, avec baie-commun.css / baie-commun.js :
//    styles et scripts de home.html extraits tels quels (prières, « Maintenant », Bulle Focus, tâche du jour, omnibox).
//  - SendHomeData envoie en plus « favs » (TOUS les favoris) et « tabs » (onglets ouverts montrables) ; l'ancienne page les ignore.
//  - Les icônes de la barre de favoris (<données>\icones\<hôte>.png) partent en data: vers la baie : aucune requête externe.
//  - Messages de la baie : switchTab, openFav, favMove, favAdd, favRemove, favRename (écritures par SaveList).
//  - Quand les onglets changent, les données repartent vers la baie, groupées (250 ms de calme, 1 s au plus).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using LiteCore;

partial class BrowserForm
{
    const string AccueilUrl = "https://litebrowser.home/index.html";
    const string BaieUrl = "https://litebrowser.home/baie.html";
    /// Réglage « Accueil : la baie de nuit (essai) » (accueil.baie). Statique : HomeUrl et IsHome le sont.
    static bool baieOn;
    static bool IsBaie(string url) => url != null && url.StartsWith(BaieUrl, StringComparison.OrdinalIgnoreCase);

    readonly ConditionalWeakTable<BrowserTab, object> baieIds = new();
    /// Accueils « baie » qui chargent un favori (la page plonge) : Échap ou Arrêter coupe le chargement, l'accueil remonte.
    readonly HashSet<CoreWebView2> baieCharge = new(), baieArretDemande = new();

    /// Suit le chargement lancé depuis la baie : s'il est arrêté ou échoue sans quitter l'accueil, la page le sait (baieArret).
    void BaieSuivre(CoreWebView2 core, BrowserTab from = null, (double X, double Y)? lueur = null)
    {
        if (core == null || !baieCharge.Add(core)) return;
        EventHandler<CoreWebView2NavigationCompletedEventArgs> fin = null;
        EventHandler<CoreWebView2ContentLoadingEventArgs> arrive = null;
        EventHandler<CoreWebView2NavigationStartingEventArgs> part = null;
        part = (_, _) => // la navigation est partie (et cet évènement la retient tant qu'il n'a pas rendu la main) : la lueur se prépare juste après, pendant que le site répond (5.4.0)
        {
            core.NavigationStarting -= part;
            if (lueur is { } l && from != null && from == Cur) BeginInvoke(new Action(() => BaieLueurPreparer(from.View, l.X, l.Y)));
        };
        core.NavigationStarting += part;
        arrive = (_, _) => // la page du site commence à s'afficher : la lueur de la plongée s'ouvre par-dessus elle (300 ms), page déjà cliquable
        {
            core.ContentLoading -= arrive;
            if (lueur is { } l && from != null && from == Cur && !IsBaie(core.Source)) BaieLueur(from.View, l.X, l.Y, .92); // seulement sur l'onglet regardé (juge 2 : site lent puis autre onglet = lueur sur le mauvais)
        };
        core.ContentLoading += arrive;
        fin = (_, e) =>
        {
            core.NavigationCompleted -= fin; core.ContentLoading -= arrive; core.NavigationStarting -= part; baieCharge.Remove(core);
            bool demande = baieArretDemande.Remove(core); // Échap, « Échap pour revenir », Arrêter : sinon une annulation vient d'ailleurs (Bulle Focus, couvre-feu…)
            if (!e.IsSuccess && IsBaie(core.Source) && (demande || e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)) try { core.PostWebMessageAsJson("{\"type\":\"baieArret\"}"); } catch { }
        };
        core.NavigationCompleted += fin;
    }

    /// Échap côté fenêtre (la page n'a pas la main) : coupe le chargement lancé depuis la baie de l'onglet affiché.
    bool BaieEchap()
    {
        var c = Core;
        if (c == null || !baieCharge.Contains(c)) return false;
        baieArretDemande.Add(c);
        try { c.Stop(); } catch { }
        return true;
    }
    int baieNextId;
    readonly Dictionary<string, string> baieIcones = new(StringComparer.OrdinalIgnoreCase); // hôte → data:image/png
    System.Windows.Forms.Timer baieTimer;
    long baiePremier;
    string baieSignature;
    /// Envois faits parce que les onglets ont changé (compté pour le test « baie-donnees »).
    int baieEnvois;

    void BaieCharger() => baieOn = settings.TryGetValue("accueil.baie", out var v) && v == "1";

    /// Id stable d'un onglet pour la page (ne change pas quand l'onglet bouge dans la barre).
    int BaieId(BrowserTab t)
    {
        if (!baieIds.TryGetValue(t, out var o)) { o = ++baieNextId; baieIds.Add(t, o); }
        return (int)o;
    }

    /// Au démarrage : baie.html et le code repris de home.html, à côté de index.html ; écoute des changements d'onglets.
    void BaieCopier()
    {
        var chrono = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            string Res(string n) { using var s = asm.GetManifestResourceStream(n); using var r = new StreamReader(s, Encoding.UTF8); return r.ReadToEnd(); }
            File.WriteAllText(Path.Combine(homeDir, "baie.html"), Res("baie.html"), new UTF8Encoding(false));
            var home = Res("home.html");
            File.WriteAllText(Path.Combine(homeDir, "baie-commun.css"), Baie.CommunCss(home) ?? "/* styles de l'accueil introuvables */", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(homeDir, "baie-commun.js"), Baie.CommunJs(home) ?? "window.BAIE_COMMUN = false;", new UTF8Encoding(false));
        }
        catch (Exception ex) { Trace("baie : copie impossible · " + ex.Message); /* déjà ouverte par une autre fenêtre */ }
        long tPages = chrono.ElapsedMilliseconds;
        if (baieOn) BaieCopierDecor(); // éteint : rien à copier (le réglage allumé plus tard les copie avant d'ouvrir la baie)
        baieTimer = new System.Windows.Forms.Timer();
        baieTimer.Tick += (_, _) => BaieEnvoyer();
        strip.Invalidated += (_, _) => BaieChange(); // ouvert, fermé, adresse, titre, endormi : la barre se redessine
        Trace($"baie : copie au démarrage {tPages} ms (pages) + {chrono.ElapsedMilliseconds - tPages} ms (décor)");
    }

    /// Images du décor (ressources « baie/… » de l'exe : base, l0..l11, village, prof, fond, lieux.json, gros plans facultatifs)
    /// copiées dans &lt;données&gt;\accueil\baie\ quand elles ont changé, puis decor.json écrit d'après lieux.json.
    /// Remplacer les images du dépôt (même noms) et recompiler suffit : rien d'autre à changer.
    void BaieCopierDecor()
    {
        var dir = Path.Combine(homeDir, "baie");
        var marque = Path.Combine(dir, ".version-exe");
        string version = typeof(BrowserForm).Assembly.ManifestModule.ModuleVersionId.ToString(); // change à chaque compilation qui change le contenu (images comprises)
        try
        {
            // Déjà copié par cet exe et rien n'a bougé sur le disque (présence et taille, sans rien lire) : rien à faire.
            // Le démarrage ne relit plus 1,7 Mo d'images ni ne recalcule l'empreinte (40 à 220 ms mesurés au lancement).
            if (File.Exists(marque) && File.ReadAllText(marque) == version && File.Exists(Path.Combine(dir, "decor.json")))
            {
                var a = Assembly.GetExecutingAssembly(); bool pareil = true;
                foreach (var n in a.GetManifestResourceNames())
                {
                    var rel = n.Replace('\\', '/');
                    if (!rel.StartsWith("baie/", StringComparison.OrdinalIgnoreCase)) continue;
                    var f = new FileInfo(Path.Combine(dir, rel[5..].Replace('/', Path.DirectorySeparatorChar)));
                    using var st = a.GetManifestResourceStream(n);
                    if (!f.Exists || f.Length != st.Length) { pareil = false; break; }
                }
                if (pareil) return;
            }
        }
        catch { }
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            var gardes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "decor.json", ".version-exe" };
            foreach (var n in asm.GetManifestResourceNames())
            {
                var rel = n.Replace('\\', '/');
                if (!rel.StartsWith("baie/", StringComparison.OrdinalIgnoreCase)) continue;
                rel = rel[5..];
                gardes.Add(rel);
                byte[] data;
                using (var s = asm.GetManifestResourceStream(n)) { using var ms = new MemoryStream(); s.CopyTo(ms); data = ms.ToArray(); }
                var dest = Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(dest) && new FileInfo(dest).Length == data.Length && File.ReadAllBytes(dest).AsSpan().SequenceEqual(data)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.WriteAllBytes(dest, data);
            }
            // une image retirée de l'exe (ex. un gros plan) ne reste pas sur le disque : decor.json ne doit pas la proposer
            if (Directory.Exists(dir))
                foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    var rel = Path.GetRelativePath(dir, f).Replace('\\', '/');
                    if (!gardes.Contains(rel)) try { File.Delete(f); } catch { }
                }
        }
        catch (Exception ex) { Trace("baie : images du décor non copiées · " + ex.Message); }
        BaieEcrireDecor();
        try { if (File.Exists(Path.Combine(dir, "decor.json"))) File.WriteAllText(marque, version); } catch { }
    }

    /// decor.json (lu par baie.html) : positions, boîtes des lumières, champ de recherche, gros plans présents ; version = empreinte
    /// des fichiers (jamais une vieille image gardée en cache). Pas de lieux.json lisible : pas de decor.json, la page prend la liste.
    void BaieEcrireDecor()
    {
        var dir = Path.Combine(homeDir, "baie");
        var path = Path.Combine(dir, "decor.json");
        try
        {
            var lj = Path.Combine(dir, "lieux.json");
            bool Existe(string rel) { var f = Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar)); return File.Exists(f) && new FileInfo(f).Length > 0; }
            var d = BaieDecor.Lire(File.Exists(lj) ? File.ReadAllText(lj) : null, Existe);
            if (d == null) { if (File.Exists(path)) File.Delete(path); return; }
            ulong h = 14695981039346656037;
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith("decor.json") && !f.EndsWith(".version-exe")).OrderBy(f => f, StringComparer.Ordinal))
                foreach (var b in Encoding.UTF8.GetBytes(Path.GetRelativePath(dir, f) + ":" + new FileInfo(f).Length + ":" + File.GetLastWriteTimeUtc(f).Ticks + ";")) { h ^= b; h *= 1099511628211; }
            File.WriteAllText(path, BaieDecor.Json(d, h.ToString("x16")), new UTF8Encoding(false));
        }
        catch (Exception ex) { Trace("baie : decor.json non écrit · " + ex.Message); }
    }

    /// Réglage changé dans la page Réglages : les accueils ouverts passent tout de suite à la bonne page.
    void BaieRegler(bool on)
    {
        if (on == baieOn) return;
        if (on) BaieCopierDecor();
        baieOn = on;
        baieSignature = null;
        foreach (var t in tabs)
        {
            var c = t.View.CoreWebView2;
            if (c != null && IsHome(c.Source)) try { c.Navigate(HomeUrl); } catch { }
            else if (t.Lazy && t.IsHome) t.PendingUrl = "";
        }
    }

    // ---------- Données envoyées à l'accueil ----------

    /// Adresse d'un onglet. Un onglet qui vient de se réveiller montre encore about:blank : on garde alors l'adresse qu'il
    /// charge (comme la session), sinon son favori ouvrirait un doublon.
    string BaieUrlDe(BrowserTab t)
    {
        string src = null;
        try { src = t.View?.CoreWebView2?.Source; } catch { }
        bool Vraie(string u) => !string.IsNullOrEmpty(u) && (u.StartsWith("http://") || u.StartsWith("https://"));
        if (Vraie(src)) return src;
        foreach (var u in new[] { t.PendingUrl, t.LastUrl, t.RetryUrl }) if (Vraie(u)) return u;
        return src;
    }
    bool BaieEndormi(BrowserTab t) { try { return t.Lazy || t.Discarded || t.View?.CoreWebView2?.IsSuspended == true; } catch { return false; } }

    /// Onglets qu'un favori peut reconnaître : pas privés, pas un accueil, pas une page de mot de passe ou de paiement
    /// (les pages de LiteBrowser comme Nur Live comptent : leur favori bascule dessus).
    List<(BrowserTab Tab, string Url)> BaieCandidats() =>
        tabs.Where(t => !t.Private).Select(t => (t, u: BaieUrlDe(t)))
            .Where(x => !string.IsNullOrEmpty(x.u) && !IsHome(x.u) && !(x.t.IsHome && string.IsNullOrEmpty(x.t.View?.CoreWebView2?.Source)) && !Baie.Sensible(x.u))
            .Select(x => (x.t, x.u)).ToList();

    /// Tous les favoris, dans l'ordre de favoris.txt (sans plafond ni tuiles imposées : l'ancienne page garde « tiles »).
    object[] BaieFavoris(bool icones)
    {
        var cand = BaieCandidats();
        var urls = cand.Select(c => c.Url).ToList();
        return favorites.Select((f, i) =>
        {
            int k = Baie.OngletRepere(f.Url, urls);
            return (object)new
            {
                index = i, title = f.Title, url = f.Url, host = Baie.Hote(f.Url),
                icon = icones ? BaieIcone(f.Url) : null,
                open = k >= 0 ? BaieId(cand[k].Tab) : 0,
                meme = k >= 0 && Baie.OngletPourFavori(f.Url, new[] { urls[k] }) == 0, // la même page : un clic y bascule ; sinon il ouvre l'adresse du favori
            };
        }).ToArray();
    }

    /// Onglets ouverts montrables (jamais privés, internes, de connexion ou de paiement), adresse sans paramètres.
    object[] BaieOnglets(bool icones = false) =>
        tabs.Where(t => Baie.Montrable(BaieUrlDe(t), t.Private, IsLocalPage(BaieUrlDe(t)) || t.IsHome && string.IsNullOrEmpty(t.View?.CoreWebView2?.Source)))
            .Select(t =>
            {
                var u = BaieUrlDe(t);
                return (object)new
                {
                    id = BaieId(t), title = string.IsNullOrWhiteSpace(t.Title) ? Baie.Hote(u) : t.Title, host = Baie.Hote(u),
                    url = Baie.UrlPublique(u), active = t == Cur, asleep = BaieEndormi(t), icon = icones ? BaieIcone(u) : null,
                };
            }).ToArray();

    /// Icône locale d'un site (celle de la barre de favoris), en data: ; null = la page met l'initiale.
    string BaieIcone(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || !u.Scheme.StartsWith("http")) return null;
        var host = u.Host;
        if (baieIcones.TryGetValue(host, out var d)) return d;
        string file = host == NurLive.Host && nurLiveUi != null ? Path.Combine(nurLiveUi, "assets", "m8-logo.png") : Path.Combine(dataDir, "icones", host + ".png");
        try
        {
            if (File.Exists(file) && new FileInfo(file).Length is > 0 and < 64 * 1024)
                return baieIcones[host] = "data:image/png;base64," + Convert.ToBase64String(File.ReadAllBytes(file));
        }
        catch { }
        if (ShotsDir == null) FavIcon(url); // pas encore là : la barre de favoris la télécharge une fois (jamais pendant un test)
        return null;
    }

    /// Une icône vient d'arriver (téléchargée par la barre de favoris) : la baie la reçoit.
    void BaieIconeArrivee(string host)
    {
        if (!baieOn) return;
        baieIcones.Remove(host);
        baieSignature = null;
        BaieChange();
    }

    // ---------- Envois groupés quand les onglets changent ----------

    void BaieChange()
    {
        if (!baieOn || baieTimer == null) return;
        long now = Environment.TickCount64;
        if (!baieTimer.Enabled) baiePremier = now;
        baieTimer.Stop();
        baieTimer.Interval = Baie.Delai(baiePremier, now);
        baieTimer.Start();
    }

    string BaieSignatureDe() =>
        string.Join("\n", tabs.Select(t => $"{BaieId(t)}|{(t.Private ? "p" : BaieUrlDe(t))}|{t.Title}|{(t == Cur ? 1 : 0)}|{(BaieEndormi(t) ? 1 : 0)}"));

    void BaieEnvoyer()
    {
        baieTimer.Stop();
        if (!baieOn) return;
        var sig = BaieSignatureDe();
        if (sig == baieSignature) return;
        baieSignature = sig;
        bool sent = false;
        foreach (var t in tabs)
        {
            var c = t.View.CoreWebView2;
            if (c != null && IsBaie(c.Source)) { SendHomeData(c); sent = true; }
        }
        if (sent) baieEnvois++;
    }

    // ---------- Messages de la baie ----------

    void BaieAvis(CoreWebView2 core, string texte, bool erreur = false)
    {
        try { core.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "baieAvis", texte, erreur })); } catch { }
    }

    void BaieFavorisChanges()
    {
        SaveList(favPath, favorites); RefreshFavBar(); UpdateUi(); RefreshLocalPages(); RefreshSettingsPages();
    }

    /// Aller à un onglet déjà ouvert (dans sa fenêtre s'il a été sorti de la barre).
    bool BaieBasculer(BrowserTab t)
    {
        if (t == null || t.Private || !tabs.Contains(t)) return false;
        if (t.Window != null && !t.Window.IsDisposed) BringDetachedFront(t.Window);
        else SelectTab(tabs.IndexOf(t));
        return true;
    }

    bool HandleBaieMessage(CoreWebView2 core, BrowserTab from, string type, JsonElement root)
    {
        if (!IsBaie(core.Source)) return false;
        string Str(string n) => root.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        int Int(string n, int def = -1) => root.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var x) ? x : def;
        bool Bool(string n) => root.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
        // index envoyé par la page + adresse pour vérifier (la liste a pu changer entre-temps)
        int Fav(string idx)
        {
            int i = Int(idx); var u = Str("url");
            if (u != null && (i < 0 || i >= favorites.Count || favorites[i].Url != u)) i = favorites.FindIndex(f => f.Url == u);
            return i >= 0 && i < favorites.Count ? i : -1;
        }
        switch (type)
        {
            case "switchTab":
                {
                    int id = Int("id");
                    var t = tabs.FirstOrDefault(x => !x.Private && baieIds.TryGetValue(x, out var o) && (int)o == id);
                    if (!BaieBasculer(t)) BaieAvis(core, "Cet onglet n’est plus ouvert.", true);
                    return true;
                }
            case "openFav":
                {
                    int i = Fav("index");
                    if (i < 0) { BaieAvis(core, "Ce favori n’existe plus.", true); SendHomeData(core); return true; }
                    var url = favorites[i].Url;
                    var cand = BaieCandidats().Where(c => c.Tab != from).ToList();
                    int k = Baie.OngletPourFavori(url, cand.Select(c => c.Url).ToList());
                    if (k >= 0 && BaieBasculer(cand[k].Tab)) return true; // déjà ouvert : pas de doublon
                    if (Bool("nouvelOnglet")) _ = NewTab(url);
                    else
                    {
                        (double, double)? lueur = root.TryGetProperty("lueur", out var lu) && lu.ValueKind == JsonValueKind.Object && lu.TryGetProperty("x", out var lx) && lu.TryGetProperty("y", out var ly)
                            && lx.TryGetDouble(out var x) && ly.TryGetDouble(out var y) ? (x, y) : null;
                        BaieSuivre(core, from, lueur); BaieNavigueQuand = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); core.Navigate(url); from?.View.Focus();
                    }
                    return true;
                }
            case "baieStop": // Échap ou « Échap pour revenir » pendant la plongée : on arrête le chargement, la page remonte d'elle-même
                {
                    if (baieCharge.Contains(core)) { baieArretDemande.Add(core); try { core.Stop(); } catch { } }
                    return true;
                }
            case "favMove":
                {
                    int de = Fav("from"), vers = Int("to");
                    if (de < 0 || !Baie.Deplacer(favorites, de, Math.Clamp(vers, 0, Math.Max(0, favorites.Count - 1)))) { SendHomeData(core); return true; }
                    BaieFavorisChanges();
                    return true;
                }
            case "favAdd":
                {
                    var url = Baie.AdresseFavori(Str("url"));
                    if (url == null) { BaieAvis(core, "Ce n’est pas une adresse de site. Exemple : youtube.com", true); return true; }
                    if (favorites.Any(f => f.Url == url)) { BaieAvis(core, "Déjà dans tes favoris."); return true; }
                    var titre = Clean(Str("titre") ?? Str("title"));
                    if (titre.Length == 0) titre = Baie.NomParDefaut(url);
                    int at = Int("index", favorites.Count);
                    favorites.Insert(Math.Clamp(at, 0, favorites.Count), (titre, url));
                    BaieFavorisChanges();
                    BaieAvis(core, "« " + titre + " » ajouté aux favoris.");
                    return true;
                }
            case "favRemove":
                {
                    var u = Str("url");
                    if (u == null || favorites.RemoveAll(f => f.Url == u) == 0) { SendHomeData(core); return true; }
                    BaieFavorisChanges();
                    return true;
                }
            case "favRename":
                {
                    int k = favorites.FindIndex(f => f.Url == Str("url"));
                    var titre = Clean(Str("title") ?? Str("titre"));
                    if (k < 0 || titre.Length == 0) { SendHomeData(core); return true; }
                    favorites[k] = (titre, favorites[k].Url);
                    BaieFavorisChanges();
                    return true;
                }
        }
        return false;
    }
}
