// Suite « finition », passe de relecture (avocat du diable) : un essai par défaut relevé, écrit AVANT sa correction.
// Chaque essai doit échouer sur le code d'avant et passer après. Hors écran : aucune souris, aucune fenêtre visible,
// aucune vraie caméra (moteur des tests : faux périphériques, voir Program.cs).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using LiteCore;
using Microsoft.Web.WebView2.Core;

partial class BrowserForm
{
    async Task FinitionRelecture()
    {
        foreach (var (nom, essai) in new (string, Func<Task>)[]
        {
            ("1 thème de la page d'erreur", Relecture_ErreurTheme),
            ("2 fin de téléchargement fenêtre inactive", Relecture_DlInactive),
            ("3 téléchargement d'une fenêtre détachée", Relecture_DlDetache),
            ("4 clic dans la page ferme les cartes", Relecture_CartesClicDehors),
            ("5 muet et pause prière", Relecture_MuetPause),
            ("6 une seule carte", Relecture_UneCarte),
            ("7 demander où enregistrer", Relecture_DlDemander),
            ("8 adresse mal tapée", Relecture_TexteIntrouvable),
            ("9 réseau revenu, fenêtre détachée", Relecture_ReseauDetache),
            ("10 zoom et changement d'onglet", Relecture_ZoomOnglet),
            ("A page qui capture", Relecture_Capture),
            ("B annuler « Enregistrer sous »", Relecture_DlAnnule),
            ("C info-bulles à 150 %", Relecture_BullesDpi),
        })
        {
            try { await essai(); }
            catch (Exception e) { FC("relecture " + nom + " : l'essai s'est déroulé sans erreur", false, e.GetType().Name + " " + e.Message); }
            finally { Anim.Liberer(); Anim.Force(null); CarteFinition.SourisTest = null; FenetreActiveTest = true; }
        }
    }

    // ---------- aides ----------

    /// Lance un petit téléchargement depuis la page (lien « download » d'un blob, geste utilisateur simulé) ; approuve
    /// la demande « téléchargements multiples » si le moteur la pose.
    async Task FTelecharger(CoreWebView2 c, string nom)
    {
        string js = "{\"expression\":\"(() => { const a = document.createElement('a'); a.href = URL.createObjectURL(new Blob(['LiteBrowser '.repeat(2000)], {type: 'text/plain'})); a.download = 'NOM'; document.body.appendChild(a); a.click(); })()\",\"userGesture\":true}";
        void Perm(object s, CoreWebView2PermissionRequestedEventArgs e) { if (e.PermissionKind == CoreWebView2PermissionKind.MultipleAutomaticDownloads) e.State = CoreWebView2PermissionState.Allow; }
        c.PermissionRequested += Perm;
        try
        {
            await c.CallDevToolsProtocolMethodAsync("Runtime.evaluate", js.Replace("NOM", nom));
            for (int i = 0; i < 30; i++)
            {
                foreach (var a in permQueue.Where(x => x.Kind == "downloads").ToList()) DecidePerm(a, true, false);
                await Task.Delay(50);
            }
        }
        finally { c.PermissionRequested -= Perm; }
    }

    string DossierTests()
    {
        var d = Path.GetFullPath(Path.Combine(ShotsDir, finNom + "_relecture"));
        Directory.CreateDirectory(d);
        return d;
    }

