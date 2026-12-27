// Tests de LiteBrowser.  dotnet run --project tests            (hors ligne)
//                        dotnet run --project tests -- --online (+ vrais services en ligne)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using LiteCore;

static class Program
{
    static int failures, passed;
    static readonly string Fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures");

    static void Check(string name, bool ok, string detail = null)
    {
        if (ok) passed++; else failures++;
        Console.WriteLine((ok ? "  OK   " : "  FAIL ") + name + (ok || detail == null ? "" : "  → " + detail));
    }

    static void Section(string title) => Console.WriteLine("\n== " + title);

    static async Task<int> Main(string[] args)
    {
        bool online = args.Contains("--online");

        Urls();
        Updates();
        SessionAndSites();
        SitePrefsTests();
        Extensions();
        M8Tests();
        ChannelTests();
        SearchTests();
        OmniTests();
        TabTests();
        PaletteTests();
        QrTests(); // Zaki A
        FocusTests();
        RangementTests(); // Zaki B
        CouvrefeuTests();
        VendrediTests(); // Zaki C
        PausePriereTests(); // Zaki C
        RecueilTests(); // Perf P3
        SuggestionsAvisTests(); // DA K1
        FiabiliteTests(); // L1 (passe Inégalable)
        LendemainTests(); // L5 : Fajr de demain après ʿIshāʾ
        RessortTests(); // L2 (passe Inégalable)
        FocusFinTests(); // L3 (passe Inégalable)
        BaieTests(); // Zaki B1 : branchements de la baie de nuit
        BaieDecorTests(); // baie de nuit : décor, recadrage, noms, plongée, repli
        DesignGuard();
        await SuiviTests();
        WindowAndTabPlaceTests();
        NurLiveTests();
        PrayerParsing();
        YouTube();
        Mobilic();
        ToolsTests();
        if (online) await Online();

        Console.WriteLine($"\n{passed} réussis, {failures} échoués");
        return failures == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------
    static void Urls()
    {
        Section("Barre d'adresse");
        const string g = "https://www.google.com/search?q=";
        (string In, string Out)[] cases =
        {
            ("youtube.com", "https://youtube.com"),
            ("www.youtube.com/watch?v=abc", "https://www.youtube.com/watch?v=abc"),
            ("https://example.org/a b", "https://example.org/a b"),
            ("localhost:3000", "http://localhost:3000"),
            ("192.168.1.1", "http://192.168.1.1"),
            ("météo paris", g + "m%C3%A9t%C3%A9o%20paris"),
            ("gentle mates", g + "gentle%20mates"),
            ("chatgpt", g + "chatgpt"),
            ("1.5", g + "1.5"),
            ("fr.wikipedia.org", "https://fr.wikipedia.org"),
            ("  amazon.fr  ", "https://amazon.fr"),
            ("", null),
        };
        foreach (var (i, o) in cases)
        {
            var r = UrlTools.ToUrl(i, g);
            Check($"« {i} » → {o ?? "rien"}", r == o, r);
        }
        Check("forme courte", UrlTools.ShortForm("https://www.youtube.com/") == "youtube.com");

        var list = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "doubleclick.net" };
        Check("bloque un sous-domaine", UrlTools.HostMatches("ad.g.doubleclick.net", list));
        Check("ne bloque pas un faux ami", !UrlTools.HostMatches("notdoubleclick.net", list));
        Check("ne bloque pas youtube", !UrlTools.HostMatches("www.youtube.com", list));
    }

    // ------------------------------------------------------------------
    static void Updates()
    {
        Section("Mises à jour");
        string Rel(string tag) => "{\"tag_name\":\"" + tag + "\",\"assets\":[{\"name\":\"LiteBrowser.exe\",\"browser_download_url\":\"https://github.com/Atlantaas/LiteBrowser/releases/download/" + tag + "/LiteBrowser.exe\"}]}";
        var cur = new Version(2, 2, 0, 0);
        Check("v3.0.0 > 2.2.0 : mise à jour proposée", VersionTools.NewerRelease(Rel("v3.0.0"), cur)?.Version == new Version(3, 0, 0));
        Check("même version : rien", VersionTools.NewerRelease(Rel("v2.2.0"), cur) == null);
        Check("version plus ancienne : rien", VersionTools.NewerRelease(Rel("v2.1.0"), cur) == null);
        Check("tag invalide « v2 » : ignoré", VersionTools.NewerRelease(Rel("v2"), cur) == null);
        Check("pas d'exe dans la release : rien",
            VersionTools.NewerRelease("{\"tag_name\":\"v9.0.0\",\"assets\":[]}", cur) == null);
        Check("exe hébergé ailleurs que sur GitHub : refusé",
            VersionTools.NewerRelease("{\"tag_name\":\"v9.0.0\",\"assets\":[{\"name\":\"LiteBrowser.exe\",\"browser_download_url\":\"https://evil.example/LiteBrowser.exe\"}]}", cur) == null);
        Check("exe en http (non chiffré) : refusé", !VersionTools.IsTrustedDownload("http://github.com/a/b.exe"));
        Check("faux domaine github.com.evil : refusé", !VersionTools.IsTrustedDownload("https://github.com.evil.net/a.exe"));
        Check("stockage GitHub accepté", VersionTools.IsTrustedDownload("https://objects.githubusercontent.com/x/LiteBrowser.exe"));
    }

    // ------------------------------------------------------------------
    static void SitePrefsTests()
    {
        Section("Réglages par site (zoom, autorisations)");
        Check("zoom + depuis 100 %", SitePrefs.NextZoom(1, 1) == 1.1);
        Check("zoom - depuis 100 %", SitePrefs.NextZoom(1, -1) == 0.9);
        Check("zoom + depuis un zoom hors liste (Ctrl+molette)", SitePrefs.NextZoom(1.2, 1) == 1.25);
        Check("zoom - depuis un zoom hors liste", SitePrefs.NextZoom(1.2, -1) == 1.1);
        Check("zoom bloqué à 500 %", SitePrefs.NextZoom(5, 1) == 5);
        Check("zoom bloqué à 25 %", SitePrefs.NextZoom(0.25, -1) == 0.25);
        Check("libellé 125 %", SitePrefs.ZoomLabel(1.25) == "125 %", SitePrefs.ZoomLabel(1.25));
        Check("libellé 67 %", SitePrefs.ZoomLabel(0.6667) == "67 %");

        var p = new SitePrefs();
        Check("zoom retenu", p.SetZoom("https://www.youtube.com/watch?v=x", 1.25) && p.ZoomFor("https://youtube.com/") == 1.25);
        Check("même site avec ou sans www.", p.ZoomFor("https://www.youtube.com/feed") == 1.25);
        Check("autre site : 100 %", p.ZoomFor("https://example.com/") == 1);
        Check("même valeur : rien à enregistrer", !p.SetZoom("https://youtube.com/", 1.25));
        Check("retour à 100 % : le site est oublié", p.SetZoom("https://youtube.com/", 1.0) && p.Zoom.Count == 0);
        Check("pas de zoom retenu pour une page non web", !p.SetZoom("about:blank", 1.5) && p.Zoom.Count == 0);

        Check("autorisation retenue", p.SetPerm("https://meet.google.com/abc", "microphone", true) && p.PermFor("https://meet.google.com/x", "microphone") == true);
        Check("autre autorisation du même site : pas encore choisie", p.PermFor("https://meet.google.com/", "camera") == null);
        Check("blocage retenu", p.SetPerm("https://meet.google.com/", "camera", false) && p.PermFor("https://meet.google.com/", "camera") == false);
        Check("même décision : rien à enregistrer", !p.SetPerm("https://meet.google.com/", "camera", false));
        p.SetZoom("https://fr.wikipedia.org/wiki/M8", 1.5);
        var back = SitePrefs.Parse(p.Serialize());
        Check("enregistré puis relu (zoom)", back.ZoomFor("https://fr.wikipedia.org/") == 1.5, p.Serialize());
        Check("enregistré puis relu (autorisations)", back.PermFor("https://meet.google.com/", "microphone") == true && back.PermFor("https://meet.google.com/", "camera") == false);
        Check("retirer un choix", back.RemovePerm("meet.google.com", "camera") && back.PermFor("https://meet.google.com/", "camera") == null && back.Perms.Count == 1);
        Check("retirer le dernier choix d'un site l'oublie", back.RemovePerm("meet.google.com", "microphone") && back.Perms.Count == 0);
        Check("retirer un choix inexistant", !back.RemovePerm("exemple.fr", "camera"));
        var bad = SitePrefs.Parse("{\"zoom\":{\"a.com\":\"x\",\"b.com\":99,\"c.com\":1,\"d.com\":1.5},\"perms\":{\"e.com\":{\"inconnue\":true,\"camera\":\"oui\",\"microphone\":false}}}");
        Check("fichier abîmé : valeurs invalides ignorées", bad.Zoom.Count == 1 && bad.ZoomFor("https://d.com/") == 1.5 && bad.Perms["e.com"].Count == 1);
        Check("fichier illisible : réglages vides", SitePrefs.Parse("{pas du json").Zoom.Count == 0 && SitePrefs.Parse(null).Perms.Count == 0);
        Check("phrase de la carte", SitePrefs.PermAsk("microphone") == "veut utiliser ton micro" && SitePrefs.PermShort("geolocation") == "Position");
    }

    static void SessionAndSites()
    {
        Section("Session (onglets rouverts au démarrage)");
        var tabs = new[]
        {
            new SessionTab("https://www.youtube.com/watch?v=1", "Vidéo\tavec tab", true),
            new SessionTab("", "Nouvel onglet", false),
            new SessionTab("https://liquipedia.net/valorant/Gentle_Mates", "M8", false),
        };
        var (back, sel) = Session.Parse(Session.Serialize(tabs, 2));
        Check("3 onglets relus", back.Count == 3);
        Check("onglet épinglé conservé", back[0].Pinned && !back[2].Pinned);
        Check("onglet sélectionné conservé", sel == 2);
        Check("titre nettoyé (pas de tabulation)", back[0].Title == "Vidéo avec tab");
        Check("page d'accueil = adresse vide", back[1].Url == "");
        var (bad, _) = Session.Parse("selected=9\n0\tjavascript:alert(1)\tx\n0\tfile:///C:/secret.txt\tx\n0\thttps://ok.fr\tok\n");
        Check("adresses javascript: et file: ignorées", bad.Count == 1 && bad[0].Url == "https://ok.fr");
        Check("sélection hors limites ramenée", Session.Parse("selected=9\n0\thttps://a.fr\ta\n").Selected == 0);
        Check("fichier vide : aucune session", Session.Parse("").Tabs.Count == 0);

        Section("Sites sans bloqueur");
        var set = SiteList.Parse("Twitch.tv, lequipe.fr;;  pasunsite");
        Check("liste lue (minuscules, éléments invalides ignorés)", set.Count == 2 && set.Contains("twitch.tv"));
        Check("sous-domaine couvert", SiteList.Contains(set, "https://www.twitch.tv/gentlemates"));
        Check("autre site non couvert", !SiteList.Contains(set, "https://www.youtube.com/"));
        Check("hôte sans www.", SiteList.Host("https://www.LEQUIPE.fr/a") == "lequipe.fr");
        Check("page interne ignorée", SiteList.Host("chrome-extension://abc/popup.html") == null);
        Check("liste réécrite triée", SiteList.Format(set) == "lequipe.fr,twitch.tv");
    }

