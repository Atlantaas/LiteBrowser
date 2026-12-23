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

    // ---- Porte honnête et chronométrée (Zaki B) ----
    /// « Garder la porte toute la journée » (focus.always) et ses sites (focus.alwaysSites : TikTok et Shorts par défaut), même sans bulle.
    bool focusAlways;
    List<string> focusAlwaysList = Bulle.DefaultAlways.ToList();
    /// Passes de la porte de la journée (5 ou 15 min, la porte revient à la fin de chacun) et onglets qui en profitent.
    readonly Dictionary<string, DateTime> alwaysPasses = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<BrowserTab, string> alwaysPassTabs = new();
    /// Temps du jour par site (secondes), compté ici seulement (réglage focus.temps) : rien n'est envoyé dehors.
    Dictionary<string, int> focusTime = new(StringComparer.OrdinalIgnoreCase);
    string focusTimeDay = "";
    DateTime focusTimeLast = DateTime.MinValue, focusTimeSaved = DateTime.Now, focusCountAt = DateTime.MinValue;
    bool focusTimeDirty, focusCountBusy;
    /// Onglet et adresse vus au tic d'avant : une arrivée SANS rechargement sur les Shorts (YouTube change de page en direct) passe aussi par la porte.
    BrowserTab focusLastTab;
    string focusLastSrc;
    /// Tests : durée réelle en secondes d'un passe « 5 min » (LITEBROWSER_PASS_SEC) ; « 15 min » dure 3 fois plus.
    int focusPassTestSec = Environment.GetEnvironmentVariable("LITEBROWSER_PASS_SEC") is string ps && int.TryParse(ps, out var psv) && psv > 0 ? psv : 0;
    /// Tests : « la fenêtre a le focus » forcé (hors écran, la fenêtre n'est jamais active).
    bool? focusWindowTest;
    bool focusChipPass;

    TimeSpan PassLength(int minutes) => focusPassTestSec > 0 ? TimeSpan.FromSeconds(focusPassTestSec * minutes / (double)Bulle.PassMinutes) : TimeSpan.FromMinutes(minutes);

    const string FocusUrl = "https://litebrowser.home/focus.html";
    bool FocusOn => focusUntil > DateTime.Now;
    static bool IsFocusPage(string url) => url != null && url.StartsWith(FocusUrl, StringComparison.OrdinalIgnoreCase);

    /// Adresse de l'état Focus de Sanctuary. LITEBROWSER_FOCUS_HUB la remplace pour les tests ; en mode test sans elle : rien.
    static string FocusHubUrl =>
        Environment.GetEnvironmentVariable("LITEBROWSER_FOCUS_HUB") is string u && u.Length > 0 ? u
        : SmokeReport != null || ShotsDir != null ? null : "http://127.0.0.1:3847/api/sanctuary/focus/status";

    void FocusInit()
    {
        focusChip = new PillButton("", Polices.Ui(9f)) { Subtle = true, Visible = false, Theme = theme, BackColor = theme.Bar, MonoDigits = true }; // Jury J1 : lettres en Figtree, chiffres en Mono (comme la pastille de prière)
        focusChip.Click += (_, _) => ShowFocusMenu();
        toolbar.Controls.Add(focusChip);
        tip.SetToolTip(focusChip, "Bulle Focus : les sites qui font fuir passent d’abord par une porte");
        focusTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        focusTimer.Tick += (_, _) => FocusTick();
        focusTimer.Start();
        FormClosed += (_, _) => { try { focusTimer.Stop(); focusHttp?.Dispose(); if (focusTimeDirty) FocusSave(); } catch { } };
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
        focusAlways = settings.TryGetValue("focus.always", out var fa) && fa == "1";
        focusAlwaysList = Bulle.ParseAlways(settings.TryGetValue("focus.alwaysSites", out var fas) ? fas : "");
        focusTimeDay = Bulle.DayKey(DateTime.Now);
        focusTime = Bulle.ParseTime(settings.TryGetValue("focus.temps", out var ft) ? ft : "", focusTimeDay);
    }

    void FocusSave()
    {
        settings["focus.sites"] = string.Join(",", focusSites);
        settings["focus.minutes"] = focusMinutes.ToString();
        settings["focus.until"] = FocusOn ? new DateTimeOffset(focusUntil).ToUnixTimeMilliseconds().ToString() : "0";
        settings["focus.source"] = focusSource;
        settings["focus.started"] = FocusOn ? new DateTimeOffset(focusStartedAt).ToUnixTimeMilliseconds().ToString() : "0";
        settings["focus.hubIgnored"] = focusHubIgnoredSaved.ToString();
        settings["focus.always"] = focusAlways ? "1" : "0";
        settings["focus.alwaysSites"] = string.Join(",", focusAlwaysList);
        settings["focus.temps"] = Bulle.FormatTime(focusTimeDay, focusTime);
        focusTimeDirty = false; focusTimeSaved = DateTime.Now;
        SaveSettings();
    }

    void StartFocus(int minutes, string source = "local", DateTime? until = null)
    {
        FocusFinFinir(); // L3 · M2 : une nouvelle bulle pose tout de suite la fin de la précédente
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
            $"{left} min. YouTube, Twitch, TikTok… passent d’abord par une porte. Nur Live et les pages déjà ouvertes ne bougent pas.");
    }

    void StopFocus(bool finished = false)
    {
        if (focusSource == "sanctuary" && !finished && focusHubEnds > 0)
            focusHubIgnoredSaved = focusHubEnds; // arrêtée ici : pas relancée par le prochain relevé ni au redémarrage
        bool was = FocusOn || finished;
        bool m2 = finished && was && FocusFinPreparer(DateTime.Now - focusStartedAt); // L3 · M2 : la durée réellement tenue (Features/Continuites.cs)
        focusUntil = DateTime.MinValue;
        focusPasses.Clear(); focusPassUsed.Clear(); focusPassTabs.Clear();
        FocusSave();
        UpdateFocusChip();
        RefreshHomeTabs();
        RefreshFocusPages(stopped: !finished);
        FlushHeldLives(); // alertes de live gardées pendant la bulle (AlertesCalmes.cs)
        void Proposer() => ToolMessage(finished ? "Bulle Focus terminée" : "Bulle Focus arrêtée",
            finished ? "Bravo, tu as tenu jusqu’au bout. Les sites s’ouvrent de nouveau normalement." : "Les sites s’ouvrent de nouveau normalement.",
            null, FocusTacheBouton(finished), FocusTacheBouton(finished) != null ? OuvrirTacheDuJour : null); // Perf P3 : « Cocher ta tâche du jour ? » (Features/Recueil.cs)
        if (m2) FocusFinJouer(Proposer); // L3 · M2 : la pastille se remplit, « 25 min tenues » s'écrit, puis la proposition (1,2 s)
        else if (was) Proposer();
    }

    void FocusTick()
    {
        if (IsDisposed) return;
        if (focusUntil != DateTime.MinValue && !FocusOn) { focusUntil = DateTime.MinValue; StopFocus(finished: true); }
        // fin d'un passe (5 ou 15 min) : les onglets allés sur le site pendant le passe retrouvent la porte, on prévient une seule fois
        PassesEnd(focusPasses, focusPassTabs, FocusOn, (src, key) => Bulle.MatchHost(src, new[] { key }) != null);
        PassesEnd(alwaysPasses, alwaysPassTabs, focusAlways, (src, key) => Bulle.MatchAlways(src, new[] { key }) != null);
        FocusShortsCheck();
        if ((DateTime.Now - focusCountAt).TotalSeconds >= 5) { focusCountAt = DateTime.Now; _ = FocusCount(); }
        if (DateTime.Now.Second % 15 == 0 || (FocusOn && (focusUntil - DateTime.Now).TotalSeconds < 70) || focusChipPass || CurrentPass() != null) UpdateFocusChip();
        if ((DateTime.Now - focusHubLast).TotalSeconds >= 20) _ = FocusHubPoll();
    }

    void PassesEnd(Dictionary<string, DateTime> passes, Dictionary<BrowserTab, string> passTabs, bool active, Func<string, string, bool> onSite)
    {
        foreach (var kv in passes.Where(kv => kv.Value <= DateTime.Now).ToList())
        {
            passes.Remove(kv.Key);
            var during = passTabs.Where(x => x.Value == kv.Key).Select(x => x.Key).ToList();
            foreach (var tab in during) passTabs.Remove(tab);
            if (!active) continue;
            int back = 0;
            foreach (var tab in during)
            {
                if (!tabs.Contains(tab) && !detached.Any(w => w.Tab == tab)) continue; // onglet fermé entre-temps
                var c = tab.View?.CoreWebView2;
                string src = null;
                try { src = c?.Source; } catch { }
                if (c == null || IsFocusPage(src) || !onSite(src, kv.Key)) continue;
                try { c.Navigate(Bulle.GateUrl("https://" + HomeHost, src)); back++; } catch { }
            }
            if (back > 0) ToolMessage("Ton passe est fini", $"{Bulle.Nice(kv.Key)} repasse par la porte. Tu reprends ce que tu faisais ?");
        }
    }

    /// Passe en cours sur l'onglet affiché : (site, fin). Sinon null.
    (string Key, DateTime Until)? CurrentPass()
    {
        string src = null;
        try { src = Cur is BrowserTab t && !t.Lazy ? t.View?.CoreWebView2?.Source : null; } catch { }
        if (src == null || IsFocusPage(src)) return null;
        var now = DateTime.Now;
        foreach (var kv in focusPasses) if (kv.Value > now && FocusOn && Bulle.MatchHost(src, new[] { kv.Key }) != null) return (kv.Key, kv.Value);
        foreach (var kv in alwaysPasses) if (kv.Value > now && focusAlways && Bulle.MatchAlways(src, new[] { kv.Key }) != null) return (kv.Key, kv.Value);
        return null;
    }

    /// Site dont on compte le temps pour cette adresse (hôte de la liste de la bulle ou de la journée). null : on ne compte pas.
    string CountKey(string url)
    {
        if (url == null || IsFocusPage(url) || IsLocalPage(url)) return null;
        return Bulle.MatchHost(url, focusSites) ?? (Bulle.MatchAlways(url, focusAlwaysList) is string k ? k.Split('/')[0] : null);
    }

    /// Toutes les 5 s : l'onglet affiché est sur un site de la liste, la fenêtre n'est pas réduite, et elle a le focus ou la vidéo avance
    /// (sonde de Features/Suivi.cs) : on ajoute le temps au compteur du jour. Onglet privé : jamais compté.
    async Task FocusCount()
    {
        if (focusCountBusy || IsDisposed) return;
        focusCountBusy = true;
        try
        {
            var now = DateTime.Now;
            int step = Bulle.Step(focusTimeLast, now);
            focusTimeLast = now;
            var day = Bulle.DayKey(now);
            if (day != focusTimeDay) { focusTimeDay = day; focusTime.Clear(); focusTimeDirty = true; }
            var t = Cur;
            var core = t == null || t.Lazy || t.Private ? null : t.View?.CoreWebView2;
            string src = null;
            try { src = core?.Source; } catch { }
            var key = CountKey(src);
            if (step > 0 && key != null)
            {
                bool focused = focusWindowTest ?? ActiveForm == this;
                bool playing = false;
                if (!focused) try { playing = SanctuaryShare.ParseProbe(await core.ExecuteScriptAsync(SanctuaryShare.ProbeScript)).Playing; } catch { }
                if (Bulle.ShouldCount(true, WindowState == FormWindowState.Minimized, focused, playing))
                {
                    focusTime[key] = Math.Min(86400, (focusTime.TryGetValue(key, out var s) ? s : 0) + step);
                    focusTimeDirty = true;
                }
            }
            if (focusTimeDirty && (now - focusTimeSaved).TotalSeconds >= 60) FocusSave();
        }
        catch { /* page en cours de fermeture : rien à compter */ }
        finally { focusCountBusy = false; }
    }

    /// Porte de la journée : YouTube passe sur un Short sans recharger la page (pas de NavigationStarting). Si l'onglet affiché
    /// ENTRE sur une adresse de la liste (il n'y était pas au tic d'avant), il passe par la porte. Une page déjà ouverte ne bouge pas.
    void FocusShortsCheck()
    {
        var t = Cur;
        string src = null;
        try { src = t != null && !t.Lazy ? t.View?.CoreWebView2?.Source : null; } catch { }
        bool sameTab = t == focusLastTab;
        var prev = focusLastSrc;
        focusLastTab = t; focusLastSrc = src;
        if (!focusAlways || !sameTab || src == null || prev == null || src == prev || IsFocusPage(src) || t.Loading) return;
        var d = Bulle.Decide(src, FocusOn, focusSites, focusPasses, focusAlways, focusAlwaysList, alwaysPasses, DateTime.Now, IsLocalPage(src));
        if (!d.Gate || !d.Always || Bulle.MatchAlways(prev, new[] { d.Key }) != null) return;
        Trace($"Porte de la journée : {src} (sans rechargement)");
        try { t.View.CoreWebView2.Navigate(Bulle.GateUrl("https://" + HomeHost, src)); } catch { }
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
        if (FocusFinPastille()) return; // L3 · M2 : la pastille du moment de fin (Features/Continuites.cs)
        bool want = FocusOn;
        var pass = CurrentPass();
        if (pass is (string pk, DateTime pu))
        {
            // passe en cours sur la page affichée : le temps qu'il reste, seconde par seconde
            focusChip.Text = Bulle.Nice(pk) + " · " + Bulle.Clock(pu, DateTime.Now);
            focusChip.Subtle = (pu - DateTime.Now).TotalSeconds >= 60;
            focusChip.Tag = "on"; // visible (LayoutToolbar)
            focusChipPass = true;
            tip.SetToolTip(focusChip, "Temps qu’il reste à ton passe : à la fin, la porte revient");
        }
        else
        {
            focusChip.Text = want ? "Focus · " + Bulle.Left(focusUntil, DateTime.Now).Replace("encore ", "") : "";
            focusChip.Subtle = !want || (focusUntil - DateTime.Now).TotalMinutes >= 1;
            focusChip.Tag = want ? "on" : "off";
            if (focusChipPass) tip.SetToolTip(focusChip, "Bulle Focus : les sites qui font fuir passent d’abord par une porte");
            focusChipPass = false;
        }
        focusChip.Theme = theme; focusChip.BackColor = theme.Bar;
        focusChip.Invalidate();
        LayoutToolbar();
    }

    void ShowFocusMenu()
    {
        if (MenuReclick(focusChip)) return;
        var m = NewMenu(out _, out _);
        m.Tag = focusChip;
        if (CurrentPass() is (string pk, DateTime pu))
        {
            m.Items.Add(new ToolStripMenuItem($"Passe sur {Bulle.Nice(pk)} · encore {Bulle.Clock(pu, DateTime.Now)}") { Enabled = false });
            m.Items.Add(MI("Fermer la porte maintenant", () => { focusPasses.Remove(pk); alwaysPasses.Remove(pk); EndPassNow(pk); }));
            m.Items.Add(new ToolStripSeparator());
        }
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
        m.Items.Add(MI("Porte toute la journée et temps du jour…", () => OpenSettings("focus")));
        m.Show(focusChip, new Point(focusChip.Width, focusChip.Height + S(6)), ToolStripDropDownDirection.BelowLeft);
    }

    /// « Fermer la porte maintenant » : l'onglet affiché retrouve la porte tout de suite (le passe est rendu).
    void EndPassNow(string key)
    {
        var c = Cur?.View?.CoreWebView2;
        string src = null;
        try { src = c?.Source; } catch { }
        focusPassTabs.Remove(Cur); alwaysPassTabs.Remove(Cur);
        if (c != null && src != null && !IsFocusPage(src)) try { c.Navigate(Bulle.GateUrl("https://" + HomeHost, src)); } catch { }
        UpdateFocusChip();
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
        if (!FocusOn && !focusAlways || e.IsRedirected && IsFocusPage(core.Source)) return false;
        var url = e.Uri;
        var d = Bulle.Decide(url, FocusOn, focusSites, focusPasses, focusAlways, focusAlwaysList, alwaysPasses, DateTime.Now, IsLocalPage(url));
        // onglet qui va sur un site pendant son passe (quelle que soit la navigation) : il retrouvera la porte à la fin
        if (!d.Gate && d.Key != null) { if (d.Always) alwaysPassTabs[t] = d.Key; else focusPassTabs[t] = d.Key; }
        // Précédent / Suivant / Actualiser (et réveil d'un onglet libéré) : une page déjà ouverte ne passe jamais par la porte
        try { if (e.NavigationKind != CoreWebView2NavigationKind.NewDocument) return false; } catch { }
        if (!d.Gate) return false;
        e.Cancel = true;
        var gate = Bulle.GateUrl("https://" + HomeHost, url);
        Trace((d.Always ? "Porte de la journée" : "Bulle Focus") + $" : porte devant {url}");
        // onglet de la barre OU sorti dans sa propre fenêtre (il n'est plus dans « tabs »)
        BeginInvoke(new Action(async () =>
        {
            try
            {
                if (!tabs.Contains(t) && !detached.Any(w => w.Tab == t)) return;
                // déjà sur une porte : seule l'ancre change (pas de rechargement), on renvoie les données du nouveau site
                bool onGate = IsFocusPage(core.Source);
                core.Navigate(gate);
                if (onGate) { await Task.Delay(250); if (IsFocusPage(core.Source)) SendFocusData(core); }
            }
            catch { }
        }));
        return true;
    }

    /// Données de la porte (thème, fin de bulle, site visé).
    void SendFocusData(CoreWebView2 core)
    {
        var target = Bulle.TargetFromGate(core.Source);
        var site = Bulle.MatchHost(target, focusSites) ?? SiteList.Host(target) ?? "";
        bool bulleGate = FocusOn && Bulle.MatchHost(target, focusSites) != null;
        var alwaysKey = focusAlways ? Bulle.MatchAlways(target, focusAlwaysList) : null;
        bool always = !bulleGate && alwaysKey != null;
        var countKey = CountKey(target) ?? site;
        int todaySec = countKey != null && focusTime.TryGetValue(countKey, out var ts) ? ts : 0;
        var json = JsonSerializer.Serialize(new
        {
            type = "focusGate",
            always,
            siteName = Bulle.Nice(always ? alwaysKey : site),
            today = countKey.Length > 0 ? Bulle.TodayLine(todaySec, countKey) : "",
            todayShort = todaySec < 60 ? "0 min" : Bulle.Duration(todaySec),
            todaySec,
            passes = Bulle.PassChoices,
            theme = themeName,
            endsAt = FocusOn ? new DateTimeOffset(focusUntil).ToUnixTimeMilliseconds() : 0,
            startedAt = FocusOn ? new DateTimeOffset(focusStartedAt).ToUnixTimeMilliseconds() : 0,
            minutes = focusMinutes,
            source = focusSource,
            site,
            passUsed = !always && focusPassUsed.Contains(site), // porte de la journée : pas de limite, la porte revient à chaque fin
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
        if (IsSettings(core.Source)) return HandleFocusSettings(core, type, root); // Réglages › Bulle Focus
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
                int minutes = Bulle.CleanPass(root.TryGetProperty("minutes", out var pm) && pm.ValueKind == JsonValueKind.Number && pm.TryGetInt32(out var pmi) ? pmi : Bulle.PassMinutes);
                var d = Bulle.Decide(target, FocusOn, focusSites, focusPasses, focusAlways, focusAlwaysList, alwaysPasses, DateTime.Now);
                if (target == null || d.Key == null) return true;
                if (d.Always)
                {
                    // porte de la journée : un passe de 5 ou 15 min, autant de fois qu'il faut, mais la porte revient à chaque fin
                    alwaysPasses[d.Key] = DateTime.Now + PassLength(minutes);
                    alwaysPassTabs[t] = d.Key;
                    Trace($"Porte de la journée : {minutes} min accordées à {d.Key}");
                    core.Navigate(target);
                    UpdateFocusChip();
                    return true;
                }
                var site = d.Key;
                if (focusPassUsed.Contains(site)) { SendFocusData(core); return true; } // un seul passe par site et par bulle
                focusPasses[site] = DateTime.Now + PassLength(minutes);
                focusPassUsed.Add(site);
                focusPassTabs[t] = site;
                Trace($"Bulle Focus : {minutes} min accordées à {site}");
                core.Navigate(target);
                UpdateFocusChip();
                return true;
            }
            case "focusSettingsOpen":
                OpenSettings("focus");
                return true;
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
            // porte des Shorts : la page d'avant est souvent le Short lui-même (arrivé sans rechargement) → l'accueil du site
            var target = Bulle.TargetFromGate(core.Source);
            var key = focusAlways ? Bulle.MatchAlways(target, focusAlwaysList) : null;
            if (key != null && key.Contains('/') && !(FocusOn && Bulle.MatchHost(target, focusSites) != null))
            { core.Navigate(new Uri(target).GetLeftPart(UriPartial.Authority) + "/"); return; }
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

    /// Réglages › Bulle Focus : porte toute la journée, ses sites, sites de la bulle, temps du jour.
    bool HandleFocusSettings(CoreWebView2 core, string type, JsonElement root)
    {
        if (type != "focusSettings") return false;
        string Str(string n) => root.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        switch (Str("op"))
        {
            case "always":
                focusAlways = root.TryGetProperty("on", out var on) && on.ValueKind == JsonValueKind.True;
                if (!focusAlways) { alwaysPasses.Clear(); alwaysPassTabs.Clear(); }
                FocusSave(); UpdateFocusChip(); RefreshFocusPages();
                break;
            case "alwaysSites":
                focusAlwaysList = Bulle.ParseAlways(Str("value"));
                FocusSave(); RefreshFocusPages();
                break;
            case "sites":
                focusSites = Bulle.ParseSites(Str("value"));
                FocusSave(); RefreshFocusPages();
                break;
        }
        try { core.PostWebMessageAsJson(JsonSerializer.Serialize(FocusSettingsData())); } catch { }
        return true;
    }

    object FocusSettingsData() => new
    {
        type = "focusData",
        always = focusAlways,
        alwaysSites = string.Join(", ", focusAlwaysList),
        sites = string.Join(", ", focusSites),
        on = FocusOn,
        today = focusTime.Where(kv => kv.Value >= 60).OrderByDescending(kv => kv.Value)
            .Select(kv => new { name = Bulle.Nice(kv.Key), text = Bulle.Duration(kv.Value), sec = kv.Value }).ToArray(),
    };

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

    // ================== Test hors écran : « nom=focus2 » (porte honnête et chronométrée) ==================

    async Task Focus2Test(string name)
    {
        var r = new List<string>();
        void C(string what, bool ok, string d = "") => r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : ""));
        async Task Wait(Func<bool> cond, int ms = 10000) { for (int i = 0; i < ms / 100 && !cond(); i++) await Task.Delay(100); }
        async Task<string> Js(CoreWebView2 c, string s) { try { return await c.ExecuteScriptAsync(s); } catch (Exception ex) { return "erreur " + ex.Message; } }
        async Task Count(int sec) { focusTimeLast = DateTime.Now.AddSeconds(-sec); await FocusCount(); }
        int Yt() => focusTime.TryGetValue("youtube.com", out var s) ? s : 0;
        try
        {
            focusPassTestSec = 3; // un passe « 5 min » dure 3 s, « 15 min » 9 s
            focusWindowTest = false; // hors écran : fenêtre jamais active, seul le lecteur compte
            focusTime.Clear();
            C("porte de la journée désactivée par défaut, TikTok et Shorts proposés", !focusAlways && focusAlwaysList.SequenceEqual(new[] { "tiktok.com", "youtube.com/shorts" }), string.Join(",", focusAlwaysList));

            // ---- compteur du jour ----
            await NewTab("https://www.youtube.com/robots.txt");
            var tab = Cur; var core = tab.View.CoreWebView2;
            await Wait(() => !tab.Loading && core.Source.Contains("youtube.com"));
            C("sans bulle : YouTube s'ouvre directement", core.Source.Contains("youtube.com") && !IsFocusPage(core.Source), core.Source);
            await Count(5);
            C("fenêtre sans focus et rien ne joue : rien n'est compté", Yt() == 0, Yt() + " s");
            await Js(core, "(()=>{const c=document.createElement('canvas');c.width=64;c.height=36;const g=c.getContext('2d');let n=0;" +
                "setInterval(()=>{g.fillStyle=(n++%2)?'#D669D2':'#111';g.fillRect(0,0,64,36)},50);" +
                "const v=document.createElement('video');v.muted=true;v.srcObject=c.captureStream(20);document.body.append(v);v.play();})()");
            for (int i = 0; i < 30 && Yt() == 0; i++) { await Task.Delay(300); await Count(5); }
            C("une vidéo avance sur l'onglet affiché : le temps est compté", Yt() == 5, Yt() + " s");
            await Js(core, "document.querySelector('video').pause()"); await Task.Delay(300);
            await Count(5);
            C("vidéo en pause, fenêtre sans focus : le compteur s'arrête", Yt() == 5, Yt() + " s");
            focusWindowTest = true;
            await Count(5);
            C("fenêtre qui a le focus : compté même sans vidéo", Yt() == 10, Yt() + " s");
            await Count(3600);
            C("trou de plus d'une minute (veille du PC) : rien d'ajouté", Yt() == 10, Yt() + " s");
            await NewTab("https://example.com/");
            await Wait(() => !Cur.Loading && (Cur.View.CoreWebView2?.Source ?? "").Contains("example.com"));
            await Count(5);
            C("un autre onglet affiché : YouTube n'est plus compté", Yt() == 10, Yt() + " s");
            await NewTab("https://www.youtube.com/robots.txt", priv: true);
            await Wait(() => !Cur.Loading && (Cur.View.CoreWebView2?.Source ?? "").Contains("youtube.com"));
            await Count(5);
            C("onglet privé : jamais compté", Yt() == 10, Yt() + " s");
            CloseTab(sel);
            FocusSave();
            C("compteur gardé en local (réglage focus.temps, jour qui commence à 4 h)", settings.TryGetValue("focus.temps", out var ft) && ft.StartsWith(Bulle.DayKey(DateTime.Now) + ";youtube.com=10"), ft ?? "absent");
            focusWindowTest = false;

            // ---- porte de la bulle : temps du jour, passe 5 / 15 min, retour de la porte ----
            focusTime["youtube.com"] = 47 * 60;
            StartFocus(25); await Task.Delay(300);
            SelectTab(tabs.IndexOf(tab));
            core.Navigate("https://www.youtube.com/robots.txt?v=1");
            await Wait(() => IsFocusPage(core.Source)); await Task.Delay(1500);
            C("YouTube pendant la bulle : la porte", IsFocusPage(core.Source), core.Source);
            var today = await Js(core, "document.getElementById('today').textContent");
            C("la porte dit « Aujourd'hui : 47 min sur YouTube »", today.Contains("Aujourd’hui : 47 min sur YouTube"), today);
            var btns = await Js(core, "[...document.querySelectorAll('#pass,#pass15')].filter(b=>!b.hidden).map(b=>b.innerText.replace(/\\s+/g,' ')).join(' | ')");
            C("deux passes proposés : 5 min et 15 min", btns.Contains("5 min") && btns.Contains("15 min"), btns);
            await ShotAsync(name + "_porte");
            await Js(core, "document.getElementById('pass').click()");
            await Wait(() => !IsFocusPage(core.Source) && core.Source.Contains("youtube.com"));
            C("« 5 min » : le site s'ouvre", !IsFocusPage(core.Source) && core.Source.Contains("youtube.com"), core.Source);
            UpdateFocusChip();
            C("le temps restant du passe se voit dans la pastille", focusChip.Visible && focusChip.Text.StartsWith("YouTube · 0:0"), focusChip.Text);
            await ShotAsync(name + "_pastille_passe");
            await Task.Delay(3300);
            FocusTick();
            await Wait(() => IsFocusPage(core.Source)); await Task.Delay(1000);
            C("fin du passe (raccourci à 3 s) : la porte revient toute seule", IsFocusPage(core.Source), core.Source);
            var hidden = await Js(core, "document.getElementById('pass').hidden && document.getElementById('pass15').hidden");
            C("… et dans la bulle, plus de passe pour YouTube", hidden == "true", hidden);
            StopFocus(); await Task.Delay(300);

            // ---- porte toute la journée, hors bulle ----
            focusAlways = true; FocusSave();
            core.Navigate("https://www.tiktok.com/robots.txt");
            await Wait(() => IsFocusPage(core.Source) && Bulle.TargetFromGate(core.Source)?.Contains("tiktok") == true); await Task.Delay(1500);
            C("mode « toute la journée », sans bulle : TikTok passe par la porte", !FocusOn && IsFocusPage(core.Source), core.Source);
            var k = await Js(core, "document.getElementById('k').textContent + ' | ' + document.getElementById('t').textContent + ' | ' + document.getElementById('stop').hidden");
            C("… porte « de la journée », sans lien pour arrêter une bulle", k.Contains("Porte de la journée") && k.Contains("TikTok") && k.EndsWith("true\""), k);
            await ShotAsync(name + "_journee");
            await Js(core, "document.getElementById('pass15').click()");
            await Wait(() => !IsFocusPage(core.Source) && core.Source.Contains("tiktok.com"));
            C("« 15 min » : TikTok s'ouvre", !IsFocusPage(core.Source) && core.Source.Contains("tiktok.com"), core.Source);
            C("… passe de 15 min (9 s en test)", alwaysPasses.TryGetValue("tiktok.com", out var au) && (au - DateTime.Now).TotalSeconds is > 7 and <= 9.1, au.ToString("HH:mm:ss"));
            await Task.Delay(9300);
            FocusTick();
            await Wait(() => IsFocusPage(core.Source)); await Task.Delay(1000);
            C("fin du passe : la porte de la journée revient", IsFocusPage(core.Source), core.Source);
            var again = await Js(core, "document.getElementById('pass').hidden");
            C("… et on peut reprendre un passe (pas de limite hors bulle, mais la porte revient à chaque fois)", again == "false", again);

            // Shorts : avec rechargement, puis sans (YouTube change de page en direct)
            core.Navigate("https://www.youtube.com/robots.txt?v=2");
            await Wait(() => !IsFocusPage(core.Source) && core.Source.Contains("robots.txt?v=2"));
            C("YouTube hors Shorts : pas de porte hors bulle", !IsFocusPage(core.Source), core.Source);
            FocusShortsCheck(); // adresse d'avant notée
            await Js(core, "history.pushState({}, '', '/shorts/abc123')");
            await Wait(() => core.Source.Contains("/shorts/"), 3000);
            FocusShortsCheck();
            await Wait(() => IsFocusPage(core.Source)); await Task.Delay(800);
            C("arrivée sur un Short sans rechargement : la porte", IsFocusPage(core.Source) && Bulle.TargetFromGate(core.Source)?.Contains("/shorts/abc123") == true, core.Source);
            await Js(core, "document.getElementById('back').click()");
            await Wait(() => !IsFocusPage(core.Source));
            C("« Revenir » depuis la porte des Shorts : l'accueil du site, pas le Short", !IsFocusPage(core.Source) && !core.Source.Contains("/shorts"), core.Source);

            // Nur Live et les pages de LiteBrowser : jamais, même si on les met dans la liste
            var old = focusAlwaysList;
            focusAlwaysList = new List<string> { "litebrowser.home", NurLive.Host, "tiktok.com" };
            core.Navigate(MultiUrl);
            await Wait(() => core.Source.StartsWith(MultiUrl));
            await Task.Delay(500);
            C("Nur Live (multistream) passe toujours", core.Source.StartsWith(MultiUrl) && !IsFocusPage(core.Source), core.Source);
            var nl = "https://" + NurLive.Host + "/index.html";
            C("Nur Live : jamais de porte, même dans la liste", !Bulle.Decide(nl, true, new[] { NurLive.Host }, null, true, focusAlwaysList, null, DateTime.Now, IsLocalPage(nl)).Gate);
            focusAlwaysList = old;

            // Réglages › Bulle Focus
            OpenSettings("focus");
            await Wait(() => Cur != null && IsSettings(Cur.View.CoreWebView2?.Source) && !Cur.Loading);
            var sc = Cur.View.CoreWebView2;
            await Task.Delay(1500);
            var row = await Js(sc, "(()=>{const i=document.querySelector('[data-focus=\"always\"]');const t=document.getElementById('focusToday');return i?(i.checked?'on':'off')+'|'+document.querySelector('[data-focus=\"alwaysSites\"]').value+'|'+t.innerText.replace(/\\s+/g,' '):'absent'})()");
            C("Réglages : « Garder la porte toute la journée » cochée, sites et temps du jour", row.StartsWith("\"on|tiktok.com, youtube.com/shorts|") && row.Contains("YouTube") && row.Contains("47 min"), row);
            await Js(sc, "document.getElementById('focus').scrollIntoView()"); await Task.Delay(400);
            await ShotAsync(name + "_reglages");
            await Js(sc, "document.querySelector('[data-focus=\"always\"]').click()");
            await Wait(() => !focusAlways, 3000);
            C("décocher dans les Réglages coupe la porte de la journée", !focusAlways);
            SelectTab(tabs.IndexOf(tab));
            core.Navigate("https://www.tiktok.com/robots.txt");
            await Wait(() => core.Source.Contains("tiktok.com")); await Task.Delay(800);
            C("… TikTok s'ouvre de nouveau directement", core.Source.Contains("tiktok.com") && !IsFocusPage(core.Source), core.Source);
        }
        catch (Exception ex) { C("le test a planté", false, ex.ToString()); }
        finally { if (FocusOn) StopFocus(); focusAlways = false; focusPassTestSec = 0; focusWindowTest = null; }
        System.IO.File.WriteAllLines(System.IO.Path.Combine(ShotsDir, name + ".txt"), r);
    }

    bool homeReadyFor(BrowserTab t) => t != null && !t.Loading && IsHome(t.View.CoreWebView2?.Source);
}
