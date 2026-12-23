// Passe « Inégalable », lot L1 : défauts prouvés par la testeuse (horaires d'hier, hors ligne, Ctrl+W en rafale, compte à rebours,
// double clic sur la pause prière, arc du jour en fenêtre étroite, temps de la Bulle Focus, compteur de blocage, hub lent, champ de saisie).
// Ce fichier : le test hors écran « nom=fiabilite » (et ses variantes « fiabilite-hl » hors ligne, « fiabilite-hub » hub lent).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using LiteCore;

partial class BrowserForm
{
    // ================== 1 · 4 · pastille de la tête ==================

    System.Windows.Forms.Timer pastilleMinute;

    /// Horaires d'un jour passé encore en mémoire (pas de réseau ni de Sanctuary depuis minuit) : la tête le dit, sans compte à rebours.
    void PastillePerimee()
    {
        var lib = Prayers.LibelleAncien(prayerDay, PrieresMaintenant);
        prayerChip.Text = char.ToUpper(lib[0]) + lib[1..] + " · en attente";
        prayerChip.Subtle = true;
        tip.SetToolTip(prayerChip, $"Ce sont les {lib}{(string.IsNullOrEmpty(prayerDay.City) ? "" : " (" + prayerDay.City + ")")} : ni réseau ni Sanctuary depuis minuit.\nLes horaires du jour s'affichent dès qu'ils arrivent.");
        RecueilPastille(TimeSpan.FromDays(1)); // ni trait des 15 min, ni recueil sur des heures d'un autre jour
        pastilleMinute?.Stop();
        prayerChip.Tag = "on";
        prayerChip.Invalidate();
        LayoutToolbar();
    }

    /// La pastille change de minute pile quand le compte à rebours de l'accueil change (au lieu d'attendre le tour de 20 s).
    void PastilleAuChangement(TimeSpan left)
    {
        if (pastilleMinute == null)
        {
            pastilleMinute = new System.Windows.Forms.Timer();
            pastilleMinute.Tick += (_, _) => { pastilleMinute.Stop(); if (!IsDisposed) UpdatePrayerChip(); };
            Disposed += (_, _) => pastilleMinute?.Dispose();
        }
        pastilleMinute.Stop();
        if (left <= TimeSpan.Zero || left > TimeSpan.FromMinutes(61)) return;
        pastilleMinute.Interval = Math.Max(50, (int)Compte.ProchainChangement(left).TotalMilliseconds + 40);
        pastilleMinute.Start();
    }

    // ================== 2 · 10 · horaires gardés sur le disque, hub lent ==================

    /// « ok », « lent » (pas de réponse en 8 s), « ferme » (connexion refusée), « perime » (pas les horaires du jour) ; null = jamais lu.
    string hubEtat;
    /// Dernière lecture du calcul ratée faute de réseau (la ville est connue).
    bool prayersHorsLigne;

    /// Horloge des horaires (cache, hub). null = l'heure du PC ; le test hors écran la règle pour vérifier 3 h, 14 h, 21 h, 23 h 50 et minuit passé.
    Func<DateTime> prieresHorloge;
    DateTime PrieresMaintenant => prieresHorloge?.Invoke() ?? DateTime.Now;

    sealed class HorsLigneException : Exception { public HorsLigneException(string m) : base(m) { } }

    string CacheChemin => Path.Combine(dataDir, PrieresCache.Fichier);

    void CacheGarder(PrayerDay day, string sorte, string cle)
    {
        if (SmokeReport != null || day == null) return;
        try
        {
            string old = File.Exists(CacheChemin) ? File.ReadAllText(CacheChemin) : "";
            var tmp = CacheChemin + ".tmp";
            File.WriteAllText(tmp, PrieresCache.Ajouter(old, day, sorte, cle, PrieresMaintenant.Date));
            File.Move(tmp, CacheChemin, true);
        }
        catch { }
    }

    PrayerDay CacheLire(DateTime date, string sorte, string cle)
    {
        try { return File.Exists(CacheChemin) ? PrieresCache.Lire(File.ReadAllText(CacheChemin), date, sorte, cle) : null; } catch { return null; }
    }

    /// Calcul (API Aladhan, méthode et ville réglées). En ligne : aujourd'hui et demain sont gardés sur le disque.
    /// Hors ligne : le jour gardé est servi (« Hors ligne : horaires calculés pour <ville> ») ; sinon HorsLigneException.
    async Task<PrayerDay> PrieresCalcul()
    {
        var cle = PrieresCache.Cle(prayerLat, prayerLon, prayerMethod);
        var today = PrieresMaintenant.Date;
        try
        {
            var day = await Prayers.FetchAsync(today, prayerLat, prayerLon, prayerMethod, prayerCity);
            prayersHorsLigne = false;
            CacheGarder(day, "calc", cle);
            if (SmokeReport == null && CacheLire(today.AddDays(1), "calc", cle) == null)
                try { CacheGarder(await Prayers.FetchAsync(today.AddDays(1), prayerLat, prayerLon, prayerMethod, prayerCity), "calc", cle); } catch { } // le Fajr d'après minuit, même sans réseau
            return day;
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or IOException)
        {
            prayersHorsLigne = true;
            var ville = string.IsNullOrEmpty(prayerCity) ? "ta ville" : prayerCity;
            if (CacheLire(today, "calc", cle) is PrayerDay c)
            {
                c.Source = "Hors ligne : horaires calculés pour " + ville;
                if (string.IsNullOrEmpty(c.City)) c.City = prayerCity;
                return c;
            }
            throw new HorsLigneException($"Hors ligne : horaires indisponibles pour {ville}. Nouvel essai dans quelques minutes.");
        }
    }

    /// Hub lent ou muet : ses horaires du jour restent (en mémoire, sinon ceux gardés sur le disque) au lieu du calcul.
    bool HubGarde()
    {
        if (HubPrieres.Garder(prayerDay, PrieresMaintenant)) { prayerError = null; return true; }
        if (CacheLire(PrieresMaintenant.Date, "hub", "") is PrayerDay garde) { prayerDay = garde; prayerError = null; return true; }
        return false;
    }

    // ================== L5 · le vrai Fajr de demain ==================

    /// Accroche au jour affiché les horaires du lendemain déjà connus (même source que le jour) : Prayers.Suivante en tire le Fajr
    /// d'après ʿIshāʾ, la page le reçoit (HomePrayers.demain). Rien de connu : null, et l'heure d'aujourd'hui est dite comme telle.
    void PrieresLendemain()
    {
        var day = prayerDay;
        if (day == null) return;
        try { day.Lendemain = ChercherLendemain(day, day.Date.Date.AddDays(1)); } catch { day.Lendemain = null; }
    }

