// Pause prière (couper le son de tout ce qui joue, mettre les vidéos en pause à leur place, puis tout remettre comme avant)
// et palette de commandes (F2, ou « > » au début de la barre d'adresse : on tape ce qu'on veut faire).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using LiteCore;

partial class BrowserForm
{
    // ================== Pause prière ==================

    /// Onglets dont la pause prière a coupé le son (null = pas de pause en cours). Rien n'est rechargé : un direct
    /// (Twitch, Nur Live) est seulement muet et ne se fige pas.
    List<BrowserTab> prayerMuted;
    /// Zaki B4 : par onglet, vidéos à durée finie mises en pause à leur place, et directs laissés muets (Features/PausePriere.Logique.cs).
    readonly Dictionary<BrowserTab, (int Held, int Live)> prayerHeld = new();
    readonly List<Task> prayerHolding = new();
    DateTime prayerPauseAt;
    System.Windows.Forms.Timer prayerPauseTimer;

    bool PrayerPaused => prayerMuted != null;

    /// Perf P1 : tous les onglets, ceux des fenêtres détachées compris (comme le couvre-feu).
    List<BrowserTab> PrayerTabs() => tabs.Concat(detached.Select(w => w.Tab)).Where(x => x != null).Distinct().ToList();
    bool PrayerTabAlive(BrowserTab t) => tabs.Contains(t) || detached.Any(w => w.Tab == t);

    /// Perf P1 : cadres (iframes) de chaque onglet et leur adresse, pour garder aussi les vidéos intégrées (un cours
    /// YouTube dans une page) ; les lecteurs Twitch / Kick sont reconnus à leur adresse et jamais figés.
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<BrowserTab, Dictionary<Microsoft.Web.WebView2.Core.CoreWebView2Frame, string>> prayerFrames = new();

    /// Branché sur FrameCreated (Program.cs, « Perf P1 »).
    void PrayerTrackFrame(BrowserTab t, Microsoft.Web.WebView2.Core.CoreWebView2Frame f)
    {
        var map = prayerFrames.GetOrCreateValue(t);
        map[f] = "";
        f.NavigationStarting += (_, n) => map[f] = n.Uri ?? "";
        f.Destroyed += (_, _) => map.Remove(f);
    }

    List<(Microsoft.Web.WebView2.Core.CoreWebView2Frame Frame, bool Live)> PrayerFramesOf(BrowserTab t) =>
        prayerFrames.TryGetValue(t, out var map) ? map.Select(kv => (kv.Key, PausePriere.CadreDirect(kv.Value))).ToList() : new();

    void StartPrayerPause()
    {
        if (PrayerPaused) { PrayerPauseMessage(); return; }
        prayerMuted = new List<BrowserTab>();
        prayerHeld.Clear(); prayerHolding.Clear();
        foreach (var t in PrayerTabs()) PrayerMute(t, hold: true); // Perf P1 : fenêtres détachées comprises
        _ = PrayerHoldAnnounce();
        prayerPauseAt = DateTime.Now;
        // Au bout de 20 min, on propose de remettre le son (jamais tout seul : ça couperait une prière plus longue)
        prayerPauseTimer?.Dispose();
        prayerPauseTimer = new System.Windows.Forms.Timer { Interval = 20 * 60 * 1000 };
        prayerPauseTimer.Tick += (_, _) => { prayerPauseTimer?.Stop(); if (PrayerPaused) PrayerPauseMessage(); };
        prayerPauseTimer.Start();
        PrayerPauseMessage();
        RecueilDemarrer(); // Perf P3 : l'aiguille rejoint la prière (Features/Recueil.cs)
        UpdatePrayerChip();
        RefreshHomeTabs();
    }

    /// Coupe le son d'un onglet qui joue. hold : seulement au clic sur « Pause prière » (les vidéos qui jouent à ce
    /// moment sont mises en pause à leur place). Un onglet qui se met à jouer pendant la pause (récitation d'Al-Kahf
    /// lancée pendant Jumu'a…) est seulement muet, jamais figé. Déjà muet : on n'y touche pas.
    void PrayerMute(BrowserTab t, bool hold = false)
    {
        var c = t?.View?.CoreWebView2;
        if (!PrayerPaused || c == null || prayerMuted.Contains(t) || c.IsMuted || !(t.Audio || c.IsDocumentPlayingAudio)) return;
        try { c.IsMuted = true; t.Muted = true; prayerMuted.Add(t); } catch { }
        if (hold) prayerHolding.Add(PrayerHold(t, c));
        strip.Invalidate();
    }

