// Soirée et journée (refonte v5, nuit du 22 déc.) : couvre-feu, minuteur de sommeil, tâche du jour, score caché.
// - Couvre-feu (désactivé par défaut) : 30 min avant le coucher, une notification douce, une seule. À l'heure, une NOUVELLE
//   navigation vers un site qui distrait (liste de la Bulle Focus) passe par la porte focus.html avec un texte de couvre-feu.
//   Fin toute seule à 4 h. Jamais Nur Live ni les pages intégrées ; une page déjà ouverte ne bouge pas.
// - Minuteur de sommeil : coupe le son des onglets qui jouent au bout de 15, 30 ou 60 min (seulement le son, comme la pause
//   prière : rien n'est rechargé). Lancé depuis l'accueil, ou tout seul à l'heure du coucher si le réglage le demande.
// - Tâche du jour : une ligne sur l'accueil, rappelée sur la porte (« Tu voulais : … »), effacée le lendemain.
// - Score caché : les scores des matchs sont masqués sur l'accueil (anti-spoiler) sauf réglage « toujours afficher ».
// Tout reste dans le dossier des données (réglages curfew.*, day.*, matches.*) : rien n'est envoyé ailleurs.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using LiteCore;

partial class BrowserForm
{
    bool curfewOn, showScore, dayDone, curfewWasApplying;
    TimeSpan curfewBed = Couvrefeu.DefaultBed, curfewDepart = Couvrefeu.DefaultDepart;
    int curfewSleepAuto; // 0 = pas de minuteur automatique à l'heure du coucher
    string curfewSkip = "", curfewWarned = "", curfewSleepKey = "", curfewUsedKey = "", dayTask = "", dayDate = "", dayPrevious = "";
    // Passes « 5 min » et minuteur de sommeil comptés en temps RÉEL écoulé (UTC) : le changement d'heure ne les allonge ni ne
    // les raccourcit d'une heure. NuitNow() (heure locale, décalable en test) ne sert qu'à l'heure affichée et au coucher.
    static DateTime Ecoule => DateTime.UtcNow;
    readonly Dictionary<string, DateTime> curfewPasses = new(StringComparer.OrdinalIgnoreCase); // fin du passe, en UTC
    readonly HashSet<string> curfewPassUsed = new(StringComparer.OrdinalIgnoreCase);
    /// Onglets allés sur un site PENDANT son passe : eux seuls retrouvent la porte à la fin.
    readonly Dictionary<BrowserTab, string> curfewPassTabs = new();
    DateTime sleepUntil = DateTime.MinValue; // en UTC
    int sleepMinutes;
    List<BrowserTab> sleepMuted;
    System.Windows.Forms.Timer nuitTimer;
    /// Décalage d'horloge pour le test hors écran (jamais en usage normal).
    TimeSpan nuitClockOffset = TimeSpan.Zero;

    DateTime NuitNow() => DateTime.Now + nuitClockOffset;
    bool CurfewApplies => Couvrefeu.Applies(NuitNow(), curfewBed, curfewOn, curfewSkip);
    /// La porte affichée est celle du couvre-feu (une Bulle Focus en cours garde la sienne, plus stricte).
    bool CurfewGateMode => !FocusOn && CurfewApplies;
    bool SleepOn => sleepUntil != DateTime.MinValue;

    void NuitInit()
    {
        nuitTimer = new System.Windows.Forms.Timer { Interval = 2000 };
        nuitTimer.Tick += (_, _) => NuitTick();
        nuitTimer.Start();
        FormClosed += (_, _) => { try { nuitTimer.Stop(); } catch { } };
    }

    void NuitLoadSettings()
    {
        string G(string k) => settings.TryGetValue(k, out var v) ? v : "";
        curfewOn = G("curfew.on") == "1";
        curfewBed = Couvrefeu.ParseBed(G("curfew.bed"));
        curfewDepart = Couvrefeu.ParseDepart(G("curfew.depart"));
        curfewSleepAuto = int.TryParse(G("curfew.sleep"), out var sl) ? Couvrefeu.CleanSleep(sl) : 0;
        curfewSkip = G("curfew.skip");
        curfewWarned = G("curfew.warned");
        // gardés pour la nuit en cours : un redémarrage ne relance ni le minuteur automatique ni un nouveau passe « 5 min »
        curfewSleepKey = G("curfew.sleepKey");
        var used = G("curfew.used").Split('|');
        curfewUsedKey = used[0];
        curfewPassUsed.Clear();
        if (used.Length > 1) foreach (var site in used[1].Split(',', StringSplitOptions.RemoveEmptyEntries)) curfewPassUsed.Add(site);
        showScore = G("matches.showScore") == "1";
        (dayTask, dayDone, dayPrevious) = TacheDuJour.ForToday(G("day.task"), G("day.date"), G("day.done") == "1", NuitNow().Date);
        dayDate = dayTask.Length > 0 ? TacheDuJour.DayKey(NuitNow()) : "";
    }

