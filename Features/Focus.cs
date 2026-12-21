// Bulle Focus (refonte v5) : une session de concentration DANS le navigateur.
// - Lancée depuis l'accueil (25 / 50 / 90 min), la palette F2 (« focus »), le menu ☰, ou toute seule quand le Focus de
//   Sanctuary est verrouillé sur ce PC (GET 127.0.0.1:3847/api/sanctuary/focus/status, relu toutes les 20 s).
// - Pendant la bulle, une NOUVELLE navigation vers un site « fuite » (Features/Focus.Logique.cs) montre d'abord la page
//   d'intention focus.html : revenir, ou « 5 min, pas plus » pour ce site. Jamais Nur Live ni une page déjà ouverte.
// - Une pastille dans la barre d'outils montre le temps restant ; clic = menu (Arrêter, +5 min, sites).
// Rien n'est envoyé à Sanctuary : LiteBrowser lit seulement son état.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using LiteCore;

partial class BrowserForm
{
    DateTime focusUntil = DateTime.MinValue, focusStartedAt = DateTime.MinValue;
    /// Onglets qui ont pris un passe « 5 min » : à la fin du passe, s'ils sont encore sur le site, la porte revient
    /// (YouTube, Twitch… changent de page sans recharger : sans ça le passe durerait toute la soirée).
    readonly Dictionary<BrowserTab, string> focusPassTabs = new();
    /// Fin donnée par Sanctuary pour la bulle en cours, et celle d'une bulle Sanctuary arrêtée ici (pas relancée, même après redémarrage).
    long focusHubEnds, focusHubIgnoredSaved;
    int focusMinutes = 25;
    string focusSource = "local"; // local | sanctuary
    List<string> focusSites = Bulle.DefaultSites.ToList();
    readonly Dictionary<string, DateTime> focusPasses = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> focusPassUsed = new(StringComparer.OrdinalIgnoreCase);
    PillButton focusChip;
    System.Windows.Forms.Timer focusTimer;
    HttpClient focusHttp;
    DateTime focusHubLast;
    bool focusHubBusy;

    const string FocusUrl = "https://litebrowser.home/focus.html";
    bool FocusOn => focusUntil > DateTime.Now;
    static bool IsFocusPage(string url) => url != null && url.StartsWith(FocusUrl, StringComparison.OrdinalIgnoreCase);

    /// Adresse de l'état Focus de Sanctuary. LITEBROWSER_FOCUS_HUB la remplace pour les tests ; en mode test sans elle : rien.
    static string FocusHubUrl =>
        Environment.GetEnvironmentVariable("LITEBROWSER_FOCUS_HUB") is string u && u.Length > 0 ? u
        : SmokeReport != null || ShotsDir != null ? null : "http://127.0.0.1:3847/api/sanctuary/focus/status";

    void FocusInit()
    {
        focusChip = new PillButton("", Polices.Mono(9f)) { Subtle = true, Visible = false, Theme = theme, BackColor = theme.Bar };
        focusChip.Click += (_, _) => ShowFocusMenu();
        toolbar.Controls.Add(focusChip);
        tip.SetToolTip(focusChip, "Bulle Focus : les sites qui font fuir passent d'abord par une porte");
        focusTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        focusTimer.Tick += (_, _) => FocusTick();
        focusTimer.Start();
        FormClosed += (_, _) => { try { focusTimer.Stop(); focusHttp?.Dispose(); } catch { } };
        UpdateFocusChip();
    }

    void FocusLoadSettings()
    {
        focusSites = Bulle.ParseSites(settings.TryGetValue("focus.sites", out var fs) ? fs : "");
        if (settings.TryGetValue("focus.minutes", out var fm) && int.TryParse(fm, out var m)) focusMinutes = Bulle.CleanMinutes(m);
        // une bulle en cours survit à un redémarrage de LiteBrowser (mise à jour, plantage)
        if (settings.TryGetValue("focus.until", out var fu) && long.TryParse(fu, out var ms) && ms > 0)
        {
            var until = DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime;
            if (until > DateTime.Now)
            {
                focusUntil = until; focusSource = settings.TryGetValue("focus.source", out var src) && src == "sanctuary" ? "sanctuary" : "local";
                focusStartedAt = settings.TryGetValue("focus.started", out var st) && long.TryParse(st, out var stm) && stm > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(stm).LocalDateTime : DateTime.Now;
                if (focusSource == "sanctuary") focusHubEnds = ms;
            }
        }
        if (settings.TryGetValue("focus.hubIgnored", out var hi) && long.TryParse(hi, out var him)) focusHubIgnoredSaved = him;
    }