    /// Zaki B4 / Perf P1 : dans la page et dans chacun de ses cadres, deux relevés à 700 ms d'écart, puis vidéo à durée
    /// finie → vraie pause, moment retenu ; direct (durée infinie ou 2^30, plus d'un jour, plage qui suit le temps réel,
    /// twitch.tv / kick.com, badge YouTube) → seulement muet. Les lecteurs Twitch / Kick intégrés ne sont jamais touchés.
    async Task PrayerHold(BrowserTab t, Microsoft.Web.WebView2.Core.CoreWebView2 c)
    {
        var docs = new List<Func<string, Task<string>>> { c.ExecuteScriptAsync };
        int live = 0;
        foreach (var (f, isLive) in PrayerFramesOf(t))
        {
            if (!isLive) { docs.Add(f.ExecuteScriptAsync); continue; }
            try { live += PausePriere.ParseCount(await f.ExecuteScriptAsync(PausePriere.CompteScript)); } catch { }
        }
        async Task<PausePriere.Releve> Releve(Func<string, Task<string>> run)
        {
            try { return PausePriere.ParseReleve(await run(PausePriere.ReleveScript)); } catch { return PausePriere.Releve.Vide; }
        }
        var avant = await Task.WhenAll(docs.Select(Releve));
        var t0 = DateTime.UtcNow;
        if (avant.Any(r => r.Lecteurs.Count > 0)) await Task.Delay(PausePriere.EcartReleveMs);
        var ecart = (DateTime.UtcNow - t0).TotalSeconds;
        int held = 0;
        var touched = new List<Func<string, Task<string>>>();
        for (int i = 0; i < docs.Count; i++)
        {
            if (avant[i].Lecteurs.Count == 0) continue;
            var apres = await Releve(docs[i]);
            var (pause, directs) = PausePriere.Decide(avant[i], apres, ecart);
            live += directs.Count;
            if (pause.Count == 0 && directs.Count == 0) continue;
            try
            {
                var n = PausePriere.ParseCount(await docs[i](PausePriere.GardeScript(pause, directs)));
                if (n > 0) { held += n; touched.Add(docs[i]); }
            }
            catch { }
        }
        if (PrayerPaused) { prayerHeld[t] = (held, live); return; }
        // reprise demandée pendant la réponse de la page : on relance aussitôt ce qui vient d'être mis en pause
        foreach (var run in touched) try { await run(PausePriere.ResumeScript); } catch { }
    }

    /// Le message de la pause redit ce qui a été fait une fois que les pages ont répondu (au plus 2,5 s).
    async Task PrayerHoldAnnounce()
    {
        var all = Task.WhenAll(prayerHolding.ToList());
        await Task.WhenAny(all, Task.Delay(2500));
        if (PrayerPaused && prayerHeld.Values.Any(v => v.Held > 0 || v.Live > 0)) PrayerPauseMessage();
    }

    void ResumePrayerPause()
    {
        if (!PrayerPaused) return;
        var list = prayerMuted;
        var held = prayerHeld.ToList();
        prayerMuted = null;
        prayerHeld.Clear(); prayerHolding.Clear();
        prayerPauseTimer?.Dispose(); prayerPauseTimer = null;
        int back = 0;
        foreach (var t in list)
        {
            if (GardeRemetSon(t)) { back++; continue; } // 5.4.0 : onglet fermé mais gardé pour Ctrl+Maj+T (Features/Finition.Reouvrir.cs)
            var c = t.View?.CoreWebView2;
            if (c == null || !c.IsMuted) continue; // fermé, libéré, ou son déjà remis à la main
            try { c.IsMuted = false; t.Muted = false; back++; } catch { }
        }
        strip.Invalidate();
        RecueilReprendre(); // Perf P3 : l'aiguille revient sur l'onglet (Features/Recueil.cs)
        UpdatePrayerChip();
        RefreshHomeTabs();
        FlushHeldLives(); // alertes de live gardées pendant la prière (AlertesCalmes.cs)
        ToolMessage("Son remis", PausePriere.ResumeText(back, 0, 0));
        _ = PrayerResumeVideos(held, back);
    }