    void NuitSave()
    {
        settings["curfew.on"] = curfewOn ? "1" : "0";
        settings["curfew.bed"] = Couvrefeu.Hm(curfewBed);
        settings["curfew.depart"] = Couvrefeu.Hm(curfewDepart);
        settings["curfew.sleep"] = curfewSleepAuto.ToString();
        settings["curfew.skip"] = curfewSkip ?? "";
        settings["curfew.warned"] = curfewWarned ?? "";
        settings["curfew.sleepKey"] = curfewSleepKey ?? "";
        settings["curfew.used"] = curfewUsedKey + "|" + string.Join(",", curfewPassUsed);
        settings["matches.showScore"] = showScore ? "1" : "0";
        // la tâche d'hier pas faite reste en réglage tant qu'aucune nouvelle n'est posée : elle est proposée « Reprendre »
        if (dayTask.Length > 0 || dayPrevious.Length == 0)
        {
            settings["day.task"] = dayTask;
            settings["day.date"] = dayTask.Length > 0 ? dayDate : "";
            settings["day.done"] = dayDone ? "1" : "0";
        }
        SaveSettings();
    }

    void NuitTick()
    {
        if (IsDisposed) return;
        var now = NuitNow();
        // nouveau jour : la tâche d'hier quitte l'accueil (proposée « Reprendre » si elle n'était pas faite)
        if (dayTask.Length > 0 && dayDate != TacheDuJour.DayKey(now))
        {
            (dayTask, dayDone, dayPrevious) = TacheDuJour.ForToday(dayTask, dayDate, dayDone, now.Date);
            dayDate = dayTask.Length > 0 ? TacheDuJour.DayKey(now) : "";
            NuitRefreshPages();
        }
        // 30 min avant : une notification douce, une seule par nuit
        if (Couvrefeu.ShouldWarn(now, curfewBed, curfewOn, curfewWarned, curfewSkip))
        {
            curfewWarned = Couvrefeu.NightKey(Couvrefeu.NextStart(now, curfewBed));
            NuitSave();
            // coucher après minuit : le départ est « ce matin », pas « demain »
            var bedAt = Couvrefeu.NextStart(now, curfewBed);
            string when = bedAt.Hour < 12 ? "Départ ce matin" : "Demain départ";
            Notify("Couvre-feu dans 30 min",
                $"À {Couvrefeu.Spoken(curfewBed)}, {Couvrefeu.WarnSubject(focusSites)} par une porte. {when} à {Couvrefeu.Spoken(curfewDepart)}."); // Perf P2 : la vraie liste
        }
        bool applies = CurfewApplies;
        if (applies != curfewWasApplying)
        {
            curfewWasApplying = applies;
            curfewPasses.Clear(); curfewPassTabs.Clear();
            if (applies)
            {
                var key = Couvrefeu.CurrentOrNextKey(now, curfewBed);
                DropHeldAlerts(); // alertes gardées pendant Focus / la prière : jetées, rien ne sonne la nuit (AlertesCalmes.cs)
                // un passe par site et par NUIT : « Pas ce soir » puis « Le remettre », ou un redémarrage, n'en redonnent pas
                if (curfewUsedKey != key) { curfewPassUsed.Clear(); curfewUsedKey = key; NuitSave(); }
                if (curfewSleepAuto > 0 && !SleepOn && curfewSleepKey != key) { curfewSleepKey = key; NuitSave(); StartSleep(curfewSleepAuto, quiet: true); }
                ToolMessage("Couvre-feu", $"Jusqu’à {Couvrefeu.Spoken(Couvrefeu.End)}, les sites qui distraient passent par une porte. Nur Live et les pages ouvertes ne bougent pas." +
                    (SleepOn ? $" Son coupé dans {SleepLeftMinutes()} min." : ""));
            }
            NuitRefreshPages();
        }
        // fin d'un passe « 5 min » : les onglets allés sur ce site PENDANT le passe (barre et fenêtres détachées) retrouvent la porte ;
        // une page ouverte avant le couvre-feu ne bouge pas (promis dans le message du début)
        var real = Ecoule;
        foreach (var kv in curfewPasses.Where(kv => kv.Value <= real).ToList())
        {
            curfewPasses.Remove(kv.Key);
            var during = curfewPassTabs.Where(x => x.Value == kv.Key).Select(x => x.Key).ToList();
            foreach (var tab in during) curfewPassTabs.Remove(tab);
            if (!CurfewGateMode) continue;
            int back = 0;
            foreach (var tab in during)
            {
                if (!tabs.Contains(tab) && !detached.Any(w => w.Tab == tab)) continue; // onglet fermé entre-temps
                var c = tab.View?.CoreWebView2;
                string src = null;
                try { src = c?.Source; } catch { }
                if (c == null || IsFocusPage(src) || Bulle.MatchHost(src, new[] { kv.Key }) == null) continue;
                try { c.Navigate(Bulle.GateUrl("https://" + HomeHost, src)); back++; } catch { }
            }
            if (back > 0) ToolMessage("Tes 5 min sont finies", $"{kv.Key} repasse par la porte. Il est l’heure de dormir.");
        }
        if (SleepOn && real >= sleepUntil) SleepNow();
        // minuteur économe : toutes les 2 s seulement quand quelque chose approche (coucher, passe, sommeil), sinon toutes les 20 s
        bool busy = SleepOn || curfewPasses.Count > 0 || curfewOn && (applies || Couvrefeu.NextStart(now, curfewBed) - now <= TimeSpan.FromMinutes(35));
        int iv = busy || ShotsDir != null ? 2000 : 20000;
        if (nuitTimer != null && nuitTimer.Interval != iv) nuitTimer.Interval = iv;
    }