    static bool Proche(Color a, Color b, int tol) => Math.Abs(a.R - b.R) <= tol && Math.Abs(a.G - b.G) <= tol && Math.Abs(a.B - b.B) <= tol;
    static string Hexa(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    // ---------- 1. page d'erreur aux couleurs du thème courant dès la première image ----------
    async Task Relecture_ErreurTheme()
    {
        string avant = themeName;
        foreach (var id in new[] { "light", "dark" })
        {
            themeName = id; ApplyTheme();
            // nouvel onglet ouvert directement sur une adresse introuvable (comme un lien mal tapé) : dès sa création, chaque image
            // capturée doit avoir les couleurs du thème (jamais le noir ni le blanc d'Edge, ni un fondu depuis le noir)
            await NewTab($"https://lb-relecture-{id}.invalid/");
            var c = Core;
            var vus = new List<Color>();
            var w = System.Diagnostics.Stopwatch.StartNew();
            bool repeinte = false; long fin = -1;
            while (w.ElapsedMilliseconds < 5000 && (fin < 0 || w.ElapsedMilliseconds < fin + 500))
            {
                try
                {
                    using var ms = new MemoryStream();
                    await c.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
                    ms.Position = 0;
                    using var bmp = new Bitmap(ms);
                    if (revealing == Cur || Cur?.View.Visible != true) continue; // pas encore montré à l'écran (l'onglet se prépare caché)
                    vus.Add(bmp.GetPixel(4, 4));
                    if (vus.Count == 1 || repeinte) bmp.Save(Path.Combine(ShotsDir, $"{finNom}_relecture_erreur_{id}_{vus.Count}.png"));
                }
                catch { }
                if (!repeinte) { repeinte = await c.ExecuteScriptAsync("!!document.getElementById('lb-error')") == "true"; if (repeinte) fin = w.ElapsedMilliseconds; }
            }
            var schema = await c.ExecuteScriptAsync("getComputedStyle(document.documentElement).colorScheme");
            bool clair = id == "light";
            var mauvais = vus.Where(x => !Proche(x, theme.Strip, 10) && !Proche(x, theme.Bar, 10)).Select(Hexa).Distinct().ToList();
            FC($"page d'erreur, thème {(clair ? "clair" : "sombre")} : couleurs du thème à chaque image, dès son arrivée", repeinte && vus.Count >= 3 && mauvais.Count == 0,
                $"{vus.Count} images, attendu {Hexa(theme.Strip)} ou {Hexa(theme.Bar)}, vu aussi : {string.Join(" ", mauvais.Take(6))}");
            FC($"… schéma de couleurs {(clair ? "clair" : "sombre")} (pas « dark » imposé)", schema.Contains(clair ? "light" : "dark"), schema);
            CloseTab(tabs.IndexOf(Cur));
            await Task.Delay(300);
        }
        themeName = avant; ApplyTheme();
        await Task.Delay(300);
    }

    // ---------- 2. fin de téléchargement, fenêtre derrière une autre appli ----------
    async Task Relecture_DlInactive()
    {
        await FNav("https://example.com/?relecture-inactif");
        try { Core.Profile.DefaultDownloadFolderPath = DossierTests(); } catch { }
        downloadAsk = false;
        notifyTest = new List<string>();
        FenetreActiveTest = false; // une autre appli est devant
        int n0 = TelechargementsVus;
        await FTelecharger(Core, "lb-relecture-inactif.txt");
        await FUntil(() => TelechargementsVus > n0 && DernierTelechargementEtat.StartsWith("Terminé"), 8000);
        await Task.Delay(300);
        FC("fenêtre pas active : la fin du téléchargement est signalée par une notification", notifyTest.Any(x => x.Contains("lb-relecture-inactif")), string.Join(" | ", notifyTest));
        notifyTest = null;
        DlFermerCarte();
    }

    // ---------- 3. téléchargement lancé depuis une fenêtre détachée ----------
    async Task Relecture_DlDetache()
    {
        int n0t = tabs.Count;
        await NewTab("https://example.net/?relecture-detache"); await Task.Delay(1500);
        var t = Cur;
        DetachTab(tabs.IndexOf(t));
        await Task.Delay(600);
        var w = detached.LastOrDefault(x => x.Tab == t);
        if (w == null) { FC("fenêtre détachée créée pour l'essai", false); return; }
        try { t.View.CoreWebView2.Profile.DefaultDownloadFolderPath = DossierTests(); } catch { }
        downloadAsk = false;
        notifyTest = new List<string>();
        EnvolVu = false;
        int n0 = TelechargementsVus;
        await FTelecharger(t.View.CoreWebView2, "lb-relecture-detache.txt");
        await FUntil(() => TelechargementsVus > n0, 8000);
        await Task.Delay(300);
        FC("téléchargement depuis une fenêtre détachée : pas d'envol dans la fenêtre principale, une notification le signale",
            TelechargementsVus > n0 && !EnvolVu && notifyTest.Any(x => x.Contains("lb-relecture-detache")), $"envol {EnvolVu}, notifications : {string.Join(" | ", notifyTest)}");
        notifyTest = null;
        DlFermerCarte();
        w.Close();
        await Task.Delay(400);
        while (tabs.Count > n0t) CloseTab(tabs.Count - 1);
    }

    // ---------- 4. un clic dans la page ferme les cartes ----------
    async Task Relecture_CartesClicDehors()
    {
        await FNav("https://example.com/?relecture-carte");
        var loin = addr.PointToScreen(new Point(addr.Width / 2, addr.Height + S(300))); // dans la page
        async Task ClicDehors()
        {
            CarteFinition.SourisTest = () => (false, loin); await Task.Delay(120);
            CarteFinition.SourisTest = () => (true, loin); await Task.Delay(200);
            CarteFinition.SourisTest = () => (false, loin); await Task.Delay(100);
        }
        var url = Core.Source;
        FavoriGeste();
        await Task.Delay(300);
        var k = carteFavori;
        k.Modifier("ancien");
        k.Champ.Text = "Nom choisi dans la carte";
        await ClicDehors();
        bool fermee = !k.Visible;
        bool renomme = favorites.Any(f => f.Url == url && f.Title == "Nom choisi dans la carte");
        FC("Ctrl+D puis « Modifier » : un clic dans la page ferme la carte et garde le nom tapé", fermee && renomme, $"fermée {fermee}, renommé {renomme}");
        RetirerFavori(url);
        // zoom
        SiteZoomKey(Keys.Control | Keys.Add);
        await Task.Delay(200);
        await ClicDehors();
        FC("… la bulle de zoom aussi se ferme au clic dans la page", CarteZoom is not { Visible: true });
        ZoomStep(Cur, 0);
        // téléchargements (Ctrl+J)
        if (telechargements.Count > 0)
        {
            MontrerTelechargements();
            await Task.Delay(250);
            await ClicDehors();
            FC("… la carte des téléchargements aussi", CarteTelechargements is not { Visible: true });
        }
        DlFermerCarte();
    }

    // ---------- 5. muet réel et icône toujours d'accord, pause prière et onglets gardés ----------
    async Task Relecture_MuetPause()
    {
        int n0 = tabs.Count;
        await NewTab("https://example.org/?relecture-muet"); await Task.Delay(1500);
        var t = Cur; var c = t.View.CoreWebView2;
        c.IsMuted = false; t.Muted = false; t.Audio = true; // comme un onglet qui joue
        StartPrayerPause(); await Task.Delay(200);
        bool coupe = c.IsMuted && t.Muted;
        CloseTab(tabs.IndexOf(t)); await Task.Delay(300);
        ResumePrayerPause(); await Task.Delay(200);
        ReopenClosed(); await Task.Delay(600);
        bool meme = Cur == t;
        FC("pause, onglet fermé puis repris pendant la pause, fin de pause, Ctrl+Maj+T : le son est revenu et l'icône le dit",
            coupe && meme && !c.IsMuted && !t.Muted, $"coupé {coupe}, même onglet {meme}, muet réel {c.IsMuted}, icône {t.Muted}");
        // la pause dure encore à la réouverture : muet ET icône muette ; puis la fin de pause rend le son
        t.Audio = true; c.IsMuted = false; t.Muted = false;
        StartPrayerPause(); await Task.Delay(200);
        CloseTab(tabs.IndexOf(t)); await Task.Delay(300);
        ReopenClosed(); await Task.Delay(600);
        bool accord = Cur == t && c.IsMuted == t.Muted && c.IsMuted;
        ResumePrayerPause(); await Task.Delay(300);
        FC("… réouvert pendant la pause : muet avec son icône, puis le son revient à la fin de la pause", accord && !c.IsMuted && !t.Muted, $"pendant {accord}, après : muet {c.IsMuted}, icône {t.Muted}");
        if (ShotsDir != null) c.IsMuted = true; // les tests restent muets
        while (tabs.Count > n0) CloseTab(tabs.Count - 1);
        GardesExpirees();
    }

    // ---------- 6. une seule carte de tête à la fois ----------
    async Task Relecture_UneCarte()
    {
        await FNav("https://example.com/?relecture-une");
        var url = Core.Source;
        FavoriGeste(); await Task.Delay(250);
        SiteZoomKey(Keys.Control | Keys.Add); await Task.Delay(400);
        int n = Application.OpenForms.OfType<CarteFinition>().Count(f => f.Visible);
        FC("Ctrl+D puis Ctrl++ : une seule carte ouverte (la nouvelle ferme l'autre)", n == 1 && CarteZoom is { Visible: true }, $"{n} cartes ouvertes");
        FermerZoomBulle(); FermerCarteFavori();
        ZoomStep(Cur, 0);
        RetirerFavori(url);
    }

    // ---------- 7. « Demander où enregistrer » : rien avant le choix ----------
    async Task Relecture_DlDemander()
    {
        await FNav("https://www.iana.org/help/example-domains");
        DlFermerCarte();
        await Task.Delay(300);
        var dossier = DossierTests();
        int n0 = TelechargementsVus;
        bool vuAvant = false, demande = false;
        EnvolVu = false;
        downloadAsk = true;
        askSavePathTest = p => { demande = true; vuAvant = TelechargementsVus > n0 || EnvolVu || CarteTelechargements is { Visible: true }; return Path.Combine(dossier, "choisi-" + Path.GetFileName(p)); };
        await FTelecharger(Core, "lb-relecture-demander.txt");
        await FUntil(() => TelechargementsVus > n0 && DernierTelechargementEtat.StartsWith("Terminé"), 8000);
        downloadAsk = false; askSavePathTest = null;
        FC("« Demander où enregistrer » : ni envol, ni bouton, ni carte avant le choix ; tout après", demande && !vuAvant && TelechargementsVus > n0 && EnvolVu,
            $"demandé {demande}, vu avant le choix {vuAvant}, après : {TelechargementsVus - n0} ligne(s), envol {EnvolVu}");
        DlFermerCarte();
    }

    // ---------- 8. adresse mal tapée : un texte qui ne se contredit pas ----------
    async Task Relecture_TexteIntrouvable()
    {
        await NewTab("https://lb-relecture-mal-tapee.invalid/");
        string texte = "";
        for (int i = 0; i < 80; i++) { await Task.Delay(100); if (await Core.ExecuteScriptAsync("!!document.getElementById('lb-error')") == "true") { texte = await Core.ExecuteScriptAsync("document.body.innerText"); break; } }
        FC("site introuvable : « Si c'est ta connexion, la page se rechargera seule. » (plus de contradiction)",
            texte.Contains("Si c’est ta connexion") || texte.Contains("Si c'est ta connexion"), texte.Length > 200 ? texte[..200] : texte);
        FC("… et plus « se recharge seule dès que la connexion revient » sous « vérifie qu'elle est bien écrite »", !texte.Contains("dès que la connexion revient"));
        CloseTab(tabs.IndexOf(Cur));
        await Task.Delay(300);
    }

    // ---------- 9. réseau revenu : les fenêtres détachées aussi ----------
    async Task Relecture_ReseauDetache()
    {
        int n0t = tabs.Count;
        await NewTab("https://lb-relecture-detache.invalid/");
        var t = Cur;
        await FUntil(() => pageTrouble.TryGetValue(t, out var k) && k == "failed", 8000);
        DetachTab(tabs.IndexOf(t));
        await Task.Delay(600);
        var w = detached.LastOrDefault(x => x.Tab == t);
        if (w == null) { FC("fenêtre détachée créée pour l'essai", false); return; }
        int departs = 0;
        void M(object o, CoreWebView2NavigationStartingEventArgs e) => departs++;
        var c = t.View.CoreWebView2;
        c.NavigationStarting += M;
        int n = ReseauRevenu();
        await FUntil(() => departs > 0, 3000);
        c.NavigationStarting -= M;
        FC("réseau revenu : la page inaccessible d'une fenêtre détachée se recharge aussi", n >= 1 && departs > 0, $"{n} rechargée(s) par LiteBrowser, {departs} départ(s)");
        await Task.Delay(800);
        w.Close();
        await Task.Delay(400);
        while (tabs.Count > n0t) CloseTab(tabs.Count - 1);
    }

    // ---------- 10. zoom : la bulle ne garde pas le pourcentage de l'ancien onglet ----------
    async Task Relecture_ZoomOnglet()
    {
        int n0 = tabs.Count;
        await NewTab("https://example.com/?relecture-zoom-b"); await Task.Delay(1200);
        var b = Cur;
        await NewTab("https://example.net/?relecture-zoom-a"); await Task.Delay(1200);
        SiteZoomKey(Keys.Control | Keys.Add); SiteZoomKey(Keys.Control | Keys.Add); await Task.Delay(300);
        string titreA = CarteZoom?.Titre;
        SelectTab(tabs.IndexOf(b)); await Task.Delay(300);
        double zb = 1; try { zb = b.View.ZoomFactor; } catch { }
        bool juste = CarteZoom is not { Visible: true } || CarteZoom.Titre == "Zoom : " + SitePrefs.ZoomLabel(zb);
        FC("changement d'onglet : la bulle de zoom se ferme ou montre le zoom du nouvel onglet", juste, $"avant « {titreA} », après « {CarteZoom?.Titre} » (visible {CarteZoom?.Visible}), onglet {SitePrefs.ZoomLabel(zb)}");
        FermerZoomBulle();
        SelectTab(tabs.Count - 1); ZoomStep(Cur, 0);
        while (tabs.Count > n0) CloseTab(tabs.Count - 1);
    }

    // ---------- A. une page qui capture n'est jamais gardée ----------
    async Task Relecture_Capture()
    {
        int n0 = tabs.Count;
        // jamais la vraie caméra : l'essai n'a lieu que si le moteur a été lancé avec les faux périphériques
        bool faux = ArgumentsMoteur.Contains("--use-fake-device-for-media-stream");
        if (!faux) { FC("moteur des tests avec faux périphériques (jamais la vraie caméra) : sinon pas d'essai de capture", false, ArgumentsMoteur); return; }
        await NewTab("https://example.com/?relecture-capture"); await Task.Delay(1500);
        var t = Cur; var c = t.View.CoreWebView2;
        await c.ExecuteScriptAsync("window.__etat='attente';navigator.mediaDevices.getUserMedia({video:true,audio:true}).then(s=>{window.__s=s;window.__etat='live:'+s.getTracks().map(x=>x.label).join('|')}).catch(e=>window.__etat='err:'+e.name)");
        string etat = "";
        for (int i = 0; i < 60; i++)
        {
            foreach (var a in permQueue.Where(x => x.Tab == t).ToList()) DecidePerm(a, true, false);
            await Task.Delay(100);
            etat = (await c.ExecuteScriptAsync("window.__etat")).Trim('"');
            if (etat != "attente") break;
        }
        bool live = etat.StartsWith("live:") && etat.Contains("fake", StringComparison.OrdinalIgnoreCase);
        if (etat.StartsWith("live:") && !live) await c.ExecuteScriptAsync("window.__s.getTracks().forEach(x=>x.stop())"); // pas un faux flux : on coupe tout de suite
        CloseTab(tabs.IndexOf(t));
        await Task.Delay(400);
        FC("onglet en appel (caméra et micro) fermé : jamais gardé, vraiment fermé (plus de capture)", live && !OngletsGardes.Any(u => u.Contains("relecture-capture")) && t.View.IsDisposed,
            $"{etat} · gardé {OngletsGardes.Any(u => u.Contains("relecture-capture"))}, libéré {t.View.IsDisposed}");
        GardesExpirees();
        while (tabs.Count > n0) CloseTab(tabs.Count - 1);
    }

    // ---------- B. annuler « Enregistrer sous » ----------
    async Task Relecture_DlAnnule()
    {
        await FNav("https://www.iana.org/domains/reserved");
        DlFermerCarte();
        int n0 = TelechargementsVus;
        bool demande = false;
        downloadAsk = true;
        askSavePathTest = _ => { demande = true; return null; };
        await FTelecharger(Core, "lb-relecture-annule.txt");
        await FUntil(() => demande, 6000);
        await Task.Delay(1200);
        downloadAsk = false; askSavePathTest = null;
        bool enCours = telechargements.Skip(n0).Any(x => x.Etat == CoreWebView2DownloadState.InProgress);
        bool tourne = DlBouton != null && (Anim.Meut((DlBouton, "rotation")) || Anim.Anime((DlBouton, "rotation")));
        FC("« Enregistrer sous » annulé : aucune ligne en cours, l'anneau ne tourne pas", demande && !enCours && !tourne && TelechargementsVus == n0, $"demandé {demande}, lignes {TelechargementsVus - n0}, en cours {enCours}, anneau qui tourne {tourne}");
        DlFermerCarte();
    }

    // ---------- C. info-bulles à l'échelle de l'écran du contrôle ----------
    Task Relecture_BullesDpi()
    {
        const string texte = "Recharger cette page (F5)";
        var a = BulleFenetre.TaillePour(texte, 96);
        var b = BulleFenetre.TaillePour(texte, 144);
        double rh = b.Height / (double)a.Height, rw = b.Width / (double)a.Width;
        FC("info-bulle sur un écran à 150 % : texte et marges à 150 % (police à l'échelle de l'écran du contrôle)", Math.Abs(rh - 1.5) < .12 && Math.Abs(rw - 1.5) < .12, $"{a} → {b} (×{rw:0.00} / ×{rh:0.00})");
        return Task.CompletedTask;
    }
}