    /// Zaki B4 : relance les vidéos au moment retenu (page et cadres) ; s'il y avait un direct, propose « Revenir au direct ».
    async Task PrayerResumeVideos(List<KeyValuePair<BrowserTab, (int Held, int Live)>> held, int sound)
    {
        int videos = 0, lives = 0;
        var liveTabs = new List<BrowserTab>();
        foreach (var (t, (h, l)) in held)
        {
            var c = t.View?.CoreWebView2;
            if (c == null || !PrayerTabAlive(t)) continue; // onglet fermé pendant la pause (Perf P1 : fenêtre détachée comprise)
            if (h > 0)
            {
                try { videos += PausePriere.ParseCount(await c.ExecuteScriptAsync(PausePriere.ResumeScript)); } catch { }
                foreach (var (f, isLive) in PrayerFramesOf(t))
                    if (!isLive) try { videos += PausePriere.ParseCount(await f.ExecuteScriptAsync(PausePriere.ResumeScript)); } catch { }
            }
            if (l > 0) { lives += l; liveTabs.Add(t); }
        }
        lastPrayerResume = (videos, lives);
        if (videos == 0 && lives == 0) return; // le message « Son remis » déjà affiché dit tout
        ToolMessage("Son remis", PausePriere.ResumeText(sound, videos, lives), null,
            lives > 0 ? "Revenir au direct" : null, lives > 0 ? () => _ = PrayerBackToLive(liveTabs) : null);
    }

    (int Videos, int Lives) lastPrayerResume; // pour le test hors écran
    string lastPrayerText = ""; // dernier message de la pause (test hors écran)

    async Task PrayerBackToLive(List<BrowserTab> list)
    {
        int n = 0;
        foreach (var t in list)
        {
            var c = t.View?.CoreWebView2;
            if (c == null || !PrayerTabAlive(t)) continue;
            try { n += PausePriere.ParseCount(await c.ExecuteScriptAsync(PausePriere.LiveEdgeScript)); } catch { }
            var frames = PrayerFramesOf(t).Select(x => x.Frame).Concat(t.PlayerFrames.Keys).Distinct().ToList();
            foreach (var f in frames) try { n += PausePriere.ParseCount(await f.ExecuteScriptAsync(PausePriere.LiveEdgeScript)); } catch { }
        }
        ToolMessage("Direct", n == 0 ? "Le direct n’est plus là (onglet fermé ou lecteur arrêté)." : "Tu es revenu au direct.");
    }

    void PrayerPauseMessage()
    {
        var text = PausePriere.PauseText(prayerMuted?.Count ?? 0, prayerHeld.Values.Sum(x => x.Held), prayerHeld.Values.Sum(x => x.Live),
            (int)(DateTime.Now - prayerPauseAt).TotalMinutes);
        lastPrayerText = text;
        ToolMessage("Pause prière", text, null, "Reprendre le son", ResumePrayerPause);
    }

    // ================== Palette de commandes ==================

    /// F2 : la barre d'adresse s'ouvre avec « > » ; on tape « capt », « épingl », « priere »… et Entrée.
    void OpenPalette()
    {
        if (IsDisposed) return;
        addr.Box.Focus();
        BeginInvoke(new Action(() =>
        {
            addr.Box.Text = ">"; // TextChanged : affiche toutes les actions
            addr.Box.SelectionStart = addr.Box.Text.Length;
            addr.Box.SelectionLength = 0;
        }));
    }

    static bool IsPaletteText(string text) => (text ?? "").TrimStart().StartsWith(">");

    /// Compteur local des actions lancées depuis la palette (réglage « palette.usage ») : les 5 plus utilisées remontent en tête.
    Dictionary<string, int> paletteUsage;
    Dictionary<string, int> PaletteUsage => paletteUsage ??= Palette.ParseUsage(settings.TryGetValue("palette.usage", out var u) ? u : "");

    /// Actions qui n'ont pas de sens maintenant (rien à reprendre, pas de bulle à arrêter…).
    bool PaletteHidden(string id) => id switch
    {
        "prayerResume" => !PrayerPaused,
        "prayerPause" => PrayerPaused,
        "focusStart" => FocusOn,
        "focusStop" => !FocusOn,
        "sleepCancel" => !SleepOn,
        _ => false,
    };

    /// Jury J1 · icône d'onglet des pages intégrées (même taille que l'engrenage des réglages, pas le globe de repli).
    static string LocalGlyphFor(string url) =>
        IsSettings(url) ? Glyphs.Settings
        : IsFocusPage(url) ? Palette.Glyph("focusStart")
        : (url ?? "").StartsWith(MultiUrl, StringComparison.OrdinalIgnoreCase) ? Palette.Glyph("multi")
        : (url ?? "").StartsWith(ReaderUrl, StringComparison.OrdinalIgnoreCase) ? Palette.Glyph("reader")
        : null;