    void FocusSave()
    {
        settings["focus.sites"] = string.Join(",", focusSites);
        settings["focus.minutes"] = focusMinutes.ToString();
        settings["focus.until"] = FocusOn ? new DateTimeOffset(focusUntil).ToUnixTimeMilliseconds().ToString() : "0";
        settings["focus.source"] = focusSource;
        settings["focus.started"] = FocusOn ? new DateTimeOffset(focusStartedAt).ToUnixTimeMilliseconds().ToString() : "0";
        settings["focus.hubIgnored"] = focusHubIgnoredSaved.ToString();
        SaveSettings();
    }

    void StartFocus(int minutes, string source = "local", DateTime? until = null)
    {
        minutes = Bulle.CleanMinutes(minutes);
        focusMinutes = source == "local" ? minutes : focusMinutes;
        focusUntil = until ?? DateTime.Now.AddMinutes(minutes);
        focusStartedAt = DateTime.Now;
        focusStoppedNote = false;
        focusSource = source;
        focusHubEnds = source == "sanctuary" && until != null ? new DateTimeOffset(until.Value).ToUnixTimeMilliseconds() : 0;
        focusPasses.Clear(); focusPassUsed.Clear(); focusPassTabs.Clear();
        FocusSave();
        UpdateFocusChip();
        RefreshHomeTabs();
        var left = (int)Math.Ceiling((focusUntil - DateTime.Now).TotalMinutes);
        ToolMessage("Bulle Focus lancée", (source == "sanctuary" ? "Depuis Sanctuary. " : "") +
            $"{left} min. YouTube, Twitch, TikTok… passent d'abord par une porte. Nur Live et les pages déjà ouvertes ne bougent pas.");
    }

    void StopFocus(bool finished = false)
    {
        if (focusSource == "sanctuary" && !finished && focusHubEnds > 0)
            focusHubIgnoredSaved = focusHubEnds; // arrêtée ici : pas relancée par le prochain relevé ni au redémarrage
        bool was = FocusOn || finished;
        focusUntil = DateTime.MinValue;
        focusPasses.Clear(); focusPassUsed.Clear(); focusPassTabs.Clear();
        FocusSave();
        UpdateFocusChip();
        RefreshHomeTabs();
        RefreshFocusPages(stopped: !finished);
        if (was) ToolMessage(finished ? "Bulle Focus terminée" : "Bulle Focus arrêtée",
            finished ? "Bravo, tu as tenu jusqu'au bout. Les sites s'ouvrent de nouveau normalement." : "Les sites s'ouvrent de nouveau normalement.");
    }

    void FocusTick()
    {
        if (IsDisposed) return;
        if (focusUntil != DateTime.MinValue && !FocusOn) { focusUntil = DateTime.MinValue; StopFocus(finished: true); }
        // fin d'un passe « 5 min » sur la page affichée : la porte revient au prochain clic, on prévient une seule fois
        foreach (var kv in focusPasses.Where(kv => kv.Value <= DateTime.Now).ToList())
        {
            focusPasses.Remove(kv.Key);
            if (!FocusOn) continue;
            // les onglets ouverts avec ce passe et encore sur le site retrouvent la porte (c'était « 5 min, pas plus »)
            int back = 0;
            foreach (var (tab, site) in focusPassTabs.Where(x => x.Value == kv.Key).ToList())
            {
                focusPassTabs.Remove(tab);
                var c = tab.View?.CoreWebView2;
                string src = null;
                try { src = c?.Source; } catch { }
                if (c == null || Bulle.MatchHost(src, new[] { site }) == null) continue;
                try { c.Navigate(Bulle.GateUrl("https://" + HomeHost, src)); back++; } catch { }
            }
            if (back > 0) ToolMessage("Tes 5 min sont finies", $"{kv.Key} repasse par la porte. Tu reprends ce que tu faisais ?");
        }
        if (DateTime.Now.Second % 15 == 0 || (FocusOn && (focusUntil - DateTime.Now).TotalSeconds < 70)) UpdateFocusChip();
        if ((DateTime.Now - focusHubLast).TotalSeconds >= 20) _ = FocusHubPoll();
    }