    PrayerDay ChercherLendemain(PrayerDay day, DateTime demain)
    {
        string Lire(string path) { try { return File.Exists(path) ? File.ReadAllText(path) : null; } catch { return null; } }
        if ((day.Source ?? "").StartsWith("Sanctuary"))
        {
            // hub : ses horaires de demain s'il les a déjà donnés ; sinon le calendrier de la mosquée gardé par Sanctuary,
            // seulement s'il donne aujourd'hui exactement les heures du hub (même mosquée, mêmes réglages)
            if (CacheLire(demain, "hub", "") is PrayerDay h) return h;
            foreach (var (path, label) in MosqueCalendarFiles())
            {
                var json = Lire(path);
                if (Prayers.MemesHeures(Mawaqit.FromCalendar(json, day.Date, null, label), day) && Mawaqit.FromCalendar(json, demain, null, label) is PrayerDay c) return c;
            }
            return null;
        }
        var offsets = PrayerAdjust.ParseOffsets(prayerOffsets);
        if (prayerSource == "mosque" && !string.IsNullOrEmpty(prayerMosque))
        {
            var slug = Mawaqit.SlugOf(prayerMosque);
            foreach (var (path, label) in MosqueCalendarFiles())
                if (Mawaqit.FromCalendar(Lire(path), demain, slug, label) is PrayerDay c) return PrayerAdjust.Apply(c, offsets);
            return null;
        }
        if (double.IsNaN(prayerLat)) return null;
        return PrayerAdjust.Apply(CacheLire(demain, "calc", PrieresCache.Cle(prayerLat, prayerLon, prayerMethod)), offsets);
    }

    /// Minuit passé : le lendemain déjà connu devient le jour tout de suite (même heure à 23 h 59 et à 0 h 01), puis on relit.
    bool PrieresMinuit(DateTime now)
    {
        var j = Prayers.DuMoment(prayerDay, now);
        if (ReferenceEquals(j, prayerDay)) return false;
        prayerDay = j;
        PrieresLendemain();
        lastPrayerTry = DateTime.Now;
        if (!prayerBusy) _ = RefreshPrayers(); // nouveau jour : nouvelle lecture, comme avant (le relais ne dure que le temps de la relire)
        return true;
    }

    /// Pied de la carte Prières de l'accueil : d'où viennent les horaires affichés, sans rien annoncer de faux.
    string PrieresSourceLibelle()
    {
        if (prayerDay == null) return null;
        var src = prayerDay.Source ?? "";
        if (src.StartsWith("Sanctuary"))
            return src + (hubEtat is "ok" or null ? "" : hubEtat == "ferme" ? " · gardés, Sanctuary fermé" : " · gardés, Sanctuary ne répond pas");
        if (src.StartsWith("Hors ligne")) return src;
        if (prayerSource == "mosque") return "Mosquée" + (string.IsNullOrEmpty(prayerMosqueName) ? "" : " · " + prayerMosqueName);
        var methode = Prayers.Methods.FirstOrDefault(x => x.Id == prayerMethod).Name ?? "méthode " + prayerMethod;
        return (prayerSource == "sanctuary" ? HubPrieres.Repli(hubEtat) : "Calcul · ") + methode;
    }

    // ================== 3 · Ctrl+W en rafale, onglets fermés gardés ==================

    long dernierCtrlW;

    /// Ctrl+W / Ctrl+F4 : ferme l'onglet. Sur le dernier onglet, une rafale (touche répétée, ou moins de 600 ms après le Ctrl+W
    /// précédent) laisse un onglet d'accueil au lieu de fermer la fenêtre. Un Ctrl+W isolé ferme la fenêtre comme avant.
    void FermerParClavier(bool repetition)
    {
        long now = Environment.TickCount64, avant = dernierCtrlW;
        dernierCtrlW = now;
        BeginInvoke(new Action(() =>
        {
            if (IsDisposed || tabs.Count == 0) return;
            if (!FermetureRafale.GarderFenetre(tabs.Count, repetition, now, avant)) { CloseTab(sel); return; }
            if (Cur?.IsHome == true && !Cur.Private) return; // déjà l'accueil : rien à fermer
            var vieux = Cur;
            _ = NewTab(); // l'accueil d'abord (ajouté tout de suite), puis l'ancien onglet se ferme, rouvrable par Ctrl+Maj+T
            CloseTab(tabs.IndexOf(vieux));
        }));
    }

    /// Onglets fermés relus dans la session au démarrage : Ctrl+Maj+T les rend même après une relance.
    void ChargerFermesAuDemarrage()
    {
        if (SmokeReport != null) return;
        try { if (File.Exists(sessionPath)) ChargerFermes(File.ReadAllText(sessionPath)); } catch { }
    }

    void ChargerFermes(string texte)
    {
        foreach (var u in Session.ParseClosed(texte)) if (!closedTabs.Contains(u)) closedTabs.Add(u);
    }

    // ================== 5 · pause prière de l'accueil ==================

    long dernierClicPause;

    void PausePriereDepuisAccueil(JsonElement root)
    {
        bool? voulu = root.TryGetProperty("on", out var o) && o.ValueKind is JsonValueKind.True or JsonValueKind.False ? o.GetBoolean() : null;
        long now = Environment.TickCount64;
        var d = PausePriereClic.Decider(voulu, PrayerPaused, now, dernierClicPause);
        if (d == null) return;
        dernierClicPause = now;
        if (d == true) StartPrayerPause(); else ResumePrayerPause();
    }

    // ---- aides du test
    List<string> FermesDeSession(string txt) => Session.ParseClosed(txt);
    static string DansTexte(TimeSpan left) => Compte.Dans(left);
    static string ResteFocus(TimeSpan left) => Bulle.Reste(left);
    static void ChampFocusTest(TextBox b, bool on) { if (b.Parent?.Controls.OfType<CadreChamp>().FirstOrDefault(c => c.Champ == b) is CadreChamp c) c.FocusPourTest = on; }

    // ================== Test hors écran : « nom=fiabilite » ==================