    // ================== Minuteur de sommeil ==================

    int SleepLeftMinutes() => SleepOn ? Math.Max(1, (int)Math.Ceiling((sleepUntil - Ecoule).TotalMinutes)) : 0;

    void StartSleep(int minutes, bool quiet = false)
    {
        minutes = Couvrefeu.CleanSleep(minutes);
        if (minutes == 0) { CancelSleep(); return; }
        sleepMinutes = minutes;
        // test hors écran : LITEBROWSER_SLEEP_SEC remplace les minutes par des secondes
        var sec = (ShotsDir != null || SmokeReport != null) && int.TryParse(Environment.GetEnvironmentVariable("LITEBROWSER_SLEEP_SEC"), out var s) && s > 0 ? s : minutes * 60;
        sleepUntil = Ecoule.AddSeconds(sec);
        if (nuitTimer != null) nuitTimer.Interval = 2000;
        if (!quiet) ToolMessage("Minuteur de sommeil", $"Le son de tes onglets sera coupé dans {minutes} min. Rien n’est fermé.");
        NuitRefreshPages();
    }

    void CancelSleep()
    {
        if (!SleepOn) return;
        sleepUntil = DateTime.MinValue;
        ToolMessage("Minuteur de sommeil", "Minuteur annulé.");
        NuitRefreshPages();
    }

    /// Coupe le son de tout ce qui joue (onglets de la barre et fenêtres détachées). Seulement le son, comme la pause prière.
    void SleepNow()
    {
        sleepUntil = DateTime.MinValue;
        sleepMuted = new List<BrowserTab>();
        foreach (var t in tabs.Concat(detached.Select(w => w.Tab)).Where(x => x != null).Distinct().ToList())
        {
            var c = t.View?.CoreWebView2;
            try
            {
                if (c == null || c.IsMuted || !(t.Audio || c.IsDocumentPlayingAudio)) continue;
                c.IsMuted = true; t.Muted = true; sleepMuted.Add(t);
            }
            catch { }
        }
        strip.Invalidate();
        int n = sleepMuted.Count;
        Trace($"Minuteur de sommeil : son coupé sur {n} onglet(s)");
        ToolMessage("Bonne nuit", n == 0 ? "Le minuteur est fini. Rien ne jouait." : n == 1 ? "Son coupé sur 1 onglet." : $"Son coupé sur {n} onglets.",
            null, n > 0 ? "Remettre le son" : null, n > 0 ? SleepRestore : null);
        NuitRefreshPages();
    }

    void SleepRestore()
    {
        var list = sleepMuted ?? new List<BrowserTab>();
        sleepMuted = null;
        int back = 0;
        foreach (var t in list)
        {
            if (GardeRemetSon(t)) { back++; continue; } // 5.4.0 : onglet gardé pour Ctrl+Maj+T (Features/Finition.Reouvrir.cs)
            var c = t.View?.CoreWebView2;
            if (c == null || !c.IsMuted) continue;
            try { c.IsMuted = false; t.Muted = false; back++; } catch { }
        }
        strip.Invalidate();
        ToolMessage("Son remis", back == 0 ? "Aucun onglet n’avait besoin de son." : back == 1 ? "1 onglet a retrouvé son son." : $"{back} onglets ont retrouvé leur son.");
    }

    // ================== Porte du couvre-feu ==================