    /// Relit l'état Focus de Sanctuary : un verrou en cours lance la bulle ici, sa fin l'arrête (si elle venait de Sanctuary).
    async Task FocusHubPoll()
    {
        var url = FocusHubUrl;
        focusHubLast = DateTime.Now;
        if (url == null || focusHubBusy) return;
        focusHubBusy = true;
        try
        {
            string json;
            if (url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                focusHttp ??= new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
                json = await focusHttp.GetStringAsync(url);
            }
            else json = System.IO.File.Exists(url) ? await System.IO.File.ReadAllTextAsync(url) : ""; // test : faux état lu dans un fichier
            var now = DateTimeOffset.Now.ToUnixTimeMilliseconds();
            var (on, ends) = Bulle.ParseHub(json, now);
            if (IsDisposed) return;
            if (on && Math.Abs(ends - focusHubIgnoredSaved) > 5000)
            {
                var until = DateTimeOffset.FromUnixTimeMilliseconds(ends).LocalDateTime;
                if (!FocusOn) StartFocus((int)Math.Ceiling((until - DateTime.Now).TotalMinutes), "sanctuary", until);
                // Sanctuary a changé SA fin (prolongée là-bas) : on suit ; une fin locale plus tardive (+10 min ici) est gardée
                else if (focusSource == "sanctuary" && Math.Abs(ends - focusHubEnds) > 5000)
                {
                    focusHubEnds = ends;
                    if (until > focusUntil) { focusUntil = until; FocusSave(); UpdateFocusChip(); RefreshHomeTabs(); }
                }
            }
            else if (!on && FocusOn && focusSource == "sanctuary") StopFocus();
        }
        catch { /* Sanctuary fermé : rien ne change */ }
        finally { focusHubBusy = false; }
    }

    void UpdateFocusChip()
    {
        if (focusChip == null) return;
        bool want = FocusOn;
        focusChip.Text = want ? "Focus · " + Bulle.Left(focusUntil, DateTime.Now).Replace("encore ", "") : "";
        focusChip.Subtle = !want || (focusUntil - DateTime.Now).TotalMinutes >= 1;
        focusChip.Tag = want ? "on" : "off";
        focusChip.Theme = theme; focusChip.BackColor = theme.Bar;
        focusChip.Invalidate();
        LayoutToolbar();
    }

    void ShowFocusMenu()
    {
        if (MenuReclick(focusChip)) return;
        var m = NewMenu(out _, out _);
        m.Tag = focusChip;
        if (FocusOn)
        {
            m.Items.Add(new ToolStripMenuItem($"Bulle Focus · {Bulle.Left(focusUntil, DateTime.Now)} (fin à {focusUntil:HH\\:mm})") { Enabled = false });
            m.Items.Add(new ToolStripSeparator());
            if (focusSource != "sanctuary") // une bulle de Sanctuary se règle dans Sanctuary
                m.Items.Add(MI("Ajouter 10 min", () => { focusUntil = focusUntil.AddMinutes(10); FocusSave(); UpdateFocusChip(); RefreshHomeTabs(); RefreshFocusPages(); }));
            m.Items.Add(MI("Arrêter la Bulle Focus", () => StopFocus()));
        }
        else
            foreach (var d in Bulle.Durations) m.Items.Add(MI($"Lancer une Bulle Focus · {d} min", () => StartFocus(d)));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(MI("Sites qui passent par la porte…", EditFocusSites));
        m.Show(focusChip, new Point(focusChip.Width, focusChip.Height + S(6)), ToolStripDropDownDirection.BelowLeft);
    }

    void EditFocusSites()
    {
        var s = Prompt.Show(this, "Bulle Focus", "Sites qui passent par la porte (séparés par des virgules) :", theme, "Enregistrer", string.Join(", ", focusSites));
        if (s == null) return;
        focusSites = Bulle.ParseSites(s);
        FocusSave();
        ToolMessage("Bulle Focus", $"{focusSites.Count} sites passent par la porte pendant une bulle.");
    }