    async Task FiabiliteTest(string name, string kind)
    {
        var r = new List<string>();
        void C(string what, bool ok, string d = "") { r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : "")); Flush(); }
        void I(string what) { r.Add("INFO  " + what); Flush(); }
        void Flush() { try { File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r); } catch { } }
        async Task<string> Js(CoreWebView2 c, string s)
        {
            if (c == null) return "";
            var p = c.ExecuteScriptAsync(s);
            if (await Task.WhenAny(p, Task.Delay(5000)) != p) return "";
            try { return JsonSerializer.Deserialize<string>(p.Result) ?? ""; } catch { return p.Result ?? ""; }
        }
        async Task<bool> Until(Func<bool> f, int ms = 8000) { var sw = Stopwatch.StartNew(); while (sw.ElapsedMilliseconds < ms) { if (f()) return true; await Task.Delay(20); } return f(); }
        // journée de test : la prochaine prière (Asr) tombe dans « dans » (minute pile), les autres autour
        static PrayerDay Jour(DateTime date, TimeSpan dans)
        {
            var now = DateTime.Now; var nx = now + dans;
            var b = new DateTime(nx.Year, nx.Month, nx.Day, nx.Hour, nx.Minute, 0) - now.Date;
            static TimeSpan M(TimeSpan t) { int m = (((int)t.TotalMinutes % 1440) + 1440) % 1440; return new TimeSpan(m / 60, m % 60, 0); }
            return new PrayerDay
            {
                Date = date, City = "Ville de test", Hijri = "", Source = "calcul (test)",
                Times = new() { ("Fajr", "Fajr", M(b - TimeSpan.FromHours(8))), ("Sunrise", "Lever du soleil", M(b - TimeSpan.FromHours(7))), ("Dhuhr", "Dhuhr", M(b - TimeSpan.FromHours(3))),
                    ("Asr", "Asr", M(b)), ("Maghrib", "Maghrib", M(b + TimeSpan.FromMinutes(150))), ("Isha", "Isha", M(b + TimeSpan.FromMinutes(260))) },
            };
        }
        CoreWebView2 HomeCore() => tabs.FirstOrDefault(t => t.IsHome && t.View.CoreWebView2 != null)?.View.CoreWebView2;
        try
        {
            shotsPrefix = name;
            if (kind == "fiabilite-hl") { await FiabiliteHorsLigne(C, I, Js); return; }
            if (kind == "fiabilite-hub") { await FiabiliteHub(C, I, Js); return; }

            await NewTab(HomeUrl);
            await Until(() => Cur?.Loading == false, 8000); await Task.Delay(1500);
            var home = Core;

            // ---- 4 · compte à rebours : mêmes minutes dans la tête, sa bulle et l'accueil (mesuré au milieu d'une minute)
            foreach (var (label, dans) in new[] { ("32 min", TimeSpan.FromMinutes(32)), ("4 min", TimeSpan.FromMinutes(4)) })
            {
                while (DateTime.Now.Second < 20 || DateTime.Now.Second > 40) await Task.Delay(200);
                prayerDay = Jour(DateTime.Today, dans); lastPrayerTry = DateTime.Now;
                UpdatePrayerChip(); RefreshHomeTabs(); await Task.Delay(1200);
                var chip = prayerChip.Text; var bulle = tip.GetToolTip(prayerChip) ?? "";
                var h = await Js(home, "JSON.stringify({ cd: (document.querySelector('#now .cdn')||{}).textContent || '', card: (document.querySelector('#prayers .pnext')||{}).innerText || '' })");
                string Min(string s, string re) { var m = Regex.Match(s, re); return m.Success ? m.Groups[1].Value : "?"; }
                string mTete = Min(chip, "(\\d+) min"), mBulle = Min(bulle, "dans (\\d+) min"), mCarte = Min(h, "dans (\\d+) min"), mNow = Min(h.Replace("\\u00a0", " ").Replace("\u00a0", " "), "\"cd\":\"(\\d+)[ :]");
                I($"{label} à {DateTime.Now:HH:mm:ss} · tête « {chip} » · bulle « {bulle.Replace("\n", " / ")} » · accueil {h}");
                C($"4 · {label} : mêmes minutes dans la tête, sa bulle, la carte Prières et « Maintenant »", mTete == mBulle && mBulle == mCarte && mCarte == mNow,
                    $"tête {mTete} · bulle {mBulle} · carte {mCarte} · maintenant {mNow}");
                if (label == "4 min") await ShotAsync(name + "_4_tete_accueil_meme_instant");
            }

            // ---- 1 · horaires d'hier gardés (après minuit sans réseau ni hub) : jamais une prière passée annoncée « dans 1 min »
            foreach (var (label, jours) in new[] { ("hier", 1), ("3 jours", 3) })
            {
                var y = Jour(DateTime.Today, TimeSpan.FromMinutes(-120));
                y.Date = DateTime.Today.AddDays(-jours);
                prayerDay = y; lastPrayerTry = DateTime.Now; // pas de nouvel essai pendant le test
                UpdatePrayerChip(); RefreshHomeTabs(); await Task.Delay(1500);
                var nx = Prayers.Next(y, DateTime.Now);
                var h = await Js(home, "JSON.stringify({ now: (document.getElementById('now')||{}).innerText || '', card: (document.getElementById('prayers')||{}).innerText || '' })");
                I($"jour d'il y a {label} · Next = {nx.Name} {nx.At:dd/MM HH:mm} · tête « {prayerChip.Text} » · accueil {h.Replace("\\n", " ⏎ ")}");
                C($"1 · horaires d'il y a {label} : Next part d'aujourd'hui (jamais une heure passée)", nx.At > DateTime.Now && nx.At.Date >= DateTime.Today, $"{nx.At:dd/MM HH:mm}");
                C($"1 · horaires d'il y a {label} : la tête ne compte pas à rebours, elle dit que ce sont de vieux horaires", !Regex.IsMatch(prayerChip.Text, "· \\d+ min") && prayerChip.Text.Contains("oraires d"), prayerChip.Text);
                C($"1 · horaires d'il y a {label} : l'accueil dit la même chose (aucune « prochaine prière »)", h.Contains("oraires d") && !h.Contains("Prochaine prière"), h.Replace("\\n", " ⏎ "));
                if (jours == 1) await ShotAsync(name + "_1_horaires_hier");
            }
            prayerDay = Jour(DateTime.Today, TimeSpan.FromMinutes(45)); UpdatePrayerChip(); RefreshHomeTabs(); await Task.Delay(800);

            // ---- 5 · double clic sur « Pause prière » (150 ms d'écart) : la pause reste en place
            if (PrayerPaused) ResumePrayerPause();
            var dbl = await Js(home, "(() => { const b = document.querySelector('[data-prayer-pause]'); if (!b) return 'pas de bouton'; b.click(); setTimeout(() => { const c = document.querySelector('[data-prayer-pause]'); if (c) c.click(); }, 150); return 'deux clics à 150 ms'; })()");
            await Task.Delay(1200);
            C("5 · double clic sur « Pause prière » : la pause est en place, pas annulée par le 2e clic", PrayerPaused, dbl + $" · pause={PrayerPaused}");
            if (PrayerPaused) ResumePrayerPause();
            await Task.Delay(500);

            // ---- 8 · Bulle Focus : un seul format pour le temps restant (pastille, accueil, porte)
            StartFocus(90); await Task.Delay(600);
            RefreshLocalPages(); await Task.Delay(1200);
            var hf = await Js(home, "(document.getElementById('fLeft')||{}).textContent || ''");
            await NewTab(FocusUrl + "#" + Uri.EscapeDataString("https://www.youtube.com/"));
            await Until(() => Cur?.Loading == false, 8000); await Task.Delay(1500);
            var gate = await Js(Core, "(document.getElementById('left')||{}).textContent || ''");
            string chipF = focusChip.Text.Replace("Focus · ", "");
            string N(string s) => (s ?? "").Replace('\u00a0', ' ').Trim();
            I($"Focus 90 min · pastille « {focusChip.Text} » · accueil « {hf} » · porte « {gate} »");
            C("8 · Bulle Focus : même texte dans la pastille, l'accueil et la porte", N(chipF) == N(hf) && N(hf) == N(gate), $"« {N(chipF)} » / « {N(hf)} » / « {N(gate)} »");
            StopFocus(); CloseTab(sel); await Task.Delay(500);

            // ---- 9 · compteur de blocage du menu : il dit lequel
            blockedCount = 37;
            ShowMenu(); await Task.Delay(500);
            var items = lastMenu == null ? "" : string.Join(" | ", lastMenu.Items.OfType<ToolStripItem>().Select(i => i.Text).Where(t => t.Contains("loqu")));
            lastMenu?.Close();
            C("9 · menu : « 37 depuis le lancement » (et plus un nombre sans dire lequel)", items.Contains("37 depuis le lancement") && items.Contains("pisteurs"), items);

            // ---- 12 · champ de saisie : filet du thème de 1 px, accent au focus, en sombre et en clair
            foreach (var (th, nom) in new[] { (Theme.M8, "sombre"), (Theme.Light, "clair") })
            {
                using var f = Prompt.Create("Ville pour les horaires de prière", "Tape le nom de ta ville", th, "Valider", "Ville");
                f.PerformLayout();
                var box = f.Controls.OfType<TextBox>().First();
                Bitmap Rendu()
                {
                    var pic = new Bitmap(f.ClientSize.Width, f.ClientSize.Height);
                    using (var g = Graphics.FromImage(pic)) g.Clear(f.BackColor);
                    foreach (Control c in f.Controls.Cast<Control>().Reverse()) c.DrawToBitmap(pic, c.Bounds); // du fond vers le dessus
                    return pic;
                }
                // filet autour du champ : la 1re ligne du cadre, au milieu (le TextBox n'a plus de bordure à lui)
                var cadre = f.Controls.OfType<Control>().FirstOrDefault(c => c != box && c.Bounds.Contains(box.Bounds));
                Color Bord(Bitmap pic) => cadre == null ? pic.GetPixel(box.Left + box.Width / 2, Math.Max(0, box.Top - 1)) : pic.GetPixel(cadre.Left + cadre.Width / 2, cadre.Top);
                static bool Proche(Color a, Color b, int tol) => Math.Abs(a.R - b.R) <= tol && Math.Abs(a.G - b.G) <= tol && Math.Abs(a.B - b.B) <= tol;
                static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
                using (var pic = Rendu())
                {
                    pic.Save(Path.Combine(ShotsDir, $"{name}_12_saisie_{nom}.png"));
                    var bord = Bord(pic);
                    C($"12 · {nom} : le champ a un filet du thème ({Hex(th.FieldBorder)}), plus de bordure blanche ni Windows", box.BorderStyle == BorderStyle.None && Proche(bord, th.FieldBorder, 26) && !Proche(bord, Color.White, 20),
                        $"bordure {box.BorderStyle} · filet {Hex(bord)}");
                }
                ChampFocusTest(box, true);
                using (var pic = Rendu())
                {
                    pic.Save(Path.Combine(ShotsDir, $"{name}_12_saisie_{nom}_focus.png"));
                    var bord = Bord(pic);
                    C($"12 · {nom} : au focus, le filet prend l'accent ({Hex(th.Accent)})", Proche(bord, th.Accent, 40), Hex(bord));
                }
                ChampFocusTest(box, false);
            }

            // ---- 6 · fenêtre de 640 px, page à 200 % : l'arc du jour reste dans sa carte, rien ne défile de côté
            {
                var old = Size;
                Size = new Size(640, 800); await Task.Delay(900);
                SelectTab(tabs.IndexOf(tabs.First(t => t.IsHome))); await Task.Delay(400);
                Cur.View.ZoomFactor = 2.0; await Task.Delay(1500);
                const string over = "(() => { const W = document.documentElement.clientWidth; const out = [...document.querySelectorAll('body *')].filter(e => { const r = e.getBoundingClientRect(); return r.width > 0 && (r.right > W + .5 || r.left < -.5); }).slice(0, 6).map(e => e.tagName.toLowerCase() + (e.id ? '#' + e.id : '') + '.' + [...e.classList].join('.') + ' [' + e.getBoundingClientRect().left.toFixed(1) + '..' + e.getBoundingClientRect().right.toFixed(1) + ' mr ' + getComputedStyle(e).marginRight + ']'); const svg = document.querySelector('#now svg'), box = document.getElementById('now'); const sr = svg ? svg.getBoundingClientRect() : null, br = box.getBoundingClientRect(); const labels = svg ? [...svg.querySelectorAll('text')].filter(t => getComputedStyle(t).display !== 'none').map(t => { const r = t.getBoundingClientRect(); return [t.textContent, Math.round(r.left), Math.round(r.right)]; }) : []; return JSON.stringify({ W, sw: document.documentElement.scrollWidth, out, svg: sr ? [Math.round(sr.left), Math.round(sr.right)] : null, card: [Math.round(br.left), Math.round(br.right)], labels }); })()";
                var raw = await Js(Core, over);
                await ShotAsync(name + "_6_640px_200pc");
                bool okW = false, okSvg = false, okLbl = false;
                try
                {
                    using var d = JsonDocument.Parse(raw); var e = d.RootElement;
                    okW = e.GetProperty("sw").GetInt32() <= e.GetProperty("W").GetInt32() && e.GetProperty("out").GetArrayLength() == 0;
                    var card = e.GetProperty("card");
                    okSvg = e.GetProperty("svg").ValueKind == JsonValueKind.Array && e.GetProperty("svg")[0].GetInt32() >= card[0].GetInt32() && e.GetProperty("svg")[1].GetInt32() <= card[1].GetInt32();
                    okLbl = e.GetProperty("labels").EnumerateArray().All(l => l[1].GetInt32() >= card[0].GetInt32() && l[2].GetInt32() <= card[1].GetInt32());
                    // étiquettes trop proches : au moins 4 px entre deux libellés visibles
                    var xs = e.GetProperty("labels").EnumerateArray().Select(l => (L: l[1].GetInt32(), R: l[2].GetInt32())).OrderBy(x => x.L).ToList();
                    for (int i = 1; i < xs.Count; i++) if (xs[i].L < xs[i - 1].R + 4) okLbl = false;
                }
                catch { }
                C("6 · 640 px à 200 % : pas de défilement de côté, rien ne sort à droite", okW, raw);
                C("6 · … l'arc du jour tient dans sa carte", okSvg, raw);
                C("6 · … ses libellés restent dans la carte, sans se toucher", okLbl, raw);
                Cur.View.ZoomFactor = 1.0; Size = old; await Task.Delay(600);
            }

            // ---- 3 · Ctrl+W en rafale (10 appuis à 40 ms, 5 onglets) : la fenêtre reste, les onglets sont rouvrables
            bool fermee = false;
            FormClosingEventHandler garde = (_, e) => { fermee = true; e.Cancel = true; };
            FormClosing += garde;
            try
            {
                foreach (var t in tabs.ToList()) if (!t.IsHome || tabs.Count > 1) { }
                while (tabs.Count < 5) await NewTab("https://example.com/?n=" + tabs.Count);
                // pages qui ne chargent rien du dehors : adresses gardées telles quelles pour Ctrl+Maj+T
                await Task.Delay(1500);
                int avant = tabs.Count, web = tabs.Count(t => (t.View.CoreWebView2?.Source ?? "").Contains("example.com")); closedTabs.Clear();
                async Task CtrlW()
                {
                    var saved = new byte[256]; GetKeyboardState(saved);
                    var st = (byte[])saved.Clone(); st[0x11] = 0x80; st[0xA2] = 0x80;
                    SetKeyboardState(st);
                    try
                    {
                        PostKey(addr.Box.Handle, 0x100, (IntPtr)(int)Keys.W, (IntPtr)1);
                        PostKey(addr.Box.Handle, 0x101, (IntPtr)(int)Keys.W, unchecked((IntPtr)(int)0xC0000001));
                        for (int i = 0; i < 3; i++) { Application.DoEvents(); await Task.Delay(10); }
                    }
                    finally { SetKeyboardState(saved); }
                }
                for (int k = 0; k < 10 && !fermee; k++) { await CtrlW(); await Task.Delay(40); }
                await Task.Delay(1500);
                I($"rafale : {avant} onglets → {tabs.Count} · fenêtre fermée : {fermee} · rouvrables {closedTabs.Count}");
                C("3 · Ctrl+W en rafale : la fenêtre ne se ferme pas, un onglet d'accueil reste", !fermee && tabs.Count == 1 && tabs[0].IsHome, $"fermée={fermee} · {tabs.Count} onglet(s)");
                await ShotAsync(name + "_3_apres_rafale");
                var txt = SessionTexte(); // ce que la session garde sur le disque (fichier session.txt)
                var fermes = FermesDeSession(txt);
                C("3 · la session garde les onglets fermés (rouvrables après relance)", web >= 3 && fermes.Count(u => u.Contains("example.com")) == web, string.Join(" | ", fermes));
                // relance simulée : les onglets fermés sont relus depuis le texte de la session, puis Ctrl+Maj+T les rend
                closedTabs.Clear();
                ChargerFermes(txt);
                int n0 = tabs.Count;
                ReopenClosed();
                await Until(() => tabs.Count == n0 + 1 && (tabs[^1].View.CoreWebView2?.Source ?? tabs[^1].PendingUrl ?? "").Contains("example.com"), 8000);
                C("3 · après relance, Ctrl+Maj+T rend un onglet fermé", tabs.Count == n0 + 1 && (tabs[^1].PendingUrl ?? tabs[^1].View.CoreWebView2?.Source ?? "").Contains("example.com"),
                    $"{n0} → {tabs.Count} · {tabs[^1].PendingUrl ?? tabs[^1].View.CoreWebView2?.Source}");
            }
            finally { FormClosing -= garde; if (tabs.Count == 0) await NewTab(HomeUrl); }

            // ---- 1/4 · une seule règle d'arrondi : C# (tête) et page (accueil) donnent le même texte
            {
                var vals = new[] { 0.0, 20_000, 59_999, 60_000, 89_000, 3 * 60_000 + 27_000, 31 * 60_000 + 30_000, 59 * 60_000 + 59_000, 3_600_000, 3_660_000, 4 * 3_600_000 + 32 * 60_000 + 10_000 };
                var hc = HomeCore();
                var js = await Js(hc, "JSON.stringify([" + string.Join(",", vals.Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture))) + "].map(ms => until(ms)))");
                var cs = JsonSerializer.Serialize(vals.Select(v => DansTexte(TimeSpan.FromMilliseconds(v))).ToArray());
                C("4 · même fonction d'arrondi côté C# et côté page (« dans N min »)", js == cs, $"page {js} · C# {cs}");
                var jsF = await Js(hc, "JSON.stringify([90, 89.4, 60, 59.2, 29.5, 1.2, 0.4].map(m => focusLeftText({ endsAt: Date.now() + m * 60000 })))");
                var csF = JsonSerializer.Serialize(new[] { 90, 89.4, 60, 59.2, 29.5, 1.2, 0.4 }.Select(m => ResteFocus(TimeSpan.FromMinutes(m))).ToArray());
                C("8 · même format du temps restant de la Bulle Focus côté C# et côté accueil", jsF == csF, $"page {jsF} · C# {csF}");
            }
        }
        catch (Exception ex) { C("le test a planté", false, ex.ToString().Split('\n')[0]); }
        finally { Flush(); }
    }

    // ---- aides des tests hors ligne / hub : le test fournit lui-même son réseau coupé, son hub et son horloge (L4)

    /// Attend la fin d'une lecture des horaires en cours (celle du démarrage) : sinon RefreshPrayers rend la main sans rien lire.
    async Task PrieresLibre() { var w = Stopwatch.StartNew(); while ((prayerBusy || prayerPending) && w.ElapsedMilliseconds < 20000) await Task.Delay(50); }

    /// Lancé à 23 h 59 passées, le test attend minuit : il ne change jamais de jour en plein milieu.
    static async Task LoinDeMinuit() { while (DateTime.Now.TimeOfDay > new TimeSpan(23, 59, 0)) await Task.Delay(500); }

    /// Heures simulées vérifiées par les deux tests (avant Fajr, l'après-midi, après Isha, juste avant minuit, minuit passé).
    static (string Nom, DateTime At)[] HeuresSimulees(DateTime jour) => new[]
    {
        ("3 h", jour.AddHours(3)), ("14 h", jour.AddHours(14)), ("21 h", jour.AddHours(21)),
        ("23 h 50", jour.Add(new TimeSpan(23, 50, 0))), ("0 h 05 le lendemain", jour.AddDays(1).AddMinutes(5)),
    };

    /// Faux hub Sanctuary du test (boucle locale, port libre) : répond après Delai ms avec les horaires datés de l'horloge des horaires.
    sealed class HubDeTest : IDisposable
    {
        readonly System.Net.Sockets.TcpListener ecoute = new(System.Net.IPAddress.Loopback, 0);
        readonly Func<DateTime> horloge;
        public int Delai;
        public string Url { get; }
        public HubDeTest(Func<DateTime> horloge)
        {
            this.horloge = horloge;
            ecoute.Start();
            Url = $"http://127.0.0.1:{((System.Net.IPEndPoint)ecoute.LocalEndpoint).Port}/api/sanctuary/prayer";
            _ = Boucle();
        }
        async Task Boucle()
        {
            while (true)
            {
                System.Net.Sockets.TcpClient c;
                try { c = await ecoute.AcceptTcpClientAsync(); } catch { return; }
                _ = Servir(c);
            }
        }
        async Task Servir(System.Net.Sockets.TcpClient c)
        {
            using (c)
                try
                {
                    var flux = c.GetStream();
                    await flux.ReadAsync(new byte[8192]);
                    await Task.Delay(Delai);
                    var corps = System.Text.Encoding.UTF8.GetBytes("{\"ok\": true, \"date\": \"" + horloge().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) +
                        "\", \"method\": \"UOIF\", \"city\": \"Ville de test\", \"times\": {\"Fajr\": \"07:07\", \"Sunrise\": \"08:26\", \"Dhuhr\": \"13:00\", \"Asr\": \"14:21\", \"Maghrib\": \"16:43\", \"Isha\": \"19:00\"}}");
                    await flux.WriteAsync(System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {corps.Length}\r\nConnection: close\r\n\r\n"));
                    await flux.WriteAsync(corps);
                }
                catch { }
        }
        public void Dispose() { try { ecoute.Stop(); } catch { } }
    }

    // ---- 2 · hors ligne, ville connue. Le réseau est coupé par le test lui-même (proxy mort pour tout le processus) :
    // le résultat ne dépend ni du lanceur (HTTP(S)_PROXY), ni de l'heure, ni du faux hub donné par regr7.
    async Task FiabiliteHorsLigne(Action<string, bool, string> C, Action<string> I, Func<CoreWebView2, string, Task<string>> Js)
    {
        var proxyAvant = System.Net.Http.HttpClient.DefaultProxy;
        System.Net.Http.HttpClient.DefaultProxy = new System.Net.WebProxy("http://127.0.0.1:9"); // port fermé : toute lecture du réseau échoue
        try
        {
            await LoinDeMinuit();
            await PrieresLibre(); // la lecture du démarrage d'abord : la mesure ne doit pas tomber sur « déjà en cours »
            prayerSource = "calc"; prayerAuto = false; prayerMethod = 12;
            prayerLat = 48.8566; prayerLon = 2.3522; prayerCity = "Paris"; // ville de test (pas celle de l'utilisateur)
            bool enLigne;
            try { await Prayers.FetchAsync(DateTime.Today, prayerLat, prayerLon, prayerMethod, prayerCity); enLigne = true; } catch { enLigne = false; }
            C("2 · le réseau est bien coupé pour le test", !enLigne, enLigne ? "l'API des horaires a répondu" : "");
            string cle = PrieresCache.Cle(prayerLat, prayerLon, prayerMethod);
            // Fajr 06:58 le jour J, 06:59 le lendemain : on sait toujours quel jour gardé est servi
            string Jour(DateTime d, string fajr) => "{\"date\":\"" + d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + "\",\"sorte\":\"calc\",\"cle\":\"" + cle + "\",\"ville\":\"Paris\",\"source\":\"\",\"hijri\":\"\"," +
                "\"heures\":{\"Fajr\":\"" + fajr + "\",\"Sunrise\":\"08:40\",\"Dhuhr\":\"12:52\",\"Asr\":\"14:41\",\"Maghrib\":\"16:59\",\"Isha\":\"18:35\"}}";
            var cachePath = Path.Combine(dataDir, PrieresCache.Fichier);
            // cache laissé par une session en ligne la veille de « jour » : ce jour-là et le lendemain déjà connus
            void Cache(DateTime jour) => File.WriteAllText(cachePath, "{\"v\":1,\"jours\":[" + Jour(jour, "06:58") + "," + Jour(jour.AddDays(1), "06:59") + "]}");
            TimeSpan FajrAttendu(DateTime d, DateTime jour) => d.Date == jour ? new TimeSpan(6, 58, 0) : new TimeSpan(6, 59, 0);

            // a) à l'heure réelle, avec l'accueil
            var aujourdhui = DateTime.Today;
            Cache(aujourdhui);
            prayerDay = null; prayerError = null;
            var sw = Stopwatch.StartNew();
            await RefreshPrayers();
            await NewTab(HomeUrl); await Task.Delay(2500);
            var h = await Js(Core, "JSON.stringify({ now: (document.getElementById('now')||{}).innerText || '', card: (document.getElementById('prayers')||{}).innerText || '' })");
            I($"hors ligne, cache présent ({sw.ElapsedMilliseconds} ms) · source « {prayerDay?.Source} » · erreur « {prayerError} » · tête « {prayerChip.Text} » ({prayerChip.Tag}) · accueil {h.Replace("\\n", " ⏎ ")}");
            C("2 · hors ligne, ville connue : les horaires gardés sur le disque sont servis", prayerDay != null && prayerDay.Date == aujourdhui && prayerDay.Times.Count == 6 && prayerDay.Times[0].Time == new TimeSpan(6, 58, 0), $"{prayerDay?.Date:dd/MM} · {prayerDay?.Times.Count} heures · Fajr {prayerDay?.Times.FirstOrDefault().Time:hh\\:mm}");
            C("2 · … la tête affiche la prochaine prière", (string)prayerChip.Tag == "on" && prayerChip.Text.Length > 0, prayerChip.Text);
            C("2 · … un message vrai : « Hors ligne : horaires calculés pour Paris »", h.Contains("Hors ligne : horaires calculés pour Paris"), h.Replace("\\n", " ⏎ "));
            C("2 · … jamais « Choisis ta ville » quand la ville est réglée", !h.Contains("Choisis ta ville") && !h.Contains("Choisir ma ville"), h.Replace("\\n", " ⏎ "));
            await ShotAsync(ShotsName("2_accueil_hors_ligne_avec_ville"));

            // b) heures simulées (horloge des horaires) : avant Fajr, après Isha, juste avant minuit, minuit passé sans réseau
            foreach (var (nom, at) in HeuresSimulees(aujourdhui))
            {
                prieresHorloge = () => at;
                Cache(aujourdhui);
                prayerDay = null; prayerError = null;
                await RefreshPrayers();
                var d = prayerDay;
                C($"2 · {nom} : le jour gardé du {at:dd/MM} est servi, « Hors ligne : horaires calculés pour Paris »",
                    d != null && d.Date == at.Date && d.Times.Count == 6 && d.Times[0].Time == FajrAttendu(at, aujourdhui) && d.Source == "Hors ligne : horaires calculés pour Paris" && prayerError == null,
                    $"{d?.Date:dd/MM} · Fajr {d?.Times.FirstOrDefault().Time:hh\\:mm} · {d?.Source ?? prayerError}");
                if (d != null)
                {
                    var (pn, pat) = Prayers.Next(d, at);
                    bool apresIsha = at.TimeOfDay > d.Times[^1].Time;
                    C($"2 · {nom} : prochaine prière juste et à venir{(apresIsha ? " (Fajr de demain, gardé sur le disque)" : "")}",
                        pat > at && pat - at < TimeSpan.FromDays(1) && !Prayers.Perime(d, at) && PrieresSourceLibelle() == d.Source
                        && (!apresIsha || pn == "Fajr" && (at.Date != aujourdhui || CacheLire(at.Date.AddDays(1), "calc", cle) != null)),
                        $"{pn} {pat:dd/MM HH:mm}");
                }
                // même heure, sans cache : « Hors ligne » dit, aucun horaire inventé
                File.Delete(cachePath);
                prayerDay = null; prayerError = null;
                await RefreshPrayers();
                C($"2 · {nom} : sans cache, « Hors ligne » dit et aucun horaire", prayerDay == null && (prayerError ?? "").StartsWith("Hors ligne"), prayerError ?? prayerDay?.Source ?? "");
            }
            prieresHorloge = null;

            // d) L5 · après ʿIshāʾ : le Fajr de demain (06:59, celui d'aujourd'hui est 06:58) partout au même instant
            async Task<(string Tete, string Bulle, string Now, string Carte)> Lire()
            {
                UpdatePrayerChip(); RefreshHomeTabs(); await Task.Delay(1500);
                var j = await Js(Core, "JSON.stringify({ now: (document.querySelector('#now .r1')||{}).innerText || '', carte: ((document.querySelector('#prayers .pnext')||{}).innerText || '') + ' | ' + ((document.querySelector('#prayers .is-next')||{}).innerText || '') })");
                string now = "", carte = "";
                try { using var doc = JsonDocument.Parse(j); now = doc.RootElement.GetProperty("now").GetString(); carte = doc.RootElement.GetProperty("carte").GetString(); } catch { now = carte = j; }
                static string Plat(string s) => Regex.Replace(s ?? "", "\\s+", " ").Trim();
                return (prayerChip.Text, Plat(tip.GetToolTip(prayerChip)), Plat(now), Plat(carte));
            }
            // horloge qui avance (comme celle du PC), partie 30 s après la minute : la tête et la page comptent au même instant
            void Horloge(DateTime at) { var t0 = DateTime.Now; prieresHorloge = () => at.AddSeconds(30) + (DateTime.Now - t0); }
            void Pareil(string nom, (string Tete, string Bulle, string Now, string Carte) v, bool demain)
            {
                string Dans(string s) { var m = Regex.Match(s, "dans (\\d+ h( \\d\\d)?|\\d+ min)"); return m.Success ? m.Groups[1].Value : "?"; }
                C($"L5 · {nom} : même temps restant dans la bulle et la carte", Dans(v.Bulle) == Dans(v.Carte) && Dans(v.Bulle) != "?", $"bulle {Dans(v.Bulle)} · carte {Dans(v.Carte)}");
                I($"L5 · {nom} · tête « {v.Tete} » · bulle « {v.Bulle} » · Maintenant « {v.Now} » · carte « {v.Carte} »");
                C($"L5 · {nom} : la tête, sa bulle, « Maintenant » et la carte donnent Fajr 06:59 au même instant (jamais 06:58)",
                    v.Tete.Contains("Fajr 06:59") && v.Bulle.Contains("06:59") && v.Now.Contains("06:59") && v.Carte.Contains("06:59")
                    && !(v.Tete + v.Bulle + v.Now + v.Carte).Contains("06:58") && !(v.Tete + v.Bulle + v.Now).Contains("~"),
                    $"tête « {v.Tete} » · bulle « {v.Bulle} » · maintenant « {v.Now} » · carte « {v.Carte} »");
                if (demain) C($"L5 · {nom} : « demain » dit dans la bulle et l'accueil", v.Bulle.Contains("Fajr demain à 06:59") && v.Now.Contains("demain") && v.Carte.Contains("Fajr demain à 06:59"), v.Bulle + " · " + v.Carte);
            }
            foreach (var (nom, at) in new[] { ("21 h", aujourdhui.AddHours(21)), ("23 h 59", aujourdhui.Add(new TimeSpan(23, 59, 0))) })
            {
                Horloge(at);
                Cache(aujourdhui);
                prayerDay = null; prayerError = null;
                await RefreshPrayers();
                C($"L5 · {nom} : le lendemain gardé est accroché au jour", prayerDay?.Lendemain?.Date == aujourdhui.AddDays(1), $"{prayerDay?.Lendemain?.Date:dd/MM}");
                Pareil(nom, await Lire(), true);
                if (nom == "21 h") await ShotAsync(ShotsName("L5_21h_fajr_de_demain"));
            }
            // minuit passe sans relecture : le lendemain gardé prend le relais (même heure), puis la relecture donne la même chose
            var minuit = aujourdhui.AddDays(1).AddMinutes(1);
            Horloge(minuit);
            var v0 = await Lire();
            C("L5 · 0 h 01 sans relecture : le jour gardé de demain est devenu le jour", prayerDay?.Date == minuit.Date, $"{prayerDay?.Date:dd/MM}");
            Pareil("0 h 01 sans relecture", v0, false);
            await PrieresLibre();
            Pareil("0 h 01 après relecture", await Lire(), false);
            // 31/12 à 21 h : le Fajr du 01/01 de l'année suivante, lu dans le cache avec la bonne date
            var reveillon = new DateTime(aujourdhui.Year, 12, 31, 21, 0, 0);
            Horloge(reveillon);
            Cache(reveillon.Date);
            prayerDay = null; prayerError = null;
            await RefreshPrayers();
            C("L5 · 31/12 21 h : le lendemain accroché est le 01/01 de l'année suivante", prayerDay?.Lendemain?.Date == new DateTime(aujourdhui.Year + 1, 1, 1), $"{prayerDay?.Lendemain?.Date:dd/MM/yyyy}");
            Pareil("31/12 21 h", await Lire(), true);
            // lendemain inconnu : l'heure d'aujourd'hui, dite comme telle (jamais annoncée comme celle de demain)
            Horloge(aujourdhui.AddHours(21));
            File.WriteAllText(cachePath, "{\"v\":1,\"jours\":[" + Jour(aujourdhui, "06:58") + "]}");
            prayerDay = null; prayerError = null;
            await RefreshPrayers();
            var vi = await Lire();
            I($"L5 · lendemain inconnu · tête « {vi.Tete} » · bulle « {vi.Bulle} » · Maintenant « {vi.Now} » · carte « {vi.Carte} »");
            C("L5 · lendemain inconnu : la tête « Fajr ~06:58 », la bulle « Fajr ~ 06:58 (heure d’aujourd’hui) »", prayerDay?.Lendemain == null && vi.Tete.Contains("Fajr ~06:58") && vi.Bulle.Contains("Fajr ~ 06:58 (heure d’aujourd’hui)") && !vi.Bulle.Contains("demain à"), vi.Tete + " · " + vi.Bulle);
            C("L5 · lendemain inconnu : l'accueil le dit (« ~ 06:58 », « heure d’aujourd’hui »), sans « demain à »", vi.Now.Contains("~ 06:58") && vi.Now.Contains("heure d’aujourd’hui") && vi.Carte.Contains("Fajr ~ 06:58 (heure d’aujourd’hui)") && !(vi.Now + vi.Carte).Contains("demain à"),
                vi.Now + " · " + vi.Carte);
            await ShotAsync(ShotsName("L5_21h_lendemain_inconnu"));
            prieresHorloge = null;

            // c) sans cache, à l'heure réelle, avec l'accueil : message honnête, toujours pas « Choisis ta ville »
            if (File.Exists(cachePath)) File.Delete(cachePath);
            prayerDay = null; prayerError = null;
            await RefreshPrayers(); RefreshHomeTabs(); await Task.Delay(1500);
            h = await Js(Core, "JSON.stringify({ now: (document.getElementById('now')||{}).innerText || '', card: (document.getElementById('prayers')||{}).innerText || '' })");
            I($"hors ligne, sans cache · erreur « {prayerError} » · accueil {h.Replace("\\n", " ⏎ ")}");
            C("2 · hors ligne sans cache : « Hors ligne » dit, pas « Choisis ta ville »", h.Contains("Hors ligne") && !h.Contains("Choisis ta ville") && (prayerError ?? "").StartsWith("Hors ligne"), h.Replace("\\n", " ⏎ "));
            await ShotAsync(ShotsName("2_accueil_hors_ligne_sans_cache"));
            // sans ville : là seulement, « Choisis ta ville »
            prayerLat = prayerLon = double.NaN; prayerCity = null; prayerDay = null;
            await RefreshPrayers(); RefreshHomeTabs(); await Task.Delay(1500);
            h = await Js(Core, "(document.getElementById('now')||{}).innerText || ''");
            C("2 · sans ville réglée : « Choisis ta ville » (et seulement là)", h.Contains("Choisis ta ville"), h.Replace("\n", " ⏎ "));
        }
        finally { System.Net.Http.HttpClient.DefaultProxy = proxyAvant; prieresHorloge = null; }
    }

    // ---- 10 · hub Sanctuary lent (6 s) : il n'est pas annoncé fermé, ses horaires sont gardés.
    // Le hub est celui du test (pas celui donné par le lanceur, lu à chaque lecture via LITEBROWSER_PRIERE_HUB) ; l'horloge est réglable.
    async Task FiabiliteHub(Action<string, bool, string> C, Action<string> I, Func<CoreWebView2, string, Task<string>> Js)
    {
        var hubAvant = Environment.GetEnvironmentVariable("LITEBROWSER_PRIERE_HUB");
        using var hub = new HubDeTest(() => PrieresMaintenant) { Delai = 6000 };
        const string muet = "http://127.0.0.1:9/"; // port fermé : connexion refusée
        try
        {
            await LoinDeMinuit();
            await PrieresLibre(); // la lecture du démarrage d'abord (avec le hub du lanceur, quel qu'il soit)
            prayerSource = "sanctuary"; prayerAuto = false; prayerLat = prayerLon = double.NaN; prayerCity = null;
            Environment.SetEnvironmentVariable("LITEBROWSER_PRIERE_HUB", hub.Url);
            prayerDay = null; prayerError = null;
            var sw = Stopwatch.StartNew();
            await RefreshPrayers();
            long ms = sw.ElapsedMilliseconds;
            await NewTab(HomeUrl); await Task.Delay(2500);
            var foot = await Js(Core, "(document.querySelector('#prayers .credit')||{}).textContent || ''");
            I($"hub lent (hub du test, {hub.Url}) : réponse en {ms} ms · source « {prayerDay?.Source} » · erreur « {prayerError} » · pied de carte « {foot} »");
            C("10 · hub qui répond en 6 s : ses horaires sont pris (pas le calcul)", ms >= 5500 && prayerDay?.Source?.StartsWith("Sanctuary") == true && prayerDay.Date == DateTime.Today && hubEtat == "ok", $"{ms} ms · {prayerDay?.Source ?? prayerError}");
            C("10 · … jamais « Sanctuary fermé » tant qu'il répond", !foot.Contains("fermé") && foot.Contains("Sanctuary"), foot);
            // 2e lecture : le hub ne répond plus du tout → les horaires du hub du jour restent (pas de bascule sur le calcul)
            var garde = prayerDay;
            Environment.SetEnvironmentVariable("LITEBROWSER_PRIERE_HUB", muet);
            prayerLat = 48.8566; prayerLon = 2.3522; prayerCity = "Paris"; // une ville existe : l'ancien code basculait sur le calcul
            await PrieresLibre(); await RefreshPrayers(); await PrieresLibre(); RefreshHomeTabs(); await Task.Delay(1200);
            foot = await Js(Core, "(document.querySelector('#prayers .credit')||{}).textContent || ''");
            I($"hub muet ensuite · source « {prayerDay?.Source} » · pied de carte « {foot} »");
            C("10 · hub muet ensuite : les horaires du hub du jour sont gardés", garde != null && prayerDay?.Source?.StartsWith("Sanctuary") == true && prayerDay.Times.SequenceEqual(garde.Times), prayerDay?.Source ?? "");
            C("10 · … et le pied de carte le dit (« gardés, Sanctuary fermé »)", foot.Contains("gardés, Sanctuary fermé"), foot);
            await ShotAsync(ShotsName("10_hub_lent"));

            // heures simulées : le hub répond (vite) pour le jour simulé, puis se tait ; ses horaires du jour restent, en mémoire puis sur le disque
            hub.Delai = 0;
            foreach (var (nom, at) in HeuresSimulees(DateTime.Today))
            {
                prieresHorloge = () => at;
                Environment.SetEnvironmentVariable("LITEBROWSER_PRIERE_HUB", hub.Url);
                prayerDay = null; prayerError = null;
                await RefreshPrayers();
                var pris = prayerDay;
                C($"10 · {nom} : les horaires du hub du {at:dd/MM} sont pris", pris?.Source?.StartsWith("Sanctuary") == true && pris.Date == at.Date && hubEtat == "ok" && PrieresSourceLibelle() == pris.Source,
                    $"{pris?.Date:dd/MM} · {pris?.Source ?? prayerError} · hub {hubEtat}");
                Environment.SetEnvironmentVariable("LITEBROWSER_PRIERE_HUB", muet);
                await RefreshPrayers();
                C($"10 · {nom} : hub muet, ses horaires du jour restent et le pied de carte le dit",
                    pris != null && prayerDay?.Source?.StartsWith("Sanctuary") == true && prayerDay.Date == at.Date && prayerDay.Times.SequenceEqual(pris.Times) && (PrieresSourceLibelle() ?? "").Contains("gardés, Sanctuary fermé"),
                    PrieresSourceLibelle() ?? prayerError ?? "");
                prayerDay = null; prayerError = null; // appli relancée pendant que le hub se tait : les horaires gardés sur le disque
                await RefreshPrayers();
                C($"10 · {nom} : hub muet après une relance, les horaires du hub gardés sur le disque", pris != null && prayerDay?.Source?.StartsWith("Sanctuary") == true && prayerDay.Date == at.Date && prayerDay.Times.SequenceEqual(pris.Times),
                    prayerDay?.Source ?? prayerError ?? "");
            }
        }
        finally { Environment.SetEnvironmentVariable("LITEBROWSER_PRIERE_HUB", hubAvant); prieresHorloge = null; }
    }
    string shotsPrefix;
    string ShotsName(string s) => (shotsPrefix ?? "fiabilite") + "_" + s;
}