    /// Appelé au début de chaque navigation, après la Bulle Focus : vrai si la navigation est remplacée par la porte.
    bool CurfewGate(BrowserTab t, CoreWebView2 core, CoreWebView2NavigationStartingEventArgs e)
    {
        if (!CurfewGateMode || e.IsRedirected && IsFocusPage(core.Source)) return false;
        // onglet qui va sur un site pendant son passe « 5 min » (quelle que soit la navigation) : il retrouvera la porte à la fin
        var passSite = Couvrefeu.PassSiteFor(e.Uri, curfewPasses, Ecoule);
        if (passSite != null) curfewPassTabs[t] = passSite;
        // Précédent / Suivant / Actualiser (et réveil d'un onglet libéré) : une page déjà ouverte ne passe jamais par la porte
        try { if (e.NavigationKind != CoreWebView2NavigationKind.NewDocument) return false; } catch { }
        var url = e.Uri;
        if (!Couvrefeu.ShouldGate(url, true, focusSites, curfewPasses, Ecoule, IsLocalPage(url))) return false;
        e.Cancel = true;
        var gate = Bulle.GateUrl("https://" + HomeHost, url);
        Trace($"Couvre-feu : porte devant {url}");
        BeginInvoke(new Action(() => { try { if (tabs.Contains(t) || detached.Any(w => w.Tab == t)) core.Navigate(gate); } catch { } }));
        return true;
    }

    /// Perf P2 : dernière adresse vue de chaque onglet (pour reconnaître un saut de page interne).
    readonly Dictionary<BrowserTab, string> curfewLastSrc = new();

    /// Perf P2 : YouTube, Twitch… changent de vidéo ou de chaîne sans nouvelle page (history.pushState), donc sans NavigationStarting.
    /// Pendant le couvre-feu, un saut vers une autre page d'un site de la liste passe lui aussi par la porte. La page ouverte avant
    /// reste où elle est tant qu'on n'y navigue pas. Jamais Nur Live ni le multistream (pages intégrées), jamais pendant un passe.
    void CurfewSourceChanged(BrowserTab t, CoreWebView2 core, CoreWebView2SourceChangedEventArgs e)
    {
        string src;
        try { src = core.Source; } catch { return; }
        curfewLastSrc.TryGetValue(t, out var before);
        curfewLastSrc[t] = src;
        if (curfewLastSrc.Count > tabs.Count + detached.Count + 16)
            foreach (var gone in curfewLastSrc.Keys.Where(x => !tabs.Contains(x) && !detached.Any(w => w.Tab == x)).ToList()) curfewLastSrc.Remove(gone);
        bool newDoc = true;
        try { newDoc = e.IsNewDocument; } catch { }
        if (newDoc || before == null || !CurfewGateMode) return; // une nouvelle page passe déjà par CurfewGate (NavigationStarting)
        if (IsLocalPage(src) || IsLocalPage(before)) return; // Nur Live, multistream, accueil, porte : jamais
        var passSite = Couvrefeu.PassSiteFor(src, curfewPasses, Ecoule);
        if (passSite != null) { curfewPassTabs[t] = passSite; return; } // il retrouvera la porte à la fin de ses 5 min
        if (!Couvrefeu.ShouldGateInternal(before, src, true, focusSites, curfewPasses, Ecoule)) return;
        var gate = Bulle.GateUrl("https://" + HomeHost, src);
        curfewInternalGates++;
        Trace($"Couvre-feu : porte devant {src} (navigation interne depuis {before})");
        // location.replace : la porte prend la place de la vidéo cliquée dans l'historique, et « Revenir » ramène à la page d'avant
        BeginInvoke(new Action(async () =>
        {
            try
            {
                if (!tabs.Contains(t) && !detached.Any(w => w.Tab == t)) return;
                await core.ExecuteScriptAsync("location.replace(" + JsonSerializer.Serialize(gate) + ")");
                await Task.Delay(1500);
                if (core.Source == src) core.Navigate(gate); // page figée qui n'exécute plus de script : la porte quand même
            }
            catch { }
        }));
    }
    int curfewInternalGates; // pour le test hors écran

    // ================== Données des pages ==================

    object NuitHomeData()
    {
        var now = NuitNow();
        bool applies = CurfewApplies;
        bool skipped = curfewOn && curfewSkip == Couvrefeu.CurrentOrNextKey(now, curfewBed);
        return new
        {
            type = "nuit",
            curfew = new
            {
                on = curfewOn,
                bed = Couvrefeu.Hm(curfewBed),
                bedText = Couvrefeu.Spoken(curfewBed),
                departText = Couvrefeu.Spoken(curfewDepart),
                depart = Couvrefeu.Hm(curfewDepart), // Perf P3 : repère « Départ 05:00 » sur l'arc de nuit
                endText = Couvrefeu.Spoken(Couvrefeu.End),
                active = applies,
                skipped,
            },
            sleep = new { on = SleepOn, leftMs = SleepOn ? (long)Math.Max(0, (sleepUntil - Ecoule).TotalMilliseconds) : 0, minutes = sleepMinutes, choices = Couvrefeu.SleepChoices },
            task = new { text = dayTask, done = dayDone, previous = dayPrevious },
            showScore,
        };
    }