    /// Appelé au début de chaque navigation d'un onglet : vrai si elle est remplacée par la porte.
    bool FocusGate(BrowserTab t, CoreWebView2 core, CoreWebView2NavigationStartingEventArgs e)
    {
        if (!FocusOn || e.IsRedirected && IsFocusPage(core.Source)) return false;
        // Précédent / Suivant / Actualiser (et réveil d'un onglet libéré) : une page déjà ouverte ne passe jamais par la porte
        try { if (e.NavigationKind != CoreWebView2NavigationKind.NewDocument) return false; } catch { }
        var url = e.Uri;
        if (!Bulle.ShouldGate(url, true, focusSites, focusPasses, DateTime.Now, IsLocalPage(url))) return false;
        e.Cancel = true;
        var gate = Bulle.GateUrl("https://" + HomeHost, url);
        Trace($"Bulle Focus : porte devant {url}");
        // onglet de la barre OU sorti dans sa propre fenêtre (il n'est plus dans « tabs »)
        BeginInvoke(new Action(() => { try { if (tabs.Contains(t) || detached.Any(w => w.Tab == t)) core.Navigate(gate); } catch { } }));
        return true;
    }

    /// Données de la porte (thème, fin de bulle, site visé).
    void SendFocusData(CoreWebView2 core)
    {
        var target = Bulle.TargetFromGate(core.Source);
        var site = Bulle.MatchHost(target, focusSites) ?? SiteList.Host(target) ?? "";
        var json = JsonSerializer.Serialize(new
        {
            type = "focusGate",
            theme = themeName,
            endsAt = FocusOn ? new DateTimeOffset(focusUntil).ToUnixTimeMilliseconds() : 0,
            startedAt = FocusOn ? new DateTimeOffset(focusStartedAt).ToUnixTimeMilliseconds() : 0,
            minutes = focusMinutes,
            source = focusSource,
            site,
            passUsed = focusPassUsed.Contains(site),
            stopped = focusStoppedNote,
        });
        try { core.PostWebMessageAsJson(json); } catch { }
    }

    bool focusStoppedNote;
    void RefreshFocusPages(bool stopped = false)
    {
        focusStoppedNote = stopped;
        foreach (var t in tabs)
        {
            var c = t.View.CoreWebView2;
            if (c != null && IsFocusPage(c.Source)) SendFocusData(c);
        }
    }

    /// Messages venus de l'accueil ou de la porte. Vrai si le message était pour la Bulle Focus.
    bool HandleFocusMessage(CoreWebView2 core, BrowserTab t, string type, JsonElement root)
    {
        bool fromHome = IsHome(core.Source), fromGate = IsFocusPage(core.Source);
        if (!fromHome && !fromGate) return false;
        string Url() => root.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
        switch (type)
        {
            case "focusStart":
                if (!fromHome) return true;
                StartFocus(root.TryGetProperty("minutes", out var mn) && mn.TryGetInt32(out var mi) ? mi : focusMinutes);
                return true;
            case "focusStop":
            {
                var target = fromGate ? Bulle.TargetFromGate(core.Source) : null;
                StopFocus();
                if (target != null) core.Navigate(target);
                return true;
            }
            case "focusBack":
                if (!fromGate) return true;
                FocusBack(t, core);
                return true;
            case "focusPass":
            {
                if (!fromGate) return true;
                var target = Bulle.TargetFromGate(core.Source);
                var site = Bulle.MatchHost(target, focusSites);
                if (target == null || site == null) return true;
                if (focusPassUsed.Contains(site)) { SendFocusData(core); return true; } // un seul passe par site et par bulle
                focusPasses[site] = DateTime.Now.AddMinutes(Bulle.PassMinutes);
                focusPassUsed.Add(site);
                focusPassTabs[t] = site;
                Trace($"Bulle Focus : 5 min accordées à {site}");
                core.Navigate(target);
                return true;
            }
            case "focusGo":
            {
                // bulle finie pendant que la porte était affichée : le site s'ouvre
                var target = Bulle.TargetFromGate(core.Source);
                if (fromGate && target != null && !FocusOn) core.Navigate(target);
                return true;
            }
        }
        return false;
    }