    List<OmniRow> PaletteRows(string typed)
    {
        var q = typed.TrimStart()[1..];
        var rows = new List<OmniRow>();
        var top = Palette.Top(PaletteUsage);
        foreach (var c in Palette.Find(q, 9, PaletteUsage, PaletteHidden))
        {
            // Jury J1 : plus de « Action » ; le raccourci va dans sa touche, à droite (OmniPopup), l'icône dit l'action
            string sub = top.Contains(c.Id) ? "souvent" : null;
            if (c.Id == "sleepCancel" && SleepOn) sub = $"Encore {SleepLeftMinutes()} min";
            rows.Add(new OmniRow { Kind = "cmd", Title = c.Title, Sub = sub, Keys = c.Keys, Icon = Palette.Glyph(c.Id), Fill = typed, Cmd = c.Id });
        }
        if (rows.Count == 0) rows.Add(new OmniRow { Kind = "cmd", Title = "Aucune action ne correspond", Sub = "Essaie « capture », « onglet », « pri », « dodo », « qr »…", Fill = typed });
        return rows;
    }

    /// Une action de plus au compteur, enregistrée tout de suite (rien ne sort du PC).
    void PaletteRecord(string id)
    {
        Palette.Record(PaletteUsage, id);
        settings["palette.usage"] = Palette.FormatUsage(PaletteUsage);
        SaveSettings();
    }

    /// Action choisie dans la palette : la barre d'adresse reprend l'adresse de la page, puis l'action est faite.
    void RunPaletteRow(OmniRow row)
    {
        addrEdited = false;
        HideOmni();
        UpdateUi();
        if (row.Cmd == null) { addr.Box.Focus(); return; }
        if (Cur != null && !Cur.IsHome) Cur.View.Focus();
        var id = row.Cmd;
        PaletteRecord(id);
        BeginInvoke(new Action(() => { if (!IsDisposed) RunCommand(id); }));
    }

    void SendShortcut(Keys k)
    {
        var m = Message.Create(Handle, 0x0100, (IntPtr)(int)(k & Keys.KeyCode), IntPtr.Zero);
        ProcessCmdKey(ref m, k);
    }

    void RunCommand(string id)
    {
        var t = Cur;
        switch (id)
        {
            case "prayerPause": StartPrayerPause(); break;
            case "prayerResume": ResumePrayerPause(); break;
            case "prayers": ShowPrayerMenu(); break;
            case "focusStart": StartFocus(focusMinutes); break;
            case "focusStop": StopFocus(); break;
            case "newTab": _ = NewTab(); break;
            case "privateTab": _ = NewTab(priv: true); break;
            case "reopen": ReopenClosed(); break;
            case "closeTab": if (sel >= 0) CloseTab(sel); break;
            case "duplicate": if (t != null) DuplicateTab(t); break;
            case "pin": if (t != null && !t.Private) TogglePin(t); break;
            case "detach": if (sel >= 0) DetachTab(sel); break;
            case "closeDupes": CloseDuplicateTabs(); break;
            case "tidy": RangementNow(); break; // Zaki B : Features/Rangement.cs
            case "tabSearch": ShowTabSearch(); break;
            case "mute": ToggleMute(sel); break;
            case "reload": t?.View.CoreWebView2?.Reload(); break;
            case "find": SendShortcut(Keys.Control | Keys.F); break;
            case "print": SendShortcut(Keys.Control | Keys.P); break;
            case "shot": SendShortcut(Keys.Control | Keys.Shift | Keys.X); break;
            case "shotFull": SendShortcut(Keys.Control | Keys.Shift | Keys.S); break;
            case "pip": SendShortcut(Keys.Alt | Keys.P); break;
            case "reader": _ = OpenReader(); break;
            case "lens": StartLens(); break;
            case "split": SplitToggle(); break;
            case "fullscreen": ToggleF11(); break;
            case "zoomIn": ZoomStep(t, 1); break;
            case "zoomOut": ZoomStep(t, -1); break;
            case "zoomReset": ZoomStep(t, 0); break;
            case "favorite": FavoriGeste(); break;
            case "favBar": ToggleFavBar(); break;
            case "history": OpenSettings("historique"); break;
            case "downloads": MontrerTelechargements(); break;
            case "settings": OpenSettings(); break;
            case "clearData": ClearData(); break;
            case "adblock": SetAdblock(!adblock); break;
            case "multi": OpenMulti(new List<string>(), chat: true); break;
            case "qr": ToggleQrCard(fromPalette: true); break; // Features/Qr.cs
            case "sleep15": StartSleep(15); break; // Features/Couvrefeu.cs
            case "sleep30": StartSleep(30); break;
            case "sleep60": StartSleep(60); break;
            case "sleepCancel": CancelSleep(); break;
            case "curfew": OpenSettings("soiree"); break;
            case "free":
                int n = tabs.ToList().Count(x => DiscardTab(x));
                ToolMessage("Mémoire libérée", n == 0 ? "Aucun onglet inactif à libérer (épinglés, son, saisie en cours et Nur Live sont gardés)." : n == 1 ? "1 onglet libéré : il se recharge quand tu y reviens." : $"{n} onglets libérés : ils se rechargent quand tu y reviens.");
                break;
        }
    }