    object NuitGateData(CoreWebView2 core)
    {
        var target = Bulle.TargetFromGate(core.Source);
        var site = Bulle.MatchHost(target, focusSites) ?? "";
        bool mode = CurfewGateMode;
        return new
        {
            type = "nuitGate",
            curfew = mode ? new { text = Couvrefeu.GateText(NuitNow(), curfewDepart), endText = Couvrefeu.Spoken(Couvrefeu.End), passUsed = curfewPassUsed.Contains(site), site } : null,
            task = dayTask.Length > 0 && !dayDone ? dayTask : "",
        };
    }

    object NuitSettingsData() => new
    {
        type = "nuitSettings",
        curfew = curfewOn,
        bed = Couvrefeu.Hm(curfewBed),
        depart = Couvrefeu.Hm(curfewDepart),
        sleep = curfewSleepAuto,
        showScore,
    };

    void NuitPost(CoreWebView2 core, object data)
    {
        try { core.PostWebMessageAsJson(JsonSerializer.Serialize(data)); } catch { }
    }

    /// Renvoie l'état soirée / journée à l'accueil, aux portes et aux Réglages ouverts.
    void NuitRefreshPages()
    {
        foreach (var t in tabs.Concat(detached.Select(w => w.Tab)).Where(x => x != null).Distinct())
        {
            var c = t.View?.CoreWebView2;
            if (c == null) continue;
            string src;
            try { src = c.Source; } catch { continue; }
            if (IsHome(src)) NuitPost(c, NuitHomeData());
            else if (IsFocusPage(src)) { NuitPost(c, NuitGateData(c)); SendFocusData(c); }
            else if (IsSettings(src)) NuitPost(c, NuitSettingsData());
        }
    }

    // ================== Messages des pages ==================