    /// « Revenir à ce que je faisais » : la page d'avant si l'onglet en a une, sinon l'accueil.
    void FocusBack(BrowserTab t, CoreWebView2 core)
    {
        try
        {
            if (core.CanGoBack) core.GoBack();
            else core.Navigate(HomeUrl);
        }
        catch { }
    }

    void FocusBackFromCurrent()
    {
        var c = Cur?.View?.CoreWebView2;
        if (c == null) return;
        try { if (c.CanGoBack) c.GoBack(); else c.Navigate(HomeUrl); } catch { }
    }

    object FocusHomeData() => new
    {
        on = FocusOn,
        endsAt = FocusOn ? new DateTimeOffset(focusUntil).ToUnixTimeMilliseconds() : 0,
        minutes = focusMinutes,
        source = focusSource,
        sites = focusSites.Take(4).Select(s => s switch { "youtube.com" => "YouTube", "twitch.tv" => "Twitch", "tiktok.com" => "TikTok", "instagram.com" => "Instagram", "reddit.com" => "Reddit", "x.com" => "X", "kick.com" => "Kick", "facebook.com" => "Facebook", _ => s }).ToArray(),
    };

    // ================== Test hors écran : « nom=focus » ==================

    async Task FocusTest(string name)
    {
        var r = new List<string>();
        void C(string what, bool ok, string d = "") => r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : ""));
        async Task Wait(Func<bool> cond, int ms = 8000) { for (int i = 0; i < ms / 100 && !cond(); i++) await Task.Delay(100); }
        try
        {
            await NewTab("https://example.com/");
            await Wait(() => !Cur.Loading);
            var tab = Cur; var core = tab.View.CoreWebView2;
            C("sans bulle : pas de pastille Focus", !focusChip.Visible);

            StartFocus(25); await Task.Delay(300);
            C("bulle lancée : pastille « Focus · 25 min » visible", focusChip.Visible && focusChip.Text.Contains("25 min"), focusChip.Text);
            core.Navigate("https://www.youtube.com/watch?v=dQw4w9WgXcQ");
            await Wait(() => IsFocusPage(core.Source));
            await Task.Delay(1500);
            C("YouTube pendant la bulle : la porte s'affiche à la place", IsFocusPage(core.Source), core.Source);
            C("… l'adresse visée est gardée", Bulle.TargetFromGate(core.Source)?.Contains("youtube.com/watch") == true);
            var shown = await core.ExecuteScriptAsync("document.getElementById('site').textContent");
            C("… la porte nomme le site", shown.Contains("youtube.com"), shown);
            await ShotAsync(name + "_porte");

            await core.ExecuteScriptAsync("document.getElementById('back').click()");
            await Wait(() => core.Source.Contains("example.com"));
            C("« Revenir à ce que je faisais » : retour à la page d'avant", core.Source.Contains("example.com"), core.Source);

            core.Navigate("https://m.youtube.com/");
            await Wait(() => IsFocusPage(core.Source)); await Task.Delay(800);
            await core.ExecuteScriptAsync("document.getElementById('pass').click()");
            await Wait(() => core.Source.Contains("youtube.com") && !IsFocusPage(core.Source), 12000);
            C("« 5 min, pas plus » : le site s'ouvre (sous-domaine compris)", core.Source.Contains("youtube.com") && !IsFocusPage(core.Source), core.Source);
            C("… un passe de 5 min est noté pour youtube.com", focusPasses.TryGetValue("youtube.com", out var until) && (until - DateTime.Now).TotalMinutes is > 4 and <= 5);

            // 2e « 5 min » sur le même site : refusé (bouton caché), la porte reste
            core.Navigate("https://www.youtube.com/feed/trending");
            await Wait(() => !core.Source.Contains("feed/trending") || !Cur.Loading); await Task.Delay(1500);
            C("passe en cours : YouTube s'ouvre sans porte", core.Source.Contains("youtube.com") && !IsFocusPage(core.Source), core.Source);
            // fin du passe (simulée) : l'onglet encore sur YouTube repasse par la porte, même sans nouvelle navigation
            focusPasses["youtube.com"] = DateTime.Now.AddSeconds(-1);
            FocusTick();
            await Wait(() => IsFocusPage(core.Source)); await Task.Delay(1200);
            C("fin des 5 min : l'onglet resté sur YouTube retrouve la porte", IsFocusPage(core.Source), core.Source);
            var passHidden = await core.ExecuteScriptAsync("document.getElementById('pass').hidden");
            C("… et un 2e « 5 min » n'est plus proposé pour YouTube", passHidden == "true", passHidden);
            await core.ExecuteScriptAsync("document.getElementById('pass').click()"); await Task.Delay(800);
            C("… même en forçant le clic, on reste sur la porte", IsFocusPage(core.Source), core.Source);

            await NewTab("https://en.wikipedia.org/wiki/Focus");
            await Wait(() => (Cur.View.CoreWebView2?.Source ?? "").Contains("wikipedia.org"), 12000);
            C("un site hors liste s'ouvre normalement", Cur.View.CoreWebView2.Source.Contains("wikipedia.org"), Cur.View.CoreWebView2.Source);
            var wcore = Cur.View.CoreWebView2;
            wcore.Navigate("https://www.twitch.tv/gentlemates");
            await Wait(() => IsFocusPage(wcore.Source));
            C("Twitch dans un autre onglet : porte aussi", IsFocusPage(wcore.Source), wcore.Source);
            await wcore.ExecuteScriptAsync("document.getElementById('back').click()");
            await Wait(() => wcore.Source.Contains("wikipedia"));
            C("« Revenir » depuis la porte : retour à la page d'avant, pas de nouvelle porte", wcore.Source.Contains("wikipedia"), wcore.Source);
            wcore.Navigate(MultiUrl);
            await Wait(() => wcore.Source.StartsWith(MultiUrl));
            C("le multistream (page LiteBrowser) ne passe jamais par la porte", wcore.Source.StartsWith(MultiUrl), wcore.Source);

            var hd = JsonSerializer.Serialize(FocusHomeData());
            C("données de l'accueil : bulle en cours et sa fin", hd.Contains("\"on\":true") && hd.Contains("YouTube"), hd);

            StopFocus(); await Task.Delay(300);
            C("arrêter : la pastille disparaît", !focusChip.Visible);
            wcore.Navigate("https://www.twitch.tv/gentlemates");
            await Wait(() => wcore.Source.Contains("twitch.tv"));
            C("après la bulle : Twitch s'ouvre directement", wcore.Source.Contains("twitch.tv") && !IsFocusPage(wcore.Source), wcore.Source);

            // Sanctuary verrouille son Focus : la bulle se lance toute seule ici, puis s'arrête avec lui
            var fake = Environment.GetEnvironmentVariable("LITEBROWSER_FOCUS_HUB");
            if (!string.IsNullOrEmpty(fake) && !fake.StartsWith("http"))
            {
                var ends = DateTimeOffset.Now.AddMinutes(40).ToUnixTimeMilliseconds();
                System.IO.File.WriteAllText(fake, "{\"ok\":true,\"focusLock\":true,\"endsAt\":" + ends + "}");
                await FocusHubPoll();
                C("Focus verrouillé dans Sanctuary : bulle lancée ici, même fin", FocusOn && focusSource == "sanctuary" && Math.Abs((focusUntil - DateTimeOffset.FromUnixTimeMilliseconds(ends).LocalDateTime).TotalSeconds) < 2, $"{focusSource} {focusUntil:HH:mm:ss}");
                await ShotAsync(name + "_pastille");
                System.IO.File.WriteAllText(fake, "{\"ok\":true,\"focusLock\":false,\"endsAt\":0}");
                await FocusHubPoll();
                C("Focus fini dans Sanctuary : la bulle s'arrête ici", !FocusOn);
                System.IO.File.WriteAllText(fake, "pas du json");
                await FocusHubPoll();
                C("réponse illisible de Sanctuary : rien ne se lance", !FocusOn);
            }
            else C("faux Sanctuary (LITEBROWSER_FOCUS_HUB=fichier) non fourni : partie Sanctuary non testée", true);
        }
        catch (Exception ex) { C("le test a planté", false, ex.ToString()); }
        finally { if (FocusOn) StopFocus(); }
        System.IO.File.WriteAllLines(System.IO.Path.Combine(ShotsDir, name + ".txt"), r);
    }

    bool homeReadyFor(BrowserTab t) => t != null && !t.Loading && IsHome(t.View.CoreWebView2?.Source);
}
