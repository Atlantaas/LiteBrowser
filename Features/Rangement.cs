// Tri des onglets du soir (façon Arc) : un onglet non épinglé que tu n'as pas regardé depuis 24 h (réglable) passe tout seul
// dans « Rangés aujourd'hui », une liste de la page Historique (Ctrl+H) d'où il se rouvre en un clic (ou tous d'un coup).
// Décision : Features/Rangement.Logique.cs. Dernier regard : noté par SelectTab (onglet quitté et onglet choisi) et à chaque tri
// pour l'onglet affiché ; un onglet libéré par l'économiseur (DiscardTab) garde le sien (même objet BrowserTab).
// La liste et les derniers regards survivent au redémarrage : fichier « rangement.json » du dossier des données.
// DA K2 : désactivé par défaut ; proposé une seule fois dans une bulle (« Activer (24 h) » / « Non merci »), la première fois
// qu'au moins 15 onglets n'ont pas été regardés depuis plus d'un jour. Proposé = noté dans rangement.json dès l'affichage.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using LiteCore;

partial class BrowserForm
{
    int tidyHours = Rangement.DefaultHours;
    List<Rangement.Item> tidyItems = new();
    /// Dernier regard sur chaque onglet de la barre.
    readonly Dictionary<BrowserTab, DateTime> tidySeen = new();
    /// Derniers regards relus au démarrage (adresse → ms) : appliqués une fois aux onglets restaurés de la session.
    Dictionary<string, long> tidySeenSaved = new(StringComparer.Ordinal);
    System.Windows.Forms.Timer tidyTimer;
    bool tidyBusy, tidyFirstTick = true;
    DateTime tidyLastSave = DateTime.MinValue;
    /// Tests : délai en secondes à la place des heures (LITEBROWSER_TIDY_SEC, ou réglé par le test).
    int tidyDelaySec = Environment.GetEnvironmentVariable("LITEBROWSER_TIDY_SEC") is string ts && int.TryParse(ts, out var tsv) && tsv > 0 ? tsv : 0;
    string tidyLastNotice;
    /// DA K2 : la proposition a déjà été faite (ou un délai a été choisi dans les Réglages) : elle ne revient jamais.
    bool tidyOffered;
    /// Tests : nombre d'onglets oubliés annoncé par la dernière proposition (0 : aucune).
    int tidyOfferCount;

    string TidyPath => Path.Combine(dataDir, "rangement.json");

    TimeSpan TidyDelay => tidyHours <= 0 ? TimeSpan.Zero : tidyDelaySec > 0 ? TimeSpan.FromSeconds(tidyDelaySec) : TimeSpan.FromHours(tidyHours);

    void RangementInit()
    {
        RangementLoad();
        tidyTimer = new System.Windows.Forms.Timer { Interval = tidyDelaySec > 0 ? 1000 : 60_000 };
        tidyTimer.Tick += (_, _) => _ = RangementTick();
        tidyTimer.Start();
        FormClosed += (_, _) => { try { tidyTimer.Stop(); RangementSave(); } catch { } };
    }

    void RangementLoad()
    {
        try
        {
            var (h, items, seen, offered) = Rangement.Load(File.Exists(TidyPath) ? File.ReadAllText(TidyPath) : "");
            tidyHours = h;
            tidyOffered = offered;
            tidyItems = Rangement.Prune(items, DateTime.Now);
            tidySeenSaved = seen;
        }
        catch { tidyItems = new(); }
    }