    /// Messages de l'accueil, de la porte et des Réglages pour la soirée / journée. Vrai si le message est traité ici.
    /// « ready » renvoie nos données puis laisse passer (faux) : l'accueil, la porte et les Réglages reçoivent aussi les leurs.
    bool HandleNuitMessage(CoreWebView2 core, BrowserTab t, string type, JsonElement root)
    {
        string src;
        try { src = core.Source; } catch { return false; }
        bool fromHome = IsHome(src), fromGate = IsFocusPage(src), fromSettings = IsSettings(src);
        if (!fromHome && !fromGate && !fromSettings) return false;
        string Str(string n) => root.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        bool Bool(string n) => root.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
        int Int(string n) => root.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : 0;

        if (type == "ready" || type == "nuitReady")
        {
            if (fromHome) NuitPost(core, NuitHomeData());
            else if (fromGate) NuitPost(core, NuitGateData(core));
            else NuitPost(core, NuitSettingsData());
            return type == "nuitReady";
        }

        if (fromHome)
        {
            var now = NuitNow();
            switch (type)
            {
                case "nuitCurfew":
                    curfewOn = Bool("on");
                    if (curfewOn && curfewSkip == Couvrefeu.CurrentOrNextKey(now, curfewBed)) curfewSkip = "";
                    NuitSave(); NuitRefreshPages(); RefreshSettingsNuit();
                    ToolMessage("Couvre-feu", curfewOn
                        ? $"Activé : à {Couvrefeu.Spoken(curfewBed)}, les sites qui distraient passent par une porte jusqu’à 4 h. Une notification 30 min avant."
                        : "Désactivé. Tu peux le remettre depuis l’accueil ou les Réglages.");
                    NuitTick();
                    return true;
                case "nuitSkip":
                    curfewSkip = Bool("skip") ? Couvrefeu.CurrentOrNextKey(now, curfewBed) : "";
                    NuitSave(); NuitRefreshPages(); NuitTick();
                    return true;
                case "nuitSleep":
                    if (Int("minutes") > 0) StartSleep(Int("minutes")); else CancelSleep();
                    return true;
                case "dayTask":
                {
                    var text = TacheDuJour.Clean(Str("text"));
                    dayTask = text; dayDone = false; dayDate = text.Length > 0 ? TacheDuJour.DayKey(now) : "";
                    if (text.Length > 0) dayPrevious = "";
                    NuitSave(); NuitRefreshPages();
                    return true;
                }
                case "dayResume":
                    if (dayPrevious.Length > 0) { dayTask = dayPrevious; dayPrevious = ""; dayDone = false; dayDate = TacheDuJour.DayKey(now); NuitSave(); }
                    NuitRefreshPages();
                    return true;
                case "dayForget":
                    dayPrevious = ""; dayTask = ""; dayDone = false; dayDate = "";
                    NuitSave(); NuitRefreshPages();
                    return true;
                case "dayDone":
                    if (dayTask.Length > 0) { dayDone = Bool("done"); NuitSave(); }
                    NuitRefreshPages();
                    return true;
            }
            return false;
        }

        if (fromGate)
        {
            if (!CurfewGateMode)
            {
                // couvre-feu fini (4 h) ou levé pendant que la porte était affichée : « Ouvrir le site » de la porte Focus suffit
                if (type == "curfewSkip") { var tg = Bulle.TargetFromGate(src); if (tg != null && !FocusOn) core.Navigate(tg); return true; }
                return false;
            }
            var target = Bulle.TargetFromGate(src);
            switch (type)
            {
                case "focusPass":
                {
                    var site = Bulle.MatchHost(target, focusSites);
                    if (target == null || site == null) return true;
                    if (curfewPassUsed.Contains(site)) { NuitPost(core, NuitGateData(core)); return true; } // un seul passe par site et par nuit
                    curfewPasses[site] = Ecoule.AddMinutes(Couvrefeu.PassMinutes);
                    curfewPassUsed.Add(site);
                    curfewPassTabs[t] = site;
                    Trace($"Couvre-feu : 5 min accordées à {site}");
                    core.Navigate(target);
                    return true;
                }
                case "curfewSkip":
                    curfewSkip = Couvrefeu.CurrentOrNextKey(NuitNow(), curfewBed);
                    NuitSave();
                    // curfewPassUsed reste : « Le remettre » ne redonne pas de passe cette nuit (voir NuitTick)
                    curfewWasApplying = false; curfewPasses.Clear(); curfewPassTabs.Clear();
                    ToolMessage("Couvre-feu levé pour ce soir", $"Il revient demain à {Couvrefeu.Spoken(curfewBed)}.");
                    NuitRefreshPages();
                    if (target != null) core.Navigate(target);
                    return true;
                case "focusGo": // la porte croit la bulle finie : pendant le couvre-feu, le site reste derrière la porte
                case "focusStop": // pas de bulle à arrêter : la porte du couvre-feu n'a pas ce lien
                    NuitPost(core, NuitGateData(core));
                    return true;
            }
            return false; // focusBack : « Revenir à ce que je faisais » de la Bulle Focus
        }

        // Réglages : clés « nuit.* » (le reste va à ApplySetting de Program.cs)
        if (type != "set") return false;
        var key = Str("key");
        if (key == null || !key.StartsWith("nuit.")) return false;
        var val = root.TryGetProperty("value", out var vv) ? vv : default;
        string S() => val.ValueKind == JsonValueKind.String ? val.GetString() : null;
        switch (key)
        {
            case "nuit.curfew": curfewOn = val.ValueKind == JsonValueKind.True; if (curfewOn) curfewSkip = ""; break;
            case "nuit.bed": curfewBed = Couvrefeu.ParseBed(S()); curfewWarned = ""; break;
            case "nuit.depart": curfewDepart = Couvrefeu.ParseDepart(S()); break;
            case "nuit.sleep": curfewSleepAuto = Couvrefeu.CleanSleep(val.ValueKind == JsonValueKind.Number && val.TryGetInt32(out var sm) ? sm : 0); break;
            case "nuit.showScore": showScore = val.ValueKind == JsonValueKind.True; break;
            default: return true;
        }
        NuitSave();
        NuitRefreshPages();
        NuitTick();
        return true;
    }

    void RefreshSettingsNuit()
    {
        foreach (var t in tabs)
        {
            var c = t.View?.CoreWebView2;
            if (c != null && IsSettings(c.Source)) NuitPost(c, NuitSettingsData());
        }
    }

    // ================== Test hors écran : « nom=nuit » ==================