    // ================== Test hors écran ==================

    async Task CommandesTest(string name)
    {
        var r = new List<string>();
        void C(string what, bool ok, string d = "") => r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : ""));
        try
        {
            // Pause prière : un onglet qui « joue » (son simulé par le moteur muet des tests : on lit IsMuted)
            await NewTab("https://example.org/");
            for (int i = 0; i < 80 && Cur.Loading; i++) await Task.Delay(100);
            var a = Cur; var ca = a.View.CoreWebView2;
            ca.IsMuted = false; a.Audio = true; // comme un onglet qui joue un son
            await NewTab("https://example.com/");
            for (int i = 0; i < 80 && Cur.Loading; i++) await Task.Delay(100);
            var b = Cur; var cb = b.View.CoreWebView2;
            cb.IsMuted = true; b.Audio = true; // déjà muet à la main
            StartPrayerPause(); await Task.Delay(200);
            C("pause prière : l'onglet qui joue devient muet", ca.IsMuted && prayerMuted.Contains(a));
            C("… l'onglet déjà muet n'est pas dans la liste (il le restera après)", !prayerMuted.Contains(b));
            C("… la notification propose « Reprendre le son »", lastToolMessage == "Pause prière");
            await ShotAsync(name + "_pause");
            // la palette ne propose plus « Pause » mais « Reprendre »
            var rows = PaletteRows(">prière");
            C("palette pendant la pause : « Reprendre le son » proposé, pas « Pause »", rows.Any(x => x.Cmd == "prayerResume") && !rows.Any(x => x.Cmd == "prayerPause"), string.Join(", ", rows.Select(x => x.Cmd)));
            ResumePrayerPause(); await Task.Delay(200);
            C("reprendre : le son revient sur l'onglet coupé par la pause", !ca.IsMuted && !PrayerPaused);
            C("… l'onglet muet à la main reste muet", cb.IsMuted);

            // Palette : F2 ouvre la barre avec « > » et toutes les actions
            Activate(); await Task.Delay(200);
            SendShortcut(Keys.F2); await Task.Delay(500);
            C("F2 : la barre d'adresse s'ouvre avec « > »", addr.Box.Text == ">", addr.Box.Text);
            C("… et la liste montre des actions", omni.Visible && omni.Rows.Count > 0 && omni.Rows.All(x => x.Kind == "cmd"), $"{omni.Visible} {omni.Rows.Count}");
            await ShotAsync(name + "_palette");
            addr.Box.Text = ">capt"; await Task.Delay(300);
            C("« capt » : les deux captures, avec leur raccourci", omni.Rows.Count == 2 && omni.Rows[0].Keys == "Ctrl+Maj+X" && omni.Rows.All(x => x.Sub != "Action" && x.Icon != null), string.Join(" | ", omni.Rows.Select(x => x.Title + " " + x.Keys)));
            addr.Box.Text = ">barre fav"; await Task.Delay(300);
            bool fav = showFavBar;
            RunPaletteRow(omni.Rows[0]); await Task.Delay(500);
            C("Entrée sur « barre de favoris » : l'action est faite", showFavBar != fav, $"{fav} → {showFavBar}");
            C("… la barre d'adresse reprend l'adresse de la page", !IsPaletteText(addr.Box.Text) && !omni.Visible, addr.Box.Text);
            if (showFavBar != fav) ToggleFavBar();
            addr.Box.Focus(); addr.Box.Text = ">zzzz"; await Task.Delay(300);
            C("rien trouvé : une ligne qui l'explique, sans action", omni.Rows.Count == 1 && omni.Rows[0].Cmd == null, omni.Rows.FirstOrDefault()?.Title ?? "");
            C("aucune suggestion Google pour une commande", omniSuggest.Count == 0 || !omniSuggest.Any(s => s.StartsWith(">")));
            addrEdited = false; HideOmni(); UpdateUi();
        }
        catch (Exception ex) { C("le test a planté", false, ex.Message); }
        System.IO.File.WriteAllLines(System.IO.Path.Combine(ShotsDir, name + ".txt"), r);
    }
}