    // ------------------------------------------------------------------
    static byte[] MakeCrx(Dictionary<string, string> files, int version = 3)
    {
        var zipMs = new MemoryStream();
        using (var zip = new ZipArchive(zipMs, ZipArchiveMode.Create, true))
            foreach (var (name, content) in files)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open());
                w.Write(content);
            }
        var header = new byte[40];
        var ms = new MemoryStream();
        ms.Write(Encoding.ASCII.GetBytes("Cr24"));
        ms.Write(BitConverter.GetBytes(version));
        if (version == 3) { ms.Write(BitConverter.GetBytes(header.Length)); ms.Write(header); }
        else { ms.Write(BitConverter.GetBytes(10)); ms.Write(BitConverter.GetBytes(30)); ms.Write(header); }
        ms.Write(zipMs.ToArray());
        return ms.ToArray();
    }

    static void Extensions()
    {
        Section("Extensions");
        Check("ID depuis un lien du Chrome Web Store",
            Crx.ParseStoreId("https://chromewebstore.google.com/detail/nordpass/eiaeiblijfjekdanodkjadfinkhbfgcd?hl=fr") == "eiaeiblijfjekdanodkjadfinkhbfgcd");
        Check("lien sans ID : rien", Crx.ParseStoreId("https://google.com") == null);
        Check("lien du store Edge reconnu", Crx.ParseStoreId("https://microsoftedge.microsoft.com/addons/detail/coupert-automatic-coupo/pefhciejnkgdgoahgfeklebcbpmhnhhd?utm_source=x") == "pefhciejnkgdgoahgfeklebcbpmhnhhd");

        foreach (var ver in new[] { 3, 2 })
        {
            var folder = Path.Combine(Path.GetTempPath(), "lb-ext-test-" + ver);
            var crx = MakeCrx(new()
            {
                ["manifest.json"] = "{ // commentaire\n\"name\":\"__MSG_extName__\",\"default_locale\":\"en\",\"manifest_version\":3," +
                                    "\"action\":{\"default_popup\":\"/popup.html\"},\"icons\":{\"16\":\"i16.png\",\"32\":\"i32.png\",\"128\":\"i128.png\"},}",
                ["_locales/en/messages.json"] = "{\"extName\":{\"message\":\"My Extension\"}}",
                ["_locales/fr/messages.json"] = "{\"extName\":{\"message\":\"Mon extension\"}}",
                ["_metadata/verified_contents.json"] = "[]",
                ["i32.png"] = "x",
                ["popup.html"] = "<p>hi</p>",
            }, ver);
            Crx.Extract(crx, folder);
            var m = Crx.ReadManifest(folder);
            Check($"CRX{ver} : décompressée", File.Exists(Path.Combine(folder, "popup.html")));
            Check($"CRX{ver} : _metadata supprimé", !Directory.Exists(Path.Combine(folder, "_metadata")));
            Check($"CRX{ver} : nom traduit en français", m.Name == "Mon extension", m.Name);
            Check($"CRX{ver} : page popup trouvée", m.Popup == "popup.html", m.Popup);
            Check($"CRX{ver} : icône 32 px choisie", m.IconPath != null && m.IconPath.EndsWith("i32.png"), m.IconPath);
        }

        bool threw = false;
        try { Crx.ZipOffset(Encoding.ASCII.GetBytes("<html>404 not found</html>")); } catch (InvalidDataException) { threw = true; }
        Check("fichier invalide : erreur claire", threw);
    }

    // ------------------------------------------------------------------
    static void M8Tests()
    {
        Section("Matchs Gentle Mates – mêmes résultats que Nur Live (7 pages réelles du 01/11/2026)");
        const long now = 1793550720000; // 01/11/2026 16:32 UTC, heure de récupération des pages
        var all = new List<M8Match>();
        var tours = new List<M8Tournament>();
        foreach (var p in M8.Pages)
        {
            var html = File.ReadAllText(Path.Combine(Fixtures, "m8", p.Game + ".html"));
            all.AddRange(M8.ParseTeamPage(html, p.Game, p.Wiki, p.Page, now));
            tours.AddRange(M8.ParseUpcomingTournaments(html, p.Game, p.Wiki));
        }
        // Référence : sortie du parseur JavaScript de Nur Live sur les mêmes pages
        Check("1 match trouvé (comme Nur Live)", all.Count == 1, all.Count.ToString());
        if (all.Count == 1)
        {
            var m = all[0];
            Check("id identique", m.Id == "valorantgc:1793556000:krblaze", m.Id);
            Check("heure identique", m.Ts == 1793556000);
            Check("statut « à venir »", m.Status == "upcoming", m.Status);
            Check("adversaire KRÜ Blaze / KRÜ.B", m.Opponent == "KRÜ Blaze" && m.OpponentShort == "KRÜ.B", m.Opponent + " / " + m.OpponentShort);
            Check("tournoi + phase (GF)", m.Tournament == "Game Changers Championship 2026" && m.Stage == "GF", m.Tournament + " / " + m.Stage);
            Check("aucun score, aucun stream", m.Score == "" && m.Streams.Count == 0);
            Check("lien Liquipedia", m.Url == "https://liquipedia.net/valorant/Gentle_Mates_GC", m.Url);
        }
        Check("2 tournois à venir (comme Nur Live)",
            tours.Count == 2 && tours[0].Name == "VCT EMEA Kickoff" && tours[0].When == "Jan – Feb" &&
            tours[1].Name == "Game Changers Championship 2026" && tours[1].When == "Oct 22 – Nov 01",
            string.Join(" ; ", tours.Select(t => $"{t.Game}:{t.Name}:{t.When}")));
        Check("hors période (2 mois avant) : aucun match",
            M8.ParseTeamPage(File.ReadAllText(Path.Combine(Fixtures, "m8", "valorantgc.html")), "valorantgc", "valorant", "Gentle_Mates_GC", 1780000000000).Count == 0);

        Section("Matchs – cas repris des tests de Nur Live");
        var synthRow = "<table><tr class=\"table2&#95;&#95;row--body\"><td data-sort-value=\"2000000000\"><span class=\"timer-object\" data-timestamp=\"2000000000\">x</span></td><td><a href=\"/valorant/S-Tier_Tournaments\" title=\"S-Tier Tournaments\">S-Tier</a></td><td><a href=\"/valorant/VCT/2033\" title=\"VCT/2033\">VCT 2033 Masters</a></td><td></td><td>vs</td><td data-sort-value=\"Team Heretics\"><div class=\"block-team\"><span class=\"name\"><a href=\"/valorant/Team_Heretics\" title=\"Team Heretics\">TH</a></span></div></td><td><a href=\"/valorant/Special:Stream/twitch/Valorant_EMEA\">tw</a></td></tr></table>";
        var sr = M8.ParseTeamPage(synthRow, "valorant", "valorant", null, 1999990000L * 1000);
        Check("ligne de tableau : 1 match", sr.Count == 1);
        if (sr.Count == 1)
        {
            Check("à venir", sr[0].Status == "upcoming");
            Check("adversaire Team Heretics", sr[0].Opponent == "Team Heretics", sr[0].Opponent);
            Check("tournoi VCT 2033 Masters", sr[0].Tournament == "VCT 2033 Masters", sr[0].Tournament);
            Check("stream twitch/valorant_emea", sr[0].Streams.Count == 1 && sr[0].Streams[0].Key == "valorant_emea");
        }
        Check("commencé il y a 30 min → en cours", M8.ParseTeamPage(synthRow, "valorant", "valorant", null, (2000000000L + 1800) * 1000)[0].Status == "live");
        var legacy = "<table class=\"infobox_matches_content\"><tr><td class=\"team-left\"><span><a href=\"/valorant/Gentle_Mates\" title=\"Gentle Mates\">M8</a></span></td><td class=\"match-filler\">vs<span class=\"timer-object\" data-timestamp=\"2000000000\"></span></td><td class=\"team-right\"><a href=\"/valorant/Fnatic\" title=\"Fnatic\">FNC</a></td></tr><tr><td colspan=\"3\"><div class=\"tournament-text\"><a href=\"/valorant/X\" title=\"X\">Masters Test</a></div></td></tr></table>";
        Check("ancien format d'encart : 1 match", M8.ParseTeamPage(legacy, "valorant", "valorant", null, 1999990000L * 1000).Count == 1);

        Section("Alertes de match");
        var games = new Dictionary<string, bool> { ["valorant"] = true, ["valorantgc"] = true };
        var fired = new HashSet<string>();
        var due = M8.DueAlerts(sr, true, 15, games, null, fired, (2000000000L - 600) * 1000);
        Check("10 min avant : rappel", due.Select(d => d.Kind).SequenceEqual(new[] { "reminder" }));
        foreach (var d in due) fired.Add(d.Key);
        Check("pas de doublon", M8.DueAlerts(sr, true, 15, games, null, fired, (2000000000L - 300) * 1000).Count == 0);
        due = M8.DueAlerts(sr, true, 15, games, null, fired, (2000000000L + 60) * 1000);
        Check("coup d'envoi", due.Select(d => d.Kind).SequenceEqual(new[] { "start" }));
        Check("match en sourdine", M8.DueAlerts(sr, true, 15, games, new HashSet<string> { sr[0].Id }, new HashSet<string>(), (2000000000L + 60) * 1000).Count == 0);
        Check("jeu désactivé", M8.DueAlerts(sr, true, 15, new Dictionary<string, bool> { ["valorant"] = false }, null, new HashSet<string>(), (2000000000L + 60) * 1000).Count == 0);
        Check("trop tard (1 h après)", M8.DueAlerts(sr, true, 15, games, null, new HashSet<string>(), (2000000000L + 3600) * 1000).Count == 0);
        Check("alertes coupées", M8.DueAlerts(sr, false, 15, games, null, new HashSet<string>(), (2000000000L + 60) * 1000).Count == 0);

        Section("« Regarder » : chaînes choisies");
        Check("streams du match + gentlemates", M8.WatchSources(sr[0]).Select(s => s.Key).SequenceEqual(new[] { "valorant_emea", "gentlemates" }));
        Check("sinon diffuseur officiel + gentlemates",
            M8.WatchSources(new M8Match { Game = "rocketleague" }).Select(s => s.Key).SequenceEqual(new[] { "rocketleague", "gentlemates" }));
        var st = new Dictionary<string, LiveInfo>
        {
            ["twitch:squeezie"] = new() { Live = true, Title = "M8 en finale !", Game = "VALORANT" },
            ["twitch:gentlemates"] = new() { Live = false },
            ["twitch:gotaga"] = new() { Live = true, Title = "Watchparty Gentle Mates", Game = "Call of Duty" },
        };
        Check("co-stream en live choisi (squeezie)",
            LiveStatus.PickStreams("valorant", new[] { "valorant_emea" }, M8.CoStreams["valorant"], new[] { "gotaga" }, st).SequenceEqual(new[] { "squeezie" }));
        Check("aucun co-stream → une chaîne suivie qui parle de M8 sur ce jeu",
            LiveStatus.PickStreams("callofduty", new[] { "callofduty" }, "brawks", new[] { "gotaga" }, st).SequenceEqual(new[] { "gotaga" }));
        Check("personne en live → diffusion officielle",
            LiveStatus.PickStreams("rocketleague", new[] { "rocketleague" }, "gentlemates", new string[0], st).SequenceEqual(new[] { "rocketleague" }));

        Section("Cache Nur Live et récupération");
        var cache = Path.Combine(Path.GetTempPath(), "lb-nl-cache.json");
        File.WriteAllText(cache, "{\"matches\":[{\"id\":\"valorant:x\",\"game\":\"valorant\",\"ts\":2000000000,\"opponent\":\"Fnatic\",\"opponentShort\":\"FNC\",\"tournament\":\"T\",\"stage\":\"\",\"status\":\"upcoming\",\"score\":\"\",\"url\":\"u\",\"streams\":[{\"platform\":\"twitch\",\"key\":\"valorant_emea\"}]}],\"tournaments\":[],\"events\":[],\"fetchedAt\":1999999000000}");
        var c = M8.ReadNurLiveCache(cache);
        Check("cache Nur Live relu", c != null && c.Value.Matches.Count == 1 && c.Value.Matches[0].Streams[0].Key == "valorant_emea" && c.Value.FetchedAt == 1999999000000);

        // ---------- Matchs : seulement les fichiers de Nur Live, aucune demande à Liquipedia ----------
        Section("M8 : lecture des fichiers de Nur Live (aucune demande réseau)");
        {
            string Tmp() { var d = Path.Combine(Path.GetTempPath(), "lb-m8-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d); return d; }
            long t0 = 1_800_000_000_000;
            string Cache(long at, string errors = "[]", int n = 1) =>
                "{\"matches\":[" + string.Join(",", Enumerable.Range(0, n).Select(i => "{\"id\":\"valorant:" + i + "\",\"game\":\"valorant\",\"ts\":" + (t0 / 1000 + 86400 + i * 3600) + ",\"opponent\":\"Fnatic\",\"opponentShort\":\"FNC\",\"status\":\"upcoming\",\"url\":\"u\",\"streams\":[]}")) +
                "],\"tournaments\":[],\"errors\":" + errors + ",\"fetchedAt\":" + at + "}";
            var own = Path.Combine(Tmp(), "matches-cache.json");

            // Nur Live absent
            var absent = new M8Service(own, Path.Combine(Path.GetTempPath(), "lb-pas-de-nurlive-" + Guid.NewGuid().ToString("N"), "matches-cache.json"));
            absent.Relire(t0);
            var ea = absent.Etat(t0);
            Check("sans Nur Live : raison dite, jamais « Vérifie ta connexion »", !absent.NurLiveTrouve && ea.Grave && ea.Titre.Contains("Nur Live n’est pas sur ce PC") && !ea.Detail.Contains("connexion"), ea.Titre);

            // Nur Live récent, nouvelle garde sans erreur, avec clé
            var nl = Tmp(); var nlc = Path.Combine(nl, "matches-cache.json");
            File.WriteAllText(nlc, Cache(t0 - 40 * 60_000));
            File.WriteAllText(Path.Combine(nl, "liquipedia-cle.txt"), "x");
            File.WriteAllText(Path.Combine(nl, "liquipedia-garde.json"), "{\"derniereDemande\":" + (t0 - 40 * 60_000) + ",\"derniereReussite\":" + (t0 - 40 * 60_000) + ",\"refus\":0,\"pauseJusqua\":0,\"raison\":\"\"}");
            var s1 = new M8Service(own, nlc); s1.Relire(t0);
            var e1 = s1.Etat(t0);
            Check("Nur Live récent : matchs repris, source Nur Live", s1.Matches.Count == 1 && s1.Source == "Nur Live" && s1.FetchedAtMs == t0 - 40 * 60_000);
            Check("récent : pas d’alerte, âge dit (40 min)", !e1.Grave && e1.Detail.Contains("il y a 40 min"), e1.Detail);
            Check("copie gardée par LiteBrowser", File.Exists(own) && new M8Service(own).Matches.Count == 1);

            // Vieux de 6 jours : âge réel, jamais « à jour »
            File.WriteAllText(nlc, Cache(t0 - 6 * 86400_000L));
            var s2 = new M8Service(own, nlc); s2.Relire(t0);
            var e2 = s2.Etat(t0);
            Check("6 jours : âge réel affiché, signalé comme ancien", e2.Vieux && e2.Grave && e2.Detail.Contains("il y a 6 jours"), e2.Titre + " / " + e2.Detail);

            // Garde : limite, pause de 3 h
            File.WriteAllText(Path.Combine(nl, "liquipedia-garde.json"), "{\"derniereDemande\":" + t0 + ",\"derniereReussite\":0,\"refus\":2,\"pauseJusqua\":" + (t0 + 3 * 3600_000L) + ",\"raison\":\"limite\"}");
            var s3 = new M8Service(own, nlc); s3.Relire(t0);
            var e3 = s3.Etat(t0);
            Check("limite : « Liquipedia demande de patienter », nouvel essai dans 3 h", e3.Grave && e3.Titre == "Liquipedia demande de patienter" && e3.Detail.Contains("dans 3 h"), e3.Detail);

            // Garde sans clé
            File.Delete(Path.Combine(nl, "liquipedia-cle.txt"));
            File.WriteAllText(Path.Combine(nl, "liquipedia-garde.json"), "{\"derniereDemande\":0,\"derniereReussite\":0,\"refus\":0,\"pauseJusqua\":0,\"raison\":\"\"}");
            var s4 = new M8Service(own, nlc); s4.Relire(t0);
            Check("sans clé : « Planning en pause : Nur Live a besoin d’une clé »", s4.Etat(t0).Titre.Contains("clé") && !s4.NurLiveACle, s4.Etat(t0).Titre);
            File.WriteAllText(Path.Combine(nl, "liquipedia-garde.json"), "{\"raison\":\"cle-refusee\",\"pauseJusqua\":" + (t0 + 86400_000L) + "}");
            File.WriteAllText(Path.Combine(nl, "liquipedia-cle.txt"), "x");
            var s4b = new M8Service(own, nlc); s4b.Relire(t0);
            Check("clé refusée : dit", s4b.Etat(t0).Titre == "Liquipedia refuse la clé de Nur Live");

            // Ancien Nur Live : fetchedAt remis à l'heure alors que tout a échoué (429 partout)
            var old = Tmp(); var oldc = Path.Combine(old, "matches-cache.json");
            var errs = "[" + string.Join(",", M8.Pages.Select(p => "{\"game\":\"" + p.Game + "\",\"error\":\"limite Liquipedia (429)\"}")) + "]";
            File.WriteAllText(oldc, Cache(t0 - 60_000, errs));
            var s5 = new M8Service(Path.Combine(Tmp(), "m.json"), oldc); s5.Relire(t0);
            var e5 = s5.Etat(t0);
            Check("ancien Nur Live tout en 429 : pas pris pour frais", s5.FetchedAtMs == 0 && e5.Grave && e5.Titre.Contains("limite") && e5.Detail.Contains("inconnue"), e5.Titre + " / " + e5.Detail);

            // Le dossier « NurLive » est le premier cherché par l'appli
            var rootDir = new DirectoryInfo(AppContext.BaseDirectory);
            while (rootDir != null && !File.Exists(Path.Combine(rootDir.FullName, "LiteBrowser.csproj"))) rootDir = rootDir.Parent;
            string Root = rootDir?.FullName ?? ".";
            Check("Program : dossier NurLive lu en premier", File.ReadAllText(Path.Combine(Root, "Program.cs")).Contains("Path.Combine(appData, \"NurLive\", \"matches-cache.json\")"));
            // Aucune demande à Liquipedia dans le code de l'appli
            var srcs = Directory.GetFiles(Root, "*.cs").Concat(Directory.GetFiles(Path.Combine(Root, "Features"), "*.cs")).Where(f => !f.EndsWith(".Test.cs"))
                .Select(File.ReadAllText).Concat(new[] { File.ReadAllText(Path.Combine(Root, "home.html")), File.ReadAllText(Path.Combine(Root, "baie.html")) });
            Check("aucun appel à api.php ni à l’API Liquipedia dans l’appli", !srcs.Any(t => t.Contains("api.php") || t.Contains("api.liquipedia.net")));
            Check("le fichier de clé de Nur Live n’est jamais lu", !File.ReadAllText(Path.Combine(Root, "M8.cs")).Contains("ReadAllText(Path.Combine(dir, \"liquipedia-cle"));
        }

        // ---------- Tournois hors page d'équipe (Coupe de France Slash 2026, page réelle) ----------
        Section("M8 : tournois hors page d'équipe");
        Section("M8 : affiche publiée sans horaire (Monster Launch Invitational, page réelle du 04/11/2026)");
        const string cdlTitle = "Call of Duty League/Season 8/Monster Launch Invitational";
        var cdl = File.ReadAllText(Path.Combine(Fixtures, "m8", "cdl_mli_sans_horaires.html"));
        long cdlNow = new DateTimeOffset(2026, 11, 4, 20, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var mli = M8.ParseTournamentPage(cdl, "callofduty", "callofduty", cdlTitle, cdlNow);
        Check("M8 vs Cloud9 New York trouvé", mli.Count == 1 && mli[0].Opponent == "Cloud9 New York", mli.Count + " match(s)");
        long at20h = new DateTimeOffset(2026, 11, 6, 19, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        Check("vendredi 20 h à Paris, marqué à confirmer", mli.Count == 1 && !mli[0].TimeUnknown && mli[0].Ts == at20h && mli[0].Stage == "Groupe D · heure à confirmer" && mli[0].Tournament == "Monster Launch Invitational");
        Check("alerte 15 min avant", M8.DueAlerts(mli, true, 15, null, new HashSet<string>(), new HashSet<string>(), (at20h - 600) * 1000).Count == 1);
        var mliDuring = M8.ParseTournamentPage(cdl, "callofduty", "callofduty", cdlTitle, new DateTimeOffset(2026, 11, 7, 9, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds());
        Check("sans heure connue : date du jour pendant le tournoi", mliDuring.Count == 1 && mliDuring[0].TimeUnknown && mliDuring[0].Stage == "Groupe D" && M8.DateFr(mliDuring[0].Ts) == "sam. 7 nov.");
        Check("sans heure connue : aucune alerte", M8.DueAlerts(mliDuring, true, 15, null, new HashSet<string>(), new HashSet<string>(), mliDuring[0].Ts * 1000).Count == 0);
        Check("sans heure connue : reste « à venir »", M8.RefreshStatus(mliDuring, (mliDuring[0].Ts + 3600) * 1000)[0].Status == "upcoming");
        Check("après le tournoi : plus affiché", M8.ParseTournamentPage(cdl, "callofduty", "callofduty", cdlTitle, new DateTimeOffset(2026, 11, 10, 9, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds()).Count == 0);
        var nlTours = M8.UndatedAsTournaments(mliDuring);
        Check("Nur Live : sans heure, présenté comme tournoi à venir", nlTours.Count == 1 && nlTours[0].Name.Contains("M8 vs " + mliDuring[0].OpponentShort) && nlTours[0].When.Contains("horaire à venir"), nlTours.Count == 1 ? nlTours[0].Name : "");
        Check("Nur Live : avec heure, match normal", M8.UndatedAsTournaments(mli).Count == 0);
        var cdf = File.ReadAllText(Path.Combine(Fixtures, "m8", "rl_cdf_slash_2026.html"));
        long cdfNow = DateTimeOffset.Parse("2026-11-01T19:00:00Z").ToUnixTimeMilliseconds();
        var cm = M8.ParseTournamentPage(cdf, "rocketleague", "rocketleague", "NEO/Coupe de France Slash/2026", cdfNow);
        Check("Coupe de France : 10 matchs de M8 (et aucun autre)", cm.Count == 10 && cm.All(m => m.Opponent != "Gentle Mates"), cm.Count.ToString());
        var first = cm.FirstOrDefault();
        Check("1er match : lundi 2/11 19:30 contre Karmine Corp (KC)", first != null && first.Ts == 1793644200 && first.Opponent == "Karmine Corp" && first.OpponentShort == "KC",
            first == null ? "" : $"{first.Ts} {first.Opponent}");
        Check("nom du tournoi lisible", first?.Tournament == "Coupe de France Slash 2026", first?.Tournament);
        Check("phase en français (Jour 1)", first?.Stage == "Jour 1", first?.Stage);
        Check("lien vers la page du tournoi", first?.Url == "https://liquipedia.net/rocketleague/NEO/Coupe_de_France_Slash/2026", first?.Url);
        Check("« Regarder » : stream Slash (slash_ftv) trouvé", first != null && first.Streams.Count(x => x.Platform == "twitch") == 1 && first.Streams.Any(x => x.Key == "slash_ftv"),
            first == null ? "" : string.Join(",", first.Streams.Select(x => x.Platform + ":" + x.Key)));
        Check("phases traduites", M8.StageFr("Semifinals") == "Demi-finales" && M8.StageFr("Grand Final") == "Finale" && M8.StageFr("Week 3") == "Semaine 3");

        var merged = M8Service.Merge(new[] { new M8Match { Id = "rocketleague:ID_1", Game = "rocketleague", Ts = 1793644200, Opponent = "Karmine Corp", OpponentShort = "KC" } }, cm);
        Check("fusion sans doublon avec la page d'équipe", merged.Count == 10, merged.Count.ToString());

    }

    // ------------------------------------------------------------------
    static void NurLiveTests()
    {
        Section("Lecteurs de Nur Live (surveillance des pubs figées)");
        Check("lecteur Twitch reconnu", NurLive.PlayerKind("https://player.twitch.tv/?channel=Gotaga&parent=nurlive.home") == "twitch");
        Check("chaîne Twitch lue en minuscules", NurLive.ChannelOf("twitch", "https://player.twitch.tv/?parent=a&channel=Gotaga") == "twitch:gotaga");
        Check("chat Kick ignoré, lecteur Kick reconnu", NurLive.PlayerKind("https://player.kick.com/xqc/chatroom") == "" && NurLive.ChannelOf("kick", "https://player.kick.com/XQC?autoplay=true") == "kick:xqc");
        Check("lecteur YouTube intégré reconnu", NurLive.PlayerKind("https://www.youtube.com/embed/abc") == "youtube");
        Check("page ordinaire ignorée", NurLive.PlayerKind("https://www.twitch.tv/gotaga") == "" && NurLive.PlayerKind("pas une adresse") == "");
        Check("sonde : relance demandée ou non", NurLive.ProbeScript(true).Contains("const RESUME = true") && NurLive.ProbeScript(false).Contains("const RESUME = false"));
        Check("sonde : le mot Publicité d'un stream sponsorisé n'est pas une pub", !NurLive.ProbeScript(false).Contains("Publicit[ée]") && NurLive.ProbeScript(false).Contains("video-ad-label"));
        Section("Intégration de Nur Live");
        var root = Path.Combine(Path.GetTempPath(), "lb-nurlive-test");
        if (Directory.Exists(root)) Directory.Delete(root, true);
        var src = Path.Combine(root, "nur-live");
        Directory.CreateDirectory(Path.Combine(src, "ui", "js"));
        Directory.CreateDirectory(Path.Combine(src, "ui", "assets"));
        Directory.CreateDirectory(Path.Combine(src, "core"));
        File.WriteAllText(Path.Combine(src, "ui", "index.html"), "<html></html>");
        File.WriteAllText(Path.Combine(src, "ui", "js", "app.js"), "import x from './util.js';\nconst PARENTS = [\"127.0.0.1\", \"localhost\"];\nconsole.log(PARENTS);");
        File.WriteAllText(Path.Combine(src, "ui", "assets", "logo.png"), "png");
        File.WriteAllText(Path.Combine(src, "core", "model.js"), "module.exports = { reduce: (s) => s };");
        File.WriteAllText(Path.Combine(src, "core", "sources.js"), "module.exports = { sourceId: (s) => s.platform + ':' + s.key };");

        Check("dossier Nur Live reconnu", NurLive.FindFolder(new[] { Path.Combine(root, "absent"), src }) == src);
        Check("dossier incomplet ignoré", NurLive.FindFolder(new[] { Path.Combine(root) }) == null);
        Check("cherché sur le Bureau, dans Documents et OneDrive", NurLive.Candidates(null).Any(c => c.EndsWith(Path.Combine("Desktop", "nur-live"))) &&
                                                                  NurLive.Candidates(null).Any(c => c.Contains("OneDrive")));
        var dst = Path.Combine(root, "copie");
        NurLive.Prepare(src, dst);
        var app = File.ReadAllText(Path.Combine(dst, "js", "app.js"));
        Check("interface copiée (avec les images)", File.Exists(Path.Combine(dst, "index.html")) && File.Exists(Path.Combine(dst, "assets", "logo.png")));
        Check("lecteurs Twitch autorisés sur la page du navigateur", app.Contains("const PARENTS = [location.hostname];") && !app.Contains("127.0.0.1"));
        Check("variante d'écriture aussi adaptée", NurLive.PatchApp("const PARENTS = ['a','b'];") == "const PARENTS = [location.hostname];");
        Check("le dossier d'origine n'est pas modifié", File.ReadAllText(Path.Combine(src, "ui", "js", "app.js")).Contains("127.0.0.1"));
        Check("synchro : rien à recopier si rien n'a changé", NurLive.Sync(src, dst) == 0);
        File.WriteAllText(Path.Combine(src, "ui", "index.html"), "<html>v2</html>");
        File.WriteAllText(Path.Combine(src, "ui", "js", "app.js"), "const PARENTS = [\"127.0.0.1\", \"localhost\"];\nconsole.log('v2');");
        int synced = NurLive.Sync(src, dst);
        Check("synchro : seuls les 2 fichiers modifiés sont recopiés", synced == 2, synced + " fichier(s)");
        Check("synchro : nouvelle version servie, lecteurs Twitch toujours autorisés", File.ReadAllText(Path.Combine(dst, "index.html")) == "<html>v2</html>" &&
              File.ReadAllText(Path.Combine(dst, "js", "app.js")).Contains("const PARENTS = [location.hostname];") && File.ReadAllText(Path.Combine(dst, "js", "app.js")).Contains("v2"));
        Check("synchro : les fichiers inchangés restent en place", File.Exists(Path.Combine(dst, "assets", "logo.png")));
        var bridge = NurLive.Bridge("A/*__SOURCES__*/B/*__MODEL__*/C", "S", "M");
        Check("pont : modules insérés", bridge == "ASBMC");
        var real = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "nurbridge.js"));
        Check("pont réel : emplacements des modules présents", real.Contains("/*__SOURCES__*/") && real.Contains("/*__MODEL__*/") && real.Contains("window.nur ="));
    }

    // ------------------------------------------------------------------
    static void ChannelTests()
    {
        Section("Chaînes (Twitch, Kick, YouTube)");
        (string In, string Id)[] cases =
        {
            ("gotaga", "twitch:gotaga"), ("https://www.twitch.tv/Squeezie", "twitch:squeezie"), ("@ZeratoR", "twitch:zerator"),
            ("twitch: kamet0", "twitch:kamet0"), ("https://kick.com/amouranth", "kick:amouranth"), ("kick:xqc", "kick:xqc"),
            ("https://www.youtube.com/watch?v=dQw4w9WgXcQ", "youtube:v_dQw4w9WgXcQ"),
            ("https://www.youtube.com/channel/UCxxxxxxxxxxxxxxxxxxxxxx", "youtube:c_UCxxxxxxxxxxxxxxxxxxxxxx"),
            ("a", null), ("twitch.tv/directory", null), ("", null),
        };
        foreach (var (i, id) in cases)
        {
            var c = Channels.Parse(i);
            Check($"« {i} » → {id ?? "refusé"}", c?.Id == id, c?.Id);
        }
        Check("lecteur Twitch avec parent", Channels.PlayerUrl(new Channel { Key = "gentlemates" }, "litebrowser.home", true)
            == "https://player.twitch.tv/?channel=gentlemates&parent=litebrowser.home&muted=true&autoplay=true");
        Check("chat Twitch sombre", Channels.ChatUrl(new Channel { Key = "gentlemates" }, "litebrowser.home", true)
            == "https://www.twitch.tv/embed/gentlemates/chat?parent=litebrowser.home&darkpopout");
        Check("6 chaînes par défaut (comme Nur Live)", Channels.DefaultList().Count == 6 && Channels.DefaultList()[0].Notify);

        var nl = Path.Combine(Path.GetTempPath(), "lb-nl-state.json");
        File.WriteAllText(nl, "{\"version\":3,\"sources\":[{\"platform\":\"twitch\",\"key\":\"gentlemates\",\"label\":\"Gentle Mates\",\"fav\":true,\"notify\":true},{\"platform\":\"kick\",\"key\":\"xqc\",\"label\":\"xQc\"},{\"platform\":\"twitch\",\"key\":\"gentlemates\"},{\"platform\":\"bad\",\"key\":\"x\"}]}");
        var imported = Channels.ReadNurLive(nl);
        Check("chaînes de Nur Live reprises (doublons et inconnues retirés)", imported.Count == 2 && imported[0].Fav && imported[0].Notify && imported[1].Id == "kick:xqc");

        Section("Statut en live (DecAPI)");
        Check("« x is offline » → hors ligne", LiveStatus.ParseUptime("gentlemates is offline") == false);
        Check("« 2 hours, 3 minutes » → en live", LiveStatus.ParseUptime("2 hours, 3 minutes, 10 seconds") == true);
        Check("« User not found » → hors ligne", LiveStatus.ParseUptime("User not found: zzzz") == false);
        Check("durée du live : 2 h 03 min 10 s", LiveStatus.ParseUptimeDuration("2 hours, 3 minutes, 10 seconds") == new TimeSpan(2, 3, 10));
        Check("durée du live : hors ligne → aucune", LiveStatus.ParseUptimeDuration("gentlemates is offline") == null);
        {
            using var vd = System.Text.Json.JsonDocument.Parse("""[{"node":{"id":"111","createdAt":"2026-12-21T20:00:00Z","lengthSeconds":7200,"status":"RECORDED"}},{"node":{"id":"100","createdAt":"2026-12-20T20:00:00Z","lengthSeconds":3600,"status":"RECORDED"}}]""");
            long at = DateTimeOffset.Parse("2026-12-21T21:02:23Z").ToUnixTimeMilliseconds();
            Check("rediffusion du temps fort : la bonne vidéo, 20 s avant", LiveStatus.PickVod(vd.RootElement, at) == "https://www.twitch.tv/videos/111?t=1h02m03s", LiveStatus.PickVod(vd.RootElement, at) ?? "null");
            long late = DateTimeOffset.Parse("2026-12-22T09:00:00Z").ToUnixTimeMilliseconds();
            Check("… instant hors de toute rediffusion → aucune", LiveStatus.PickVod(vd.RootElement, late) == null);
        }
        Check("erreur inconnue → statut inconnu", LiveStatus.ParseUptime("Rate limit exceeded") == null);
        var prev = new Dictionary<string, LiveInfo> { ["twitch:a"] = new() { Live = false }, ["twitch:b"] = new() { Live = true }, ["twitch:c"] = new() { Live = null } };
        var next = new Dictionary<string, LiveInfo> { ["twitch:a"] = new() { Live = true }, ["twitch:b"] = new() { Live = true }, ["twitch:c"] = new() { Live = true } };
        Check("alerte seulement quand on passe de hors ligne à en live", LiveStatus.WentLive(prev, next).SequenceEqual(new[] { "twitch:a" }));
    }

    // ------------------------------------------------------------------
    static void PrayerParsing()
    {
        Section("Horaires de prière");
        var day = Prayers.Parse(File.ReadAllText(Path.Combine(Fixtures, "aladhan.json")), new DateTime(2026, 11, 1), "Creutzwald");
        Check("6 horaires lus", day.Times.Count == 6, day.Times.Count.ToString());
        Check("Fajr 06:10", day.Times.First(t => t.Key == "Fajr").Time == new TimeSpan(6, 10, 0));
        Check("Isha 18:23", day.Times.First(t => t.Key == "Isha").Time == new TimeSpan(18, 23, 0));
        Check("date hégirienne en français", day.Hijri == "21 Joumada al-Oula 1448", day.Hijri);

        var n1 = Prayers.Next(day, new DateTime(2026, 11, 1, 13, 0, 0));
        Check("13h00 → prochaine = Asr", n1.Name == "Asr", n1.Name);
        var n2 = Prayers.Next(day, new DateTime(2026, 11, 1, 6, 30, 0));
        Check("6h30 → Dhuhr (le lever du soleil ne compte pas)", n2.Name == "Dhuhr", n2.Name);
        var n3 = Prayers.Next(day, new DateTime(2026, 11, 1, 22, 0, 0));
        Check("22h00 → Fajr du lendemain", n3.Name == "Fajr" && n3.At.Day == 2, n3.Name + " " + n3.At);

        Section("Horaires de la mosquée (Mawaqit)");
        Check("lien complet", Mawaqit.NormalizeUrl("https://mawaqit.net/fr/grande-mosquee-de-paris") == "https://mawaqit.net/fr/grande-mosquee-de-paris");
        Check("lien sans https", Mawaqit.NormalizeUrl("mawaqit.net/en/m/Mosquee-Creutzwald-57150") == "https://mawaqit.net/fr/mosquee-creutzwald-57150");
        Check("nom court seul", Mawaqit.NormalizeUrl("grande-mosquee-de-paris") == "https://mawaqit.net/fr/grande-mosquee-de-paris");
        {
            // v5.0.3 : calendrier Mawaqit gardé par Sanctuary (mosque-calendar.json), lu quand mawaqit.net est illisible
            var months = string.Join(",", Enumerable.Range(1, 12).Select(m => m == 12
                ? "{\"22\":[\"07:07\",\"08:26\",\"13:00\",\"14:21\",\"16:43\",\"19:00\"]}" : "{}"));
            var cal = "{\"slug\":\"mosquee-exemple\",\"name\":\"Mosquée Exemple\",\"fetchedAt\":\"2026-11-12T00:00:00Z\",\"jumua\":\"13:00\",\"calendar\":[" + months + "]}";
            var d = Mawaqit.FromCalendar(cal, new DateTime(2026, 12, 22), "mosquee-exemple", "calendrier Mawaqit de Sanctuary");
            Check("calendrier de Sanctuary : les 6 horaires de la mosquée", d != null && d.Times.Count == 6 && d.Times[0].Time == new TimeSpan(7, 7, 0) && d.Times[5].Time == new TimeSpan(19, 0, 0));
            Check("… nom, source, Jumu'a et date hégirienne", d != null && d.City == "Mosquée Exemple" && d.Source.Contains("Sanctuary") && d.Jumua == "13:00" && d.Hijri.Contains("1448"), d?.Source + " / " + d?.Hijri);
            Check("… autre mosquée → ignoré", Mawaqit.FromCalendar(cal, new DateTime(2026, 12, 22), "grande-mosquee-de-paris", "x") == null);
            Check("… jour absent → ignoré", Mawaqit.FromCalendar(cal, new DateTime(2026, 12, 23), "mosquee-exemple", "x") == null);
            Check("… fichier illisible → ignoré", Mawaqit.FromCalendar("{oups", DateTime.Today, null, "x") == null);
            // Perf P2 : le calendrier n'a pas d'année ; lu une autre année que celle de sa lecture (fetchedAt)
            Check("… sans date de lecture (fetchedAt) → ignoré", Mawaqit.FromCalendar(cal.Replace("\"fetchedAt\":\"2026-11-12T00:00:00Z\",", ""), new DateTime(2026, 12, 22), null, "x") == null);
            Check("changements d'heure : 29/03/2026, 25/10/2026, 28/03/2027, 31/10/2027", Mawaqit.LastSunday(2026, 3).Day == 29 && Mawaqit.LastSunday(2026, 10).Day == 25
                && Mawaqit.LastSunday(2027, 3).Day == 28 && Mawaqit.LastSunday(2027, 10).Day == 31 && Mawaqit.HeureEte(new DateTime(2027, 10, 25)) && !Mawaqit.HeureEte(new DateTime(2026, 10, 25)));
            // calendrier 2026 « astronomique » : tous les horaires sautent d'1 h aux changements d'heure de 2026
            string Year(int y, Func<DateTime, int> fixedDhuhr)
            {
                var ms = new List<string>();
                for (int m = 1; m <= 12; m++)
                {
                    var days = new List<string>();
                    for (int dd = 1; dd <= DateTime.DaysInMonth(y, m); dd++)
                    {
                        var day = new DateTime(y, m, dd);
                        int ete = Mawaqit.HeureEte(day) ? 60 : 0;
                        int drift = day.DayOfYear / 4; // dérive lente d'un jour à l'autre (moins de 1 min)
                        string T(int min) => TimeSpan.FromMinutes(min).ToString(@"hh\:mm");
                        int dh = fixedDhuhr(day);
                        days.Add($"\"{dd}\":[\"{T(360 + drift + ete)}\",\"{T(450 + drift + ete)}\",\"{T(dh >= 0 ? dh : 750 + ete)}\",\"{T(900 - drift / 2 + ete)}\",\"{T(1050 - drift / 2 + ete)}\",\"{T(1140 - drift / 2 + ete)}\"]");
                    }
                    ms.Add("{" + string.Join(",", days) + "}");
                }
                return "{\"slug\":\"m\",\"name\":\"Mosquée test\",\"fetchedAt\":\"" + y + "-11-12T00:00:00Z\",\"calendar\":[" + string.Join(",", ms) + "]}";
            }
            var astro = Year(2026, _ => -1);
            var oct25 = Mawaqit.FromCalendar(astro, new DateTime(2027, 10, 25), null, "x");
            var oct25Cal = Mawaqit.FromCalendar(astro, new DateTime(2026, 10, 25), null, "x");
            Check("fetchedAt 2026, date 25/10/2027 (encore l'heure d'été en 2027) : +1 h, la bonne heure",
                oct25 != null && oct25Cal != null && Enumerable.Range(0, 6).All(i => oct25.Times[i].Time == oct25Cal.Times[i].Time + TimeSpan.FromHours(1)),
                oct25 == null ? "refusé" : string.Join(" ", oct25.Times.Select(x => x.Time.ToString(@"hh\:mm"))));
            var mar28 = Mawaqit.FromCalendar(astro, new DateTime(2027, 3, 28), null, "x");
            var mar28Cal = Mawaqit.FromCalendar(astro, new DateTime(2026, 3, 28), null, "x");
            Check("… 28/03/2027 (déjà l'heure d'été en 2027, pas en 2026) : +1 h", mar28 != null && mar28.Times[0].Time == mar28Cal.Times[0].Time + TimeSpan.FromHours(1));
            var mar29 = Mawaqit.FromCalendar(astro, new DateTime(2027, 3, 29), null, "x");
            var mar29Cal = Mawaqit.FromCalendar(astro, new DateTime(2026, 3, 29), null, "x");
            Check("… 29/03/2027 (heure d'été les deux années) : inchangé", mar29 != null && mar29.Times[0].Time == mar29Cal.Times[0].Time);
            var dec = Mawaqit.FromCalendar(astro, new DateTime(2027, 12, 22), null, "x");
            Check("… 22/12/2027 (hiver les deux années) : inchangé", dec != null && dec.Times[0].Time == Mawaqit.FromCalendar(astro, new DateTime(2026, 12, 22), null, "x").Times[0].Time);
            var y2025 = Mawaqit.FromCalendar(astro, new DateTime(2025, 10, 25), null, "x"); // 2025 : changement le 26/10 → encore l'heure d'été
            Check("… lu pour 2025 (25/10/2025, heure d'été) : +1 h aussi", y2025 != null && y2025.Times[0].Time == oct25Cal.Times[0].Time + TimeSpan.FromHours(1));
            // Dhuhr fixé à 13 h l'hiver (comme sur de vrais calendriers de mosquée) : il ne saute pas d'1 h → refus, jamais 1 h d'écart
            var fixe = Year(2026, d => Mawaqit.HeureEte(d) ? -1 : 780);
            Check("Dhuhr fixé à 13 h l'hiver : 25/10/2027 refusé (le hub puis le calcul prennent la main)", Mawaqit.FromCalendar(fixe, new DateTime(2027, 10, 25), null, "x") == null);
            Check("… mais un jour du même côté (22/12/2027) reste lu", Mawaqit.FromCalendar(fixe, new DateTime(2027, 12, 22), null, "x")?.Times[2].Time == new TimeSpan(13, 0, 0));
            Check("… et l'année du calendrier reste lue telle quelle (25/10/2026)", Mawaqit.FromCalendar(fixe, new DateTime(2026, 10, 25), null, "x")?.Times[2].Time == new TimeSpan(13, 0, 0));
            // calendrier sans heure d'été du tout : lu tel quel une autre année
            var platNoDst = Year2NoDst();
            string Year2NoDst()
            {
                var ms = new List<string>();
                for (int m = 1; m <= 12; m++)
                    ms.Add("{" + string.Join(",", Enumerable.Range(1, DateTime.DaysInMonth(2026, m)).Select(dd => $"\"{dd}\":[\"06:00\",\"07:00\",\"12:30\",\"15:30\",\"18:00\",\"19:30\"]")) + "}");
                return "{\"slug\":\"m\",\"fetchedAt\":\"2026-01-05T08:00:00Z\",\"calendar\":[" + string.Join(",", ms) + "]}";
            }
            Check("calendrier sans heure d'été : lu tel quel en 2027", Mawaqit.FromCalendar(platNoDst, new DateTime(2027, 10, 25), null, "x")?.Times[0].Time == new TimeSpan(6, 0, 0));
            // un vrai calendrier de mosquée (fichier LITEBROWSER_PRIERE_CAL, s'il est donné) : 25/10/2027 → refus ou la bonne heure, jamais 1 h d'écart
            var vrai = Environment.GetEnvironmentVariable("LITEBROWSER_PRIERE_CAL");
            if (vrai != null && File.Exists(vrai))
            {
                var j = File.ReadAllText(vrai);
                var v27 = Mawaqit.FromCalendar(j, new DateTime(2027, 10, 25), null, "x");
                Check("vrai calendrier 2026 lu le 25/10/2027 : refusé (Dhuhr fixé l'hiver)", v27 == null, v27 == null ? "" : string.Join(" ", v27.Times.Select(x => x.Time.ToString(@"hh\:mm"))));
                Check("… le 22/12/2026 : lu tel quel", Mawaqit.FromCalendar(j, new DateTime(2026, 12, 22), null, "x") != null);
            }
            Check("nom court tiré du lien", Mawaqit.SlugOf("https://mawaqit.net/fr/mosquee-exemple") == "mosquee-exemple");
        }
        Check("lien hors Mawaqit refusé", Mawaqit.NormalizeUrl("https://google.com/x y") == null);
        var mq = File.ReadAllText(Path.Combine(Fixtures, "mawaqit_paris.html"));
        var nov1 = Mawaqit.Parse(mq, new DateTime(2026, 11, 1));
        Check("nom de la mosquée", nov1.City == "GRANDE MOSQUÉE DE PARIS", nov1.City);
        Check("1er novembre : Fajr 06:01, Isha 19:00", nov1.Times.First(t => t.Key == "Fajr").Time == new TimeSpan(6, 1, 0) && nov1.Times.First(t => t.Key == "Isha").Time == new TimeSpan(19, 0, 0));
        Check("6 horaires dont le lever du soleil 07:37", nov1.Times.Count == 6 && nov1.Times[1].Time == new TimeSpan(7, 37, 0));
        Check("Jumu'a 12:50", nov1.Jumua == "12:50", nov1.Jumua);
        Check("date hégirienne calculée", !string.IsNullOrEmpty(nov1.Hijri) && nov1.Hijri.Contains("1448"), nov1.Hijri);
        var feb29 = Mawaqit.Parse(mq, new DateTime(2028, 2, 29));
        Check("autre jour lu dans le calendrier annuel (29 février)", feb29.Times.First(t => t.Key == "Dhuhr").Time == new TimeSpan(13, 8, 0));
        bool bad = false;
        try { Mawaqit.Parse("<html>pas une mosquée</html>", DateTime.Today); } catch (InvalidDataException) { bad = true; }
        Check("page qui n'est pas une mosquée : erreur claire", bad);

        Section("Ajustement manuel des horaires");
        var off = PrayerAdjust.ParseOffsets("Fajr:5, Isha:-3,Dhuhr:0,Sunrise:10,bad");
        Check("décalages lus", off.Count == 3 && off["Fajr"] == 5 && off["Isha"] == -3);
        var adj = PrayerAdjust.Apply(Mawaqit.Parse(mq, new DateTime(2026, 11, 1)), off);
        Check("Fajr +5 → 06:06, Isha −3 → 18:57", adj.Times.First(t => t.Key == "Fajr").Time == new TimeSpan(6, 6, 0) && adj.Times.First(t => t.Key == "Isha").Time == new TimeSpan(18, 57, 0));
        Check("le lever du soleil ne bouge pas", adj.Times.First(t => t.Key == "Sunrise").Time == new TimeSpan(7, 37, 0));
        Check("format enregistré", PrayerAdjust.Format(off) == "Fajr:5,Isha:-3,Sunrise:10", PrayerAdjust.Format(off));

        var withTz ="{\"data\":{\"timings\":{\"Fajr\":\"06:10 (CET)\",\"Sunrise\":\"07:21 (CET)\",\"Dhuhr\":\"12:17 (CET)\",\"Asr\":\"14:47 (CET)\",\"Maghrib\":\"17:12 (CET)\",\"Isha\":\"18:23 (CET)\"}}}";
        Check("format « 06:10 (CET) » accepté", Prayers.Parse(withTz, DateTime.Today, "x").Times.Count == 6);
        Check("adresse API correcte (point décimal)",
            Prayers.ApiUrl(new DateTime(2026, 11, 1), 49.205, 6.696, 12) ==
            "https://api.aladhan.com/v1/timings/01-11-2026?latitude=49.205&longitude=6.696&method=12");
    }

    // ------------------------------------------------------------------
    static void ToolsTests()
    {
        Section("Outils de page");
        var when = new DateTime(2026, 11, 15, 9, 5, 7);
        Check("nom de capture : titre + date", PageTools.ShotFileName("Gentle Mates – Wikipédia", "https://fr.wikipedia.org/", when, false) == "Gentle Mates – Wikipédia – 2026-11-15 à 09.05.07.png",
            PageTools.ShotFileName("Gentle Mates – Wikipédia", "https://fr.wikipedia.org/", when, false));
        Check("nom de capture : page entière", PageTools.ShotFileName("Accueil", null, when, true).EndsWith("09.05.07 (page entière).png"));
        Check("nom de capture : caractères interdits retirés", PageTools.ShotFileName("a/b:c*d?\"e<f>|g\\h", null, when, false).StartsWith("a b c d e f g h – "),
            PageTools.ShotFileName("a/b:c*d?\"e<f>|g\\h", null, when, false));
        Check("nom de capture : sans titre = le site", PageTools.ShotFileName("  ", "https://www.twitch.tv/gentlemates", when, false).StartsWith("twitch.tv – "));
        Check("nom de capture : rien du tout", PageTools.ShotFileName(null, "about:blank", when, false).StartsWith("Page – "));
        Check("nom de capture : nom réservé de Windows", PageTools.ShotFileName("con", null, when, false).StartsWith("_con – "));
        var longName = PageTools.ShotFileName(new string('x', 300), null, when, false);
        Check("nom de capture : titre trop long coupé", longName.Length < 110, longName.Length.ToString());
        var taken = new HashSet<string> { "a.png", "a (2).png" };
        Check("nom libre : (3)", PageTools.UniqueName("a.png", taken.Contains) == "a (3).png");
        Check("nom libre : déjà libre", PageTools.UniqueName("b.png", taken.Contains) == "b.png");
        Check("compteur : 3 / 12", PageTools.FindCounter(3, 12, "m8") == "3 / 12");
        Check("compteur : aucun résultat", PageTools.FindCounter(-1, 0, "zz") == "Aucun résultat");
        Check("compteur : rien tapé", PageTools.FindCounter(0, 0, "") == "");
        Check("compteur : actif inconnu", PageTools.FindCounter(-1, 5, "a") == "0 / 5");
        var c1 = PageTools.FullPageClip(1280.4, 3000, 1.25);
        Check("page entière à 125 % : clip.scale = 1 (le moteur applique déjà le dpr)", c1.Width == 1281 && c1.Height == 3000 && c1.Scale == 1 && !c1.Cut && c1.PixelHeight == 3750, c1.ToString());
        var c1b = PageTools.FullPageClip(1040, 5472, 1.5);
        Check("page entière à 150 % : image = CSS × 1,5", c1b.Scale == 1 && c1b.PixelWidth == 1560 && c1b.PixelHeight == 8208 && !c1b.Cut, c1b.ToString());
        var c1c = PageTools.FullPageClip(1280, 3000, 1);
        Check("page entière à 100 % : taille CSS", c1c.Scale == 1 && c1c.PixelWidth == 1280 && c1c.PixelHeight == 3000, c1c.ToString());
        var c2 = PageTools.FullPageClip(1280, 40000, 1.5);
        Check("page entière : très longue, coupée sous 16384 px réels", c2.Height == 16384 && c2.Cut && c2.PixelHeight <= 16384 && c2.PixelHeight > 16300, c2.ToString());
        var c3 = PageTools.FullPageClip(1280, 12000, 2);
        Check("page entière : échelle réduite plutôt que coupée", c3.Height == 12000 && c3.PixelHeight <= 16384 && c3.Scale < 1 && !c3.Cut, c3.ToString());
        var c3b = PageTools.FullPageClip(1280, 12000, 1.5);
        Check("page entière à 150 % : la limite compte le dpr (18 000 px réels → réduite)", c3b.PixelHeight <= 16384 && c3b.Scale < 1 && !c3b.Cut, c3b.ToString());
        var c4 = PageTools.FullPageClip(16000, 16000, 1);
        Check("page entière : surface limitée", c4.PixelWidth * c4.PixelHeight <= 150_000_001 && c4.PixelWidth <= 16384, c4.ToString());
        var c4b = PageTools.FullPageClip(9000, 9000, 1.25);
        Check("page entière : surface limitée en comptant le dpr", c4b.PixelWidth * c4b.PixelHeight <= 150_000_001, c4b.ToString());
        var c5 = PageTools.FullPageClip(double.NaN, 0, 0);
        Check("page entière : mesures absurdes", c5.Width == 1 && c5.Height == 1 && c5.Scale == 1, c5.ToString());
        Check("image dans l'image : réussite = pas de message", PageTools.PipMessage("ok") == null && PageTools.PipMessage("ok:playing:300") == null && PageTools.PipMessage("closed") == null);
        Check("image dans l'image : pas de vidéo", PageTools.PipMessage("none")?.Title == "Aucune vidéo sur cette page");
        Check("image dans l'image : refus du site", PageTools.PipMessage("refused")?.Title.Contains("refuse") == true);
        Check("image dans l'image : refus du navigateur expliqué", PageTools.PipMessage("error:NotAllowedError:x")?.Text.Contains("Clique") == true);
        Check("image dans l'image : erreur inconnue", PageTools.PipMessage("error:Foo:bar")?.Text == "bar" && PageTools.PipMessage(null) != null);
    }

    // ------------------------------------------------------------------
    static void YouTube()
    {
        Section("Bloqueur de pubs YouTube (Node.js)");
        var node = FindNode();
        if (node == null) { Console.WriteLine("  (Node.js absent, test ignoré)"); return; }
        var scriptFile = Path.Combine(Path.GetTempPath(), "lb_yt_adblock.js");
        File.WriteAllText(scriptFile, YouTubeAdblock.Script);
        var psi = new ProcessStartInfo(node, $"\"{Path.Combine(AppContext.BaseDirectory, "youtube_test.js")}\" \"{scriptFile}\"")
        { RedirectStandardOutput = true, RedirectStandardError = true };
        using var p = Process.Start(psi);
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        foreach (var line in output.Split('\n').Where(l => l.Trim().Length > 0)) Console.WriteLine(line.StartsWith("  ") ? line : "         " + line);
        Check("script YouTube validé", p.ExitCode == 0);
    }


    static void Mobilic()
    {
        Section("Pré-remplissage Mobilic");
        var js = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "mobilic-prefill.js"));
        Check("limité au domaine Mobilic", js.Contains("mobilic.beta.gouv.fr"));
        Check("inactif dans un iframe (cadre principal seulement)", js.Contains("window.top !== window"));
        Check("nom de mission par défaut", js.Contains("mondial relay"));
        Check("adresse Rombas", js.Contains("Chronopost-Mondial Relay (Rombas)"));
        Check("véhicule 175", js.Contains("\"175\""));
        Check("motif 1", js.Contains("reason: \"1\""));
        Check("aucun clic automatique sur Continuer", !js.Contains("Continuer") || js.Contains("clique toi-même sur Continuer"));
        Check("valeurs mémorisées en localStorage", js.Contains("localStorage"));
        Check("bouton Fermer (x) dans Réglages", js.Contains("id='mp-x'") && js.Contains("aria-label='Fermer'"));
        Check("Enregistrer ferme le panneau", js.Contains("id='mp-save'") && js.Contains("Enregistrer") && js.Contains("closePanel"));
        Check("fermeture Échap et clic extérieur", js.Contains("Escape") && js.Contains("onDocPointerDown") && js.Contains("mobilic-prefill-backdrop"));
        Check("Enregistrer et pré-remplir", js.Contains("Enregistrer et pré-remplir"));
        Check("le panneau ne recouvre pas Pré-remplir", js.Contains("right: 148px"));
        Check("clic d'un jour d'historique enregistré", js.Contains("onHistoryDayClick") && js.Contains("addEventListener(\"click\", onHistoryDayClick, true)"));
        Check("toast Date enregistrée", js.Contains("Date enregistrée :"));
        Check("limites Mobilic J-30", js.Contains("isMobilicDateAllowed") && js.Contains("J-30"));
        Check("heure de début par défaut 06:00", js.Contains("startTime: \"06:00\"") && js.Contains("Heure de début") && js.Contains("id='mp-start-time'"));
        Check("ne prend pas un MuiDialog de formulaire pour le calendrier", js.Contains("pickerHasCalendar") && js.Contains("listInMonthDayButtons") && js.Contains("boutonsJour="));
        Check("saisie native datetime-local (Début)", js.Contains("datetime-local") && js.Contains("applyNativeDateValue") && js.Contains("findField(\"Début\")"));
        Check("diagnostics du sélecteur de date", js.Contains("[LiteBrowser Mobilic]") && js.Contains("describePicker") && js.Contains("tryTypeMuiSections"));
        Check("ne pré-remplit pas l'heure de fin", !js.Contains("findField(\"Fin\")"));
    }
    static string FindNode()
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            foreach (var name in new[] { "node", "node.exe" })
            {
                var f = Path.Combine(dir, name);
                if (File.Exists(f)) return f;
            }
        return null;
    }

    // ------------------------------------------------------------------
    static void WindowAndTabPlaceTests()
    {
        Section("Fenêtre retenue et places des onglets");
        var p1 = new System.Drawing.Rectangle(0, 0, 1920, 1040);
        var p2 = new System.Drawing.Rectangle(1920, 0, 2560, 1400);
        var min = new System.Drawing.Size(520, 320);
        var r = new System.Drawing.Rectangle(150, 90, 1300, 800);
        Check("format lu à l'identique", WindowPlace.TryParse(WindowPlace.Format(r, true), out var back, out bool max) && back == r && max);
        Check("fichier abîmé ou trop petit : ignoré", !WindowPlace.TryParse("1;2;3", out _, out _) && !WindowPlace.TryParse("0;0;50;50;0", out _, out _) && !WindowPlace.TryParse(null, out _, out _));
        Check("sur son écran : inchangée", WindowPlace.Fit(r, new[] { p1, p2 }, p1, min) == r);
        Check("sur le 2e écran : y reste", WindowPlace.Fit(new System.Drawing.Rectangle(2000, 50, 1600, 1000), new[] { p1, p2 }, p1, min) == new System.Drawing.Rectangle(2000, 50, 1600, 1000));
        var lost = WindowPlace.Fit(new System.Drawing.Rectangle(2000, 50, 1600, 1000), new[] { p1 }, p1, min);
        Check("2e écran débranché : centrée sur l'écran principal", p1.Contains(lost) && lost.Size == new System.Drawing.Size(1600, 1000), lost.ToString());
        Check("plus grande que l'écran : ramenée", WindowPlace.Fit(new System.Drawing.Rectangle(-10, -10, 5000, 3000), new[] { p1 }, p1, min) == p1);
        var tabsX = new List<(int, int)> { (8, 44), (52, 200), (252, 200), (452, 200) };
        Check("onglet lâché sur la moitié gauche d'un onglet : avant lui", TabPlace.DropIndex(tabsX, 100) == 1);
        Check("onglet lâché sur la moitié droite : après lui", TabPlace.DropIndex(tabsX, 400) == 3);
        Check("onglet lâché après le dernier : au bout", TabPlace.DropIndex(tabsX, 900) == 4);
        Check("épinglé : reste dans le groupe des épinglés", TabPlace.InGroup(5, true, 2, 6) == 2 && TabPlace.InGroup(0, true, 2, 6) == 0);
        Check("non épinglé : jamais au milieu des épinglés", TabPlace.InGroup(0, false, 2, 6) == 2 && TabPlace.InGroup(9, false, 2, 6) == 6);
    }

    /// Garde-fou de la refonte v5 : aucune capitale espacée, ni cyan, ni police non embarquée dans les pages intégrées.
    static void DesignGuard()
    {
        Section("Garde-fou design (refonte v5)");
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "LiteBrowser.csproj"))) dir = dir.Parent;
        if (dir == null) { Check("dossier du projet trouvé", false); return; }
        foreach (var name in new[] { "home.html", "settings.html", "multi.html", "focus.html", "lecture.html" })
        {
            var f = Path.Combine(dir.FullName, name);
            if (!File.Exists(f)) { Check(name + " présent", false); continue; }
            var css = File.ReadAllText(f);
            var upper = System.Text.RegularExpressions.Regex.Matches(css, @"text-transform\s*:\s*uppercase").Count;
            var spacing = System.Text.RegularExpressions.Regex.Matches(css, @"letter-spacing\s*:\s*\.?[1-9]").Count;
            Check($"{name} : aucune capitale espacée (uppercase {upper}, letter-spacing positif {spacing})", upper == 0 && spacing == 0);
            var cyan = System.Text.RegularExpressions.Regex.IsMatch(css, @"#0ff\b|#00ffff|\bcyan\b|#22d3ee|#06b6d4", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            Check($"{name} : pas de cyan", !cyan);
            Check($"{name} : polices embarquées (Figtree)", css.Contains("fonts/Figtree"));
        }
        foreach (var font in new[] { "Figtree-Regular.ttf", "Lora-SemiBold.ttf", "JetBrainsMono-Regular.ttf" })
            Check("police embarquée : " + font, File.Exists(Path.Combine(dir.FullName, "fonts", font)));
    }

    /// Zaki C : vendredi (Al-Kahf du Maghrib du jeudi au Maghrib du vendredi, rappel de Jumu'a une seule fois).
    static void VendrediTests()
    {
        Section("Vendredi : Al-Kahf et Jumu'a");
        var fri = new DateTime(2026, 12, 25); var mg = new TimeSpan(16, 50, 0);
        Check("vendredi 10:00 : fenêtre Al-Kahf", Vendredi.KahfWindow(fri.AddHours(10), mg));
        Check("jeudi 21:00 : fenêtre Al-Kahf (après Maghrib)", Vendredi.KahfWindow(fri.AddDays(-1).AddHours(21), mg));
        Check("jeudi 16:00 : pas encore", !Vendredi.KahfWindow(fri.AddDays(-1).AddHours(16), mg));
        Check("vendredi 17:00 : fini (après Maghrib)", !Vendredi.KahfWindow(fri.AddHours(17), mg));
        Check("samedi : rien", !Vendredi.KahfWindow(fri.AddDays(1).AddHours(10), mg));
        Check("Maghrib inconnu : repli 18:00", Vendredi.KahfWindow(fri.AddDays(-1).AddHours(18.5), null) && !Vendredi.KahfWindow(fri.AddHours(18.5), null));
        Check("Jumu'a de la mosquée, sinon Dhuhr", Vendredi.JumuaTime("13:00", new TimeSpan(12, 40, 0)) == new TimeSpan(13, 0, 0)
            && Vendredi.JumuaTime(null, new TimeSpan(12, 40, 0)) == new TimeSpan(12, 40, 0) && Vendredi.JumuaTime("abc", null) == null);
        var j = new TimeSpan(13, 0, 0);
        Check("rappel : pas à 11:59, oui à 12:00 et 12:59, pas à 13:00", !Vendredi.ShouldRemind(fri.AddHours(11.98), j, "") && Vendredi.ShouldRemind(fri.AddHours(12), j, "")
            && Vendredi.ShouldRemind(fri.AddMinutes(12 * 60 + 59), j, "") && !Vendredi.ShouldRemind(fri.AddHours(13), j, ""));
        Check("rappel : une seule fois par vendredi", !Vendredi.ShouldRemind(fri.AddHours(12.5), j, Vendredi.DayKey(fri)) && Vendredi.ShouldRemind(fri.AddDays(7).AddHours(12.5), j, Vendredi.DayKey(fri)));
        Check("rappel : jamais un autre jour", !Vendredi.ShouldRemind(fri.AddDays(1).AddHours(12.5), j, ""));
        Check("texte à 12:05 : « Jumu'a à 13:00 » / « Clique pour couper le son à 12:45 »", Vendredi.RemindTitle(j) == "Jumu'a à 13:00"
            && Vendredi.RemindText(fri.AddHours(12).AddMinutes(5), j) == "Clique pour couper le son à 12:45", Vendredi.RemindText(fri.AddHours(12).AddMinutes(5), j));
        // Perf P1 : le clic programme la coupure à Jumu'a − 15 min, jamais une heure déjà passée
        Check("clic à 12:05 : coupure programmée à 12:45", Vendredi.PauseAt(fri.AddHours(12).AddMinutes(5), j) == fri.AddHours(12).AddMinutes(45));
        Check("clic à 12:44:59 : encore programmée (12:45)", Vendredi.PauseAt(fri.AddHours(12).AddMinutes(44).AddSeconds(59), j) == fri.AddHours(12).AddMinutes(45));
        Check("clic à 12:45 pile ou 12:50 : coupure tout de suite", Vendredi.PauseAt(fri.AddHours(12).AddMinutes(45), j) == null && Vendredi.PauseAt(fri.AddHours(12).AddMinutes(50), j) == null);
        Check("texte à 12:50 : jamais une heure passée (« maintenant »)", Vendredi.RemindText(fri.AddHours(12).AddMinutes(50), j) == "Clique pour couper le son maintenant", Vendredi.RemindText(fri.AddHours(12).AddMinutes(50), j));
        Check("Jumu'a à 12:10 vue à 11:30 : coupure à 11:55", Vendredi.RemindText(fri.AddHours(11.5), new TimeSpan(12, 10, 0)) == "Clique pour couper le son à 11:55");
        Check("confirmation après le clic", Vendredi.ScheduledText(fri.AddHours(12).AddMinutes(45), j) == "Le son sera coupé à 12:45, 15 min avant Jumu'a (13:00).", Vendredi.ScheduledText(fri.AddHours(12).AddMinutes(45), j));
        var dh = new TimeSpan(12, 40, 0);
        Check("accueil jeudi soir sans heure de la mosquée : pas le Dhuhr du jeudi (« Jumu'a demain » sans heure)", Vendredi.HomeJumua(fri.AddDays(-1).AddHours(21), null, dh) == null);
        Check("accueil jeudi soir avec l'heure de la mosquée : 13:00", Vendredi.HomeJumua(fri.AddDays(-1).AddHours(21), "13:00", dh) == j);
        Check("accueil vendredi sans heure de la mosquée : Dhuhr du vendredi", Vendredi.HomeJumua(fri.AddHours(10), "", dh) == dh);
        Check("lien Al-Kahf : quran.com/18", Vendredi.KahfUrl == "https://quran.com/18");
    }

    /// Zaki C : pause prière qui garde la place (réponses des scripts de page).
    static void PausePriereTests()
    {
        Section("Pause prière : vidéos gardées");
        Check("compte lu", PausePriere.ParseCount("3") == 3 && PausePriere.ParseCount("null") == 0);
        // Perf P1 : relevé des lecteurs et décision « pause » / « direct seulement muet »
        var rel = PausePriere.ParseReleve("{\"h\":\"www.youtube.com\",\"p\":\"/watch\",\"yl\":false,\"v\":[[1,600.5,600.5],[2,-1,30],[3,null,null]]}");
        Check("relevé lu : hôte, chemin, 3 lecteurs (Infinity/NaN → -1/-2)", rel.Hote == "www.youtube.com" && rel.Chemin == "/watch" && rel.Lecteurs.Count == 3
            && rel.Lecteurs[0] == new PausePriere.Lecteur(1, 600.5, 600.5) && rel.Lecteurs[1].Duree == -1 && rel.Lecteurs[2].Duree == -2 && rel.Lecteurs[2].FinLisible == -1);
        Check("relevé illisible → vide", PausePriere.ParseReleve(null).Lecteurs.Count == 0 && PausePriere.ParseReleve("\"x\"").Lecteurs.Count == 0 && PausePriere.ParseReleve("{").Lecteurs.Count == 0
            && PausePriere.ParseReleve("{\"v\":[[0,10,10],[\"a\",1,1],[4,10]]}").Lecteurs.Count == 0);
        bool Direct(double d, string h = "exemple.fr", string p = "/", double finA = -1, double finB = -1, bool yl = false, double ecart = 0.7)
            => PausePriere.EstDirect(new PausePriere.Lecteur(1, d, finB), finA, ecart, h, p, yl);
        Check("cours de 20 min : vraie pause", !Direct(1200));
        Check("durée infinie : direct", Direct(-1));
        Check("durée inconnue (NaN) : on n'y touche pas", Direct(-2));
        Check("Twitch : durée 1073741824 (2^30, finie) → direct", Direct(1073741824) && Direct(PausePriere.DureeDirect + 5));
        Check("plus de 24 h : direct ; 23 h 59 : vidéo", Direct(86400.5) && !Direct(86340));
        Check("fin de la plage lisible qui suit le temps réel (+0,7 s en 0,7 s) : direct, même à durée finie", Direct(3600, finA: 3590, finB: 3590.7));
        Check("plage lisible fixe (vidéo entière) : vraie pause", !Direct(3600, finA: 3600, finB: 3600));
        Check("plage lisible qui avance trop peu (+0,1 s en 0,7 s) : vraie pause", !Direct(3600, finA: 100, finB: 100.1));
        Check("un seul relevé (ou écart nul) : la plage seule ne décide pas", !Direct(3600, finA: -1, finB: 50) && !Direct(3600, finA: 10, finB: 50, ecart: 0));
        Check("hôte twitch.tv / www.twitch.tv / kick.com : direct", Direct(1200, "twitch.tv") && Direct(1200, "www.twitch.tv", "/gentlemates") && Direct(1200, "kick.com", "/xqc") && Direct(1200, "player.kick.com"));
        Check("rediffusion Twitch (/videos/…) ou Kick (…/videos/…) : vraie pause", !Direct(1200, "www.twitch.tv", "/videos/123") && !Direct(1200, "kick.com", "/xqc/videos/abc"));
        Check("faux hôte (nottwitch.tv, twitch.tv.exemple.fr) : pas un direct", !Direct(1200, "nottwitch.tv") && !Direct(1200, "twitch.tv.exemple.fr"));
        Check("badge « en direct » de YouTube : direct", Direct(1200, "www.youtube.com", "/watch", yl: true));
        var (pz, dz) = PausePriere.Decide(
            new PausePriere.Releve("site.fr", "/", false, new[] { new PausePriere.Lecteur(1, 600, 600), new PausePriere.Lecteur(2, 900, 50) }),
            new PausePriere.Releve("site.fr", "/", false, new[] { new PausePriere.Lecteur(1, 600, 600), new PausePriere.Lecteur(2, 900, 50.7), new PausePriere.Lecteur(3, -1, -1) }), 0.7);
        Check("décision : 1 en pause, 2 (plage qui avance) et 3 (infini) directs", pz.SequenceEqual(new[] { 1 }) && dz.SequenceEqual(new[] { 2, 3 }), string.Join(",", pz) + " / " + string.Join(",", dz));
        Check("décision sans 2e relevé : rien", PausePriere.Decide(PausePriere.Releve.Vide, null, 0.7).Pause.Count == 0);
        Check("cadre Twitch / Kick jamais figé", PausePriere.CadreDirect("https://player.twitch.tv/?channel=x&parent=a") && PausePriere.CadreDirect("https://player.kick.com/xqc")
            && !PausePriere.CadreDirect("https://www.youtube.com/embed/abc") && !PausePriere.CadreDirect("file:///C:/cours.html") && !PausePriere.CadreDirect(""));
        Check("script de garde : pause seulement des lecteurs désignés", PausePriere.GardeScript(new[] { 1, 4 }, new[] { 2 }).Contains("const P=[1,4],L=[2]")
            && PausePriere.GardeScript(Array.Empty<int>(), Array.Empty<int>()).Contains("const P=[],L=[]"));
        Check("« Revenir au direct » reconnaît 2^30, plus d'un jour, Twitch et Kick", PausePriere.LiveEdgeScript.Contains("d>=1073741824") && PausePriere.LiveEdgeScript.Contains("d>86400")
            && PausePriere.LiveEdgeScript.Contains("twitch") && PausePriere.LiveEdgeScript.Contains("kick") && PausePriere.LiveEdgeScript.Contains("lbLive"));
        Check("message de pause : ce qui se lance reste seulement muet", PausePriere.PauseText(0, 0, 0, 0) == "Rien ne jouait. Ce qui se lance maintenant reste muet."
            && PausePriere.PauseText(2, 1, 1, 0) == "2 onglets sont muets. 1 vidéo est en pause à sa place : elle reprendra au même moment. Le direct continue, sans le son. Ce qui se lance maintenant sera muet aussi.",
            PausePriere.PauseText(2, 1, 1, 0));
        Check("message de pause après 21 min", PausePriere.PauseText(1, 0, 0, 21) == "Depuis 21 min. 1 onglet est muet. Ce qui se lance maintenant sera muet aussi.", PausePriere.PauseText(1, 0, 0, 21));
        Check("message : rien", PausePriere.ResumeText(0, 0, 0) == "Aucun onglet n’avait besoin de son.");
        Check("message : son + vidéo + direct", PausePriere.ResumeText(1, 1, 1) == "1 onglet a retrouvé son son, 1 vidéo reprend là où tu l’avais laissée, le direct a continué sans toi.", PausePriere.ResumeText(1, 1, 1));
        Check("reprise : une vidéo relancée à la main n'est pas ramenée en arrière", PausePriere.ResumeScript.Contains("if(!v.paused)return"));
    }

    /// Perf P3 : « l'aiguille rejoint la prière » (Features/Recueil.Logique.cs).
    static void RecueilTests()
    {
        Section("Recueil : l'aiguille rejoint la prière");
        Check("trait : rien à plus de 15 min, ni après l'heure", Recueil.Progres(15.5) < 0 && Recueil.Progres(60) < 0 && Recueil.Progres(0) < 0);
        Check("trait : vide à 15 min, 6/15 à 9 min, 14/15 à 1 min", Recueil.Progres(15) == 0 && Math.Abs(Recueil.Progres(8.5) - .4f) < 1e-6 && Math.Abs(Recueil.Progres(.2) - 14 / 15f) < 1e-6);
        Check("trait : largeur faite arrondie au pixel", Recueil.LargeurFaite(100, .4f) == 40 && Recueil.LargeurFaite(101, 1 / 3f) == 34 && Recueil.LargeurFaite(80, -1) == 0);
        Check("glissement : 280 ms + 0,25 ms/px, borné 360–560", Recueil.Glisse(0) == 360 && Recueil.Glisse(400) == 380 && Recueil.Glisse(-800) == 480 && Recueil.Glisse(5000) == 560);
        Check("cubic-bezier : bornes, ease (0.25,0.1,0.25,1) à 0,5 ≈ 0,8024", Courbes.Bezier(.25f, .1f, .25f, 1, 0) == 0 && Courbes.Bezier(.25f, .1f, .25f, 1, 1) == 1 && Math.Abs(Courbes.Bezier(.25f, .1f, .25f, 1, .5f) - .8024f) < .002f, Courbes.Bezier(.25f, .1f, .25f, 1, .5f).ToString());
        Check("cubic-bezier : linéaire (0,0,1,1) = t ; déplacement (0.77,0,0.175,1) lent au départ, passé la moitié à mi-temps", Math.Abs(Courbes.Bezier(0, 0, 1, 1, .3f) - .3f) < .001f && Courbes.Bezier(.77f, 0, .175f, 1, .5f) is > .5f and < .7f && Courbes.Bezier(.77f, 0, .175f, 1, .2f) < .1f, Courbes.Bezier(.77f, 0, .175f, 1, .5f).ToString());
        float Peak(float d) { float m = 0; for (int i = 0; i <= 200; i++) m = Math.Max(m, Courbes.Aiguille(i / 200f, d)); return m; }
        Check("aiguille : dépassement plafonné à 3 px (40, 200, 375 px), aucun au-delà", (Peak(40) - 1) * 40 <= 3.01f && (Peak(200) - 1) * 200 <= 3.01f && (Peak(375) - 1) * 375 <= 3.01f && Peak(1000) <= 1.0001f && Peak(40) > 1, $"{(Peak(40) - 1) * 40:0.00} {(Peak(200) - 1) * 200:0.00} px");
        Check("aiguille : arrive à 1, durée 160 + 0,08 ms/px bornée 160–260", Courbes.Aiguille(1, 200) == 1 && Courbes.DureeAiguille(0) == 160 && Courbes.DureeAiguille(500) == 200 && Courbes.DureeAiguille(-3000) == 260);
        Check("interruption : temps restant × 0,8, au moins 120 ms", Recueil.DureeReprise(500) == 400 && Recueil.DureeReprise(50) == 120);
        // aiguille de 100 px à x = 200 (centre 250), pastille : trait d'arrivée à x = 900, trait de 24 px
        RecueilImage F(float ms) => Recueil.Aller(ms, 200, 100, 900, 24, true);
        int g = Recueil.Glisse(900 - 238);
        var a0 = F(0); var a1 = F(80); var a2 = F(140); var aMid = F(140 + g / 2f); var a3 = F(140 + g); var a4 = F(140 + g + 120); var aEnd = F(Recueil.DureeAller(662, true));
        Check("t = 0 : aiguille pleine sur la porte, pas encore de trait", a0.GateA == 1 && a0.GateW == 100 && a0.TrailA == 0 && a0.Pour == 0 && a0.Dim == 0 && F(100).Dim == 0);
        Check("temps 1 : l'aiguille se resserre (centrée) et s'efface, le trait s'ouvre au seuil depuis le centre de la porte", a1.GateA > 0 && a1.GateA < 1 && a1.GateW < 100 && a1.GateW > 24 && Math.Abs(a1.GateX + a1.GateW / 2 - 250) < .01f && a1.TrailA > 0 && Math.Abs(a1.TrailX + a1.TrailW / 2 - 250) < .01f && a1.TrailW > 0 && a1.TrailW <= 24, $"{a1.GateA} {a1.GateW}");
        var a70 = F(70);
        Check("jury D10 · fondu croisé : aiguille et trait tous deux à ≈ 50 % vers 70 ms, le trait arrive en (0.2, 0, 0, 1)", a70.GateA is > .4f and < .6f && a70.TrailA is > .4f and < .6f && a70.TrailW > 24 * .85f, $"porte {a70.GateA:0.00} trait {a70.TrailA:0.00} largeur {a70.TrailW:0.0}");
        Check("fin du temps 1 : plus d'aiguille, trait plein sous la porte", a2.GateA == 0 && a2.TrailA == 1 && Math.Abs(a2.TrailX - 238) < .01f);
        float headMid = aMid.TrailX + aMid.TrailW - 24;
        Check("temps 2 : à mi-temps, la tête du trait a passé la moitié du chemin (départ lent, arrivée douce)", headMid > (238 + 900) / 2f && headMid < 238 + .8f * (900 - 238) && aMid.Dim > 0 && aMid.Dim < 1, $"{headMid}");
        Check("jury D3 · courbe du trajet (0.45, 0, 0.2, 1)", Math.Abs(Recueil.Trajet(.3f) - Courbes.Bezier(.45f, 0, .2f, 1, .3f)) < 1e-6f && Recueil.Trajet(.5f) is > .5f and < .8f, Recueil.Trajet(.5f).ToString());
        // jury D2 / D3 : image par image à 60 i/s (trait de 32 px) ; avant : 19 px puis 378 px pour le même intervalle
        (float Step, float MinW, float MaxW, int Ms) Trajet60(float dist)
        {
            float maxStep = 0, minW = 1e9f, maxW = 0;
            RecueilImage? prev = null;
            int gl = Recueil.Glisse(dist);
            for (float ms = 140; ms <= 140 + gl; ms += 1000f / 60)
            {
                var im = Recueil.Aller(ms, 50, 120, 50 + 60 - 16 + dist, 32, true);
                if (prev is { } pv) maxStep = Math.Max(maxStep, Math.Max(Math.Abs(im.TrailX - pv.TrailX), Math.Abs(im.TrailX + im.TrailW - pv.TrailX - pv.TrailW)));
                minW = Math.Min(minW, im.TrailW); maxW = Math.Max(maxW, im.TrailW); prev = im;
            }
            return (maxStep, minW, maxW, gl);
        }
        var t900 = Trajet60(900); var t1405 = Trajet60(1405);
        Check("DA K2 · trait étiré : 32 px au repos, 32 + min(96, Δx d'une image) en route (avant : 48 au plus)", t1405.MinW >= 32 - .01f && t1405.MaxW <= 128.01f && t1405.MaxW > 80, $"{t1405.MinW:0.0}–{t1405.MaxW:0.0} px");
        // DA K2 · aller à 60 i/s, toutes les images : l'intervalle [x, x + largeur] de l'image n recoupe ou touche celui de l'image n − 1
        // (avant : trait de 80 px pour 90 à 108 px par image, trous de 1 à 29 px). Distances de 40 px à 4 000 px (très grand écran).
        (float Gap, int Pairs) Trous(float dist, float seg)
        {
            float gap = 0; int pairs = 0; RecueilImage? prev = null;
            float nx = 50, nw = 120, toX = nx + nw / 2 - seg / 2 + dist;
            int tot = Recueil.DureeAller(dist, true);
            for (float ms = 0; ms <= tot + 1; ms += Recueil.Image)
            {
                var im = Recueil.Aller(ms, nx, nw, toX, seg, true);
                if (prev is { } pv && pv.TrailW > 0 && im.TrailW > 0 && pv.TrailA > 0 && im.TrailA > 0)
                {
                    float g2 = Math.Max(im.TrailX - (pv.TrailX + pv.TrailW), pv.TrailX - (im.TrailX + im.TrailW));
                    gap = Math.Max(gap, g2); pairs++;
                }
                prev = im;
            }
            return (gap, pairs);
        }
        var trous = new[] { 40f, 300, 900, 1405, 2200, 4000, -900, -1405 }.Select(d => (d, r: Trous(d, 32))).ToList();
        var trous40 = new[] { 900f, 1405, 2600 }.Select(d => (d, r: Trous(d, 40))).ToList(); // écran à 125 % : trait de 40 px
        Check("DA K2 · aller à 60 i/s : chaque image du trait recouvre ou touche la précédente (aucun trou), à toutes les distances",
            trous.Concat(trous40).All(t => t.r.Gap <= 0.001f && t.r.Pairs > 20), string.Join(" · ", trous.Select(t => $"{t.d:0} px : {Math.Max(0, t.r.Gap):0.0}")));
        Check("DA K2 · ancien plafond (1,5 × seg) : le constat des trous est bien reproduit par la mesure", OldGap(1405) > 0, $"{OldGap(1405):0.0} px de trou avec 1,5 × seg");
        float OldGap(float dist)
        {
            // même trajet que Recueil.Aller (temps 2), avec l'ancien étirement min(1,5 × seg, Δx)
            float seg = 32, fromX = 50 + 60 - 16, toX = fromX + dist, gap = 0, px = float.NaN, pw = 0; int gl = Recueil.Glisse(dist);
            for (float u = 0; u <= gl; u += Recueil.Image)
            {
                float x = fromX + (toX - fromX) * Recueil.Trajet(u / gl), dx = x - (fromX + (toX - fromX) * Recueil.Trajet(Math.Max(0, u - Recueil.Image) / gl));
                float e = Math.Min(seg * 1.5f, Math.Abs(dx)), tx = dx >= 0 ? x - e : x, tw = seg + e;
                if (!float.IsNaN(px)) gap = Math.Max(gap, Math.Max(tx - (px + pw), px - (tx + tw)));
                px = tx; pw = tw;
            }
            return gap;
        }
        Check("jury D3 · 900 px à 60 i/s : aucun bord du trait ne bouge de plus d'environ 80 px d'une image à l'autre", t900.Step <= 85, $"pas max {t900.Step:0.0} px sur {t900.Ms} ms");
        Check("jury D3 · 1 405 px (plafond de 560 ms) : pas max ≤ 120 px à 60 i/s, le trait étiré (jusqu'à 128 px) le couvre en entier", t1405.Step <= 120, $"pas max {t1405.Step:0.0} px sur {t1405.Ms} ms");
        Check("fin du temps 2 : le trait est sous la pastille", Math.Abs(a3.TrailX - 900) < .01f && a3.TrailW == 24 && a3.Pour == 0);
        Check("temps 3 : le trait s'est résorbé en 120 ms, la pastille se remplit", a4.TrailA == 0 && a4.TrailW == 0 && a4.Pour > .5f && a4.Pour < 1, $"{a4.Pour}");
        Check("fin : pastille pleine, tête atténuée (500 ms dès 160 ms, décélérée, jamais linéaire)", aEnd.Pour == 1 && aEnd.Dim == 1 && aEnd.GateA == 0 && F(160 + 250).Dim > .6f && F(660).Dim == 1, F(160 + 250).Dim.ToString());
        Check("durée totale ≈ 900 ms", Recueil.DureeAller(662, true) == 140 + g + 300 && Recueil.DureeAller(662, true) is > 800 and < 1100, Recueil.DureeAller(662, true) + " ms");
        var m1 = Recueil.Aller(120, 200, 100, 0, 24, false); var m2 = Recueil.Aller(660, 200, 100, 0, 24, false);
        Check("pastille masquée : effacement sur place (240 ms), aucun trait, tête atténuée quand même", m1.GateA > 0 && m1.GateA < 1 && m1.TrailA == 0 && m1.GateX < 0 && m2.GateA == 0 && m2.Dim == 1 && m2.Pour == 0);
        var r1 = Recueil.RetourImage(100, true); var r2 = Recueil.RetourImage(200, true); var r3 = Recueil.RetourImage(500, true);
        var r0 = Recueil.RetourImage(60, true);
        Check("reprise : la pastille se vide en 200 ms ; jury D2 : l'aiguille revient dès 100 ms, pendant le vidage, la tête avec elle (300 ms)", r0.GateA == 0 && r1.Pour > 0 && r1.Pour < 1 && r1.GateA == 1 && r1.Dim == 1 && r2.Pour == 0 && r2.GateA == 1 && r3.Dim == 0 && Recueil.DureeRetour(true) == 400);
        // jury D2 · aiguille élastique : de la pastille (x 1 500, 32 px) à la porte (x 95, 200 px), 1 405 px
        float eStep = 0, eOver = 0, eMaxW = 0, eGap = 0; (float L, float R)? ep = null; int ed = Recueil.Glisse(95 + 100 - 1516);
        bool eOrder = true;
        for (float ms = 0; ms <= ed + Recueil.Traine + 1; ms += 1000f / 60)
        {
            var e = Recueil.Elastique(ms, 1500, 32, 95, 200, ed);
            if (ep is { } q) { eStep = Math.Max(eStep, Math.Max(Math.Abs(e.L - q.L), Math.Abs(e.R - q.R))); eGap = Math.Max(eGap, e.R < q.L ? q.L - e.R : 0); eOrder &= e.L <= q.L + .01f && e.R <= q.R + .01f; }
            eOver = Math.Max(eOver, Math.Max(95 - e.L, 0)); eMaxW = Math.Max(eMaxW, e.R - e.L); ep = e;
        }
        var eEnd = Recueil.Elastique(ed + Recueil.Traine, 1500, 32, 95, 200, ed);
        Check("jury D2 · élastique : bord avant (0.4, 0, 0.2, 1) sur Glisse(d), bord arrière 80 ms plus tard ; elle s'allonge puis se pose", Math.Abs(eEnd.L - 95) < .01f && Math.Abs(eEnd.R - 295) < .01f && eMaxW > 232 && eOrder && Recueil.DureeElastique(-1405) == ed + 80, $"largeur max {eMaxW:0} px");
        Check("jury D2 · dépassement ≤ 3 px", eOver <= 3, $"{eOver:0.00} px");
        Check("jury D2 · à 60 i/s, l'aiguille d'une image recouvre toujours celle d'avant (aucun trou), bord avant ≤ 120 px par image (avant : 506 px d'un coup)", eGap == 0 && eStep <= 120, $"trou max {eGap:0} px · pas max {eStep:0.0} px sur {ed + 80} ms");
        // jury D9 · recueil relancé pendant un retour : le trait glisse jusqu'à la pastille
        var wv = new RecueilImage(1, -1, 0, 0, 0, 0, .3f, .4f);
        var v0 = Recueil.MixVers(wv, 400, 1200, 32, 0, 380, 72); var vMid = Recueil.MixVers(wv, 400, 1200, 32, .5f); var v1 = Recueil.MixVers(wv, 400, 1200, 32, 1);
        Check("jury D9 · MixVers : part de l'aiguille, glisse vers la pastille, s'y résorbe ; pastille pleine, tête recueillie", v0.TrailX == 400 && v0.GateA == 1 && v0.GateX == 380 && vMid.TrailX > 600 && vMid.TrailX < 1200 && vMid.TrailA == 1 && v1.TrailW == 0 && v1.TrailA == 0 && v1.Pour == 1 && v1.Dim == 1 && v1.GateA == 0, $"{vMid.TrailX:0}");
        var vt = Recueil.MixVers(new RecueilImage(0, -1, 0, 700, 40, .8f, .5f, 1), 0, 1200, 32, 0);
        Check("jury D9 · un trait déjà en route repart d'où il est", vt.TrailX == 700 && vt.TrailW == 40 && vt.TrailA >= .8f);
        // jury D11 · remplissage OutCubic sur 280 ms
        var fill = Recueil.Aller(140 + g + 140, 200, 100, 900, 24, true);
        Check("jury D11 · remplissage de la pastille en OutCubic (280 ms)", Math.Abs(fill.Pour - Recueil.OutCubic(.5f)) < 1e-5f && Recueil.Aller(140 + g + 280, 200, 100, 900, 24, true).Pour == 1, $"{fill.Pour:0.000}");
        Check("reprise sans pastille : réapparition sur place en 240 ms", Recueil.RetourImage(120, false).GateA is > 0 and < 1 && Recueil.RetourImage(240, false).GateA == 1 && Recueil.RetourImage(300, false).Dim == 0);

        var day = new PrayerDay { Date = new DateTime(2026, 12, 22), City = "Test", Times = new() { ("Fajr", "Fajr", new TimeSpan(7, 7, 0)), ("Sunrise", "Lever", new TimeSpan(8, 26, 0)), ("Dhuhr", "Dhuhr", new TimeSpan(13, 0, 0)), ("Asr", "Asr", new TimeSpan(14, 21, 0)), ("Maghrib", "Maghrib", new TimeSpan(16, 43, 0)), ("Isha", "Isha", new TimeSpan(19, 0, 0)) } };
        var d = day.Date;
        Check("heure atteinte : pendant 10 min, Lever jamais", Recueil.Atteinte(day, d.AddHours(13).AddMinutes(9.9))?.Name == "Dhuhr" && Recueil.Atteinte(day, d.AddHours(13).AddMinutes(10)) == null && Recueil.Atteinte(day, d.AddHours(8).AddMinutes(27)) == null && Recueil.Atteinte(day, d.AddHours(12.99)) == null);
        Check("pastille hors recueil : texte habituel", Recueil.Pastille(day, d.AddHours(13).AddMinutes(2), false, false, default) == null);
        var p1 = Recueil.Pastille(day, d.AddHours(13).AddMinutes(2), true, false, default);
        Check("à l'heure : « ☼  Dhuhr · maintenant » (soleil le jour) + infobulle de la pause", p1?.Text == "☼  Dhuhr · maintenant" && p1?.Tip == "C’est l’heure de Dhuhr. Clique pour la pause prière : le son de tes onglets est coupé.", p1?.Text);
        var p2 = Recueil.Pastille(day, d.AddHours(13).AddMinutes(16), true, true, d.AddHours(13).AddMinutes(2));
        Check("pause au-delà de 10 min : « ☼  Pause prière · 14 min » (icône de la dernière prière)", p2?.Text == "☼  Pause prière · 14 min" && p2?.Tip == "Clique pour remettre le son.", p2?.Text);
        var p3 = Recueil.Pastille(day, d.AddHours(15).AddMinutes(30), true, true, d.AddHours(15).AddMinutes(20));
        Check("pause lancée avant l'heure : « ☾  Maghrib 16:43 · en pause »", p3?.Text == "☾  Maghrib 16:43 · en pause", p3?.Text);
        var p4 = Recueil.Pastille(day, d.AddHours(13).AddMinutes(3), true, true, d.AddHours(12).AddMinutes(50));
        Check("pause avant l'heure, puis l'heure arrive : « maintenant »", p4?.Text == "☼  Dhuhr · maintenant" && p4?.Tip == "Clique pour remettre le son.", p4?.Text);
        Check("sans horaires, en pause : « Pause prière · N min » (pas d'icône)", Recueil.Pastille(null, d.AddMinutes(7), true, true, d)?.Text == "Pause prière · 7 min");
        Check("jury 13 · lune seulement pour Fajr, Maghrib et ʿIshāʾ ; soleil sobre pour Dhuhr et ʿAṣr ; rien pour le lever", Recueil.Icone("Fajr") == "☾  " && Recueil.Icone("Maghrib") == "☾  " && Recueil.Icone("Isha") == "☾  " && Recueil.Icone("Dhuhr") == "☼  " && Recueil.Icone("Asr") == "☼  " && Recueil.Icone("Sunrise") == "" && Recueil.Icone(day, "Maghrib") == "☾  " && Recueil.Icone(day, "Asr") == "☼  ");
        var ech = Recueil.Echantillons(day);
        Check("jury 13 · largeur fixe : mesurée sur les textes les plus longs (compte à rebours, maintenant, en pause, pause prière)", ech.Count == 2 + 5 * 4 && ech.Contains("☾  Maghrib 00:00 · 59 min") && ech.Contains("☾  Maghrib 00:00 · < 1 min") /* L1 : dernière minute */ && ech.Contains("☼  Dhuhr 00:00 · en pause") && ech.Contains("☾  Pause prière · 99 min") && !ech.Any(x => x.Contains("Lever")), ech.Count.ToString());
        Check("clé : une fois par prière et par jour", Recueil.Cle(d.AddHours(13), "Dhuhr") == "20261222-Dhuhr");
    }

    /// Couvre-feu, minuteur de sommeil et tâche du jour (Features/Couvrefeu.Logique.cs).
    static void CouvrefeuTests()
    {
        Section("Couvre-feu et tâche du jour");
        var bed = Couvrefeu.DefaultBed;
        DateTime D(int day, int h, int m) => new DateTime(2026, 12, day, h, m, 0);

        Check("coucher par défaut 21:30, départ 5:00", Couvrefeu.Hm(bed) == "21:30" && Couvrefeu.Hm(Couvrefeu.DefaultDepart) == "05:00");
        Check("lecture de l'heure : « 22:15 », « 23h », « 0:30 »",
            Couvrefeu.ParseBed("22:15") == new TimeSpan(22, 15, 0) && Couvrefeu.ParseBed("23h") == new TimeSpan(23, 0, 0) && Couvrefeu.ParseBed("0:30") == new TimeSpan(0, 30, 0));
        Check("heure illisible ou absurde (midi, 25:00, vide) → 21:30",
            Couvrefeu.ParseBed("12:00") == bed && Couvrefeu.ParseBed("25:00") == bed && Couvrefeu.ParseBed("") == bed && Couvrefeu.ParseBed(null) == bed && Couvrefeu.ParseBed("ab") == bed);
        Check("départ illisible → 5:00, « 4:30 » gardé", Couvrefeu.ParseDepart("x") == Couvrefeu.DefaultDepart && Couvrefeu.ParseDepart("4:30") == new TimeSpan(4, 30, 0));

        Check("21:29 : pas encore", !Couvrefeu.IsActive(D(22, 21, 29), bed));
        Check("21:30 pile : couvre-feu", Couvrefeu.IsActive(D(22, 21, 30), bed));
        Check("minuit franchi (02:10) : toujours la nuit d'hier", Couvrefeu.ActiveStart(D(23, 2, 10), bed) == D(22, 21, 30));
        Check("se termine tout seul à 4 h (03:59 oui, 04:00 non)", Couvrefeu.IsActive(D(23, 3, 59), bed) && !Couvrefeu.IsActive(D(23, 4, 0), bed));
        Check("en journée (14:00) : rien", !Couvrefeu.IsActive(D(23, 14, 0), bed));
        var late = new TimeSpan(0, 30, 0);
        Check("coucher après minuit (00:30) : 23:50 non, 00:40 oui, 04:00 non",
            !Couvrefeu.IsActive(D(22, 23, 50), late) && Couvrefeu.ActiveStart(D(23, 0, 40), late) == D(23, 0, 30) && !Couvrefeu.IsActive(D(23, 4, 0), late));
        Check("prochain coucher après minuit vu le soir : c'est la nuit qui vient", Couvrefeu.NextStart(D(22, 22, 0), late) == D(23, 0, 30));
        Check("veille de vendredi (jeu. 24 déc.) : même heure, rien de spécial", Couvrefeu.ActiveStart(D(24, 22, 0), bed) == D(24, 21, 30));

        Check("notification : 21:00 oui (30 min avant)", Couvrefeu.ShouldWarn(D(22, 21, 0), bed, true, "", ""));
        Check("notification : 20:59 non (trop tôt)", !Couvrefeu.ShouldWarn(D(22, 20, 59), bed, true, "", ""));
        Check("notification : une seule par nuit", !Couvrefeu.ShouldWarn(D(22, 21, 10), bed, true, "20261222", ""));
        Check("notification : rien si désactivé ou levé ce soir",
            !Couvrefeu.ShouldWarn(D(22, 21, 10), bed, false, "", "") && !Couvrefeu.ShouldWarn(D(22, 21, 10), bed, true, "", "20261222"));
        Check("notification : pas après l'heure du coucher", !Couvrefeu.ShouldWarn(D(22, 21, 31), bed, true, "", ""));

        Check("désactivé par défaut : jamais appliqué", !Couvrefeu.Applies(D(22, 22, 0), bed, false, ""));
        Check("levé pour cette nuit : pas appliqué, même après minuit", !Couvrefeu.Applies(D(23, 1, 0), bed, true, "20261222"));
        Check("levé hier : appliqué ce soir", Couvrefeu.Applies(D(23, 22, 0), bed, true, "20261222"));
        Check("clé de la nuit : en cours, sinon la prochaine", Couvrefeu.CurrentOrNextKey(D(23, 1, 0), bed) == "20261222" && Couvrefeu.CurrentOrNextKey(D(23, 15, 0), bed) == "20261223");

        var sites = Bulle.DefaultSites;
        var passes = new Dictionary<string, DateTime>();
        var now = D(22, 22, 0);
        Check("couvre-feu : YouTube passe par la porte", Couvrefeu.ShouldGate("https://www.youtube.com/watch?v=x", true, sites, passes, now));
        Check("couvre-feu : Wikipédia s'ouvre", !Couvrefeu.ShouldGate("https://fr.wikipedia.org/", true, sites, passes, now));
        Check("couvre-feu : jamais Nur Live ni une page intégrée", !Couvrefeu.ShouldGate("https://litebrowser.home/nurlive/index.html", true, sites, passes, now, local: true));
        Check("hors couvre-feu : rien", !Couvrefeu.ShouldGate("https://www.twitch.tv/x", false, sites, passes, now));
        passes["twitch.tv"] = now.AddMinutes(3);
        Check("passe « 5 min » en cours : Twitch s'ouvre", !Couvrefeu.ShouldGate("https://www.twitch.tv/x", true, sites, passes, now));
        Check("passe fini : la porte revient", Couvrefeu.ShouldGate("https://www.twitch.tv/x", true, sites, passes, now.AddMinutes(4)));
        Check("onglet allé sur Twitch pendant le passe : retenu (clips.twitch.tv compris)",
            Couvrefeu.PassSiteFor("https://clips.twitch.tv/abc", passes, now) == "twitch.tv");
        Check("YouTube sans passe, ou passe fini : onglet pas retenu",
            Couvrefeu.PassSiteFor("https://www.youtube.com/", passes, now) == null && Couvrefeu.PassSiteFor("https://www.twitch.tv/x", passes, now.AddMinutes(4)) == null);
        Check("aucun passe : rien", Couvrefeu.PassSiteFor("https://www.twitch.tv/x", new Dictionary<string, DateTime>(), now) == null && Couvrefeu.PassSiteFor(null, passes, now) == null);

        // Alertes gardées pendant Focus / la prière (Features/AlertesCalmes.cs) : une seule notification, texte relu à la sortie
        Check("raison : Bulle Focus", AlertesRetenues.During(new[] { AlertesRetenues.Focus, AlertesRetenues.Focus }) == "pendant ta Bulle Focus");
        Check("raison : prière", AlertesRetenues.During(new[] { AlertesRetenues.Priere }) == "pendant ta prière");
        Check("raison mélangée ou inconnue : rien", AlertesRetenues.During(new[] { AlertesRetenues.Focus, AlertesRetenues.Priere }) == "" && AlertesRetenues.During(new string[] { null }) == "" && AlertesRetenues.During(null) == "");
        long nowMs = 1_800_000_000_000; // 15 janv. 2027, 08:00 UTC
        M8Match Mm(long ts, string status, bool unknown = false) => new() { Id = "m1", Game = "valorant", Ts = ts, OpponentShort = "KC", Tournament = "VCT", Stage = "Finale", Status = status, TimeUnknown = unknown };
        var tz = TimeZoneInfo.Utc;
        Check("match pas commencé : minutes recalculées (plus de « dans 30 min » périmé)",
            AlertesRetenues.MatchTitle(Mm(1_800_000_600, "upcoming"), "M8 vs KC dans 30 min", nowMs, tz) == "M8 vs KC dans 10 min",
            AlertesRetenues.MatchTitle(Mm(1_800_000_600, "upcoming"), "M8 vs KC dans 30 min", nowMs, tz));
        Check("match pas commencé, heure plus connue : titre gardé",
            AlertesRetenues.MatchTitle(Mm(1_800_000_600, "upcoming", unknown: true), "M8 vs KC dans 30 min", nowMs, tz) == "M8 vs KC dans 30 min");
        Check("match commencé : « a commencé à 07:30 »",
            AlertesRetenues.MatchTitle(Mm(1_800_000_000 - 1800, "live"), "M8 vs KC : c'est parti !", nowMs, tz) == "M8 vs KC a commencé à 07:30",
            AlertesRetenues.MatchTitle(Mm(1_800_000_000 - 1800, "live"), "x", nowMs, tz));
        Check("match fini ou introuvable : rien",
            AlertesRetenues.MatchTitle(Mm(1_800_000_000 - 9000, "finished"), "x", nowMs, tz) == null && AlertesRetenues.MatchTitle(null, "x", nowMs, tz) == null);
        Check("infos du match : jeu · tournoi · étape", AlertesRetenues.MatchInfo(Mm(0, "live")) == M8.Info("valorant").Label + " · VCT · Finale", AlertesRetenues.MatchInfo(Mm(0, "live")));
        var both = AlertesRetenues.Compose("M8 vs KC a commencé à 07:30", "Valorant · VCT", new[] { "Gotaga", "Kameto" }, "pendant ta prière");
        Check("match + lives : UNE notification, titre du match, lives dans le texte",
            both.Title == "M8 vs KC a commencé à 07:30" && both.Body == "Valorant · VCT · en live aussi : Gotaga, Kameto · gardé pendant ta prière — clique pour regarder le match.", both.Body);
        var one = AlertesRetenues.Compose(null, null, new[] { "Gotaga" }, "pendant ta Bulle Focus");
        Check("un seul live : « Passé en direct pendant ta Bulle Focus »", one.Title == "Gotaga est en live" && one.Body == "Passé en direct pendant ta Bulle Focus. Clique pour regarder.", one.Body);
        var many = AlertesRetenues.Compose(null, null, new[] { "A", "B", "C", "D" }, "");
        Check("4 lives sans raison connue : pas de « pendant ta pause »", many.Title == "4 chaînes en live" && many.Body == "A, B, C… · clique pour les regarder ensemble.", many.Title + " | " + many.Body);
        Check("match fini et aucun live encore en direct : aucune notification", AlertesRetenues.Compose(null, null, new string[0], "pendant ta prière").Title == null);

        Check("texte du soir", Couvrefeu.GateText(D(22, 21, 30), Couvrefeu.DefaultDepart) == "Couvre-feu : il est 21 h 30, demain départ à 5 h.", Couvrefeu.GateText(D(22, 21, 30), Couvrefeu.DefaultDepart));
        Check("texte après minuit", Couvrefeu.GateText(D(23, 0, 5), new TimeSpan(4, 45, 0)) == "Couvre-feu : il est 0 h 05, départ à 4 h 45 ce matin.", Couvrefeu.GateText(D(23, 0, 5), new TimeSpan(4, 45, 0)));
        Check("minuteur de sommeil : 15, 30, 60 seulement", Couvrefeu.CleanSleep(15) == 15 && Couvrefeu.CleanSleep(60) == 60 && Couvrefeu.CleanSleep(45) == 0 && Couvrefeu.CleanSleep(-1) == 0);

        var today = new DateTime(2026, 12, 22);
        Check("tâche : une seule ligne, espaces nettoyés", TacheDuJour.Clean("  réviser\r\nle   chapitre 3 ") == "réviser le chapitre 3");
        Check("tâche : coupée à 140 caractères", TacheDuJour.Clean(new string('a', 300)).Length == TacheDuJour.MaxLength);
        Check("tâche du jour gardée aujourd'hui", TacheDuJour.ForToday("Lecture", "2026-12-22", false, today) == ("Lecture", false, ""));
        Check("tâche faite aujourd'hui : reste marquée faite", TacheDuJour.ForToday("Lecture", "2026-12-22", true, today) == ("Lecture", true, ""));
        Check("le lendemain : champ vide, tâche d'hier proposée", TacheDuJour.ForToday("Lecture", "2026-12-21", false, today) == ("", false, "Lecture"));
        Check("le lendemain d'une tâche faite : rien à reprendre", TacheDuJour.ForToday("Lecture", "2026-12-21", true, today) == ("", false, ""));
        Check("tâche d'il y a 3 jours : oubliée", TacheDuJour.ForToday("Lecture", "2026-12-19", false, today) == ("", false, ""));
        Check("pas de tâche : rien", TacheDuJour.ForToday(null, null, false, today) == ("", false, ""));

        // Perf P2 : navigation interne (pushState) et préavis
        var liste = new[] { "youtube.com", "twitch.tv", "tiktok.com" };
        var rien = new Dictionary<string, DateTime>();
        var t0 = new DateTime(2026, 12, 22, 22, 0, 0);
        Check("interne : autre vidéo YouTube (v=) → porte", Couvrefeu.ShouldGateInternal("https://www.youtube.com/watch?v=AAA", "https://www.youtube.com/watch?v=BBB&pp=x", true, liste, rien, t0));
        Check("interne : même vidéo, paramètre ajouté ou ancre → rien", !Couvrefeu.ShouldGateInternal("https://www.youtube.com/watch?v=AAA", "https://www.youtube.com/watch?v=AAA&t=42s", true, liste, rien, t0)
            && !Couvrefeu.ShouldGateInternal("https://www.twitch.tv/gentlemates", "https://www.twitch.tv/gentlemates#chat", true, liste, rien, t0)
            && !Couvrefeu.ShouldGateInternal("https://www.twitch.tv/gentlemates", "https://www.twitch.tv/gentlemates/", true, liste, rien, t0));
        Check("interne : autre chaîne Twitch → porte", Couvrefeu.ShouldGateInternal("https://www.twitch.tv/gentlemates", "https://www.twitch.tv/kamet0", true, liste, rien, t0));
        Check("interne : site hors liste, couvre-feu pas en cours, autre site → rien",
            !Couvrefeu.ShouldGateInternal("https://example.com/a", "https://example.com/b", true, liste, rien, t0)
            && !Couvrefeu.ShouldGateInternal("https://www.twitch.tv/a", "https://www.twitch.tv/b", false, liste, rien, t0)
            && !Couvrefeu.ShouldGateInternal("https://www.twitch.tv/a", "https://www.youtube.com/b", true, liste, rien, t0));
        Check("interne : passe « 5 min » en cours → rien", !Couvrefeu.ShouldGateInternal("https://www.twitch.tv/a", "https://www.twitch.tv/b", true, liste,
            new Dictionary<string, DateTime> { ["twitch.tv"] = t0.AddMinutes(3) }, t0));
        Check("interne : Nur Live et pages intégrées (local) → jamais", !Couvrefeu.ShouldGateInternal("https://www.twitch.tv/a", "https://www.twitch.tv/b", true, liste, rien, t0, local: true));
        Check("préavis : les 2 premiers sites de la vraie liste", Couvrefeu.WarnSubject(liste) == "YouTube, Twitch et les autres sites qui distraient passent"
            && Couvrefeu.WarnSubject(new[] { "reddit.com", "kick.com" }) == "Reddit et Kick passent" && Couvrefeu.WarnSubject(new[] { "x.com" }) == "X passe",
            Couvrefeu.WarnSubject(liste));
        Check("préavis : liste vide → « les sites qui distraient »", Couvrefeu.WarnSubject(Array.Empty<string>()) == "les sites qui distraient passent" && Couvrefeu.WarnSubject(null) == "les sites qui distraient passent");
    }

    static void FocusTests()
    {
        Section("Horaires : suivre Sanctuary");
        var hubJson = "{\"ok\":true,\"method\":\"UOIF\",\"city\":\"Creutzwald\",\"name\":\"Fajr\",\"at\":\"07:07\",\"times\":{\"Fajr\":\"07:07\",\"Sunrise\":\"08:25\",\"Dhuhr\":\"13:00\",\"Asr\":\"14:20\",\"Maghrib\":\"16:42\",\"Isha\":\"19:00\"}}";
        var hd = Prayers.ParseSanctuary(hubJson, new DateTime(2026, 12, 21));
        Check("réponse réelle du hub (21/12) : 6 horaires, ville et source", hd != null && hd.Times.Count == 6 && hd.City == "Creutzwald" && hd.Source == "Sanctuary (UOIF)", hd == null ? "null" : string.Join(" ", hd.Times.Select(x => x.Key + "=" + x.Time)));
        Check("… Isha à 19:00 comme dans l'appli", hd != null && hd.Times.Any(x => x.Key == "Isha" && x.Time == new TimeSpan(19, 0, 0)));
        Check("… date hégirienne calculée en local (le hub ne la donne pas)", hd?.Hijri?.Contains("1448") == true, hd?.Hijri ?? "null");
        Check("Sanctuary sans horaires (ok:false) → calcul habituel", Prayers.ParseSanctuary("{\"ok\":false}", DateTime.Today) == null);
        Check("réponse illisible ou heures absurdes → calcul habituel", Prayers.ParseSanctuary("<html>", DateTime.Today) == null
            && Prayers.ParseSanctuary("{\"ok\":true,\"times\":{\"Fajr\":\"99:99\",\"Dhuhr\":\"13:00\"}}", DateTime.Today) == null);

        // v5.0.1 : le hub ne date pas ses horaires → on vérifie que le compte à rebours colle à l'heure qu'il est
        var fresh = "{\"ok\":true,\"at\":\"07:07\",\"countdown\":\"07:20:26\",\"times\":{}}";
        Check("hub frais : 23:46:34 + 7 h 20 min 26 s = Fajr 07:07 demain", Prayers.SanctuaryFresh(fresh, new DateTime(2026, 12, 21, 23, 46, 34)));
        Check("après minuit, appli fermée depuis la veille : compte à rebours périmé → pas pris", !Prayers.SanctuaryFresh(fresh, new DateTime(2026, 12, 22, 2, 0, 0)));
        Check("en journée : Dhuhr 13:00 dans 1 h 30 à 11:30 → frais", Prayers.SanctuaryFresh("{\"ok\":true,\"at\":\"13:00\",\"countdown\":\"01:30:00\"}", new DateTime(2026, 12, 22, 11, 30, 0)));
        Check("2 min d'écart toléré (rafraîchissement de l'appli)", Prayers.SanctuaryFresh("{\"ok\":true,\"at\":\"13:00\",\"countdown\":\"01:28:00\"}", new DateTime(2026, 12, 22, 11, 30, 0)));
        Check("champ date d'hier → périmé, d'aujourd'hui → frais", !Prayers.SanctuaryFresh("{\"ok\":true,\"date\":\"2026-12-21\"}", new DateTime(2026, 12, 22, 0, 5, 0))
            && Prayers.SanctuaryFresh("{\"ok\":true,\"date\":\"2026-12-22\"}", new DateTime(2026, 12, 22, 0, 5, 0)));
        Check("sans at / countdown : impossible de savoir → on fait confiance", Prayers.SanctuaryFresh("{\"ok\":true}", DateTime.Now));

        Section("Bulle Focus (porte d'intention)");
        var sites = Bulle.DefaultSites;
        var now = new DateTime(2026, 12, 21, 21, 0, 0);
        var none = new Dictionary<string, DateTime>();
        Check("YouTube pendant la bulle : porte", Bulle.ShouldGate("https://www.youtube.com/watch?v=x", true, sites, none, now));
        Check("sous-domaine (m.youtube.com, clips.twitch.tv) : porte", Bulle.ShouldGate("https://m.youtube.com/", true, sites, none, now) && Bulle.ShouldGate("https://clips.twitch.tv/abc", true, sites, none, now));
        Check("faux ami (notyoutube.com) : pas de porte", !Bulle.ShouldGate("https://notyoutube.com/", true, sites, none, now));
        Check("site hors liste : pas de porte", !Bulle.ShouldGate("https://fr.wikipedia.org/", true, sites, none, now));
        Check("sans bulle : jamais de porte", !Bulle.ShouldGate("https://www.youtube.com/", false, sites, none, now));
        Check("page interne (Nur Live, multistream) : jamais de porte", !Bulle.ShouldGate("https://www.twitch.tv/x", true, sites, none, now, local: true));
        Check("adresse non web (about:blank, fichier) : pas de porte", !Bulle.ShouldGate("about:blank", true, sites, none, now) && !Bulle.ShouldGate("file:///C:/a.html", true, sites, none, now));
        var pass = new Dictionary<string, DateTime> { ["youtube.com"] = now.AddMinutes(3) };
        Check("passe « 5 min » en cours : le site s'ouvre", !Bulle.ShouldGate("https://www.youtube.com/", true, sites, pass, now));
        Check("… mais pas un autre site de la liste", Bulle.ShouldGate("https://www.twitch.tv/", true, sites, pass, now));
        Check("passe fini : la porte revient", Bulle.ShouldGate("https://www.youtube.com/", true, sites, pass, now.AddMinutes(4)));
        var gate = Bulle.GateUrl("https://litebrowser.home", "https://www.youtube.com/watch?v=a&t=1#x");
        Check("adresse visée gardée telle quelle dans la porte", Bulle.TargetFromGate(gate) == "https://www.youtube.com/watch?v=a&t=1#x", gate);
        Check("porte piégée (javascript:) : rien à ouvrir", Bulle.TargetFromGate(Bulle.GateUrl("https://litebrowser.home", "javascript:alert(1)")) == null);
        Check("temps restant lisible", Bulle.Left(now.AddMinutes(17.2), now) == "encore 18 min" && Bulle.Left(now.AddMinutes(65), now) == "encore 1 h 05" && Bulle.Left(now, now) == "terminée");
        Check("durée hors limites ramenée (0 → 25, 2 → 5, 999 → 240)", Bulle.CleanMinutes(0) == 25 && Bulle.CleanMinutes(2) == 5 && Bulle.CleanMinutes(999) == 240);
        Check("liste de sites : vide → liste par défaut, www. retiré, ordre gardé", Bulle.ParseSites("").Count == Bulle.DefaultSites.Length && Bulle.ParseSites("www.Youtube.com, lemonde.fr").SequenceEqual(new[] { "youtube.com", "lemonde.fr" }));
        long nowMs = 1_000_000;
        Check("Sanctuary : verrou Focus en cours lu", Bulle.ParseHub("{\"ok\":true,\"focusLock\":true,\"endsAt\":2000000}", nowMs) == (true, 2000000));
        Check("Sanctuary : verrou fini ou ok:false ou illisible → rien", Bulle.ParseHub("{\"ok\":true,\"focusLock\":true,\"endsAt\":5}", nowMs) == (false, 0)
            && Bulle.ParseHub("{\"ok\":false}", nowMs) == (false, 0) && Bulle.ParseHub("<html>", nowMs) == (false, 0) && Bulle.ParseHub(null, nowMs) == (false, 0));

        Section("Porte chronométrée (Zaki B)");
        var always = Bulle.DefaultAlways;
        var noneA = new Dictionary<string, DateTime>();
        Check("journée : TikTok passe par la porte hors bulle", Bulle.ShouldGate("https://www.tiktok.com/@x", false, sites, none, now, false, true, always, noneA));
        Check("journée : un Short passe par la porte, pas le reste de YouTube", Bulle.ShouldGate("https://www.youtube.com/shorts/abc", false, sites, none, now, false, true, always, noneA)
            && !Bulle.ShouldGate("https://www.youtube.com/watch?v=x", false, sites, none, now, false, true, always, noneA));
        Check("journée : faux ami « /shortsx » et « notiktok.com » : pas de porte", !Bulle.ShouldGate("https://www.youtube.com/shortsx", false, sites, none, now, false, true, always, noneA)
            && !Bulle.ShouldGate("https://notiktok.com/", false, sites, none, now, false, true, always, noneA));
        Check("option coupée : TikTok s'ouvre hors bulle", !Bulle.ShouldGate("https://www.tiktok.com/", false, sites, none, now, false, false, always, noneA));
        Check("Nur Live / pages de LiteBrowser : jamais, même dans la liste", !Bulle.ShouldGate("https://litebrowser.home/multi.html", true, new[] { "litebrowser.home" }, none, now, true, true, new[] { "litebrowser.home" }, noneA));
        var ap = new Dictionary<string, DateTime> { ["tiktok.com"] = now.AddMinutes(15) };
        Check("passe de la journée en cours : TikTok s'ouvre, la porte revient à la fin", !Bulle.ShouldGate("https://www.tiktok.com/", false, sites, none, now, false, true, always, ap)
            && Bulle.ShouldGate("https://www.tiktok.com/", false, sites, none, now.AddMinutes(16), false, true, always, ap));
        var dB = Bulle.Decide("https://www.youtube.com/shorts/a", true, sites, none, true, always, noneA, now);
        Check("bulle et journée sur le même site : la bulle décide (un passe par bulle)", dB.Gate && dB.Key == "youtube.com" && !dB.Always, dB.ToString());
        var dJ = Bulle.Decide("https://m.tiktok.com/v/1", false, sites, none, true, always, noneA, now);
        Check("journée : clé « tiktok.com », mode toujours", dJ.Gate && dJ.Key == "tiktok.com" && dJ.Always, dJ.ToString());
        Check("liste de la journée : vide → TikTok et Shorts ; adresses nettoyées", Bulle.ParseAlways("").SequenceEqual(always)
            && Bulle.ParseAlways("https://www.Instagram.com/reels/, x.com").SequenceEqual(new[] { "instagram.com/reels", "x.com" }));
        Check("passe : 5 ou 15 min, autre valeur → 5", Bulle.CleanPass(15) == 15 && Bulle.CleanPass(5) == 5 && Bulle.CleanPass(60) == 5 && Bulle.CleanPass(0) == 5);
        Check("comptage : affiché + (focus ou vidéo), jamais réduit", Bulle.ShouldCount(true, false, true, false) && Bulle.ShouldCount(true, false, false, true)
            && !Bulle.ShouldCount(true, false, false, false) && !Bulle.ShouldCount(false, false, true, true) && !Bulle.ShouldCount(true, true, true, true));
        Check("pas de comptage : 5 s → 5, 25 s → 10 (plafond), veille (2 min) ou horloge reculée → 0", Bulle.Step(now, now.AddSeconds(5)) == 5 && Bulle.Step(now, now.AddSeconds(25)) == 10
            && Bulle.Step(now, now.AddMinutes(2)) == 0 && Bulle.Step(now, now.AddSeconds(-3)) == 0 && Bulle.Step(DateTime.MinValue, now) == 0);
        Check("jour de comptage : commence à 4 h", Bulle.DayKey(new DateTime(2026, 12, 23, 1, 30, 0)) == "2026-12-22" && Bulle.DayKey(new DateTime(2026, 12, 23, 4, 0, 0)) == "2026-12-23");
        var tm = Bulle.ParseTime("2026-12-22;youtube.com=2820;twitch.tv=120;bad;x=-3", "2026-12-22");
        Check("temps du jour relu (entrées abîmées ignorées)", tm.Count == 2 && tm["youtube.com"] == 2820 && tm["twitch.tv"] == 120);
        Check("temps d'un autre jour : remis à zéro", Bulle.ParseTime("2026-12-21;youtube.com=2820", "2026-12-22").Count == 0 && Bulle.ParseTime(null, "2026-12-22").Count == 0);
        Check("temps du jour réécrit, le plus long d'abord", Bulle.FormatTime("2026-12-22", tm) == "2026-12-22;youtube.com=2820;twitch.tv=120");
        Check("ligne de la porte : « Aujourd'hui : 47 min sur YouTube »", Bulle.TodayLine(2820, "youtube.com") == "Aujourd’hui : 47 min sur YouTube"
            && Bulle.TodayLine(30, "tiktok.com") == "Aujourd’hui : pas encore de temps compté sur TikTok" && Bulle.Duration(3900) == "1 h 05");
        Check("pastille du passe : « 4:32 », jamais négatif", Bulle.Clock(now.AddSeconds(272), now) == "4:32" && Bulle.Clock(now.AddSeconds(-5), now) == "0:00");
        Check("noms lisibles", Bulle.Nice("youtube.com/shorts") == "YouTube Shorts" && Bulle.Nice("tiktok.com") == "TikTok" && Bulle.Nice("lemonde.fr") == "lemonde.fr");
    }

    static void RangementTests()
    {
        Section("Tri des onglets du soir (Zaki B)");
        var now = new DateTime(2026, 12, 22, 21, 0, 0);
        var day = TimeSpan.FromHours(24);
        Rangement.TabInfo T(string url = "https://example.com/", bool shown = false, bool pinned = false, bool priv = false, bool audio = false, bool nl = false, bool input = false, double hoursAgo = 30)
            => new(url, shown, pinned, priv, audio, nl, input, now.AddHours(-hoursAgo));
        Check("page ordinaire pas regardée depuis 30 h : rangée", Rangement.ShouldTidy(T(), now, day));
        Check("regardée il y a 23 h : gardée", !Rangement.ShouldTidy(T(hoursAgo: 23), now, day));
        Check("pile 24 h : rangée", Rangement.ShouldTidy(T(hoursAgo: 24), now, day));
        Check("jamais : affiché, épinglé, privé, son, Nur Live, texte tapé", !Rangement.ShouldTidy(T(shown: true), now, day) && !Rangement.ShouldTidy(T(pinned: true), now, day)
            && !Rangement.ShouldTidy(T(priv: true), now, day) && !Rangement.ShouldTidy(T(audio: true), now, day) && !Rangement.ShouldTidy(T(nl: true), now, day) && !Rangement.ShouldTidy(T(input: true), now, day));
        Check("jamais les pages de LiteBrowser, about:blank, fichiers", !Rangement.ShouldTidy(T("https://litebrowser.home/index.html"), now, day)
            && !Rangement.ShouldTidy(T("about:blank"), now, day) && !Rangement.ShouldTidy(T("file:///C:/a.html"), now, day) && !Rangement.ShouldTidy(T(""), now, day));
        Check("réglage « jamais » (délai 0) : rien", !Rangement.ShouldTidy(T(hoursAgo: 999), now, TimeSpan.Zero));
        Check("DA K2 · délais proposés : 12 h, 24 h, 3 jours, jamais ; défaut et valeur inconnue → jamais", Rangement.DefaultHours == 0 && Rangement.Choices.SequenceEqual(new[] { 12, 24, 72, 0 }) && Rangement.CleanHours(5) == 0 && Rangement.CleanHours(24) == 24 && Rangement.CleanHours(72) == 72 && Rangement.CleanHours(0) == 0);
        Check("libellés", Rangement.Label(72) == "après 3 jours sans y aller" && Rangement.Label(12) == "après 12 h sans y aller" && Rangement.Label(0) == "jamais");
        Check("notification : « 1 onglet rangé » / « 4 onglets rangés »", Rangement.Notice(1) == "1 onglet rangé" && Rangement.Notice(4) == "4 onglets rangés");
        long Ms(DateTime d) => new DateTimeOffset(d).ToUnixTimeMilliseconds();
        var list = Rangement.Add(new List<Rangement.Item> { new("https://a.fr/", "A", Ms(now.AddHours(-2))), new("https://old.fr/", "Vieux", Ms(now.AddDays(-20))) },
            new[] { new Rangement.Item("https://a.fr/", "A2", Ms(now)), new Rangement.Item("https://b.fr/", "B", Ms(now)), new Rangement.Item("https://litebrowser.home/x", "X", Ms(now)) }, now);
        Check("ajout : plus récent d'abord, sans doublon, plus de 14 jours retirés, pages intégrées écartées",
            list.Count == 2 && list.All(i => i.At == Ms(now)) && list.Any(i => i.Url == "https://a.fr/" && i.Title == "A2") && !list.Any(i => i.Url.Contains("old")), string.Join(", ", list.Select(i => i.Url)));
        var many = Enumerable.Range(0, 250).Select(i => new Rangement.Item($"https://s{i}.fr/", "", Ms(now.AddMinutes(-i))));
        Check("200 onglets au plus", Rangement.Prune(many, now).Count == 200 && Rangement.Prune(many, now)[0].Url == "https://s0.fr/");
        var json = Rangement.Save(72, list, new Dictionary<string, long> { ["https://c.fr/"] = 42 });
        var (h, items, seen, off) = Rangement.Load(json);
        Check("fichier relu : délai, liste et derniers regards", h == 72 && items.Count == 2 && items[0].Title.Length > 0 && seen["https://c.fr/"] == 42 && !off);
        var bad = Rangement.Load("pas du json");
        Check("DA K2 · fichier abîmé ou absent : jamais, liste vide, pas encore proposé", bad.hours == 0 && bad.items.Count == 0 && bad.seen.Count == 0 && !bad.offered && Rangement.Load("").hours == 0);
        // DA K2 · proposition unique
        Check("DA K2 · proposition : seulement désactivé, jamais proposé, et 15 onglets oubliés ou plus",
            Rangement.ShouldOffer(0, false, 15) && Rangement.ShouldOffer(0, false, 40) && !Rangement.ShouldOffer(0, false, 14) && !Rangement.ShouldOffer(0, true, 40)
            && !Rangement.ShouldOffer(24, false, 40) && !Rangement.ShouldOffer(12, false, 40) && Rangement.OfferMin == 15 && Rangement.OfferHours == 24);
        Check("DA K2 · texte de la proposition et de ses deux boutons", Rangement.OfferText(17) == "Tu as 17 onglets que tu n’as pas regardés depuis plus d’un jour. Les ranger tout seuls ? Ils restent rouvrables dans l’Historique."
            && Rangement.OfferYes == "Activer (24 h)" && Rangement.OfferNo == "Non merci", Rangement.OfferText(17));
        var o1 = Rangement.Load(Rangement.Save(0, list, null, offered: true)); var o2 = Rangement.Load(Rangement.Save(24, list, null, offered: true));
        Check("DA K2 · « déjà proposé » survit au redémarrage (refusé : jamais ; accepté : 24 h)", o1.offered && o1.hours == 0 && o2.offered && o2.hours == 24);
        var v1d = Rangement.Load("{\"v\":1,\"hours\":24,\"items\":[],\"seen\":{}}"); var v1c = Rangement.Load("{\"v\":1,\"hours\":72,\"items\":[],\"seen\":{}}");
        Check("DA K2 · fichier v1 : 24 h (l'ancien défaut) devient « jamais » et sera proposé ; 3 jours (choisi) est gardé", v1d.hours == 0 && !v1d.offered && v1c.hours == 72 && v1c.offered,
            $"{v1d.hours} h / {v1c.hours} h");
        Check("fichier piégé (javascript:) : ignoré", Rangement.Load("{\"items\":[{\"url\":\"javascript:alert(1)\",\"title\":\"x\",\"at\":5}]}").items.Count == 0);
    }

    static void PaletteTests()
    {
        Section("Palette de commandes");
        Check("rien tapé : 9 actions", Palette.Find("").Count == 9);
        Check("« priere » : la pause prière d'abord", Palette.Find("priere").FirstOrDefault()?.Id == "prayerPause", Palette.Find("priere").FirstOrDefault()?.Id);
        Check("« capt » : les deux captures", Palette.Find("capt").Select(c => c.Id).SequenceEqual(new[] { "shot", "shotFull" }), string.Join(",", Palette.Find("capt").Select(c => c.Id)));
        Check("« Épingler » avec accent ou non", Palette.Find("epingl").FirstOrDefault()?.Id == "pin" && Palette.Find("Épingl").FirstOrDefault()?.Id == "pin");
        Check("synonyme : « screenshot »", Palette.Find("screenshot").Any(c => c.Id == "shot"));
        Check("deux mots : « son onglet » → couper le son", Palette.Find("son onglet").FirstOrDefault()?.Id == "mute", Palette.Find("son onglet").FirstOrDefault()?.Id);
        Check("rien de trouvé : liste vide", Palette.Find("zzzz").Count == 0);
        Check("identifiants uniques", Palette.All.Select(c => c.Id).Distinct().Count() == Palette.All.Length);
        bool Droite(string s) => System.Text.RegularExpressions.Regex.IsMatch(s ?? "", @"\p{L}'\p{L}");
        Check("jury 5 · titres de la palette : apostrophes typographiques (’), aucune droite", !Palette.All.Any(c => Droite(c.Title)) && Palette.All.Any(c => c.Title.Contains("l’onglet")), string.Join(" | ", Palette.All.Where(c => Droite(c.Title)).Select(c => c.Title)));
        Check("jury 11 · une icône par action (seule « Libérer la mémoire » garde l'éclair), 30 icônes différentes au moins", Palette.All.All(c => Palette.Glyph(c.Id).Length == 1 && (c.Id == "free" || Palette.Glyph(c.Id) != "\uE945")) && Palette.All.Select(c => Palette.Glyph(c.Id)).Distinct().Count() >= 30, Palette.All.Select(c => Palette.Glyph(c.Id)).Distinct().Count().ToString());
        var logique = new[] { Bulle.TodayLine(2820, "youtube.com"), Bulle.TodayLine(30, "tiktok.com"), Bulle.Duration(30), PausePriere.ResumeText(0, 0, 0), PausePriere.ResumeText(1, 1, 1),
            QrPartage.Message(QrPartage.Refus.Prive, ""), QrPartage.Message(QrPartage.Refus.PageInterne, ""), QrPartage.Message(QrPartage.Refus.SurCePc, "http://localhost/") };
        Check("jury 5 · textes de la Logique (porte, reprise, carte QR) : apostrophes typographiques", !logique.Any(Droite) && logique.Count(s => s.Contains('’')) >= 6, string.Join(" | ", logique.Where(Droite)));

        // Zaki A (B5) : palette qui apprend, alias SMS
        string Ids(IEnumerable<Palette.Cmd> l) => string.Join(",", l.Select(c => c.Id));
        Check("alias « pri » : pause prière d'abord (pas « onglet privé »)", Palette.Find("pri").FirstOrDefault()?.Id == "prayerPause", Ids(Palette.Find("pri")));
        Check("alias « priere » : pause, reprise, horaires", Palette.Find("priere").Take(3).Select(c => c.Id).SequenceEqual(new[] { "prayerPause", "prayerResume", "prayers" }), Ids(Palette.Find("priere")));
        Check("alias « dodo » : minuteur de sommeil 30 min d'abord", Palette.Find("dodo").FirstOrDefault()?.Id == "sleep30" && Palette.Find("dodo").Take(4).All(c => c.Id.StartsWith("sleep")), Ids(Palette.Find("dodo")));
        Check("alias « sommeil » = « dodo »", Ids(Palette.Find("sommeil").Take(4)) == Ids(Palette.Find("dodo").Take(4)));
        Check("alias « qr » et « tel » : la carte QR", Palette.Find("qr").FirstOrDefault()?.Id == "qr" && Palette.Find("tel").FirstOrDefault()?.Id == "qr", Ids(Palette.Find("tel")));
        Check("« Téléphone » avec accent et majuscule : la carte QR", Palette.Find("Téléphone").FirstOrDefault()?.Id == "qr", Ids(Palette.Find("Téléphone")));
        Check("alias « couvre » : couvre-feu", Palette.Find("couvre").FirstOrDefault()?.Id == "curfew", Ids(Palette.Find("couvre")));
        Check("alias écrit en majuscules : « DODO »", Palette.Find("DODO").FirstOrDefault()?.Id == "sleep30");
        Check("chaque alias pointe vers des actions qui existent", Palette.Aliases.Values.SelectMany(v => v).All(id => Palette.All.Any(c => c.Id == id)));
        Check("« capt » toujours les deux captures (aucune nouvelle action n'y répond)", Ids(Palette.Find("capt")) == "shot,shotFull");

        var use = new Dictionary<string, int>();
        Check("sans compteur : l'ordre habituel", Ids(Palette.Find("", 9, use)) == Ids(Palette.All.Take(9)));
        for (int i = 0; i < 4; i++) Palette.Record(use, "shot");
        for (int i = 0; i < 2; i++) Palette.Record(use, "qr");
        Palette.Record(use, "reader");
        Palette.Record(use, "inconnue");
        Check("compteur : les actions inconnues sont ignorées", !use.ContainsKey("inconnue") && use["shot"] == 4);
        Check("rien tapé : les plus utilisées d'abord (shot 4, qr 2, reader 1)", Ids(Palette.Find("", 9, use).Take(3)) == "shot,qr,reader", Ids(Palette.Find("", 9, use)));
        Check("… puis le reste dans l'ordre habituel", Palette.Find("", 9, use)[3].Id == "prayerPause");
        foreach (var id in new[] { "pin", "mute", "split" }) for (int i = 0; i < 3; i++) Palette.Record(use, id);
        var top = Palette.Top(use);
        Check("5 au plus remontent ; à égalité, l'ordre habituel", top.SequenceEqual(new[] { "shot", "pin", "mute", "split", "qr" }), string.Join(",", top));
        Check("« reader » (6e) ne remonte pas", Palette.Find("", 9, use)[5].Id == "prayerPause", Ids(Palette.Find("", 9, use)));
        Check("une recherche garde d'abord la pertinence : « capt » commence par la capture visible", Palette.Find("capt", 9, use).First().Id == "shot");
        var u2 = new Dictionary<string, int> { ["shotFull"] = 9 };
        Check("à pertinence égale, la plus utilisée passe devant (« capt » → page entière)", Ids(Palette.Find("capt", 9, u2)) == "shotFull,shot", Ids(Palette.Find("capt", 9, u2)));
        Check("un alias reste devant la fréquence", Palette.Find("dodo", 9, new Dictionary<string, int> { ["sleep60"] = 50 }).First().Id == "sleep30");
        Check("actions cachées retirées avant de couper la liste", Palette.Find("", 9, null, id => id.StartsWith("prayer")).Count == 9 && !Palette.Find("", 9, null, id => id.StartsWith("prayer")).Any(c => c.Id.StartsWith("prayer")));
        var fmt = Palette.FormatUsage(use);
        var back = Palette.ParseUsage(fmt);
        Check("réglage palette.usage : aller-retour", back.Count == use.Count && back.All(kv => use[kv.Key] == kv.Value), fmt);
        Check("réglage abîmé : ignoré sans planter", Palette.ParseUsage("shot:abc,qr:-2,,zzz:5,pin:3:4,mute: 2").Count == 1 && Palette.ParseUsage(null).Count == 0, string.Join(",", Palette.ParseUsage("shot:abc,qr:-2,,zzz:5,pin:3:4,mute: 2").Keys));
        var big = new Dictionary<string, int> { ["shot"] = 100000 };
        Palette.Record(big, "shot");
        Check("compteur plafonné", big["shot"] == 100000);
    }

    /// Zaki A (A2) : encodeur QR maison (Features/Qr.Logique.cs), relu par un décodeur de test indépendant (tests/QrDecodeur.cs).
    static void QrTests()
    {
        Section("QR code « Continuer sur le téléphone »");
        // tables de la norme
        Check("tailles : version 1 = 21, version 10 = 57, version 40 = 177", QrCode.Size(1) == 21 && QrCode.Size(10) == 57 && QrCode.Size(40) == 177);
        Check("octets totaux (norme) : v1 26, v2 44, v7 196, v10 346, v40 3706",
            QrCode.RawDataModules(1) / 8 == 26 && QrCode.RawDataModules(2) / 8 == 44 && QrCode.RawDataModules(7) / 8 == 196 && QrCode.RawDataModules(10) / 8 == 346 && QrCode.RawDataModules(40) / 8 == 3706);
        Check("données niveau M (norme) : v1 16, v5 86, v10 216, v40 2334",
            QrCode.DataCodewords(1) == 16 && QrCode.DataCodewords(5) == 86 && QrCode.DataCodewords(10) == 216 && QrCode.DataCodewords(40) == 2334,
            $"{QrCode.DataCodewords(1)} {QrCode.DataCodewords(5)} {QrCode.DataCodewords(10)} {QrCode.DataCodewords(40)}");
        Check("capacité en octets, niveau M (norme) : v1 14, v2 26, v10 213, v40 2331",
            QrCode.ByteCapacity(1) == 14 && QrCode.ByteCapacity(2) == 26 && QrCode.ByteCapacity(10) == 213 && QrCode.ByteCapacity(40) == 2331,
            $"{QrCode.ByteCapacity(1)} {QrCode.ByteCapacity(2)} {QrCode.ByteCapacity(10)} {QrCode.ByteCapacity(40)}");
        bool alignOk = true; string alignBad = "";
        for (int v = 1; v <= 40; v++) if (!QrCode.AlignmentPositions(v).SequenceEqual(QrDecodeur.Alignement[v])) { alignOk = false; alignBad += v + " "; }
        Check("motifs d'alignement = table E.1 de la norme (40 versions)", alignOk, alignBad);
        Check("bits de format : M masque 0 = 101010000010010 (norme, table C.1)", QrCode.FormatBits(0) == 0b101010000010010, Convert.ToString(QrCode.FormatBits(0), 2));
        Check("bits de format : M masque 5 = 100000011001110", QrCode.FormatBits(5) == 0b100000011001110, Convert.ToString(QrCode.FormatBits(5), 2));
        Check("bits de version 7 = 000111110010010100 (norme, annexe D)", QrCode.VersionBits(7) == 0b000111110010010100, Convert.ToString(QrCode.VersionBits(7), 2));
        // Reed-Solomon : exemple de la norme (annexe I, « 01234567 » en 1-M)
        var div = QrCode.RsDivisor(10);
        var ecc = QrCode.RsRemainder(new byte[] { 0x10, 0x20, 0x0C, 0x56, 0x61, 0x80, 0xEC, 0x11, 0xEC, 0x11, 0xEC, 0x11, 0xEC, 0x11, 0xEC, 0x11 }, div);
        Check("Reed-Solomon : exemple de la norme (« 01234567 », 1-M)", ecc.SequenceEqual(new byte[] { 0xA5, 0x24, 0xD4, 0xC1, 0xED, 0x36, 0xC7, 0x87, 0x2C, 0x55 }), BitConverter.ToString(ecc));

        // https://example.com
        const string ex = "https://example.com";
        var m = QrCode.Encode(ex, out int ver, out int mask);
        Check("« https://example.com » : version 2 (25 × 25)", m != null && ver == 2 && m.GetLength(0) == 25, $"v{ver} {m?.GetLength(0)}");
        bool Finder(int cx, int cy)
        {
            for (int dy = -3; dy <= 3; dy++) for (int dx = -3; dx <= 3; dx++)
            { int d = Math.Max(Math.Abs(dx), Math.Abs(dy)); if (m[cy + dy, cx + dx] != (d != 2)) return false; }
            return true;
        }
        Check("… trois motifs de repérage aux coins", Finder(3, 3) && Finder(21, 3) && Finder(3, 21) && !m[7, 7] && !m[7, 17] && !m[17, 7]);
        var lu = QrDecodeur.Lire(m);
        Check("… le décodeur de test relit l'adresse", lu.Ok && lu.Texte == ex, lu.Erreur ?? lu.Texte);
        Check("… format lu = niveau M et le masque choisi", lu.Niveau == 0 && lu.Masque == mask, $"niveau {lu.Niveau} masque {lu.Masque}/{mask}");
        int bestP = int.MaxValue, bestK = -1;
        for (int k = 0; k < 8; k++) { int p = QrCode.Penalty(QrCode.Encode(ex, out _, out _, forceMask: k)); if (p < bestP) { bestP = p; bestK = k; } }
        Check("… le masque choisi a la plus faible pénalité", bestK == mask, $"{bestK} / {mask}");
        // un module abîmé dans les données : les syndromes le voient
        var abime = (bool[,])m.Clone(); abime[24, 24] = !abime[24, 24];
        Check("un module abîmé est détecté (Reed-Solomon)", !QrDecodeur.Lire(abime).Ok);

        // toutes les versions et tous les masques
        var rnd = new Random(7);
        int okAll = 0, total = 0; string first = "";
        for (int v = 1; v <= 40; v++)
        {
            int cap = QrCode.ByteCapacity(v), lo = v == 1 ? 1 : QrCode.ByteCapacity(v - 1) + 1;
            foreach (int len in new[] { lo, cap })
            {
                var sb = new StringBuilder("https://ex.fr/");
                while (Encoding.UTF8.GetByteCount(sb.ToString()) < len) sb.Append((char)('a' + rnd.Next(26)));
                var s = sb.ToString();
                if (Encoding.UTF8.GetByteCount(s) > cap) s = s[..^1];
                var mm = QrCode.Encode(s, out int vv, out int kk, forceMask: (v + len) % 8);
                var d = mm == null ? null : QrDecodeur.Lire(mm);
                total++;
                if (d != null && d.Ok && d.Texte == s && vv == v && d.Masque == kk) okAll++;
                else if (first == "") first = $"v{v} ({s.Length} car.) → v{vv} {d?.Erreur}";
            }
        }
        Check("versions 1 à 40, au plus petit et au plein : tout se relit (80 codes, masques variés)", okAll == total, $"{okAll}/{total} {first}");
        var utf = "https://fr.wikipedia.org/wiki/Prière_(islam)?q=ṣalāt&é=ü";
        var mu = QrCode.Encode(utf);
        Check("UTF-8 (accents, ṣ) : relu à l'identique", QrDecodeur.Lire(mu).Texte == utf);
        Check("trop long pour 40-M : null", QrCode.Encode(new string('a', 2332)) == null && QrCode.Encode(new string('a', 2331)) != null);
        Check("limite version : 214 octets refusés jusqu'à v10", QrCode.Encode(new string('a', 214), 10) == null && QrCode.Encode(new string('a', 213), 10) != null);
        var dump = Environment.GetEnvironmentVariable("QR_DUMP");
        if (!string.IsNullOrEmpty(dump))
        {
            Directory.CreateDirectory(dump);
            File.WriteAllText(Path.Combine(dump, "example.pbm"), QrDecodeur.Pbm(m));
            File.WriteAllText(Path.Combine(dump, "utf8.pbm"), QrDecodeur.Pbm(mu));
            foreach (var v in new[] { 1, 7, 10, 25, 40 })
                File.WriteAllText(Path.Combine(dump, $"v{v}.pbm"), QrDecodeur.Pbm(QrCode.Encode("https://ex.fr/" + new string('x', QrCode.ByteCapacity(v) - 14))));
        }

        // la carte : ce qui est accepté ou refusé
        Check("carte : une page web passe", QrPartage.Verifier("https://example.com/", false, false) == QrPartage.Refus.Aucun);
        Check("carte : onglet privé refusé", QrPartage.Verifier("https://example.com/", true, false) == QrPartage.Refus.Prive && QrPartage.Message(QrPartage.Refus.Prive, "").Contains("privé"));
        Check("carte : pages LiteBrowser refusées", QrPartage.Verifier("https://litebrowser.home/settings.html", false, true) == QrPartage.Refus.PageInterne
            && QrPartage.Verifier("https://LiteBrowser.home/home.html", false, false) == QrPartage.Refus.PageInterne);
        Check("carte : file://, about:, data: refusés", new[] { "file:///C:/x.pdf", "about:blank", "data:text/html,x", "edge://settings" }.All(u => QrPartage.Verifier(u, false, false) == QrPartage.Refus.PasWeb));
        Check("carte : onglet vide", QrPartage.Verifier("", false, false) == QrPartage.Refus.Vide);
        var long3000 = "https://example.com/?q=" + new string('a', 3000 - 23);
        var msg = QrPartage.Message(QrPartage.Verifier(long3000, false, false), long3000);
        Check("carte : 3 000 caractères → message clair", QrPartage.Verifier(long3000, false, false) == QrPartage.Refus.TropLong && msg.Contains("3 000 caractères") && msg.Contains("Copie le lien"), msg);
        Check("carte : limite = version 25", QrPartage.Verifier("https://e.fr/" + new string('a', QrCode.ByteCapacity(25) - 13), false, false) == QrPartage.Refus.Aucun
            && QrPartage.Verifier("https://e.fr/" + new string('a', QrCode.ByteCapacity(25) - 12), false, false) == QrPartage.Refus.TropLong, QrCode.ByteCapacity(25).ToString());
        Check("hôte affiché : sans www., IDN en clair", QrPartage.Hote("https://www.youtube.com/watch?v=1") == "youtube.com" && QrPartage.Hote("https://xn--bcher-kva.de/") == "bücher.de" && QrPartage.Hote("pas une adresse") == "", QrPartage.Hote("https://xn--bcher-kva.de/"));
        Check("nombres : 3000 → « 3 000 », 999 → « 999 »", QrPartage.Nombre(3000) == "3 000" && QrPartage.Nombre(999) == "999" && QrPartage.Nombre(1234567) == "1 234 567");
        // Perf P2 : adresse locale → IP du PC sur le Wi-Fi
        Check("adresse locale : 127.0.0.1, localhost, *.local, ::1", new[] { "http://127.0.0.1:3847/", "http://localhost/x", "https://nas.local/a", "http://[::1]:8080/", "http://app.localhost:3000/" }.All(QrPartage.EstLocale)
            && !QrPartage.EstLocale("https://example.com/") && !QrPartage.EstLocale("http://192.168.1.10:3847/") && !QrPartage.EstLocale("https://localhost.fr/"));
        var rl = QrPartage.Verifier("http://127.0.0.1:3847/mural?x=1#h", false, false, "192.168.1.20", out var pl);
        Check("127.0.0.1 → IP du PC, port, chemin, paramètres et ancre gardés", rl == QrPartage.Refus.Aucun && pl == "http://192.168.1.20:3847/mural?x=1#h", pl);
        QrPartage.Verifier("https://nas.local/photos", false, false, "10.0.0.7", out var pn);
        Check("*.local en https sans port → https://10.0.0.7/photos", pn == "https://10.0.0.7/photos", pn);
        var rs = QrPartage.Verifier("http://localhost:3000/", false, false, null, out var ps);
        Check("sans IP du réseau local → refus « Cette adresse n'existe que sur ce PC »", rs == QrPartage.Refus.SurCePc && ps == "http://localhost:3000/" && QrPartage.Message(rs, ps).StartsWith("Cette adresse n’existe que sur ce PC"));
        Check("… une IP publique ou mal formée ne sert pas", QrPartage.Verifier("http://localhost/", false, false, "8.8.8.8", out _) == QrPartage.Refus.SurCePc
            && QrPartage.Verifier("http://localhost/", false, false, "192.168.1", out _) == QrPartage.Refus.SurCePc);
        Check("une vraie page web reste telle quelle (même avec une IP)", QrPartage.Verifier("https://example.com/a", false, false, "192.168.1.2", out var pw) == QrPartage.Refus.Aucun && pw == "https://example.com/a");
        Check("IP privées : 192.168, 10, 172.16-31 seulement", QrPartage.IpPrivee("192.168.0.1") && QrPartage.IpPrivee("10.1.2.3") && QrPartage.IpPrivee("172.16.0.1") && QrPartage.IpPrivee("172.31.255.1")
            && !QrPartage.IpPrivee("172.32.0.1") && !QrPartage.IpPrivee("172.15.0.1") && !QrPartage.IpPrivee("169.254.1.1") && !QrPartage.IpPrivee("127.0.0.1") && !QrPartage.IpPrivee("fe80::1") && !QrPartage.IpPrivee(null));
        var cartes = new List<(string, string, string, bool, bool)>
        {
            ("172.20.48.1", "vEthernet (WSL)", "Hyper-V Virtual Ethernet Adapter", true, false),
            ("192.168.56.1", "Ethernet 2", "VirtualBox Host-Only Ethernet Adapter", true, false),
            ("10.8.0.2", "OpenVPN", "TAP-Windows Adapter V9", true, true),
            ("192.168.1.30", "Ethernet", "Realtek PCIe GbE", false, true),
            ("169.254.3.4", "Bluetooth", "Bluetooth Device (Personal Area Network)", true, false),
            ("192.168.1.20", "Wi-Fi", "Carte Wi-Fi", true, true),
        };
        Check("carte choisie : le vrai Wi-Fi actif (pas Hyper-V/WSL, VirtualBox, VPN, carte coupée, Bluetooth)", QrPartage.ChoisirIp(cartes) == "192.168.1.20", QrPartage.ChoisirIp(cartes));
        Check("… aucune carte valable → null", QrPartage.ChoisirIp(cartes.Take(5)) == null && QrPartage.ChoisirIp(null) == null);
        Check("… sans passerelle, la première carte réelle active quand même", QrPartage.ChoisirIp(new[] { ("10.0.0.9", "Ethernet", "Intel I219", true, false) }) == "10.0.0.9");
    }

    static void TabTests()
    {
        Section("Onglets : recherche et doublons");
        Check("sans accents ni majuscules", TabTools.Fold("Électricité Œuvre") == "electricite oeuvre", TabTools.Fold("Électricité Œuvre"));
        Check("recherche vide : tout correspond", TabTools.Matches("  ", "Peu importe", "https://a.fr/"));
        Check("mot du titre, accents ignorés", TabTools.Matches("electricite", "Électricité — Wikipédia", "https://fr.wikipedia.org/wiki/%C3%89lectricit%C3%A9"));
        Check("mot de l'adresse", TabTools.Matches("youtube", "Lofi girl", "https://www.youtube.com/watch?v=1"));
        Check("plusieurs mots : tous requis", TabTools.Matches("wiki gentle", "Gentle Mates — Wikipédia", "https://fr.wikipedia.org/wiki/Gentle_Mates"));
        Check("un mot absent : ne correspond pas", !TabTools.Matches("wiki twitch", "Gentle Mates — Wikipédia", "https://fr.wikipedia.org/wiki/Gentle_Mates"));
        Check("« https » ne trouve pas tout", !TabTools.Matches("https", "Lofi", "https://www.youtube.com/"));
        Check("même adresse, hôte en majuscules", TabTools.DuplicateKey("https://Example.com/a?x=1") == TabTools.DuplicateKey("https://example.com/a?x=1"));
        Check("# vide ignoré", TabTools.DuplicateKey("https://example.com/#") == TabTools.DuplicateKey("https://example.com/"));
        Check("autre page : pas un double", TabTools.DuplicateKey("https://example.com/a") != TabTools.DuplicateKey("https://example.com/b"));
        Check("page intégrée : jamais un double", TabTools.DuplicateKey("https://litebrowser.home/index.html") == null && TabTools.DuplicateKey("") == null);
        var tabs = new List<(string, bool, bool)>
        {
            ("https://a.fr/", false, false),   // 0
            ("https://b.fr/", false, false),   // 1
            ("https://a.fr/", false, false),   // 2
            ("https://a.fr/", false, false),   // 3 (affiché)
            ("https://b.fr/", true, false),    // 4 épinglé
            ("https://c.fr/", false, true),    // 5 privé
            ("https://c.fr/", false, false),   // 6 normal : pas le double du privé
            ("https://litebrowser.home/index.html", false, false), // 7
            ("https://litebrowser.home/index.html", false, false), // 8
        };
        var close = TabTools.DuplicatesToClose(tabs, 3);
        Check("doublons : garde l'onglet affiché et l'épinglé", close.SequenceEqual(new[] { 0, 1, 2 }), string.Join(",", close));
        var close2 = TabTools.DuplicatesToClose(tabs, 6);
        Check("doublons : sinon garde le premier", close2.SequenceEqual(new[] { 1, 2, 3 }), string.Join(",", close2));
        Check("aucun doublon : rien à fermer", TabTools.DuplicatesToClose(new List<(string, bool, bool)> { ("https://a.fr/", false, false), ("https://b.fr/", false, false) }, 0).Count == 0);
        var pins = new List<(string, bool, bool)> { ("https://a.fr/", true, false), ("https://a.fr/", true, false) };
        Check("deux épinglés identiques : jamais fermés", TabTools.DuplicatesToClose(pins, -1).Count == 0);
    }

    // ------------------------------------------------------------------
    static void OmniTests()
    {
        Section("Barre d'adresse façon Brave");
        var hist = new List<Omni.Entry>
        {
            new("YouTube", "https://www.youtube.com/"), new("YouTube", "https://www.youtube.com/"),
            new("Lofi - YouTube", "https://www.youtube.com/watch?v=abc"),
            new("Gentle Mates", "https://www.gentlemates.com/fr"),
            new("Accueil", "https://litebrowser.home/index.html"),
        };
        var favs = new List<Omni.Entry> { new("Twitch", "https://www.twitch.tv/") };
        var r = Omni.Rank("you", favs, hist);
        Check("« you » → l'accueil YouTube en premier", r.Count >= 2 && r[0].Url == "https://www.youtube.com/", string.Join(" | ", r.Select(x => x.Url)));
        Check("pages intégrées jamais proposées", Omni.Rank("acc", favs, hist).All(x => !x.Url.Contains("litebrowser.home")));
        Check("favori marqué « fav »", Omni.Rank("twi", favs, hist).FirstOrDefault()?.Kind == "fav");
        Check("recherche dans le titre : « gentle »", Omni.Rank("gentle", favs, hist).Any(x => x.Url.Contains("gentlemates")));
        Check("rien tapé → rien", Omni.Rank("  ", favs, hist).Count == 0);
        Check("« you » complété en « youtube.com »", Omni.InlineCompletion("you", r) == "youtube.com", Omni.InlineCompletion("you", r));
        Check("la casse tapée est gardée : « YOu » → « YOutube.com »", Omni.InlineCompletion("YOu", r) == "YOutube.com");
        Check("pas de complétion avec un espace", Omni.InlineCompletion("you tube", r) == null);
        Check("« www.yo » → « www.youtube.com »", Omni.InlineCompletion("www.yo", r) == "www.youtube.com");
        var k = Omni.Keyword(":yt lofi girl");
        Check(":yt lofi girl → YouTube", k is { } kk && kk.Name == "YouTube" && kk.Query == "lofi girl" && kk.Prefix.Contains("youtube.com/results"));
        Check(":w seul → Wikipédia, recherche vide", Omni.Keyword(":w") is { } kw && kw.Name == "Wikipédia" && kw.Query == "");
        Check(":zz → pas un raccourci", Omni.Keyword(":zz test") == null && Omni.Keyword("yt lofi") == null);
        Check("affichage sans https:// ni www.", Omni.Display("https://www.youtube.com/") == "youtube.com" && Omni.Display("https://fr.wikipedia.org/wiki/M8") == "fr.wikipedia.org/wiki/M8");
        Check("http:// reste visible (non sécurisé)", Omni.Display("http://exemple.fr/") == "http://exemple.fr/");
        Check("suggestions Google", string.Join(",", Omni.ParseSuggest("[\"gent\",[\"gentle mates\",\"gentleman\",\"Gentle Mates\"]]")) == "gentle mates,gentleman");
        Check("suggestions DuckDuckGo", string.Join(",", Omni.ParseSuggest("[{\"phrase\":\"gentle mates\"},{\"phrase\":\"gentle mates valorant\"}]")) == "gentle mates,gentle mates valorant");
        Check("réponse illisible → aucune suggestion", Omni.ParseSuggest("<html>") .Count == 0);
        Check("adresse de suggestions : Google / DuckDuckGo", Omni.SuggestUrl("google", "a b").Contains("suggestqueries.google.com") && Omni.SuggestUrl("qwant", "a").Contains("duckduckgo.com/ac"));

        Section("Navigateur par défaut : liens reçus");
        Check("lien https reçu", Launch.UrlFromArgs(new[] { "https://discord.com/x" }) == "https://discord.com/x");
        Check("guillemets retirés", Launch.UrlFromArgs(new[] { "\"https://a.fr/\"" }) == "https://a.fr/");
        Check("option --truc ignorée", Launch.UrlFromArgs(new[] { "--flag", "http://b.fr" }) == "http://b.fr");
        var tmp = Path.Combine(Path.GetTempPath(), "lb test é.html");
        File.WriteAllText(tmp, "<p>x</p>");
        var fu = Launch.UrlFromArgs(new[] { tmp });
        Check("fichier .html de l'Explorateur → file:///", fu != null && fu.StartsWith("file:///") && fu.Contains("lb%20test"), fu);
        File.Delete(tmp);
        Check("programme ou commande refusés", Launch.UrlFromArgs(new[] { "javascript:alert(1)", "calc.exe" }) == null && !Launch.Allowed("javascript:alert(1)"));
        Check("rien reçu → null", Launch.UrlFromArgs(Array.Empty<string>()) == null);

        Section("Import des favoris de Brave");
        var bm = "{\"roots\":{\"bookmark_bar\":{\"type\":\"folder\",\"children\":[{\"type\":\"url\",\"name\":\"Twitch\",\"url\":\"https://www.twitch.tv/\"}," +
                 "{\"type\":\"folder\",\"name\":\"Esport\",\"children\":[{\"type\":\"url\",\"name\":\"\",\"url\":\"https://www.gentlemates.com/\"}]}]}," +
                 "\"other\":{\"type\":\"folder\",\"children\":[{\"type\":\"url\",\"name\":\"Réglages\",\"url\":\"chrome://settings\"}]}},\"version\":1}";
        var got = Bookmarks.ParseChromium(bm);
        Check("2 favoris lus (dossiers compris, chrome:// ignoré)", got.Count == 2, string.Join(" | ", got));
        Check("favori sans nom → nom du site", got.Any(x => x.Title == "gentlemates.com"));
        var neu = Bookmarks.NewOnes(new List<(string, string)> { ("Twitch", "https://www.twitch.tv/") }, got.Concat(got));
        Check("doublons et favoris déjà présents ignorés", neu.Count == 1 && neu[0].Url == "https://www.gentlemates.com/");
        Check("fichier abîmé → aucun favori, pas de plantage", Bookmarks.ParseChromium("{pas du json").Count == 0);
    }

    static void SearchTests()
    {
        Section("Suggestions de chaînes");
        var a = ChannelSearch.Candidates("gota");
        Check("« gota » → gota (tel quel) puis gotaga", a.Count >= 2 && a[0] == "gota" && a.Contains("gotaga"), string.Join(",", a));
        var b = ChannelSearch.Candidates("squ");
        Check("« squ » → squeezie proposé", b.Contains("squeezie"), string.Join(",", b));
        Check("« ge » (trop court pour un pseudo) → suggestions par préfixe", ChannelSearch.Candidates("ge").Contains("gentlemates"));
        Check("1 lettre → rien", ChannelSearch.Candidates("g").Count == 0);
        Check("lien twitch.tv/Gotaga → gotaga en premier", ChannelSearch.Candidates("https://twitch.tv/Gotaga")[0] == "gotaga");
        Check("au plus 5 candidats", ChannelSearch.Candidates("a").Count == 0 && ChannelSearch.Candidates("an").Count <= 5);
        Check("tes chaînes sont aussi proposées", ChannelSearch.Candidates("zzmonpote", new[] { "zzmonpote_tv" }).Contains("zzmonpote_tv"));
        var found = ChannelSearch.ParseSearch("{\"data\":{\"searchUsers\":{\"edges\":[" +
            "{\"node\":{\"login\":\"petit\",\"displayName\":\"Petit\",\"profileImageURL\":\"https://x/a.png\",\"followers\":{\"totalCount\":10},\"stream\":null}}," +
            "{\"node\":null}," +
            "{\"node\":{\"login\":\"grand\",\"displayName\":\"\",\"followers\":{\"totalCount\":5000},\"stream\":null}}," +
            "{\"node\":{\"login\":\"enlive\",\"displayName\":\"EnLive\",\"followers\":{\"totalCount\":3},\"stream\":{\"viewersCount\":42,\"game\":{\"displayName\":\"Valorant\"}}}}" +
            "]}}}");
        Check("recherche Twitch : en live d'abord, puis les plus suivis", string.Join(",", found.Select(h => h.Key)) == "enlive,grand,petit", string.Join(",", found.Select(h => h.Key)));
        Check("recherche Twitch : live, spectateurs et jeu lus", found[0].Live && found[0].Viewers == 42 && found[0].Game == "Valorant");
        Check("recherche Twitch : nom vide remplacé par le pseudo", found[1].Name == "grand");
        var bridge = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "nurbridge.js"));
        Check("Nur Live : la recherche passe par le navigateur", bridge.Contains("rpc(\"search\""));
    }

    static async Task Online()
    {
        Section("En ligne : recherche de chaînes");
        var hits = await ChannelSearch.SearchAsync("gotag");
        Check("« gotag » → Gotaga trouvé avec avatar", hits.Any(h => h.Key == "gotaga" && h.Avatar?.StartsWith("https://") == true),
            string.Join(",", hits.Select(h => h.Key)));
        Check("pseudo inexistant écarté", !hits.Any(h => h.Key == "gotag" && h.Avatar == null));
        var g = hits.FirstOrDefault(h => h.Key == "gotaga");
        Check("Gotaga : live (viewers) ou abonnés", g != null && (g.Live ? g.Viewers > 0 : g.Followers > 1000), g == null ? "" : $"live={g.Live} v={g.Viewers} f={g.Followers}");

        Section("En ligne : extensions réelles");
        foreach (var (name, id) in new[] { ("NordPass", "eiaeiblijfjekdanodkjadfinkhbfgcd"), ("TrendTrack", "cncdmciajmaojninbopinpijdodjgfpd") })
        {
            try
            {
                var folder = Path.Combine(Path.GetTempPath(), "lb-real-" + id);
                await Crx.DownloadAsync(id, folder);
                var m = Crx.ReadManifest(folder);
                Check($"{name} téléchargée et lisible ({m.Name})", m.Name != null && !m.Name.StartsWith("__MSG_"), m.Name);
                Check($"{name} : popup = {m.Popup}", m.Popup != null && File.Exists(Path.Combine(folder, m.Popup)));
            }
            catch (Exception e) { Check($"{name} téléchargée", false, e.Message); }
        }

        Section("En ligne : prières");
        try
        {
            var geo = await Prayers.GeocodeAsync("Creutzwald");
            Check("ville trouvée : " + geo?.City, geo != null && Math.Abs(geo.Value.Lat - 49.2) < 0.2, geo?.ToString());
            var day = await Prayers.FetchAsync(DateTime.Today, geo.Value.Lat, geo.Value.Lon, 12, geo.Value.City);
            Check("horaires du jour : " + string.Join(" ", day.Times.Select(t => $"{t.Key} {t.Time:hh\\:mm}")), day.Times.Count == 6);
        }
        catch (Exception e) { Check("prières en ligne", false, e.Message); }
        try
        {
            var ip = await Prayers.LocateByIpAsync();
            Check("localisation par IP : " + ip?.City, ip != null);
        }
        catch (Exception e) { Check("localisation par IP", false, e.Message); }

        Section("En ligne : lives Twitch (DecAPI)");
        try
        {
            var st = await LiveStatus.FetchAsync(Channels.DefaultList());
            Check($"statut de {st.Count} chaînes : " + string.Join(", ", st.Select(kv => kv.Key.Split(':')[1] + (kv.Value.Live == true ? " LIVE" : kv.Value.Live == false ? " off" : " ?"))),
                st.Count == 6 && st.Values.All(v => v.Live != null));
            Check("avatars récupérés", st.Values.Count(v => !string.IsNullOrEmpty(v.Avatar)) >= 5);
        }
        catch (Exception e) { Check("DecAPI", false, e.Message); }

        Section("En ligne : mises à jour GitHub");
        try
        {
            using var http = Net.Client(TimeSpan.FromSeconds(15));
            var json = await http.GetStringAsync("https://api.github.com/repos/Atlantaas/LiteBrowser/releases/latest");
            var r = VersionTools.NewerRelease(json, new Version(0, 0, 1));
            Check("dernière release trouvée : v" + r?.Version, r != null && r.Value.Url.EndsWith(".exe"));
        }
        catch (Exception e) { Check("GitHub", false, e.Message); }
    }

    // ---------- Partage d'activité avec Sanctuary (Features/Suivi.Logique.cs) ----------
    static async Task SuiviTests()
    {
        Section("Partage d'activité avec Sanctuary");
        Check("site : hôte sans www, en minuscules", SanctuaryShare.Site("https://WWW.YouTube.com/watch?v=abc&t=3") == "youtube.com");
        Check("site : sous-domaine gardé", SanctuaryShare.Site("https://music.youtube.com/x") == "music.youtube.com");
        Check("site : pages de LiteBrowser, fichiers, IP, local = vide",
            SanctuaryShare.Site("https://litebrowser.home/settings.html") == "" && SanctuaryShare.Site("file:///C:/x.html") == ""
            && SanctuaryShare.Site("http://192.168.18.1/admin") == "" && SanctuaryShare.Site("http://localhost:3000/") == ""
            && SanctuaryShare.Site("about:blank") == "" && SanctuaryShare.Site(null) == "" && SanctuaryShare.Site("edge://settings") == "");
        Check("sonde : 0 à 3, le reste = rien", SanctuaryShare.ParseProbe("3") == (true, true) && SanctuaryShare.ParseProbe("1") == (true, false)
            && SanctuaryShare.ParseProbe("2") == (false, true) && SanctuaryShare.ParseProbe("null") == (false, false) && SanctuaryShare.ParseProbe("7") == (false, false) && SanctuaryShare.ParseProbe(null) == (false, false));

        Check("Twitch : une chaîne = stream, en direct si ça joue", SanctuaryShare.Classify("https://www.twitch.tv/gotaga", true, false) == ("stream", true));
        Check("Twitch : rediffusion = vidéo, pas en direct", SanctuaryShare.Classify("https://www.twitch.tv/videos/123", true, true) == ("video", false));
        Check("Twitch : accueil sans lecture = page", SanctuaryShare.Classify("https://www.twitch.tv/directory", false, false) == ("page", false));
        Check("YouTube : vidéo", SanctuaryShare.Classify("https://www.youtube.com/watch?v=1", true, false) == ("video", false));
        Check("YouTube : direct = stream", SanctuaryShare.Classify("https://www.youtube.com/watch?v=1", true, true) == ("stream", true));
        Check("YouTube : accueil sans lecture = page", SanctuaryShare.Classify("https://www.youtube.com/", false, false) == ("page", false));
        Check("autre site : page, ou vidéo si une vidéo joue", SanctuaryShare.Classify("https://lemonde.fr/a", false, false) == ("page", false) && SanctuaryShare.Classify("https://www.netflix.com/watch/1", true, false) == ("video", false));

        var yt = SanctuaryShare.Build(new[] { new ShareTab { Url = "https://www.youtube.com/watch?v=SECRET123", Selected = true, VideoPlaying = true, Audio = true } });
        Check("rapport YouTube", yt == "{\"app\":\"litebrowser\",\"site\":\"youtube.com\",\"kind\":\"video\",\"playing\":true,\"live\":false,\"nurLive\":{\"count\":0},\"others\":[]}", yt);
        Check("… jamais l'adresse ni l'identifiant de la vidéo", !yt.Contains("SECRET123") && !yt.Contains("http") && !yt.Contains("watch"));

        var tw = SanctuaryShare.Build(new[] { new ShareTab { Url = "https://www.twitch.tv/nomdechaine", Selected = true, VideoPlaying = true } });
        Check("rapport Twitch : stream en direct, sans le nom de la chaîne", tw.Contains("\"site\":\"twitch.tv\"") && tw.Contains("\"kind\":\"stream\"") && tw.Contains("\"live\":true") && !tw.Contains("nomdechaine"), tw);

        var nl = SanctuaryShare.Build(new[] { new ShareTab { Url = "https://nurlive.home/index.html", Selected = true, NurLive = true, Players = 3, Audio = true } });
        Check("Nur Live : twitch.tv, stream, 3 lives", nl.Contains("\"site\":\"twitch.tv\"") && nl.Contains("\"kind\":\"stream\"") && nl.Contains("\"playing\":true") && nl.Contains("\"nurLive\":{\"count\":3}"), nl);
        var nl0 = SanctuaryShare.Build(new[] { new ShareTab { Url = "https://nurlive.home/index.html", Selected = true, NurLive = true, Players = 0 } });
        Check("Nur Live vide : page sans site", nl0.Contains("\"site\":\"\"") && nl0.Contains("\"kind\":\"page\"") && nl0.Contains("\"playing\":false"), nl0);

        Check("onglet affiché privé : RIEN (null)", SanctuaryShare.Build(new[] {
            new ShareTab { Url = "https://www.youtube.com/watch?v=1", Selected = true, Private = true, VideoPlaying = true },
            new ShareTab { Url = "https://www.twitch.tv/x", Audio = true } }) == null);
        Check("aucun onglet affiché : rien", SanctuaryShare.Build(new ShareTab[0]) == null && SanctuaryShare.Build(null) == null);

        var bg = SanctuaryShare.Build(new[] {
            new ShareTab { Url = "https://docs.google.com/document/d/abc", Selected = true },
            new ShareTab { Url = "https://www.twitch.tv/chaine", Audio = true },
            new ShareTab { Url = "https://www.twitch.tv/autre", Audio = true },
            new ShareTab { Url = "https://www.youtube.com/watch?v=2", Audio = true, Muted = true },
            new ShareTab { Url = "https://secret.example/prive", Audio = true, Private = true },
            new ShareTab { Url = "https://lemonde.fr/", Audio = false },
            new ShareTab { Url = "https://nurlive.home/index.html", NurLive = true, Players = 2, Audio = true } });
        Check("onglets de fond : seulement ceux qui jouent du son, ni privés ni muets, sans doublon",
            bg.Contains("\"site\":\"docs.google.com\",\"kind\":\"page\",\"playing\":false") && bg.EndsWith("\"others\":[{\"site\":\"twitch.tv\",\"kind\":\"stream\"}]}"), bg);
        Check("… le site privé n'apparaît nulle part", !bg.Contains("secret") && !bg.Contains("youtube") && !bg.Contains("lemonde"));

        var t0 = new DateTime(2026, 12, 13, 12, 0, 0);
        Check("Sanctuary fermé : 3 essais, puis un par minute", SanctuaryShare.ShouldTry(2, t0, t0.AddSeconds(15)) && !SanctuaryShare.ShouldTry(3, t0, t0.AddSeconds(45)) && SanctuaryShare.ShouldTry(3, t0, t0.AddSeconds(60)));

        // Envoi réel sur un petit serveur local, puis hub fermé : silencieux dans les deux cas
        string got = null; int port = 0;
        var srv = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        try
        {
            srv.Start(); port = ((System.Net.IPEndPoint)srv.LocalEndpoint).Port;
            var serve = Task.Run(async () =>
            {
                using var c = await srv.AcceptTcpClientAsync();
                using var ns = c.GetStream();
                var buf = new byte[8192]; var sb = new StringBuilder();
                while (true)
                {
                    int n = await ns.ReadAsync(buf, 0, buf.Length);
                    if (n <= 0) break;
                    sb.Append(Encoding.UTF8.GetString(buf, 0, n));
                    var txt = sb.ToString(); int h = txt.IndexOf("\r\n\r\n");
                    if (h < 0) continue;
                    var m = System.Text.RegularExpressions.Regex.Match(txt, @"Content-Length:\s*(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (m.Success && Encoding.UTF8.GetByteCount(txt.Substring(h + 4)) >= int.Parse(m.Groups[1].Value)) break;
                }
                got = sb.ToString();
                var res = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 11\r\nConnection: close\r\n\r\n{\"ok\":true}");
                await ns.WriteAsync(res, 0, res.Length);
            });
            using var http = new System.Net.Http.HttpClient(new System.Net.Http.SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(3) };
            bool ok = await SanctuaryShare.PostAsync(http, "http://127.0.0.1:" + port + "/api/activity/browser", yt);
            await Task.WhenAny(serve, Task.Delay(3000));
            Check("envoi : POST JSON reçu par le serveur local", ok && got != null && got.StartsWith("POST /api/activity/browser") && got.Contains("application/json") && got.EndsWith(yt), got);
            srv.Stop();
            var sw = Stopwatch.StartNew();
            bool off = await SanctuaryShare.PostAsync(http, "http://127.0.0.1:" + port + "/api/activity/browser", yt);
            Check("Sanctuary fermé : pas d'erreur, réponse « non » en moins de 3 s", !off && sw.ElapsedMilliseconds < 3500, sw.ElapsedMilliseconds + " ms");
            Check("rien à envoyer (privé) : aucun appel", !await SanctuaryShare.PostAsync(http, "http://127.0.0.1:" + port + "/", null));
        }
        catch (Exception e) { Check("serveur local de test", false, e.Message); }
        finally { try { srv.Stop(); } catch { } }
        Check("adresse par défaut : ce PC seulement", SanctuaryShare.Endpoint.StartsWith("http://127.0.0.1:3847/"));
    }

    static void SuggestionsAvisTests() // DA K1
    {
        Section("Avis des suggestions de recherche (5.1)");
        Check("installation neuve : coupées, aucun bandeau", SuggestionsAvis.Decide(false, null, null) == (false, "1"));
        Check("mise à jour avec « 1 » écrit par l'ancienne version : coupées, bandeau", SuggestionsAvis.Decide(true, "1", null) == (false, "0"));
        Check("mise à jour sans la clé : coupées, bandeau", SuggestionsAvis.Decide(true, null, null) == (false, "0"));
        Check("coupées avant la 5.1 (choix) : aucun bandeau", SuggestionsAvis.Decide(true, "0", null) == (false, "1"));
        Check("bandeau en attente : il reste, suggestions coupées", SuggestionsAvis.Decide(true, "0", "0") == (false, "0") && SuggestionsAvis.Ask("0"));
        Check("après « Les remettre » : allumées, le bandeau ne revient pas", SuggestionsAvis.Choose(true) == (true, "1") && SuggestionsAvis.Decide(true, "1", "1") == (true, "1") && !SuggestionsAvis.Ask("1"));
        Check("après « Garder coupées » : coupées pour toujours", SuggestionsAvis.Choose(false) == (false, "1") && SuggestionsAvis.Decide(true, "0", "1") == (false, "1"));
        Check("valeur d'avis inconnue : traitée comme absente", SuggestionsAvis.Decide(true, "1", "x") == (false, "0"));
    }
    static void FiabiliteTests() // L1
    {
        Section("Fiabilité (passe Inégalable, L1)");
        var d = new DateTime(2026, 12, 23);
        PrayerDay Day(DateTime date) => new PrayerDay
        {
            Date = date, City = "Ville de test",
            Times = new() { ("Fajr", "Fajr", new TimeSpan(7, 7, 0)), ("Sunrise", "Lever du soleil", new TimeSpan(8, 26, 0)), ("Dhuhr", "Dhuhr", new TimeSpan(13, 0, 0)),
                ("Asr", "Asr", new TimeSpan(14, 21, 0)), ("Maghrib", "Maghrib", new TimeSpan(16, 43, 0)), ("Isha", "Isha", new TimeSpan(19, 0, 0)) },
        };
        // 1 · Next part d'aujourd'hui, même avec un jour d'horaires daté d'hier ou d'il y a 3 jours
        var now = d.AddHours(14).AddMinutes(24);
        foreach (var age in new[] { 0, 1, 3 })
        {
            var n = Prayers.Next(Day(d.AddDays(-age)), now);
            Check($"Next avec un jour vieux de {age} j : Maghrib d'aujourd'hui, jamais une heure passée", n.Name == "Maghrib" && n.At == d.AddHours(16).AddMinutes(43), $"{n.Name} {n.At:dd/MM HH:mm}");
        }
        var late = Prayers.Next(Day(d.AddDays(-1)), d.AddHours(23));
        Check("Next après Isha avec le jour d'hier : Fajr de demain", late.Name == "Fajr" && late.At == d.AddDays(1).AddHours(7).AddMinutes(7), $"{late.At:dd/MM HH:mm}");
        Check("jour d'hier : périmé, « horaires d’hier »", Prayers.Perime(Day(d.AddDays(-1)), now) && Prayers.LibelleAncien(Day(d.AddDays(-1)), now) == "horaires d’hier");
        Check("jour d'il y a 3 jours : « horaires du 20/12 » ; aujourd'hui : pas périmé", Prayers.LibelleAncien(Day(d.AddDays(-3)), now) == "horaires du 20/12" && !Prayers.Perime(Day(d), now));

        // 4 · une seule règle d'arrondi (vers le bas), la même que until() de home.html
        Check("compte : 31 min 30 s → « dans 31 min » / « 31 min »", Compte.Dans(TimeSpan.FromSeconds(31 * 60 + 30)) == "dans 31 min" && Compte.Pastille(TimeSpan.FromSeconds(31 * 60 + 30)) == "31 min");
        Check("compte : 3 min 27 s → 3 (comme « 3:27 » de l'accueil)", Compte.Minutes(TimeSpan.FromSeconds(207)) == 3 && Compte.Dans(TimeSpan.FromSeconds(207)) == "dans 3 min");
        Check("compte : dernière minute → « maintenant » / « < 1 min »", Compte.Dans(TimeSpan.FromSeconds(42)) == "maintenant" && Compte.Pastille(TimeSpan.FromSeconds(42)) == "< 1 min");
        Check("compte : 1 h 05 et 1 h pile, 2 jours", Compte.Dans(TimeSpan.FromMinutes(65.5)) == "dans 1 h 05" && Compte.Dans(TimeSpan.FromMinutes(60)) == "dans 1 h" && Compte.Dans(TimeSpan.FromHours(49)) == "dans 2 jours");
        Check("compte : jamais négatif (heure passée → « maintenant », 0 min)", Compte.Minutes(TimeSpan.FromMinutes(-5)) == 0 && Compte.Dans(TimeSpan.FromMinutes(-5)) == "maintenant");
        Check("compte : prochain changement de minute (3 min 27 s → dans 27 s)", Math.Abs(Compte.ProchainChangement(TimeSpan.FromSeconds(207)).TotalSeconds - 27) < .01);

        // 8 · un seul format pour la Bulle Focus
        Check("bulle : « 1 h 30 », « 1 h 00 », « 29 min », « 1 min »", Bulle.Reste(TimeSpan.FromMinutes(90)) == "1 h 30" && Bulle.Reste(TimeSpan.FromMinutes(59.2)) == "1 h 00"
            && Bulle.Reste(TimeSpan.FromMinutes(28.5)) == "29 min" && Bulle.Reste(TimeSpan.FromSeconds(20)) == "1 min");
        Check("bulle : Left = « encore » + Reste", Bulle.Left(d.AddMinutes(90), d) == "encore 1 h 30" && Bulle.Left(d, d) == "terminée");

        // 2 · horaires gardés sur le disque
        var cle = PrieresCache.Cle(48.8566, 2.3522, 12);
        Check("cache : clé = position à 4 décimales + méthode", cle == "48.8566,2.3522,12", cle);
        var j1 = PrieresCache.Ajouter("", Day(d), "calc", cle, d);
        var j2 = PrieresCache.Ajouter(j1, Day(d.AddDays(1)), "calc", cle, d);
        var lu = PrieresCache.Lire(j2, d.AddDays(1), "calc", cle);
        Check("cache : demain relu tel quel (6 heures, noms, ville)", lu != null && lu.Times.Count == 6 && lu.Times[3] == ("Asr", "Asr", new TimeSpan(14, 21, 0)) && lu.City == "Ville de test" && lu.Date == d.AddDays(1));
        Check("cache : une autre ville ou méthode ne lit rien", PrieresCache.Lire(j2, d, "calc", PrieresCache.Cle(45.76, 4.83, 12)) == null && PrieresCache.Lire(j2, d, "calc", PrieresCache.Cle(48.8566, 2.3522, 3)) == null);
        Check("cache : le hub et le calcul sont séparés", PrieresCache.Lire(j2, d, "hub", "") == null);
        var j3 = PrieresCache.Ajouter(j2, Day(d.AddDays(3)), "calc", cle, d.AddDays(3));
        Check("cache : les jours d'avant hier sont retirés", PrieresCache.Lire(j3, d, "calc", cle) == null && PrieresCache.Lire(j3, d.AddDays(3), "calc", cle) != null);
        var j4 = PrieresCache.Ajouter(j2, Day(d), "calc", cle, d);
        Check("cache : un jour réécrit n'est pas doublé", System.Text.RegularExpressions.Regex.Matches(j4, "2026-12-23").Count == 1, j4);
        Check("cache : fichier illisible ou jour incomplet → rien d'inventé", PrieresCache.Lire("pas du json", d, "calc", cle) == null
            && PrieresCache.Lire("{\"jours\":[{\"date\":\"2026-12-23\",\"sorte\":\"calc\",\"cle\":\"" + cle + "\",\"heures\":{\"Fajr\":\"07:07\",\"Asr\":\"14:21\"}}]}", d, "calc", cle) == null);

        // 10 · hub lent ou muet
        var hubDay = Day(d); hubDay.Source = "Sanctuary (UOIF)";
        Check("hub muet : ses horaires du jour sont gardés", HubPrieres.Garder(hubDay, d.AddHours(15)));
        Check("hub muet : pas ceux d'hier, pas ceux du calcul", !HubPrieres.Garder(Day(d), d.AddHours(15)) && !HubPrieres.Garder(new PrayerDay { Date = d.AddDays(-1), Source = "Sanctuary", Times = hubDay.Times }, d.AddHours(15)));
        Check("repli : « fermé » seulement si la connexion est refusée", HubPrieres.Repli("ferme").StartsWith("Sanctuary fermé") && HubPrieres.Repli("lent").StartsWith("Sanctuary ne répond pas") && !HubPrieres.Repli(null).Contains("fermé"));

        // 5 · pause prière : double clic
        Check("pause : 1er clic « Pause prière » → lance", PausePriereClic.Decider(true, false, 10_000, 0) == true);
        Check("pause : 2e clic à 150 ms → ignoré", PausePriereClic.Decider(false, true, 10_150, 10_000) == null && PausePriereClic.Decider(null, true, 10_150, 10_000) == null);
        Check("pause : « Reprendre le son » 1 s plus tard → reprend", PausePriereClic.Decider(false, true, 11_000, 10_000) == false);
        Check("pause : intention déjà faite (déjà en pause) → rien", PausePriereClic.Decider(true, true, 20_000, 10_000) == null);

        // 3 · Ctrl+W en rafale, onglets fermés gardés
        Check("rafale : Ctrl+W isolé sur le dernier onglet → la fenêtre se ferme comme avant", !FermetureRafale.GarderFenetre(1, false, 50_000, 10_000) && !FermetureRafale.GarderFenetre(1, false, 50_000, 0));
        Check("rafale : 40 ms après le précédent, ou touche répétée → la fenêtre reste", FermetureRafale.GarderFenetre(1, false, 50_040, 50_000) && FermetureRafale.GarderFenetre(1, true, 90_000, 0));
        Check("rafale : plusieurs onglets → on ferme normalement", !FermetureRafale.GarderFenetre(3, true, 50_040, 50_000));
        var sess = Session.Serialize(new[] { new SessionTab("https://example.org/", "Org", false) }, 0, new[] { "https://example.com/?a=1", "https://litebrowser.home/index.html#x", "javascript:alert(1)", "https://example.com/?a=2" });
        var (ouverts, _) = Session.Parse(sess);
        Check("session : les onglets fermés sont gardés (pages web seulement), les ouverts inchangés", Session.ParseClosed(sess).Contains("https://example.com/?a=1")
            && Session.ParseClosed(sess).Contains("https://example.com/?a=2") && !Session.ParseClosed(sess).Any(u => u.StartsWith("javascript")) && ouverts.Count == 1 && ouverts[0].Url == "https://example.org/", sess);
        Check("session : une ancienne version ignore les lignes « closed= »", !Session.Parse("selected=0\nclosed=https://example.com/\n").Tabs.Any());
        var beaucoup = Session.Serialize(Array.Empty<SessionTab>(), 0, Enumerable.Range(0, 40).Select(i => "https://example.com/?n=" + i));
        Check("session : au plus 25 onglets fermés, les plus récents", Session.ParseClosed(beaucoup).Count == Session.MaxFermes && Session.ParseClosed(beaucoup)[^1].EndsWith("n=39"));
    }
    // ---------- L5 · après ʿIshāʾ, le vrai Fajr de demain (Core.cs Prayers.Suivante, PrieresCache.Demain) ----------
    static void LendemainTests()
    {
        Section("Fajr de demain après ʿIshāʾ (L5)");
        PrayerDay J(DateTime date, int fajrMin) => new PrayerDay
        {
            Date = date, City = "Ville de test",
            Times = new() { ("Fajr", "Fajr", new TimeSpan(6, fajrMin, 0)), ("Sunrise", "Lever du soleil", new TimeSpan(8, 30, 0)), ("Dhuhr", "Dhuhr", new TimeSpan(12, 52, 0)),
                ("Asr", "Asr", new TimeSpan(14, 41, 0)), ("Maghrib", "Maghrib", new TimeSpan(16, 59, 0)), ("Isha", "Isha", new TimeSpan(18, 35, 0)) },
        };
        var d = new DateTime(2026, 12, 23);
        var cle = PrieresCache.Cle(48.8566, 2.3522, 12);
        var cache = PrieresCache.Ajouter(PrieresCache.Ajouter("", J(d, 58), "calc", cle, d), J(d.AddDays(1), 59), "calc", cle, d);
        // 1 · après ʿIshāʾ, lendemain connu (cache) : l'heure exacte du lendemain
        var jour = PrieresCache.Lire(cache, d, "calc", cle); jour.Lendemain = PrieresCache.Demain(cache, d.AddHours(21), "calc", cle);
        var s21 = Prayers.Suivante(jour, d.AddHours(21));
        Check("21 h, lendemain gardé : Fajr de demain à 06:59 (pas 06:58 d'aujourd'hui)", s21.Name == "Fajr" && s21.At == d.AddDays(1).Add(new TimeSpan(6, 59, 0)) && s21.Demain && !s21.Estimee, $"{s21.Name} {s21.At:dd/MM HH:mm} estimée={s21.Estimee}");
        var n21 = Prayers.Next(jour, d.AddHours(21));
        Check("… Next (tête, menu, recueil) donne la même heure", n21.At == s21.At, $"{n21.At:dd/MM HH:mm}");
        // 2 · minuit : 23 h 59 puis 0 h 01, même prochaine prière à la même heure
        var a = Prayers.Suivante(jour, d.Add(new TimeSpan(23, 59, 0)));
        var apres = d.AddDays(1).AddMinutes(1);
        var jourApres = Prayers.DuMoment(jour, apres);
        var b = Prayers.Suivante(jourApres, apres);
        Check("23 h 59 puis 0 h 01 : même prière, même heure (Fajr 06:59)", a.Name == "Fajr" && b.Name == "Fajr" && a.At == b.At && b.At == d.AddDays(1).Add(new TimeSpan(6, 59, 0)) && !b.Estimee,
            $"23:59 → {a.Name} {a.At:dd/MM HH:mm} · 00:01 → {b.Name} {b.At:dd/MM HH:mm}");
        Check("0 h 01 : le lendemain gardé devient le jour (pas « horaires d’hier »)", jourApres.Date == apres.Date && !Prayers.Perime(jourApres, apres), $"{jourApres.Date:dd/MM}");
        Check("0 h 01 sans lendemain gardé : le jour d'hier reste (dit « horaires d’hier », rien d'inventé)", Prayers.DuMoment(J(d, 58), apres).Date == d && Prayers.Perime(Prayers.DuMoment(J(d, 58), apres), apres));
        // 3 · 31 décembre → 1er janvier : le cache est lu avec la date du 01/01 de l'année suivante
        var sy = new DateTime(2026, 12, 31);
        var cacheAn = PrieresCache.Ajouter(PrieresCache.Ajouter("", J(sy, 58), "calc", cle, sy), J(new DateTime(2027, 1, 1), 59), "calc", cle, sy);
        var dem = PrieresCache.Demain(cacheAn, sy.AddHours(21), "calc", cle);
        Check("31/12 : le cache du lendemain est celui du 01/01/2027", dem != null && dem.Date == new DateTime(2027, 1, 1), $"{dem?.Date:dd/MM/yyyy}");
        var j31 = PrieresCache.Lire(cacheAn, sy, "calc", cle); j31.Lendemain = dem;
        var s31 = Prayers.Suivante(j31, sy.AddHours(21));
        Check("31/12 à 21 h : Fajr du 01/01/2027 à 06:59", s31.At == new DateTime(2027, 1, 1, 6, 59, 0) && !s31.Estimee, $"{s31.At:dd/MM/yyyy HH:mm}");
        Check("31/12 : un lendemain daté d'un autre jour n'est jamais pris", Prayers.Suivante(new PrayerDay { Date = sy, Times = J(sy, 58).Times, Lendemain = J(new DateTime(2026, 1, 1), 59) }, sy.AddHours(21)).Estimee);
        // 4 · lendemain inconnu : heure d'aujourd'hui, dite comme telle
        var seul = J(d, 58);
        var e = Prayers.Suivante(seul, d.AddHours(21));
        Check("lendemain inconnu : Estimee, heure d'aujourd'hui reportée", e.Estimee && e.At == d.AddDays(1).Add(new TimeSpan(6, 58, 0)), $"{e.At:dd/MM HH:mm}");
        Check("… le libellé dit « heure d’aujourd’hui »", Prayers.LibelleEstime(e.Name, e.At) == "Fajr ~ 06:58 (heure d’aujourd’hui)", Prayers.LibelleEstime(e.Name, e.At));
        Check("… forme courte de la pastille « Fajr ~06:58 »", Prayers.PastilleEstimee(e.Name, e.At) == "Fajr ~06:58", Prayers.PastilleEstimee(e.Name, e.At));
        Check("avant ʿIshāʾ : rien n'est estimé", !Prayers.Suivante(seul, d.AddHours(15)).Estimee && !Prayers.Suivante(seul, d.AddHours(3)).Demain);
        // 5 · hub : « at » lu après ʿIshāʾ = Fajr de demain de Sanctuary
        var hubJson = "{\"ok\":true,\"date\":\"2026-12-23\",\"key\":\"Fajr\",\"name\":\"Fajr\",\"at\":\"06:59\",\"times\":{\"Fajr\":\"06:58\",\"Sunrise\":\"08:30\",\"Dhuhr\":\"12:52\",\"Asr\":\"14:41\",\"Maghrib\":\"16:59\",\"Isha\":\"18:35\"}}";
        var hubSoir = Prayers.ParseSanctuary(hubJson, d, d.AddHours(21));
        var sh = Prayers.Suivante(hubSoir, d.AddHours(22));
        Check("hub lu après ʿIshāʾ : son Fajr de demain (06:59) est pris", sh.At == d.AddDays(1).Add(new TimeSpan(6, 59, 0)) && !sh.Estimee, $"{sh.At:dd/MM HH:mm}");
        var hubMatin = Prayers.ParseSanctuary(hubJson.Replace("06:59", "06:58"), d, d.AddHours(3));
        Check("hub lu avant Fajr : son « at » n'est pas pris pour demain", hubMatin.FajrLendemain == null && Prayers.Suivante(hubMatin, d.AddHours(21)).Estimee);
        Check("calendrier gardé : pris pour demain seulement s'il donne aujourd'hui les heures du hub", Prayers.MemesHeures(J(d, 58), J(d, 58)) && !Prayers.MemesHeures(J(d, 58), J(d, 57)));
    }

    // ---------- L2 · le ressort de la barre d'onglets (Features/Ressort.Logique.cs) ----------
    static void RessortTests()
    {
        // une trajectoire simulée à cadence fixe : valeurs affichées, position à t, temps d'arrêt
        (float Fin, float Max, float Min, float At96, int ArretMs) Suivre(ReglageRessort reg, float de, float a, float v0, float pas, int dureeMs = 1500)
        {
            var r = new Ressort(reg, de); r.Viser(a); if (v0 != 0) r.Lancer(v0);
            float max = r.Valeur, min = r.Valeur, at96 = float.NaN; int arret = -1;
            for (float t = 0; t < dureeMs; )
            {
                bool bouge = r.Avancer(pas); t += pas;
                max = Math.Max(max, r.Valeur); min = Math.Min(min, r.Valeur);
                if (float.IsNaN(at96) && t >= 96 - .001f) at96 = r.Position;
                if (!bouge && arret < 0) arret = (int)t;
            }
            return (r.Valeur, max, min, at96, arret);
        }
        var c8 = Suivre(Ressort.Vif, 0, 200, 0, 8); var c16 = Suivre(Ressort.Vif, 0, 200, 0, 16); var c33 = Suivre(Ressort.Vif, 0, 200, 0, 33);
        var c32 = Suivre(Ressort.Vif, 0, 200, 0, 32);
        Check("ressort : même position finale en 8, 16 ou 33 ms par image", c8.Fin == 200 && c16.Fin == 200 && c33.Fin == 200, $"{c8.Fin} {c16.Fin} {c33.Fin}");
        Check("ressort : même position au même instant (96 ms) en 8, 16 ou 32 ms par image", Math.Abs(c8.At96 - c16.At96) < .01f && Math.Abs(c16.At96 - c32.At96) < .01f, $"{c8.At96:0.000} {c16.At96:0.000} {c32.At96:0.000}");
        Check("ressort vif : 200 px posés en 220 à 320 ms, quelle que soit la cadence", c8.ArretMs is >= 200 and <= 320 && Math.Abs(c8.ArretMs - c16.ArretMs) <= 16, $"{c8.ArretMs} / {c16.ArretMs} / {c33.ArretMs} ms");
        Check("ressort vif : aucun dépassement (départ arrêté)", c8.Max <= 200 && c16.Max <= 200 && c33.Max <= 200 && c8.Min >= 0, $"max {c8.Max}");
        var lance = Suivre(Ressort.Vif, 0, 120, 6000, 16);
        var lanceBas = Suivre(Ressort.Vif, 300, 120, -6000, 16);
        Check("ressort vif : aucun dépassement même lancé fort vers la cible", lance.Max <= 120 && lanceBas.Min >= 120 && lance.Fin == 120, $"max {lance.Max:0.00}, min {lanceBas.Min:0.00}");
        var pose = Suivre(Ressort.Pose, 0, 100, 2500, 16);
        var poseFort = Suivre(Ressort.Pose, 0, 40, 9000, 8);
        var poseRetour = Suivre(Ressort.Pose, 160, 0, -4000, 16);
        Check("ressort posé : léger rebond visible, dépassement ≤ 3 px avec une vitesse de départ", pose.Max > 100.2f && pose.Max <= 103 && poseFort.Max <= 43 && poseRetour.Min >= -3, $"{pose.Max - 100:0.00} px, fort {poseFort.Max - 40:0.00} px, retour {-poseRetour.Min:0.00} px");
        Check("ressort posé : se pose exactement sur sa cible", pose.Fin == 100 && poseFort.Fin == 40 && poseRetour.Fin == 0);
        var a1 = new Ressort(Ressort.Vif, 0); a1.Viser(200); a1.Avancer(100);
        var a2 = new Ressort(Ressort.Vif, 0); a2.Viser(200); a2.Avancer(32);
        Check("ressort : une image perdue (100 ms) n'avance que de 32 ms (pas de saut)", a1.Position == a2.Position, $"{a1.Position} / {a2.Position}");
        var rv = new Ressort(Ressort.Vif, 0); rv.Viser(200); rv.Avancer(16); rv.Avancer(16); float avant = rv.Valeur, vAvant = rv.Vitesse; rv.Viser(50);
        Check("ressort : nouvelle cible en route → repart de la position et de la vitesse actuelles", rv.Valeur == avant && rv.Vitesse == vAvant && !rv.AuRepos);
        var arret = new Ressort(Ressort.Vif, 0); arret.Viser(.4f);
        var arret2 = new Ressort(Ressort.Vif, 0); arret2.Viser(.6f);
        Check("ressort : arrêt sous 0,5 px et 5 px/s", arret.AuRepos && arret.Position == .4f && !arret2.AuRepos && !arret.Avancer(16));
        var frac = new Ressort(Ressort.Vif, 0, unite: 200); frac.Viser(1); int pasF = 0; while (frac.Avancer(16) && pasF < 200) pasF++;
        Check("ressort d'une fraction (0 → 1 d'une largeur de 200 px) : seuils comptés en pixels", frac.AuRepos && frac.Position == 1 && pasF * 16 is >= 200 and <= 320, $"{pasF * 16} ms");
        var repos = new Ressort(Ressort.Vif, 50);
        Check("ressort au repos : rien ne bouge, Avancer rend faux", repos.AuRepos && !repos.Avancer(16) && repos.Valeur == 50);
    }
    // ---------- L3 · M2, fin de la Bulle Focus (Features/FocusFin.Logique.cs) ----------
    static void FocusFinTests()
    {
        Section("Fin de Bulle Focus (M2)");
        Check("durée tenue : 25 min", FocusFin.Texte(TimeSpan.FromMinutes(25)) == "25 min tenues");
        Check("durée tenue : arrondie à la minute (24 min 40 s → 25 min)", FocusFin.Texte(TimeSpan.FromSeconds(24 * 60 + 40)) == "25 min tenues");
        Check("durée tenue : singulier (1 min, 1 h)", FocusFin.Texte(TimeSpan.FromMinutes(1)) == "1 min tenue" && FocusFin.Texte(TimeSpan.FromMinutes(60)) == "1 h tenue");
        Check("durée tenue : heures et minutes (1 h 30, 2 h)", FocusFin.Texte(TimeSpan.FromMinutes(90)) == "1 h 30 tenues" && FocusFin.Texte(TimeSpan.FromMinutes(120)) == "2 h tenues", FocusFin.Texte(TimeSpan.FromMinutes(90)));
        Check("moins d'une minute : pas de « 0 min »", FocusFin.Texte(TimeSpan.FromSeconds(20)) == "Bulle tenue" && FocusFin.Texte(TimeSpan.FromSeconds(-5)) == "Bulle tenue");
        var a0 = FocusFin.A(0); var a250 = FocusFin.A(250); var a500 = FocusFin.A(500); var a700 = FocusFin.A(700); var a900 = FocusFin.A(900);
        Check("t = 0 : vide, rien d'écrit", a0.Pour == 0 && a0.Ecrit == 0);
        Check("remplissage d'abord (250 ms : plus de la moitié, texte pas encore écrit)", a250.Pour > .5f && a250.Pour < 1 && a250.Ecrit == 0, $"{a250.Pour:0.00} {a250.Ecrit:0.00}");
        Check("à 500 ms : pleine, puis le texte s'écrit (700 ms : en cours)", a500.Pour == 1 && a500.Ecrit == 0 && a700.Ecrit > 0 && a700.Ecrit < 1, $"{a700.Ecrit:0.00}");
        Check("à 900 ms : tout est écrit ; la proposition arrive à 1,2 s (total du moment)", a900.Pour == 1 && a900.Ecrit == 1 && FocusFin.Proposer == 1200);
        bool monte = true; float pp = 0, pe = 0; string ou = "";
        for (int ms = 0; ms <= 1200; ms += 4) { var x = FocusFin.A(ms); if (x.Pour < pp - 1e-5f || x.Ecrit < pe - 1e-5f) { monte = false; ou += $" {ms}ms:{pp}->{x.Pour}/{pe}->{x.Ecrit}"; } pp = x.Pour; pe = x.Ecrit; }
        Check("remplissage et écriture ne reculent jamais (image par image)", monte, ou);
    }
    // ---------- Zaki B1 : la baie de nuit (Features/Baie.Logique.cs) ----------
    static void BaieTests()
    {
        Section("Baie de nuit : branchements");
        Check("sensible : page de connexion (chemin)", Baie.Sensible("https://www.amazon.fr/ap/signin?x=1") && Baie.Sensible("https://site.fr/login") && Baie.Sensible("https://site.fr/mot-de-passe/oublie"));
        Check("sensible : paiement et banques", Baie.Sensible("https://www.paypal.com/fr/home") && Baie.Sensible("https://pay.google.com/") && Baie.Sensible("https://boutique.fr/checkout/etape-2") && Baie.Sensible("https://clients.boursorama.com/"));
        Check("sensible : comptes (accounts.google.com, login.microsoftonline.com)", Baie.Sensible("https://accounts.google.com/v3/signin") && Baie.Sensible("https://login.microsoftonline.com/"));
        Check("pas sensible : sites ordinaires (YouTube, Gmail, Wikipédia, page « display »)", !Baie.Sensible("https://www.youtube.com/watch?v=abc") && !Baie.Sensible("https://mail.google.com/mail/u/0/") && !Baie.Sensible("https://fr.wikipedia.org/wiki/Paris") && !Baie.Sensible("https://site.fr/display/payant"));
        Check("adresse publique : sans paramètres ni ancre", Baie.UrlPublique("https://example.org/page?jeton=secret#a") == "https://example.org/page" && Baie.UrlPublique("about:blank") == null && Baie.UrlPublique("chrome-extension://abc/popup.html") == null);
        Check("montrable : jamais privé, interne ou sensible", Baie.Montrable("https://example.com/", false, false) && !Baie.Montrable("https://example.com/", true, false) && !Baie.Montrable("https://litebrowser.home/settings.html", false, true) && !Baie.Montrable("https://example.com/login", false, false));
        Check("hôte affiché sans www", Baie.Hote("https://www.YouTube.com/x") == "youtube.com" && Baie.Hote("data:text/html,x") == "");
        var urls = new List<string> { "https://www.youtube.com/watch?v=1", null, "https://youtube.com/feed/subscriptions/", "https://twitch.tv/m8" };
        Check("favori → onglet : même page d'abord (www, barre finale)", Baie.OngletPourFavori("https://www.youtube.com/feed/subscriptions", urls) == 2);
        Check("favori → onglet : jamais une autre page du même site (le clic ouvre l'adresse du favori)", Baie.OngletPourFavori("https://www.youtube.com/", urls) == -1 && Baie.OngletPourFavori("https://www.twitch.tv/", urls) == -1);
        Check("repère « ouvert » : favori racine = n'importe quelle page du site ; favori précis = sa page seulement",
            Baie.OngletRepere("https://www.youtube.com/", urls) == 0 && Baie.OngletRepere("https://www.twitch.tv/", urls) == 3
            && Baie.OngletRepere("https://youtube.com/playlist?list=x", urls) == -1 && Baie.OngletRepere("https://www.youtube.com/feed/subscriptions", urls) == 2);
        var meme = new List<string> { "http://127.0.0.1:8123/site4", "http://127.0.0.1:8123/site6" };
        Check("plusieurs favoris du même site : /site7 n'ouvre ni /site4 ni /site6, /site6 bascule sur le sien, la racine voit le site ouvert",
            Baie.OngletPourFavori("http://127.0.0.1:8123/site7", meme) == -1 && Baie.OngletRepere("http://127.0.0.1:8123/site7", meme) == -1
            && Baie.OngletPourFavori("http://127.0.0.1:8123/site6/", meme) == 1 && Baie.OngletRepere("http://127.0.0.1:8123/", meme) == 0 && Baie.OngletPourFavori("http://127.0.0.1:8123/", meme) == -1);
        Check("racine d'un site : chemin vide ou « / », sans paramètres", Baie.EstRacine("https://youtube.com") && Baie.EstRacine("https://youtube.com/") && !Baie.EstRacine("https://youtube.com/?q=1") && !Baie.EstRacine("https://youtube.com/feed") && !Baie.EstRacine("file:///c:/x"));
        Check("favori → onglet : rien d'ouvert = -1 (adresses nulles sautées)", Baie.OngletPourFavori("https://github.com/", urls) == -1 && Baie.OngletPourFavori(null, urls) == -1);
        var l = Enumerable.Range(0, 8).ToList();
        Check("déplacer 0 → 5", Baie.Deplacer(l, 0, 5) && string.Join("", l) == "12345067");
        Check("déplacer 7 → 0 puis place invalide refusée", Baie.Deplacer(l, 7, 0) && string.Join("", l) == "71234506" && !Baie.Deplacer(l, 0, 8) && !Baie.Deplacer(l, -1, 2) && string.Join("", l) == "71234506");
        Check("adresse de favori : https ajouté", Baie.AdresseFavori("exemple.fr/page") == "https://exemple.fr/page" && Baie.AdresseFavori(" https://www.youtube.com ") == "https://www.youtube.com/");
        Check("adresse de favori : refusée si ce n'est pas une adresse", Baie.AdresseFavori("youtube") == null && Baie.AdresseFavori("pas une adresse") == null && Baie.AdresseFavori("javascript:alert(1)") == null && Baie.AdresseFavori("") == null);
        Check("nom par défaut : le site", Baie.NomParDefaut("https://www.youtube.com/feed") == "Youtube.com");
        Check("délai : 250 ms de calme", Baie.Delai(0, 0) == 250 && Baie.Delai(0, 600) == 250);
        Check("délai : jamais plus d'1 s après le 1er changement", Baie.Delai(0, 900) == 100 && Baie.Delai(0, 1200) == 1);
        int envois = 0; long premier = -1, echeance = -1;
        for (long t = 0; t <= 4000; t += 10)
        {
            if (t < 600 && t % 30 == 0) { if (echeance < 0) premier = t; echeance = t + Baie.Delai(premier, t); } // 20 onglets en 600 ms
            if (echeance >= 0 && t >= echeance) { envois++; echeance = -1; }
        }
        Check("rafale de 20 changements en 600 ms : 1 ou 2 envois", envois is >= 1 and <= 2, envois + " envoi(s)");

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "LiteBrowser.csproj"))) dir = dir.Parent;
        if (dir == null) { Check("dossier du projet trouvé", false); return; }
        var home = File.ReadAllText(Path.Combine(dir.FullName, "home.html"));
        var js = Baie.CommunJs(home); var css = Baie.CommunCss(home);
        Check("code repris de home.html : trouvé", js != null && css != null);
        if (js == null || css == null) return;
        foreach (var f in new[] { "function prayerInfo", "function renderNow", "function cdLoop", "function renderFocus", "function renderDtask", "function renderNuit", "function renderOmni", "function setHtml", "function renderStats", "window.BAIE_COMMUN = true" })
            Check("code repris : " + f, js.Contains(f));
        Check("code repris : matchs Gentle Mates et lives gardés ; ni tuiles, ni démarrage de l'accueil classique", js.Contains("function renderMatches") && js.Contains("function renderLives") && !js.Contains("function renderTiles") && !js.Contains("post({ type: 'ready' })") && !js.Contains("duckduckgo"));
        Check("styles repris : polices et carte « Maintenant »", css.Contains("fonts/Figtree") && css.Contains(".now{") && !css.Contains("<style"));
        Check("marque manquante : null (la baie le dit au lieu de casser)", Baie.CommunJs(home.Replace(Baie.MarqueRaccourcis, "")) == null && Baie.CommunJs(null) == null);
        // L'accueil classique et la baie, fonction par fonction : chaque élément de home.html existe dans baie.html (sauf les tuiles,
        // remplacées par les lieux et la liste des favoris), et chaque carte est rangée dans le tiroir de la baie.
        var baieHtml = File.ReadAllText(Path.Combine(dir.FullName, "baie.html"));
        var idsHome = System.Text.RegularExpressions.Regex.Matches(home.Split("<script>")[0], "id=\"([A-Za-z0-9]+)\"").Select(m => m.Groups[1].Value).Distinct().ToList();
        var remplaces = new HashSet<string> { "tiles" };
        var manquent = idsHome.Where(id => !remplaces.Contains(id) && !baieHtml.Contains($"id=\"{id}\"")).ToList();
        Check($"baie = accueil classique : les {idsHome.Count} éléments de home.html sont tous là (matchs, lives, Bulle Focus, couvre-feu, minuteur, prières…)", manquent.Count == 0 && idsHome.Count > 30, string.Join(", ", manquent));
        var tiroirIds = System.Text.RegularExpressions.Regex.Match(baieHtml, @"ids = \[([^\]]+)\];").Groups[1].Value;
        Check("tiroir de la baie : Maintenant, tâche, Bulle Focus, couvre-feu et minuteur, onglets, prières, matchs, lives",
            new[] { "now", "dtask", "focus", "nuit", "tabCard", "priCard", "mCard", "lives" }.All(id => tiroirIds.Contains($"'{id}'")), tiroirIds);
        Check("baie : avatars des lives jamais chargés au repos (data-src, chargés tiroir ouvert ou en liste)", js.Contains("<img data-src=\"${esc(c.avatar)}\"") && !js.Contains("<img src=\"${esc(c.avatar)}\""));
        foreach (var f in new[] { "renderMatches", "renderLives", "renderPrayers", "renderFocus", "renderNuit", "renderNow" })
            Check("baie : appelle " + f + " (rien n'est caché par une fonction vide)", baieHtml.Contains(f + "()") && !baieHtml.Contains("window." + f + " = () => {}"));
        try
        {
            var tmp = Path.Combine(Path.GetTempPath(), "baie-commun-test.js");
            File.WriteAllText(tmp, js);
            var psi = new System.Diagnostics.ProcessStartInfo("node", "--check \"" + tmp + "\"") { RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            using var p = System.Diagnostics.Process.Start(psi);
            var err = p.StandardError.ReadToEnd(); p.WaitForExit(20000);
            Check("code repris : JavaScript valide (node --check)", p.ExitCode == 0, err.Split('\n').FirstOrDefault());
            File.Delete(tmp);
        }
        catch (Exception ex) { Console.WriteLine("  (node absent, vérification de syntaxe sautée : " + ex.Message + ")"); }
        var baie = File.ReadAllText(Path.Combine(dir.FullName, "baie.html"));
        int upper = System.Text.RegularExpressions.Regex.Matches(baie, @"text-transform\s*:\s*uppercase").Count, spacing = System.Text.RegularExpressions.Regex.Matches(baie, @"letter-spacing\s*:\s*\.?[1-9]").Count;
        Check($"baie.html : aucune capitale espacée (uppercase {upper}, letter-spacing positif {spacing}), pas de cyan", upper == 0 && spacing == 0 && !System.Text.RegularExpressions.Regex.IsMatch(baie, @"#0ff\b|#00ffff|\bcyan\b|#22d3ee|#06b6d4", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
        Check("baie.html : styles et scripts repris, aucune icône externe", baie.Contains("href=\"baie-commun.css\"") && baie.Contains("src=\"baie-commun.js\"") && !baie.Contains("duckduckgo") && !baie.Contains("google.com/s2"));
    }
    // ---------- La baie de nuit : décor (Features/Baie.Decor.Logique.cs ; les mêmes calculs dans baie.html, comparés hors écran) ----------
    static void BaieDecorTests()
    {
        Section("Baie de nuit : décor");
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "LiteBrowser.csproj"))) dir = dir.Parent;
        if (dir == null) { Check("dossier du projet trouvé", false); return; }
        var lieuxJson = File.ReadAllText(Path.Combine(dir.FullName, "baie", "lieux.json"));
        using var doc = System.Text.Json.JsonDocument.Parse(lieuxJson);
        var root = doc.RootElement;
        double[] A(System.Text.Json.JsonElement e) => e.EnumerateArray().Select(x => x.GetDouble()).ToArray();
        var cam = root.GetProperty("cam").EnumerateArray().Select(A).ToArray();
        int W = root.GetProperty("largeur").GetInt32(), H = root.GetProperty("hauteur").GetInt32();
        double pire = 0;
        foreach (var l in root.GetProperty("lieux").EnumerateArray())
        {
            var p = BaieDecor.Projeter(cam, root.GetProperty("lens").GetDouble(), root.GetProperty("capteur").GetDouble(), W, H, A(l.GetProperty("monde")));
            var px = A(l.GetProperty("lumiere_px"));
            pire = Math.Max(pire, p == null ? 1e9 : Math.Max(Math.Abs(p[0] - px[0]), Math.Abs(p[1] - px[1])));
        }
        Check("projection de la caméra : les 12 lieux retombent sur leur lumière (± 3 px sur 2560)", pire <= 3, $"écart maxi {pire:0.0} px");

        var d = BaieDecor.Lire(lieuxJson, _ => false);
        var codJ = root.GetProperty("codage");
        Check("lieux.json lu : 12 lieux, taille 2560×1600, codage K et MAX repris du fichier (v5 : K 1024)", d != null && d.Lieux.Count == 12 && d.W == 2560 && d.H == 1600 && d.K == codJ.GetProperty("K").GetDouble() && d.Max == codJ.GetProperty("MAX").GetDouble(), $"K {d?.K} MAX {d?.Max}");
        bool grisJ = codJ.TryGetProperty("niveaux_gris", out var ngJ) && ngJ.ValueKind == System.Text.Json.JsonValueKind.True;
        Check("v5 (niveaux de gris) : chaque lieu a sa teinte, le village aussi", !grisJ || (d.Lieux.All(l => l.Teinte is { Length: 3 }) && d.VillageTeinte is { Length: 3 }), grisJ ? string.Join(",", d.Lieux[0].Teinte ?? Array.Empty<double>()) : "fichier sans niveaux de gris");
        if (d == null) return;
        Check("lieux : position en uv = lumiere_px / taille", Math.Abs(d.Lieux[0].U - 1415.5 / 2560) < 1e-6 && Math.Abs(d.Lieux[7].V - 1402.0 / 1600) < 1e-6);
        Check("lieux : chaque boîte de lumière contient sa lumière et reste dans l'image",
            d.Lieux.All(l => l.Boite[0] <= l.U && l.U <= l.Boite[0] + l.Boite[2] && l.Boite[1] <= l.V && l.V <= l.Boite[1] + l.Boite[3] && l.Boite[0] >= 0 && l.Boite[1] >= 0 && l.Boite[0] + l.Boite[2] <= 1.0000001 && l.Boite[1] + l.Boite[3] <= 1.0000001));
        Check("lieux : boîte ± 3,5 rayons (le phare : 397 px de côté)", Math.Abs(d.Lieux[0].Boite[2] * 2560 - 2 * 3.5 * 113.3) < 1);
        var gains = root.GetProperty("lieux").EnumerateArray().Select(l => l.GetProperty("gain_conseille").GetDouble()).ToList();
        Check("lieux : gain conseillé de lieux.json, tel quel (v7 : plus de bonus de reflet)", d.Lieux.Select((l, i) => Math.Abs(l.Gain - Math.Clamp(gains[i], .05, 8)) < 1e-9).All(x => x) && gains.All(g => g > 0), string.Join(" ", gains));
        Check("recherche : projetée sur l'eau, au milieu de la baie", d.RechU > .35 && d.RechU < .65 && d.RechV > .35 && d.RechV < .6 && d.RechL > .1 && d.RechL < .4, $"u {d.RechU:0.000} v {d.RechV:0.000} l {d.RechL:0.000}");
        Check("sans gros plan : aucun proposé", d.Lieux.All(l => l.GrosBase == null && l.GrosLum == null));
        var dg = BaieDecor.Lire(lieuxJson, f => f is "gros/base_g3.webp" or "gros/l3_g3.webp" or "gros/g5.webp" or "village.webp");
        Check("gros plans : pris seulement s'ils existent (base + lumière, ou une seule image)", dg.Lieux[3].GrosBase == "gros/base_g3.webp" && dg.Lieux[3].GrosLum == "gros/l3_g3.webp" && dg.Lieux[5].GrosBase == "gros/g5.webp" && dg.Lieux[5].GrosLum == null && dg.Lieux[0].GrosBase == null && dg.Village && !dg.Prof);
        var j = BaieDecor.Json(dg, "abc");
        Check("decor.json : version, taille, lieux, recherche, gros plans", j.Contains("\"version\":\"abc\"") && j.Contains("\"W\":2560") && j.Contains("\"recherche\":{\"u\":") && j.Contains("\"gros\":{\"base\":\"gros/base_g3.webp\"") && j.Contains("\"gros\":null"));
        Check("lieux.json illisible, vide ou sans lieux : pas de décor (la page prend la liste)", BaieDecor.Lire(null, null) == null && BaieDecor.Lire("{", null) == null && BaieDecor.Lire("{\"largeur\":10,\"hauteur\":10,\"lieux\":[]}", null) == null && BaieDecor.Lire("[1]", null) == null);
        var mini = BaieDecor.Lire("{\"largeur\":1000,\"hauteur\":500,\"lieux\":[{\"lumiere_uv\":[0.5,0.5],\"boite_px\":[400,200,700,300]}],\"recherche\":{\"uv\":[0.3,0.6],\"larg_rel\":0.25}}", null);
        Check("nouvelle version (v3) : boîte et recherche données telles quelles, valeurs par défaut sinon", mini != null && mini.Lieux.Count == 1 && Math.Abs(mini.Lieux[0].Boite[2] - .3) < 1e-9 && mini.Lieux[0].Gain == 1 && mini.RechU == .3 && mini.RechL == .25 && mini.K == 64);
        Check("v2/v3 (lumières en couleur) : teinte ignorée même si présente, pas de teinte de village", mini.Lieux[0].Teinte == null && mini.VillageTeinte == null
            && BaieDecor.Lire("{\"largeur\":100,\"hauteur\":100,\"codage\":{\"K\":64,\"MAX\":8},\"village_teinte\":[1,1,1],\"lieux\":[{\"lumiere_uv\":[0.5,0.5],\"teinte\":[1,0,0]}]}", null).Lieux[0].Teinte == null);
        var v5 = BaieDecor.Lire("{\"largeur\":100,\"hauteur\":100,\"codage\":{\"K\":1024,\"MAX\":8,\"niveaux_gris\":true},\"village_teinte\":[0.9,0.7,0.5],\"lieux\":[{\"lumiere_uv\":[0.5,0.5],\"teinte\":[1,0.5,0.2]},{\"lumiere_uv\":[0.2,0.2]}]}", f => f == "village.webp");
        var j5 = BaieDecor.Json(v5, "x");
        Check("v5 : K 1024, teinte par lieu (chaude par défaut), teinte du village, écrites dans decor.json (t, vt)", v5.K == 1024 && v5.Lieux[0].Teinte.SequenceEqual(new[] { 1, .5, .2 }) && v5.Lieux[1].Teinte.SequenceEqual(new[] { 1, .6, .3 })
            && v5.VillageTeinte.SequenceEqual(new[] { .9, .7, .5 }) && j5.Contains("\"t\":[1,0.5,0.2]") && j5.Contains("\"vt\":[0.9,0.7,0.5]") && j5.Contains("\"K\":1024"), j5.Length > 300 ? j5[..300] : j5);
        Check("codage absurde (K ≤ 0) : pas de décor", BaieDecor.Lire("{\"largeur\":100,\"hauteur\":100,\"codage\":{\"K\":0},\"lieux\":[{\"lumiere_uv\":[0.5,0.5]}]}", null) == null);

        // ---------- Recadrage ----------
        var pts = d.Lieux.Select(l => (l.U, l.V)).ToList();
        var c = BaieDecor.Recadrer(1440, 900, d.W, d.H, pts);
        Check("1440×900 : plein écran, image entière (échelle 0,5625), cartes repliées en une ligne en haut à droite (360 × 36)", c.Large && Math.Abs(c.S - .5625) < 1e-9 && c.Ox == 0 && c.Oy == 0 && c.ColX == 1440 - 16 - 360 && c.ColHaut == 88 && c.ColBas == 124, $"{c}");
        foreach (var (vw, vh) in new[] { (1440.0, 900.0), (1920, 1080), (1280, 800), (1366, 768), (1024, 640), (1000, 560), (800, 900), (800, 600), (600, 900), (2560, 1440), (1600, 1200), (1200, 500), (911, 430), (2560, 1300) })
        {
            var k = BaieDecor.Recadrer(vw, vh, d.W, d.H, pts);
            bool couvre = (k.Ox <= 1e-9 && k.Oy <= 1e-9 && d.W * k.S + k.Ox >= vw - 1e-6 && d.H * k.S + k.Oy >= k.SceneH - 1e-6)
                || (!k.Large && d.W * k.S >= BaieDecor.EtroitMin * vw - 1e-6 && k.Oy <= k.ColBas + 12 && k.SceneH <= Math.Max(vh, 560) + 1e-6); // en bande : l'image peut descendre sous la ligne des cartes et ne plus couvrir toute la largeur (bords fondus)
            bool sousLigne = k.Large || pts.All(p => BaieDecor.Ecran(k, d.W, d.H, p.U, p.V).Y >= k.ColBas + 8 - 1e-6);
            bool vus = pts.All(p => { var (x, y) = BaieDecor.Ecran(k, d.W, d.H, p.U, p.V); return x >= 0 && x <= vw && y >= 0 && y <= k.SceneH; });
            bool horsCol = !k.Large || pts.All(p => { var (x, y) = BaieDecor.Ecran(k, d.W, d.H, p.U, p.V); return x < k.ColX - 12 || y > k.ColBas + 12; });
            var r = BaieDecor.Recherche(k, d.W, d.H, d.RechU, d.RechV, d.RechL, vw);
            bool rech = r.X >= 16 && r.X + r.L <= vw - 16 + 1e-6 && r.Y >= 84 && r.Y + r.Ht <= k.SceneH && r.L >= 200 && r.L <= 520 && (!k.Large || r.X + r.L < k.ColX - 8 || r.Y > k.ColBas + 8);
            Check($"recadrage {vw}×{vh} ({(k.Large ? "large" : "étroit")}) : l'image couvre la scène, 12 lumières visibles, aucune sous la ligne des cartes, recherche à sa place",
                couvre && vus && horsCol && rech && sousLigne, $"s {k.S:0.000} ox {k.Ox:0} oy {k.Oy:0} scène {k.SceneH:0} · recherche {r.X:0},{r.Y:0} {r.L:0}");
        }
        var bas80 = BaieDecor.Recadrer(911, 430, d.W, d.H, pts, 80); var bas0 = BaieDecor.Recadrer(911, 430, d.W, d.H, pts);
        Check("1366×768 à 150 % (911×430) : la scène rapetisse pour laisser « Et aussi » dans la fenêtre (au plus bas : 62 % de la largeur)", !bas80.Large && bas80.S < bas0.S && (bas80.SceneH + 80 <= 430 + 1e-6 || Math.Abs(d.W * bas80.S - BaieDecor.EtroitMin * 911) < 1e-6), $"scène {bas80.SceneH:0} + 80 · s {bas80.S:0.000} / {bas0.S:0.000}");
        foreach (var (vw, vh) in new[] { (1904.0, 950.0), (1904, 947), (1904, 940), (1904, 990), (1904, 1013), (1920, 940) })
        {
            var k = BaieDecor.Recadrer(vw, vh, d.W, d.H, pts);
            Check($"écran 1920×1080, fenêtre agrandie ({vw}×{vh}) : décor plein écran (pas de bande ni de défilement), lumières hors du texte de l'en-tête", k.Large && k.SceneH == vh
                && pts.All(p => { var (x, y) = BaieDecor.Ecran(k, d.W, d.H, p.U, p.V); return y <= vh - 8 && (y >= BaieDecor.HautEntete || (y >= BaieDecor.HautMilieu && x >= BaieDecor.EnteteG && x + BaieDecor.NomD <= k.ColX - 12)); }), $"large {k.Large} s {k.S:0.000} oy {k.Oy:0}");
        }
        var e = BaieDecor.Recadrer(800, 900, d.W, d.H, pts);
        Check("800×900 : bande de décor en haut (cartes dessous), toute la largeur couverte", !e.Large && e.SceneH < 900 && d.W * e.S >= 800, $"scène {e.SceneH:0} px");

        // ---------- Noms ----------
        var lab = d.Lieux.Select(l => { var (x, y) = BaieDecor.Ecran(c, d.W, d.H, l.U, l.V); return (x, y, l.R * d.W * c.S); }).ToList();
        var tailles = d.Lieux.Select((l, i) => (90.0 + (i % 4) * 22, 28.0)).ToList();
        var rr = BaieDecor.Recherche(c, d.W, d.H, d.RechU, d.RechV, d.RechL, 1440);
        { // une lumière de favori sous le champ : il glisse au plus près, sans la couvrir ; sans lumière dessous, il ne bouge pas
            var milieu = (rr.X + rr.L / 2, rr.Y + rr.Ht / 2);
            var r2 = BaieDecor.Recherche(c, d.W, d.H, d.RechU, d.RechV, d.RechL, 1440, new[] { milieu });
            bool couvre = milieu.Item1 > r2.X - 8 && milieu.Item1 < r2.X + r2.L + 8 && milieu.Item2 > r2.Y - 8 && milieu.Item2 < r2.Y + r2.Ht + 8;
            var r3 = BaieDecor.Recherche(c, d.W, d.H, d.RechU, d.RechV, d.RechL, 1440, new[] { (5.0, 5.0) });
            Check("recherche : glisse pour ne jamais couvrir une lumière de favori, au plus près (≤ 64 px), immobile sinon", !couvre && Math.Abs(r2.Y - rr.Y) <= 64 && r2.X == rr.X && r3 == rr, $"{rr.Y:0} → {r2.Y:0}");
        }
        var obst = new List<BaieDecor.Rect> { new(rr.X, rr.Y, rr.L, rr.Ht), new(c.ColX - 8, c.ColHaut - 8, BaieDecor.LigneW + 16, c.ColBas - c.ColHaut + 16) };
        var bornes = new BaieDecor.Rect(8, 70, 1440 - 16, 900 - 76);
        var noms = BaieDecor.PlacerNoms(lab, tailles, obst, bornes);
        bool chev = false;
        for (int i = 0; i < noms.Count; i++) for (int k = i + 1; k < noms.Count; k++) if (noms[i].Ou.Touche(noms[k].Ou, 0)) chev = true;
        Check("noms (1440×900, 12 sites) : aucun ne se chevauche, ni sur la recherche ni sur la colonne, tous dans la page",
            !chev && noms.All(n => n.Ou.Dans(bornes) && !obst.Any(o => o.Touche(n.Ou, 0))), string.Join(" ", noms.Select(n => n.Cote)));
        Check("noms : collés à leur lumière (à moins de 40 px du bord du nom)", noms.Select((n, i) => Math.Max(Math.Max(n.Ou.X - lab[i].Item1, lab[i].Item1 - (n.Ou.X + n.Ou.W)), Math.Max(n.Ou.Y - lab[i].Item2, lab[i].Item2 - (n.Ou.Y + n.Ou.H)))).All(g => g <= 40));
        var bord = BaieDecor.PlacerNoms(new List<(double, double, double)> { (1400, 300, 10) }, new List<(double, double)> { (120, 28) }, null, new BaieDecor.Rect(0, 0, 1440, 900));
        Check("nom d'une lumière au bord droit : posé à gauche", bord[0].Cote == 'g' && bord[0].Ou.X + 120 <= 1400);
        var plein = BaieDecor.PlacerNoms(new List<(double, double, double)> { (50, 50, 10) }, new List<(double, double)> { (120, 28) }, new List<BaieDecor.Rect> { new(0, 0, 200, 200) }, new BaieDecor.Rect(0, 0, 200, 200));
        Check("nom sans place libre : gardé dans les bornes", plein[0].Ou.Dans(new BaieDecor.Rect(0, 0, 200, 200)));
        var gene = BaieDecor.PlacerNoms(new List<(double, double, double)> { (300, 300, 10) }, new List<(double, double)> { (100, 28) }, new List<BaieDecor.Rect> { new(310, 250, 200, 100), new(150, 280, 140, 40), new(240, 318, 120, 60), new(240, 220, 120, 62) }, new BaieDecor.Rect(0, 0, 1000, 1000));
        Check("nom sans place libre : posé là où il recouvre le moins (en bas à gauche : 1 812 px² contre 2 800 à sa gauche)", gene[0].Cote == 'g' && gene[0].Ou.Y == 312 && gene[0].Ou.X == 186, $"{gene[0]}");

        // ---------- Lumières, plongée, repli ----------
        Check("lumière : éteinte sans favori, veilleuse si fermé, pleine si ouvert, moitié si endormi",
            BaieDecor.Intensite(0, true, 1) == 0 && BaieDecor.Intensite(1, false, 1) == 6 && BaieDecor.Intensite(2, false, 1) == 22 && BaieDecor.Intensite(3, false, 1) == 7 && BaieDecor.Intensite(2, false, .5) == 11);
        Check("lumière : monte un peu au survol (ouvert ×1,35, fermé ×1,5)", BaieDecor.Intensite(2, true, 1) > 22 && BaieDecor.Intensite(2, true, 1) < 31 && BaieDecor.Intensite(1, true, 1) == 9);
        Check("plongée : 700 ms les 3 premières fois, puis 350 ms", BaieDecor.DureePlongee(0, false) == 700 && BaieDecor.DureePlongee(2, false) == 700 && BaieDecor.DureePlongee(3, false) == 350 && BaieDecor.DureePlongee(40, false) == 350);
        Check("mouvement réduit : ni plongée ni remontée", BaieDecor.DureePlongee(0, true) == 0 && BaieDecor.DureeRemontee(true) == 0 && BaieDecor.DureeRemontee(false) == 300);
        var p0 = BaieDecor.Plongee(0, 700); var p1 = BaieDecor.Plongee(700, 700); var pm = BaieDecor.Plongee(200, 700);
        Check("plongée : part de la baie (zoom 1, ni gros plan ni lueur), finit ×5 sur le gros plan dans la lueur chaude (jamais pleine : le lieu reste visible)", p0.Zoom == 1 && p0.Chaud == 0 && p0.Gros == 0 && p1.Zoom == 5 && p1.Chaud == BaieDecor.ChaudMax && BaieDecor.ChaudMax < .9 && p1.Gros == 1);
        var dec = Enumerable.Range(0, 71).Select(k => BaieDecor.Plongee(k * 10, 700)).ToList();
        Check("plongée : le gros plan est net avant que la lueur ne grandisse (rien ne cache le lieu pendant sa découverte)", dec.All(x => x.Chaud == 0 || x.Gros >= .99) && dec.Count(x => x.Gros >= .99 && x.Chaud < .1) >= 3);
        Check("si la page tarde : la lueur respire doucement (± 7 % au plus) puis s'arrête (4,8 s)", Enumerable.Range(0, 100).All(k => { var f = BaieDecor.Respire(k * 50); return f <= 1 && f >= .93; }) && BaieDecor.Respire(1200) < .96 && BaieDecor.Respire(4800) == 1 && BaieDecor.Respire(9000) == 1);
        Check("plongée : l'essentiel du mouvement au début (à 200 ms sur 700, déjà plus de 60 %)", pm.E > .6, $"{pm.E:0.00}");
        bool monte = true; double pe = -1;
        for (int ms = 0; ms <= 760; ms += 5) { var x = BaieDecor.Plongee(ms, 700); if (x.E < pe || x.Chaud < 0 || x.Chaud > 1) monte = false; pe = x.E; }
        Check("plongée : ne recule jamais, lueur entre 0 et 1, rien au-delà de la fin", monte && BaieDecor.Plongee(5000, 700) == p1 && BaieDecor.Plongee(10, 0) == p1);
        var r0 = BaieDecor.Remontee(0, 300); var r1 = BaieDecor.Remontee(300, 300);
        Check("remontée : part du gros plan (×4, lueur douce), revient à la baie (zoom 1, ni gros plan ni lueur)", r0.Zoom == 4 && r0.Gros == 1 && Math.Abs(r0.Chaud - .45) < 1e-9 && r1.Zoom == 1 && r1.Chaud == 0 && r1.Gros == 0);
        Check("repli : liste si choisie, sans WebGL, image manquante, ou première image > 150 ms",
            BaieDecor.Vue(true, false, true, true, 0) == "liste" && BaieDecor.Vue(false, false, false, true, 0) == "liste" && BaieDecor.Vue(false, false, true, false, 0) == "liste" && BaieDecor.Vue(false, false, true, true, 151) == "liste");
        Check("repli : décor fixe en mouvement réduit, la baie sinon (150 ms tout juste : la baie)", BaieDecor.Vue(false, true, true, true, 20) == "fixe" && BaieDecor.Vue(false, false, true, true, 150) == "baie");

        // ---------- Lisibilité et page ----------
        var blanc = (255, 255, 255);
        // au repos : texte clair à l'ombre douce, sans pastille (contraste mesuré sur le décor réel par baie-visuel) ;
        // au survol, au clavier et en contraste élevé le fond revient : il doit suffire même sur une lumière blanche
        var survol = BaieDecor.Voile((12, 14, 16), .88, blanc); var ligneF = BaieDecor.Voile((12, 14, 16), .92, blanc); var bouton = BaieDecor.Voile((10, 12, 14), .82, blanc);
        var html = File.ReadAllText(Path.Combine(dir.FullName, "baie.html"));
        Check("noms et boutons : sans pastille au repos, fond au survol / clavier / contraste élevé (couleurs vérifiées ici)", html.Contains("background:transparent;border:1px solid transparent;color:#E9E5DD") && html.Contains(".lieu.ouvert{color:#FFF8EE}")
            && html.Contains(".lieu.ouvert .et{color:#E2F4E9}") && html.Contains("font-weight:600;color:#ECEEF1") && html.Contains(".lieu.vu,.lieu:hover,.lieu:focus-visible{background:rgba(12,14,16,.88)")
            && html.Contains("body.decor .qb:hover,body.decor .qb:focus-visible{background:rgba(10,12,14,.82)") && html.Contains("@media (prefers-contrast:more)") && html.Contains("@media (forced-colors:active)"));
        double cf = BaieDecor.Contraste((233, 229, 221), survol), co = BaieDecor.Contraste((255, 248, 238), survol), ce = BaieDecor.Contraste((226, 244, 233), survol), cz = BaieDecor.Contraste((236, 238, 241), survol),
            cl = BaieDecor.Contraste((236, 231, 222), ligneF), cb = BaieDecor.Contraste((236, 231, 222), bouton);
        Check("au survol ou au clavier, même sur une lumière blanche (pire cas) : 4,5:1 au moins", new[] { cf, co, ce, cz, cl, cb }.All(x => x >= 4.5), $"nom {cf:0.0}, ouvert {co:0.0}, « ouvert » {ce:0.0}, « endormi » {cz:0.0}, ligne {cl:0.0}, bouton {cb:0.0}");
        Check("baie.html : aucune requête externe possible (pas d'http dans les sources d'images, styles ni scripts ; un lien <a href> ne charge rien)", !System.Text.RegularExpressions.Regex.IsMatch(html, @"(src|url)\(?=?[""']?https?://|<link[^>]+href=[""']?https?://", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
        var m = System.Text.RegularExpressions.Regex.Matches(html, @"<script>([\s\S]*?)</script>");
        try
        {
            var tmp = Path.Combine(Path.GetTempPath(), "baie-page-test.js");
            File.WriteAllText(tmp, string.Join("\n;\n", m.Select(x => x.Groups[1].Value)));
            var psi = new System.Diagnostics.ProcessStartInfo("node", "--check \"" + tmp + "\"") { RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            using var pr = System.Diagnostics.Process.Start(psi);
            var err = pr.StandardError.ReadToEnd(); pr.WaitForExit(20000);
            Check("baie.html : script valide (node --check)", m.Count >= 1 && pr.ExitCode == 0, err.Split('\n').FirstOrDefault());
            File.Delete(tmp);
        }
        catch (Exception ex) { Console.WriteLine("  (node absent, vérification de syntaxe sautée : " + ex.Message + ")"); }
    }
}