    async Task NuitTest(string name)
    {
        var r = new List<string>();
        void C(string what, bool ok, string d = "") => r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : ""));
        async Task Wait(Func<bool> cond, int ms = 8000) { for (int i = 0; i < ms / 100 && !cond(); i++) await Task.Delay(100); }
        async Task<string> Js(CoreWebView2 c, string s) { var p = c.ExecuteScriptAsync(s); return await Task.WhenAny(p, Task.Delay(4000)) == p ? p.Result : "(pas de réponse)"; }
        bool wasOn = curfewOn; var wasBed = curfewBed; string wasSkip = curfewSkip, wasTask = dayTask, wasDate = dayDate; bool wasDone = dayDone, wasScore = showScore;
        var wasSites = focusSites;
        try
        {
            if (FocusOn) StopFocus();
            // ---- accueil : tâche du jour et ligne du couvre-feu ----
            await NewTab(HomeUrl);
            await Wait(() => homeReadyFor(Cur));
            await Task.Delay(800);
            var home = Cur.View.CoreWebView2;
            curfewOn = false; showScore = false; dayTask = ""; dayDone = false; dayPrevious = ""; NuitRefreshPages(); await Task.Delay(400);
            var line = await Js(home, "document.getElementById('nuit').textContent");
            C("couvre-feu désactivé par défaut : la ligne propose de l'activer", line.Contains("Activer"), line);
            await Js(home, "(() => { const i = document.getElementById('dtIn'); i.value = 'réviser le chapitre 3'; i.form.requestSubmit(); })()");
            await Wait(() => dayTask.Length > 0);
            C("tâche du jour posée depuis l'accueil", dayTask == "réviser le chapitre 3" && dayDate == TacheDuJour.DayKey(NuitNow()), dayTask);
            await Task.Delay(400);
            await ShotAsync(name + "_accueil");
            await Js(home, "document.querySelector('[data-day-done]').click()");
            await Wait(() => dayDone);
            C("« Fait » la marque faite", dayDone);
            await Js(home, "document.querySelector('[data-day-done]').click()");
            await Wait(() => !dayDone);
            C("un 2e clic la remet à faire", !dayDone);

            // ---- score caché (faux match en direct) ----
            await Js(home, "render({ m8: { updated: Date.now(), matches: [{ id: 'nuit-test', game: 'valorant', gameLabel: 'Valorant', gameShort: 'VAL', ts: Math.floor(Date.now() / 1000) - 600, status: 'live', opp: 'Équipe Test', oppShort: 'TST', tournament: 'Test', score: '2-1', url: '#' }] } })");
            await Task.Delay(500);
            var txt = await Js(home, "document.getElementById('matches').innerText + ' | ' + document.getElementById('now').innerText");
            C("score masqué par défaut (liste et carte « Maintenant »)", !txt.Contains("2-1") && txt.Contains("Afficher le score"), txt);
            await Js(home, "document.querySelector('#matches [data-score]').click()");
            await Task.Delay(300);
            txt = await Js(home, "document.getElementById('matches').innerText");
            C("« Afficher le score » le révèle pour ce match", txt.Contains("2-1"), txt);
            showScore = true; NuitRefreshPages(); await Task.Delay(400);
            txt = await Js(home, "document.getElementById('now').innerText");
            C("réglage « toujours afficher » : score visible", txt.Contains("2-1"), txt);

            // ---- couvre-feu : horloge truquée à 22:00 ----
            nuitClockOffset = DateTime.Today.AddHours(22) - DateTime.Now;
            curfewOn = true; curfewBed = Couvrefeu.DefaultBed; curfewSkip = ""; NuitSave(); NuitTick(); await Task.Delay(300);
            C("22:00 : couvre-feu appliqué", CurfewApplies && CurfewGateMode);
            await NewTab("https://example.com/");
            await Wait(() => !Cur.Loading && Cur.View.CoreWebView2?.Source?.Contains("example.com") == true); // la page d'avant doit être chargée
            await Task.Delay(300);
            var core = Cur.View.CoreWebView2;
            core.Navigate("https://www.youtube.com/watch?v=dQw4w9WgXcQ");
            await Wait(() => IsFocusPage(core.Source)); await Task.Delay(1200);
            C("YouTube après 21 h 30 : la porte s'affiche", IsFocusPage(core.Source), core.Source);
            var gate = await Js(core, "document.getElementById('t').textContent + ' | ' + document.getElementById('intent').textContent");
            C("… avec le texte du couvre-feu", gate.Contains("Couvre-feu : il est 22 h") && gate.Contains("départ à 5 h"), gate);
            C("… et la tâche du jour (« Tu voulais : … »)", gate.Contains("Tu voulais") && gate.Contains("chapitre 3"), gate);
            await ShotAsync(name + "_porte");
            await Js(core, "document.getElementById('back').click()");
            await Wait(() => core.Source.Contains("example.com"));
            C("« Revenir » : retour à la page d'avant", core.Source.Contains("example.com"), core.Source);

            // ---- Perf P2 : navigation interne (history.pushState, comme YouTube et Twitch) ----
            // règle de test : example.com entre dans la liste ; la page example.com, ouverte avant, simule une vidéo déjà ouverte
            focusSites = new List<string>(wasSites) { "example.com" };
            await Task.Delay(800);
            C("navigation interne : la page déjà ouverte ne bouge pas", core.Source.StartsWith("https://example.com/") && !IsFocusPage(core.Source), core.Source);
            int gatesBefore = curfewInternalGates;
            await Js(core, "history.pushState({}, '', '#ancre')");
            await Task.Delay(900);
            C("… une ancre (#) ne compte pas", curfewInternalGates == gatesBefore && !IsFocusPage(core.Source), core.Source);
            await Js(core, "history.pushState({}, '', '/autre-video')");
            await Wait(() => IsFocusPage(core.Source)); await Task.Delay(800);
            C("… pushState vers une autre page du site : la porte s'affiche", IsFocusPage(core.Source) && Bulle.TargetFromGate(core.Source) == "https://example.com/autre-video", core.Source);
            gate = await Js(core, "document.getElementById('t').textContent");
            C("… avec le texte du couvre-feu", gate.Contains("Couvre-feu"), gate);
            await ShotAsync(name + "_porte_interne");
            await Js(core, "document.getElementById('back').click()");
            await Wait(() => !IsFocusPage(core.Source) && core.Source.Contains("example.com")); await Task.Delay(400);
            C("… « Revenir » ramène à la page d'avant, pas à la page cliquée", core.Source.StartsWith("https://example.com/") && !core.Source.Contains("autre-video") && !IsFocusPage(core.Source), core.Source);
            curfewPasses["example.com"] = Ecoule.AddMinutes(5);
            gatesBefore = curfewInternalGates;
            await Js(core, "history.pushState({}, '', '/pendant-le-passe')");
            await Task.Delay(1200);
            C("… pendant un passe « 5 min » : pas de porte, l'onglet est retenu pour la fin du passe",
                curfewInternalGates == gatesBefore && core.Source.EndsWith("/pendant-le-passe") && curfewPassTabs.TryGetValue(Cur, out var ps) && ps == "example.com", core.Source);
            curfewPasses.Clear(); curfewPassTabs.Clear();
            focusSites = wasSites;
            C("préavis : les 2 premiers sites de la vraie liste", Couvrefeu.WarnSubject(focusSites).StartsWith(Couvrefeu.SiteName(focusSites.FirstOrDefault() ?? "")) , Couvrefeu.WarnSubject(focusSites));

            core.Navigate(MultiUrl);
            await Wait(() => core.Source.StartsWith(MultiUrl));
            C("une page intégrée ne passe jamais par la porte", core.Source.StartsWith(MultiUrl), core.Source);
            core.Navigate("https://www.twitch.tv/gentlemates");
            await Wait(() => IsFocusPage(core.Source)); await Task.Delay(800);
            await Js(core, "document.getElementById('curfewSkip').click()");
            await Wait(() => core.Source.Contains("twitch.tv") && !IsFocusPage(core.Source), 12000);
            C("« Lever le couvre-feu ce soir » : le site s'ouvre", core.Source.Contains("twitch.tv") && !IsFocusPage(core.Source), core.Source);
            C("… et le couvre-feu ne s'applique plus cette nuit", !CurfewApplies);
            curfewSkip = ""; curfewOn = false; NuitTick();
            core.Navigate("https://www.youtube.com/");
            await Wait(() => core.Source.Contains("youtube.com")); await Task.Delay(500);
            C("couvre-feu désactivé : YouTube s'ouvre directement", core.Source.Contains("youtube.com") && !IsFocusPage(core.Source), core.Source);

            // ---- minuteur de sommeil ----
            StartSleep(15, quiet: true);
            C("minuteur lancé : 15 min", SleepOn && SleepLeftMinutes() is > 0 and <= 15, SleepLeftMinutes().ToString());
            sleepUntil = Ecoule.AddSeconds(-1); NuitTick();
            C("à la fin : son coupé, message « Bonne nuit »", !SleepOn && lastToolMessage == "Bonne nuit", lastToolMessage ?? "");
        }
        catch (Exception ex) { C("le test a planté", false, ex.ToString()); }
        finally
        {
            nuitClockOffset = TimeSpan.Zero; sleepUntil = DateTime.MinValue; focusSites = wasSites; curfewPasses.Clear(); curfewPassTabs.Clear();
            curfewOn = wasOn; curfewBed = wasBed; curfewSkip = wasSkip; dayTask = wasTask; dayDate = wasDate; dayDone = wasDone; showScore = wasScore;
            NuitSave(); NuitRefreshPages();
        }
        System.IO.File.WriteAllLines(System.IO.Path.Combine(ShotsDir, name + ".txt"), r);
    }
}