    void RangementSave()
    {
        try
        {
            // derniers regards des onglets ouverts (la plus récente si deux onglets ont la même adresse)
            var seen = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var t in tabs.Where(x => !x.Private))
            {
                var url = TidyUrl(t);
                if (!Rangement.IsWeb(url) || !tidySeen.TryGetValue(t, out var at)) continue;
                long ms = new DateTimeOffset(at).ToUnixTimeMilliseconds();
                if (!seen.TryGetValue(url, out var old) || old < ms) seen[url] = ms;
            }
            var tmp = TidyPath + ".tmp";
            File.WriteAllText(tmp, Rangement.Save(tidyHours, tidyItems, seen, tidyOffered));
            File.Move(tmp, TidyPath, overwrite: true);
            tidyLastSave = DateTime.Now;
        }
        catch (Exception ex) { CrashLog.Write("Rangement : enregistrement", ex); }
    }

    /// Appelé par SelectTab : l'onglet quitté et l'onglet choisi viennent d'être regardés.
    void RangementVu(BrowserTab leaving, int next)
    {
        var now = DateTime.Now;
        if (leaving != null) tidySeen[leaving] = now;
        if (next >= 0 && next < tabs.Count) tidySeen[tabs[next]] = now;
    }

    string TidyUrl(BrowserTab t)
    {
        string src = null;
        if (!t.Lazy) try { src = t.View?.CoreWebView2?.Source; } catch { }
        return src ?? t.PendingUrl ?? t.LastUrl ?? "";
    }

    /// Un tri : range les onglets oubliés. now : « Ranger maintenant » (tous les onglets de fond qui peuvent l'être).
    /// Renvoie le nombre d'onglets rangés.
    async Task<int> RangementTick(bool now = false)
    {
        if (tidyBusy || IsDisposed) return 0;
        tidyBusy = true;
        try
        {
            var clock = DateTime.Now;
            // nouveaux onglets : regardés maintenant ; au premier tri, les onglets restaurés reprennent leur dernier regard enregistré
            foreach (var t in tabs)
            {
                if (tidySeen.ContainsKey(t)) continue;
                tidySeen[t] = tidyFirstTick && t.Lazy && t.PendingUrl is string pu && tidySeenSaved.TryGetValue(pu, out var ms)
                    ? DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime : clock;
            }
            if (tidyFirstTick) { tidyFirstTick = false; tidySeenSaved.Clear(); }
            foreach (var gone in tidySeen.Keys.Where(k => !tabs.Contains(k)).ToList()) tidySeen.Remove(gone);
            foreach (var t in tabs.Where(x => x == Cur || SplitShows(x))) tidySeen[t] = clock;

            var delay = now ? TimeSpan.FromTicks(1) : TidyDelay;
            var done = new List<Rangement.Item>();
            if (delay > TimeSpan.Zero)
                foreach (var t in tabs.ToList())
                {
                    if (!tabs.Contains(t) || t == Cur || SplitShows(t)) continue;
                    var url = TidyUrl(t);
                    var info = await TidyInfo(t, url, clock);
                    // l'attente du script a pu laisser passer un clic : on revérifie
                    if (!Rangement.ShouldTidy(info, clock, delay) || !tabs.Contains(t) || t == Cur || SplitShows(t)) continue;
                    var title = string.IsNullOrWhiteSpace(t.Title) ? SiteList.Host(url) ?? url : t.Title;
                    if (TidyRemove(t, done.Count)) done.Add(new Rangement.Item(url, title, new DateTimeOffset(clock).ToUnixTimeMilliseconds()));
                }
            else if (!now && !tidyOffered) await RangementProposer(clock); // désactivé (« jamais ») : proposition unique
            if (done.Count > 0)
            {
                tidyItems = Rangement.Add(tidyItems, done, clock);
                RangementSave();
                SaveSessionSoon();
                Trace($"Rangement : {done.Count} onglet(s) rangé(s) : {string.Join(", ", done.Select(d => d.Url))}");
                tidyLastNotice = Rangement.Notice(done.Count);
                var back = done.ToList();
                ToolMessage(tidyLastNotice, "Ils t’attendent dans l’Historique (Ctrl+H). Rien n’est perdu.", null, "Rouvrir", () => TidyReopenWithTitles(back.Where(x => tidyItems.Any(i => i.Url == x.Url)).ToList()));
                RangementRefreshPages();
            }
            else if ((clock - tidyLastSave).TotalMinutes >= 5) RangementSave(); // derniers regards gardés en cas de plantage
            return done.Count;
        }
        catch (Exception ex) { CrashLog.Write("Rangement : tri", ex); return 0; }
        finally { tidyBusy = false; }
    }

    /// DA K2 · rangement désactivé : la première fois qu'au moins 15 onglets n'ont pas été regardés depuis plus d'un jour,
    /// une bulle le propose (« Activer (24 h) » / « Non merci »). Seulement quand la fenêtre est au premier plan, hors Nur Live
    /// et plein écran (la personne la voit) ; notée « proposée » dès qu'elle s'affiche, elle ne revient jamais.
    async Task RangementProposer(DateTime clock)
    {
        if (tidyOffered || tidyHours > 0) return;
        bool present = ShotsDir != null || ActiveForm == this;
        if (!present || WindowState == FormWindowState.Minimized || fullscreen || !toolbar.Visible || KeepsPlaying(Core)) return;
        var delay = tidyDelaySec > 0 ? TimeSpan.FromSeconds(tidyDelaySec) : TimeSpan.FromHours(Rangement.OfferHours);
        var cands = tabs.Where(t => t != Cur && !SplitShows(t)).ToList();
        // premier tri rapide sans script (texte tapé : dernière mesure connue) ; la mesure exacte seulement s'il y a de quoi proposer
        int quick = cands.Count(t => tidySeen.TryGetValue(t, out var s) && Rangement.ShouldTidy(new Rangement.TabInfo(TidyUrl(t), false, t.Pinned, t.Private, t.Audio,
            IsNurLivePage(TidyUrl(t)) || TidyUrl(t).StartsWith(MultiUrl, StringComparison.OrdinalIgnoreCase), t.HasInput, s), clock, delay));
        if (!Rangement.ShouldOffer(tidyHours, tidyOffered, quick)) return;
        int n = 0;
        foreach (var t in cands)
            if (tabs.Contains(t) && Rangement.ShouldTidy(await TidyInfo(t, TidyUrl(t), clock), clock, delay)) n++;
        if (!Rangement.ShouldOffer(tidyHours, tidyOffered, n) || IsDisposed) return;
        ToolMessage(Rangement.OfferTitle, Rangement.OfferText(n), null, Rangement.OfferYes, RangementActiver, Rangement.OfferNo, () => { }, lifeMs: 20_000);
        if (lastToolMessage != Rangement.OfferTitle || toolToast is not { Visible: true }) return; // pas affichée : on réessaiera
        tidyOffered = true;
        tidyOfferCount = n;
        Trace($"Rangement : proposition affichée ({n} onglets oubliés)");
        RangementSave();
    }

    /// « Activer (24 h) » : le rangement automatique passe à 24 h et range tout de suite les onglets oubliés.
    void RangementActiver()
    {
        tidyHours = Rangement.OfferHours;
        tidyOffered = true;
        RangementSave();
        RangementRefreshPages();
        _ = RangementTick();
    }

    async Task<Rangement.TabInfo> TidyInfo(BrowserTab t, string url, DateTime clock)
    {
        bool input = t.HasInput;
        var core = t.Lazy ? null : t.View?.CoreWebView2;
        // page chargée et éveillée : on regarde vraiment s'il y a du texte tapé ; gelée : la mesure faite juste avant le gel
        if (core != null && !core.IsSuspended) input = await HasTypedText(core);
        bool nurLive = IsNurLivePage(url) || url.StartsWith(MultiUrl, StringComparison.OrdinalIgnoreCase);
        return new Rangement.TabInfo(url, t == Cur || SplitShows(t), t.Pinned, t.Private, t.Audio, nurLive, input,
            tidySeen.TryGetValue(t, out var seen) ? seen : clock);
    }

    /// Retire un onglet de fond de la barre sans changer l'onglet affiché ni prendre le focus (ce n'est pas une fermeture :
    /// il ne va pas dans « Rouvrir l'onglet fermé »).
    bool TidyRemove(BrowserTab t, int rang = -1)
    {
        int i = tabs.IndexOf(t);
        if (i < 0 || i == sel) return false;
        var shown = Cur;
        StopSuspend(t);
        StopDiscard(t);
        DropPermAsks(t);
        strip.AnimateClose(i, rang); // Zaki L2 · C6 : repli en cascade (35 ms d'écart, 6 animés au plus)
        tabs.RemoveAt(i);
        tidySeen.Remove(t);
        content.Controls.Remove(t.View);
        try { t.View.Dispose(); } catch { } // libère réellement les processus de la page
        t.Icon?.Dispose();
        sel = tabs.IndexOf(shown);
        strip.Selected = sel;
        strip.Invalidate();
        return true;
    }

    /// Rouvre des onglets rangés : un seul s'affiche ; plusieurs reviennent « à charger » (comme au démarrage), le premier affiché.
    void TidyReopen(List<string> urls)
    {
        urls = urls.Where(Rangement.IsWeb).Distinct().ToList();
        if (urls.Count == 0 || env == null) return;
        tidyItems = tidyItems.Where(x => !urls.Contains(x.Url)).ToList();
        RangementSave();
        if (urls.Count == 1) { int n0 = tabs.Count; _ = NewTab(urls[0]); if (tabs.Count == n0 + 1 && sel >= 0) strip.Retrouve(tabs[sel]); RangementRefreshPages(); return; } // Zaki L2 · C4
        int first = tabs.Count;
        var now = DateTime.Now;
        foreach (var u in urls)
        {
            var t = CreateTab(false, priv: false);
            t.Lazy = true; t.PendingUrl = u; t.LastUrl = u;
            t.Title = SiteList.Host(u) ?? u;
            t.Icon = CachedIcon(u);
            tabs.Add(t);
            tidySeen[t] = now; // rouvert maintenant : il ne sera pas rangé au prochain tri
            strip.AnimateOpen(t);
            if (tabs.Count - first <= TabStrip.CascadeMax) strip.Retrouve(t, (tabs.Count - first - 1) * TabStrip.CascadeEcartMs); // Zaki L2 · C4 en série
        }
        SelectTab(first);
        SaveSessionSoon();
        RangementRefreshPages();
    }

    /// Titres des onglets rouverts : ceux gardés dans la liste (appelé avant de les retirer).
    void TidyReopenWithTitles(List<Rangement.Item> items)
    {
        var titles = items.ToDictionary(x => x.Url, x => x.Title);
        int before = tabs.Count;
        TidyReopen(items.Select(x => x.Url).ToList());
        if (items.Count > 1)
            foreach (var t in tabs.Skip(before))
                if (t.PendingUrl != null && titles.TryGetValue(t.PendingUrl, out var ti) && !string.IsNullOrWhiteSpace(ti)) t.Title = ti;
        strip.Invalidate();
    }

    void RangementClear()
    {
        tidyItems.Clear();
        tidySeenSaved.Clear();
        RangementSave();
        RangementRefreshPages();
    }

    /// « Ranger maintenant » (Réglages, palette F2 « ranger » / « tidy »).
    async void RangementNow()
    {
        int n = await RangementTick(now: true);
        if (n == 0) ToolMessage("Rien à ranger", "Les onglets épinglés, privés, qui jouent du son, avec un texte en cours, Nur Live et l’onglet affiché restent toujours ouverts.");
    }

    object TidyData() => new
    {
        type = "tidyData",
        hours = tidyHours,
        choices = Rangement.Choices.Select(h => new { h, label = Rangement.Label(h) }).ToArray(),
        items = tidyItems.Select(i => new { url = i.Url, title = i.Title, at = i.At }).ToArray(),
    };

    void RangementRefreshPages()
    {
        var json = JsonSerializer.Serialize(TidyData());
        foreach (var t in tabs)
        {
            var c = t.View?.CoreWebView2;
            if (c == null) continue;
            try { if (IsSettings(c.Source)) c.PostWebMessageAsJson(json); } catch { }
        }
    }

    /// Messages de la page Réglages pour le rangement (type « tidy »). Vrai si traité ici.
    bool HandleRangementMessage(CoreWebView2 core, BrowserTab t, string type, JsonElement root)
    {
        if (type != "tidy") return false;
        string src;
        try { src = core.Source; } catch { return true; }
        if (!IsSettings(src)) return true;
        string Str(string n) => root.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        switch (Str("op"))
        {
            case "hours":
                tidyHours = Rangement.CleanHours(root.TryGetProperty("hours", out var h) && h.TryGetInt32(out var hv) ? hv : Rangement.DefaultHours);
                tidyOffered = true; // un délai choisi à la main vaut réponse : plus de proposition
                RangementSave();
                break;
            case "now": RangementNow(); return true;
            case "open":
            {
                var it = tidyItems.FirstOrDefault(x => x.Url == Str("url"));
                if (it != null) TidyReopenWithTitles(new List<Rangement.Item> { it });
                return true;
            }
            case "openAll": TidyReopenWithTitles(tidyItems.ToList()); return true;
            case "forget": tidyItems = tidyItems.Where(x => x.Url != Str("url")).ToList(); RangementSave(); break;
            case "clear": tidyItems.Clear(); RangementSave(); break;
        }
        try { core.PostWebMessageAsJson(JsonSerializer.Serialize(TidyData())); } catch { }
        return true;
    }

    // ================== Test hors écran : « nom=ranger » ==================

    async Task RangerTest(string name)
    {
        var r = new List<string>();
        void C(string what, bool ok, string d = "") => r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : ""));
        async Task Wait(Func<bool> cond, int ms = 10000) { for (int i = 0; i < ms / 100 && !cond(); i++) await Task.Delay(100); }
        string Src(BrowserTab x) { try { return x.View?.CoreWebView2?.Source ?? x.PendingUrl ?? ""; } catch { return ""; } }
        async Task<BrowserTab> Open(string url, bool priv = false)
        {
            await NewTab(url, priv: priv);
            var x = Cur;
            await Wait(() => !x.Loading && Src(x).StartsWith(url.Split('#')[0]));
            return x;
        }
        try
        {
            C("DA K2 · par défaut : rangement automatique désactivé (« jamais »), pas encore proposé", tidyHours == 0 && TidyDelay == TimeSpan.Zero && !tidyOffered, tidyHours + " h");
            tidyItems.Clear();
            var plainA = await Open("https://example.com/");
            var plainB = await Open("https://example.org/");
            var pinned = await Open("https://www.iana.org/help/example-domains");
            TogglePin(pinned);
            var priv = await Open("https://example.com/?prive", priv: true);
            var typed = await Open("https://example.net/");
            await typed.View.CoreWebView2.ExecuteScriptAsync("(()=>{const i=document.createElement('textarea');document.body.append(i);i.value='brouillon de message';})()");
            var sound = await Open("https://example.edu/");
            sound.Audio = true; // son simulé : aucun vrai son pendant les tests
            var shown = await Open("https://www.iana.org/domains/reserved");
            C("6 onglets ouverts + l'onglet affiché", new[] { plainA, plainB, pinned, priv, typed, sound, shown }.All(tabs.Contains), tabs.Count + " onglets");

            // tri réglé à 2 s : un tri juste après l'ouverture ne range rien
            tidyDelaySec = 2;
            foreach (var x in tabs) tidySeen[x] = DateTime.Now; // tout vient d'être regardé
            int n0 = await RangementTick();
            C("onglets regardés à l'instant : rien n'est rangé", n0 == 0, n0.ToString());
            await Task.Delay(2600);
            lastToolMessage = null;
            int nDef = await RangementTick();
            C("DA K2 · défaut : rien n'est rangé, même après le délai", nDef == 0 && tabs.Contains(plainA) && tabs.Contains(plainB), nDef.ToString());
            C("DA K2 · 2 onglets oubliés (moins de 15) : pas de proposition", lastToolMessage != Rangement.OfferTitle && !tidyOffered, lastToolMessage ?? "rien");

            // 15 onglets oubliés de plus : onglets « à charger » (jamais chargés, rien ne sort sur le réseau)
            var oublies = new List<BrowserTab>();
            for (int i = 0; i < 15; i++)
            {
                var o = CreateTab(false, priv: false);
                o.Lazy = true; o.PendingUrl = o.LastUrl = $"https://oubli.example/onglet-{i + 1}"; o.Title = $"Onglet oublié {i + 1}";
                tabs.Add(o); strip.AnimateOpen(o);
                tidySeen[o] = DateTime.Now.AddSeconds(-5);
                oublies.Add(o);
            }
            await Task.Delay(300);
            int nOffer = await RangementTick();
            C("DA K2 · 17 onglets oubliés : rien n'est rangé, une bulle le propose", nOffer == 0 && lastToolMessage == Rangement.OfferTitle && toolToast is { Visible: true } && tidyOfferCount == 17,
                $"{nOffer} rangé(s) · « {lastToolMessage} » · {tidyOfferCount} annoncés");
            C("… texte et boutons « Activer (24 h) » / « Non merci »", toolToast != null && toolToast.Body == Rangement.OfferText(17) && toolToast.ButtonText == Rangement.OfferYes && toolToast.Button2Text == Rangement.OfferNo,
                toolToast?.Body ?? "");
            C("… les deux boutons sont posés côte à côte dans la bulle", toolToast != null && toolToast.ButtonBounds.Width > 0 && toolToast.Button2Bounds.Width > 0
                && toolToast.Button2Bounds.Left >= toolToast.ButtonBounds.Right && toolToast.Button2Bounds.Right <= toolToast.Width, $"{toolToast?.ButtonBounds} · {toolToast?.Button2Bounds}");
            C("… notée « proposée » dans rangement.json dès l'affichage", tidyOffered && File.ReadAllText(TidyPath).Contains("\"offered\":true"));
            await ShotAsync(name + "_proposition");
            try
            {
                // la bulle est une petite fenêtre à part : on la pose sur la capture, à sa place
                var file = Path.Combine(ShotsDir, name + "_proposition.png");
                System.Drawing.Bitmap shot; using (var img = System.Drawing.Image.FromFile(file)) shot = new System.Drawing.Bitmap(img);
                using (shot)
                {
                    using var tb = new System.Drawing.Bitmap(toolToast.Width, toolToast.Height);
                    toolToast.DrawToBitmap(tb, new System.Drawing.Rectangle(System.Drawing.Point.Empty, toolToast.Size));
                    using (var g = System.Drawing.Graphics.FromImage(shot)) g.DrawImage(tb, new System.Drawing.Point(toolToast.Left - Left, toolToast.Top - Top));
                    shot.Save(file, System.Drawing.Imaging.ImageFormat.Png);
                    using var seule = new System.Drawing.Bitmap(tb); seule.Save(Path.Combine(ShotsDir, name + "_proposition_bulle.png"), System.Drawing.Imaging.ImageFormat.Png);
                }
            }
            catch (Exception ex) { C("capture de la bulle", false, ex.Message); }
            lastToolMessage = null;
            int nAgain = await RangementTick();
            C("… elle ne revient pas au tri suivant", nAgain == 0 && lastToolMessage == null, lastToolMessage ?? "rien");

            // « Activer (24 h) » : délai 24 h (2 s pendant le test), les onglets oubliés partent tout de suite
            toolToast.Press();
            await Wait(() => !tabs.Contains(plainA) && oublies.All(o => !tabs.Contains(o)), 8000);
            C("DA K2 · « Activer (24 h) » : délai réglé sur 24 h et les 17 onglets oubliés rangés", tidyHours == 24 && tidyOffered && !tabs.Contains(plainA) && !tabs.Contains(plainB) && oublies.All(o => !tabs.Contains(o)),
                $"{tidyHours} h · {tidyItems.Count} rangés");
            C("… petite notification « 17 onglets rangés · Rouvrir »", tidyLastNotice == "17 onglets rangés", tidyLastNotice ?? "rien");
            tidyItems.RemoveAll(i => i.Url.StartsWith("https://oubli.example/")); // la suite du test porte sur les 2 pages d'exemple
            RangementSave();
            C("… les deux pages ordinaires sont parties", !tabs.Contains(plainA) && !tabs.Contains(plainB));
            C("… épinglé, privé, texte tapé, son et onglet affiché restent", tabs.Contains(pinned) && tabs.Contains(priv) && tabs.Contains(typed) && tabs.Contains(sound) && tabs.Contains(shown));
            C("… l'onglet affiché n'a pas changé", Cur == shown, Src(Cur));
            C("… liste « Rangés » : les 2 adresses", tidyItems.Count == 2 && tidyItems.Any(i => i.Url.Contains("example.com")) && tidyItems.Any(i => i.Url.Contains("example.org")),
                string.Join(", ", tidyItems.Select(i => i.Url)));
            C("… fichier rangement.json écrit dans le dossier des données", File.Exists(TidyPath) && File.ReadAllText(TidyPath).Contains("example.org"), TidyPath);

            // réglage « jamais » : plus rien n'est rangé, même vieux
            tidyHours = 0;
            sound.Audio = false;
            await Task.Delay(2200);
            int nNever = await RangementTick();
            C("réglage « jamais » : rien n'est rangé", nNever == 0, nNever.ToString());
            sound.Audio = true;
            tidyHours = 24;

            // la page Historique montre la liste
            OpenSettings("historique");
            await Wait(() => Cur != null && IsSettings(Src(Cur)) && !Cur.Loading);
            var set = Cur;
            await Task.Delay(1500);
            var list = await set.View.CoreWebView2.ExecuteScriptAsync("(()=>{const l=document.getElementById('tidyList');return l?l.innerText.replace(/\\s+/g,' '):'absent'})()");
            C("Historique (Ctrl+H) : « Rangés aujourd'hui » liste les 2 onglets", list.Contains("Rangés aujourd") && list.Contains("example.com") && list.Contains("example.org"), list);
            var sel2 = await set.View.CoreWebView2.ExecuteScriptAsync("(()=>{const s=document.querySelector('[data-tidy-hours]');return s?s.value:'absent'})()");
            C("Réglages › Onglets : délai « après 24 h »", sel2 == "\"24\"", sel2);
            await set.View.CoreWebView2.ExecuteScriptAsync("document.getElementById('tidy').scrollIntoView()");
            await Task.Delay(400);
            await ShotAsync(name + "_historique");

            // un clic rouvre un onglet
            int before = tabs.Count;
            await set.View.CoreWebView2.ExecuteScriptAsync("(()=>{const b=[...document.querySelectorAll('#tidyList [data-tidy-url]')].find(x=>x.dataset.tidyUrl.includes('example.com'));b&&b.click();})()");
            await Wait(() => tabs.Count > before && Src(Cur).Contains("example.com"));
            C("un clic sur un onglet rangé le rouvre", tabs.Count == before + 1 && Src(Cur).Contains("example.com"), Src(Cur));
            C("… et il sort de la liste", tidyItems.Count == 1 && tidyItems[0].Url.Contains("example.org"), string.Join(", ", tidyItems.Select(i => i.Url)));
            var reopened = Cur;
            await Task.Delay(2600);
            tidySeen[shown] = DateTime.Now; // (l'onglet de départ, lui, serait rangé à juste titre : on le garde pour la suite du test)
            SelectTab(tabs.IndexOf(set)); // on quitte l'onglet rouvert : il vient d'être regardé
            int nAfter = await RangementTick();
            C("un onglet rouvert n'est pas rangé de nouveau aussitôt", tabs.Contains(reopened) && nAfter == 0, nAfter.ToString());

            // redémarrage simulé : la liste est relue depuis le fichier
            tidyItems = new();
            RangementLoad();
            C("redémarrage simulé : la liste revient depuis rangement.json", tidyItems.Count == 1 && tidyItems[0].Url.Contains("example.org") && tidyItems[0].Title.Length > 0,
                string.Join(", ", tidyItems.Select(i => i.Url + " « " + i.Title + " »")));
            C("… avec le délai choisi, et la proposition ne reviendra pas", tidyHours == 24 && tidyOffered, $"{tidyHours} h · proposée {tidyOffered}");
            RangementRefreshPages();
            await Task.Delay(700); // la page reçoit la liste relue

            // « Tout rouvrir »
            before = tabs.Count;
            await set.View.CoreWebView2.ExecuteScriptAsync("document.getElementById('tidyAll').click()");
            await Wait(() => tabs.Count > before && tabs.Any(x => (x.PendingUrl ?? Src(x)).Contains("example.org")));
            C("« Tout rouvrir » : l'onglet revient", tabs.Count == before + 1 && tabs.Any(x => (x.PendingUrl ?? Src(x)).Contains("example.org")), tabs.Count.ToString());
            C("… la liste est vide", tidyItems.Count == 0);
            await Task.Delay(700);
            var empty = await set.View.CoreWebView2.ExecuteScriptAsync("document.getElementById('tidyList').innerText");
            C("… et la page le dit en français", empty.Contains("Aucun onglet rangé"), empty);

            // « Ranger maintenant » (palette F2 « ranger » / « tidy ») : tous les onglets de fond qui peuvent l'être
            tidyDelaySec = 0;
            tidyHours = 0; // DA K2 : « Ranger maintenant » marche aussi quand le rangement automatique est désactivé
            C("palette : « ranger » et « tidy » trouvent l'action", Palette.Find("ranger").Any(c => c.Id == "tidy") && Palette.Find("tidy").Any(c => c.Id == "tidy"));
            SelectTab(tabs.IndexOf(shown));
            RunCommand("tidy");
            await Wait(() => tidyItems.Count >= 2, 8000);
            C("« Ranger maintenant » (rangement automatique désactivé) : les 2 onglets ordinaires de fond sont rangés", tidyItems.Count == 2, string.Join(", ", tidyItems.Select(i => i.Url)));
            C("… les onglets protégés ne bougent toujours pas", tabs.Contains(pinned) && tabs.Contains(priv) && tabs.Contains(typed) && tabs.Contains(sound) && tabs.Contains(shown) && tabs.Contains(set));
            sound.Audio = false;
        }
        catch (Exception ex) { C("le test a planté", false, ex.ToString()); }
        File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r);
    }
}
