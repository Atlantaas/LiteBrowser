// Test hors écran « nom=finition » (suite) : recherche dans la page, et les gestes suivants de la passe 5.4.0.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

partial class BrowserForm
{
    async Task FinitionSuite()
    {
        await Finition_Recherche();
        await Finition_Telechargements();
        await Finition_Bulles();
        await Finition_F11();
        await Finition_Propositions();
        await Finition_Erreurs();
        await Finition_Epingle();
        await Finition_Rattacher();
        await Finition_Survol();
        await Finition_Zoom();
        await Finition_Reouvrir();
        await FinitionRelecture(); // Features/Finition.Test3.cs
    }

    // ---------- Ctrl+F : carte flottante, la page ne bouge plus ----------
    async Task Finition_Recherche()
    {
        await FNav("https://example.com/");
        var page0 = content.Bounds; var vue0 = Cur.View.Bounds;
        Anim.Figer();
        ShowFind();
        var f = FindCard;
        var (a0, dy0, g0) = Apparition.MontreEnfant(f);
        bool clavier = f.Box.Focused || f.ContainsFocus || ActiveControl == f;
        int n = FImages(() => !Apparition.EnCours(f), 40);
        var (a1, dy1, g1) = Apparition.MontreEnfant(f);
        Anim.Liberer();
        await Task.Delay(100);
        FC("Ctrl+F : la page ne bouge pas (ni le cadre, ni la vue)", content.Bounds == page0 && Cur.View.Bounds == vue0, $"{page0} → {content.Bounds} · vue {vue0} → {Cur.View.Bounds}");
        FC("… carte en haut à droite, 8 px sous la tête et 16 px du bord, devant la page", f.Visible && f.Right == content.Right - S(16) && f.Top == content.Top + S(8) && Controls.GetChildIndex(f) < Controls.GetChildIndex(content),
            $"{f.Bounds} dans {content.Bounds} · ordre {Controls.GetChildIndex(f)} / {Controls.GetChildIndex(content)}");
        FC("… le champ a le clavier dès la première image", clavier);
        FC("… entrée : part 8 px plus haut, transparente, et glisse en 160 ms (10 images)", g0 && a0 < .05f && Math.Abs(dy0 + S(8)) < .5f && n >= 9 && n <= 11, $"opacité {a0:0.00}, décalage {dy0:0.0} px, {n} images");
        FC("… état final : opaque, à sa place, plus de fantôme", a1 == 1 && dy1 == 0 && !g1);
        FCapture(f, "4_recherche");
        // Échap : sortie en fondu de 120 ms, depuis ce qui se voit
        Anim.Figer();
        CloseFind();
        var (b0, _, h0) = Apparition.MontreEnfant(f);
        int m = FImages(() => !Apparition.EnCours(f), 40);
        Anim.Liberer();
        await Task.Delay(80);
        FC("Échap : la carte s'efface en 120 ms (8 images), opacité seule, et la page ne bouge toujours pas", h0 && b0 == 1 && m >= 7 && m <= 9 && !f.Visible && content.Bounds == page0 && Cur.View.Bounds == vue0, $"{m} images");
        // reprise : Échap pendant l'entrée repart de l'opacité du moment
        Anim.Figer();
        ShowFind();
        Anim.Avancer(48);
        var (am, _, _) = Apparition.MontreEnfant(f);
        CloseFind();
        var (ar, _, _) = Apparition.MontreEnfant(f);
        FImages(() => !Apparition.EnCours(f), 40);
        Anim.Liberer();
        FC("Échap pendant l'entrée : la sortie part de l'opacité affichée (pas de saut)", am > 0 && am < 1 && Math.Abs(ar - am) < .02f, $"{am:0.00} → {ar:0.00}");
        // moins d'animations : fondu de 120 ms, sans glisser
        Anim.Force(false);
        Anim.Figer();
        ShowFind();
        var (ra, rdy, _) = Apparition.MontreEnfant(f);
        int rn = FImages(() => !Apparition.EnCours(f), 40);
        Anim.Liberer();
        FC("Ctrl+F, moins d'animations : fondu de 120 ms sans glisser", Math.Abs(rdy) < .01f && ra < .05f && rn >= 7 && rn <= 9 && f.Visible, $"décalage {rdy:0.0}, {rn} images");
        Anim.Force(null);
        CloseFind();
        await Task.Delay(200);
    }

    // ---------- Téléchargements : bouton, envol, anneau, carte ; plus de panneau d'Edge ----------
    async Task Finition_Telechargements()
    {
        FenetreActiveTest = true; // la fenêtre de test hors écran n'est jamais au premier plan : ici, comme si elle l'était
        await FNav("https://example.com/");
        var dossier = System.IO.Path.GetFullPath(System.IO.Path.Combine(ShotsDir, finNom + "_telechargements"));
        System.IO.Directory.CreateDirectory(dossier);
        try { Core.Profile.DefaultDownloadFolderPath = dossier; } catch { }
        downloadAsk = false;
        const string lancer = "{\"expression\":\"(() => { const a = document.createElement('a'); a.href = URL.createObjectURL(new Blob(['LiteBrowser '.repeat(2000)], {type: 'text/plain'})); a.download = 'NOM'; document.body.appendChild(a); a.click(); })()\",\"userGesture\":true}";
        int n0 = TelechargementsVus;
        int champ0 = addr.Width;
        Anim.Figer();
        await Core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", lancer.Replace("NOM", "lb-finition.txt"));
        await FUntil(() => TelechargementsVus > n0, 8000);
        var largeurs = new List<int>();
        int img = 0; bool pulseVue = false;
        while (img < 80 && (Anim.Anime((this, "dl-envol")) || Anim.Anime((this, "dl-bouton")) || Anim.Anime((DlBouton, "pulse"))))
        {
            Anim.Avancer(16); img++; largeurs.Add(addr.Width);
            if (DlBouton != null && DlBouton.Echelle > 1.04f) pulseVue = true;
        }
        int envolImg = EnvolImages;
        var fin = DlBouton != null ? DlBouton.RectangleToScreen(new Rectangle(DlBouton.Width / 2, DlBouton.Height / 2, 0, 0)).Location : Point.Empty;
        Anim.Liberer();
        bool panneau = true; try { panneau = Core.IsDefaultDownloadDialogOpen; } catch { }
        FC("téléchargement : le panneau de WebView2 (dessin d'Edge) ne s'ouvre plus", !panneau);
        FC("… le bouton apparaît dans la barre et s'élargit en douceur (le champ rétrécit par petits pas, pas d'un coup)",
            DlBouton is { Visible: true } && largeurs.Count > 0 && largeurs.Distinct().Count() >= 5 && largeurs.Zip(largeurs.Skip(1), (a, b) => Math.Abs(a - b)).DefaultIfEmpty().Max() <= S(12) && addr.Width == champ0 - DlBouton.Width - S(2),
            $"champ {champ0} → {addr.Width} px en {largeurs.Distinct().Count()} pas, plus grand pas {largeurs.Zip(largeurs.Skip(1), (a, b) => Math.Abs(a - b)).DefaultIfEmpty().Max()} px");
        FC("… une icône file de la page vers le bouton en 380 ms (24 images) et finit sur lui", EnvolVu && envolImg >= 23 && envolImg <= 25 && Math.Abs(EnvolFin.X - fin.X) <= 2 && Math.Abs(EnvolFin.Y - fin.Y) <= 2, $"{envolImg} images, fin {EnvolFin} / bouton {fin}");
        FC("… puis le bouton fait une petite impulsion et revient à 1", pulseVue && DlBouton.Echelle == 1);
        await FUntil(() => DernierTelechargementEtat.StartsWith("Terminé"), 8000);
        await Task.Delay(300);
        FC("… la carte LiteBrowser s'ouvre seule et dit « Terminé »", CarteTelechargements is { Visible: true } && DernierTelechargementEtat.StartsWith("Terminé")
            && CarteTelechargements.IndexDe("Ouvrir") >= 0 && CarteTelechargements.IndexDe("Afficher dans le dossier") >= 0
            && CarteTelechargements.Boutons.All(b => b.Zone.Width > 0 && CarteTelechargements.ClientRectangle.Contains(b.Zone)), DernierTelechargementEtat); // boutons dessinés dans la carte
        FC("… sous le bouton, alignée sur son bord droit", CarteTelechargements != null && Math.Abs(CarteTelechargements.Right - DlBouton.RectangleToScreen(DlBouton.ClientRectangle).Right) <= 2 && CarteTelechargements.Top >= DlBouton.RectangleToScreen(DlBouton.ClientRectangle).Bottom,
            CarteTelechargements?.Bounds.ToString());
        FC("… la coche de fin apparaît sur le bouton", DlBouton.CocheK > .9f, $"{DlBouton.CocheK:0.00}");
        FC("… aucune notification Windows (la fenêtre n'est pas réduite)", notifyTest == null || !notifyTest.Any(x => x.Contains("lb-finition")));
        if (CarteTelechargements != null) FCapture(CarteTelechargements, "5_telechargements");
        FCapture(toolbar, "5_barre_telechargement");
        // Ctrl+J : referme, puis rouvre la carte
        MontrerTelechargements();
        await Task.Delay(250);
        bool fermee = CarteTelechargements is not { Visible: true };
        MontrerTelechargements();
        await Task.Delay(250);
        FC("Ctrl+J ouvre et ferme la carte des téléchargements (plus le panneau d'Edge)", fermee && CarteTelechargements is { Visible: true } && !Core.IsDefaultDownloadDialogOpen);
        DlFermerCarte();
        // moins d'animations : pas d'envol ni d'impulsion
        await FNav("https://example.org/"); // autre site : le moteur bloque un 2e téléchargement automatique sur la même page
        Anim.Force(false);
        EnvolVu = false;
        int n1 = TelechargementsVus;
        await Core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", lancer.Replace("NOM", "lb-finition-2.txt"));
        await FUntil(() => TelechargementsVus > n1, 8000);
        await Task.Delay(100);
        FC("moins d'animations : ni envol ni impulsion, la carte s'ouvre", TelechargementsVus > n1 && !EnvolVu && DlBouton.Echelle == 1 && CarteTelechargements is { Visible: true }, $"{TelechargementsVus - n1} départ(s), envol {EnvolVu}, échelle {DlBouton.Echelle:0.00}");
        Anim.Force(null);
        await FUntil(() => DernierTelechargementEtat.StartsWith("Terminé"), 8000);
        DlFermerCarte();
        await Task.Delay(200);
    }

    // ---------- Info-bulles aux couleurs de la tête ----------
    async Task Finition_Bulles()
    {
        await Task.Delay(200);
        Anim.Figer();
        tip.SimulerEntree(reloadBtn);
        bool attend = Bulles.EnAttente && Bulles.Affichee == null;
        Bulles.DelaiEcoule(); // comme 450 ms plus tard
        var b0 = Bulles.Affichee;
        int n = FImages(() => Bulles.Affichee?.Opacite >= 1, 30);
        var b1 = Bulles.Affichee;
        Anim.Liberer();
        var r = reloadBtn.RectangleToScreen(reloadBtn.ClientRectangle);
        FC("info-bulle : rien avant le délai de 450 ms", attend);
        FC("… puis la bulle du thème, en fondu de 120 ms (8 images)", b0 != null && b0.Value.Opacite < .05f && n >= 7 && n <= 8 && b1?.Opacite == 1, $"{n} images · « {b1?.Texte} »");
        FC("… sous le bouton, centrée sur lui", b1 != null && b1.Value.Bornes.Top >= r.Bottom && Math.Abs(b1.Value.Bornes.X + b1.Value.Bornes.Width / 2 - (r.X + r.Width / 2)) <= 2, $"{b1?.Bornes} / bouton {r}");
        // couleurs : fond sombre du thème (plus la bulle claire de Windows)
        var f = Application.OpenForms.OfType<BulleFenetre>().FirstOrDefault();
        int lum = -1;
        if (f != null)
        {
            using var bmp = new Bitmap(f.Width, f.Height);
            f.DrawToBitmap(bmp, new Rectangle(Point.Empty, f.Size));
            var px = bmp.GetPixel(2, f.Height / 2); lum = (px.R * 299 + px.G * 587 + px.B * 114) / 1000;
            bmp.Save(System.IO.Path.Combine(ShotsDir, finNom + "_6_bulle.png"));
        }
        var tl = (theme.Bar.R * 299 + theme.Bar.G * 587 + theme.Bar.B * 114) / 1000;
        FC("… aux couleurs de la tête (fond proche de la barre, pas le blanc de Windows)", lum >= 0 && Math.Abs(lum - tl) <= 30, $"luminosité {lum}, barre {tl}");
        // sortie, puis bouton voisin : sans délai
        Anim.Figer();
        tip.SimulerSortie(reloadBtn);
        int m = FImages(() => Bulles.Affichee == null, 30);
        tip.SimulerEntree(homeBtn);
        var b2 = Bulles.Affichee;
        bool sansAttente = b2 != null && !Bulles.EnAttente;
        FImages(() => Bulles.Affichee?.Opacite >= 1, 30);
        Anim.Liberer();
        FC("sortie en 80 ms (5 images)", m >= 4 && m <= 6, $"{m} images");
        FC("d'un bouton à l'autre : la bulle suivante vient tout de suite (0 ms)", sansAttente && Bulles.Affichee?.Texte == tip.GetToolTip(homeBtn), Bulles.Affichee?.Texte ?? "rien");
        tip.SimulerSortie(homeBtn);
        // un clic cache la bulle
        await Task.Delay(600);
        tip.SimulerEntree(reloadBtn); Bulles.DelaiEcoule();
        // appui simulé sur le bouton (OnMouseDown) : aucun clic envoyé à Windows, la page n'est pas rechargée
        typeof(Control).GetMethod("OnMouseDown", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.Invoke(reloadBtn, new object[] { new MouseEventArgs(MouseButtons.Left, 1, 2, 2, 0) });
        await Task.Delay(200);
        FC("un clic cache la bulle", Bulles.Affichee == null);
        tip.SimulerSortie(reloadBtn);
        typeof(Control).GetMethod("OnMouseUp", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.Invoke(reloadBtn, new object[] { new MouseEventArgs(MouseButtons.Left, 1, 2, 2, 0) });
        // moins d'animations : le fondu reste (120 ms), rien ne bouge
        Anim.Force(false);
        await Task.Delay(600);
        Anim.Figer();
        tip.SimulerEntree(homeBtn); Bulles.DelaiEcoule();
        int rn = FImages(() => Bulles.Affichee?.Opacite >= 1, 30);
        Anim.Liberer();
        FC("moins d'animations : la bulle garde son fondu de 120 ms", rn >= 7 && rn <= 8, $"{rn} images");
        tip.SimulerSortie(homeBtn);
        Anim.Force(null);
        await Task.Delay(200);
    }

    // ---------- F11 sans éclair, une seule bulle ----------
    async Task Finition_F11()
    {
        await FNav("https://example.com/");
        var avant = Bounds; var etatAvant = WindowState;
        Anim.Figer();
        SetFullscreen(true);
        int etats = PleinEcranEtats; bool coupees = PleinEcranTransitionsCoupees;
        var h = fsHint;
        bool tout = h is { Visible: true };
        double a0 = h?.Opacity ?? -1; int dy0 = h != null ? h.Final.Y - h.Top : -1;
        int n = FImages(() => h != null && h.Opacity >= 1 && h.Bounds == h.Final, 30);
        Anim.Liberer();
        FC("F11 : un seul changement d'état de la fenêtre, transitions de Windows coupées (pas d'éclair restaurer → agrandir)", fullscreen && etats <= 1 && coupees, $"{etats} changement(s) d'état");
        FC("… la bulle « Appuie sur F11 pour quitter » vient tout de suite", tout && h.Message.Contains("F11") && !(toolToast is { Visible: true }), h?.Message ?? "rien");
        FC("… elle descend de 12 px en apparaissant, en 200 ms (13 images), centrée en haut", a0 < .05f && dy0 == S(12) && n >= 12 && n <= 14 && Math.Abs(h.Left + h.Width / 2 - (Left + Width / 2)) <= 2, $"opacité {a0:0.00}, {dy0} px, {n} images, {h?.Bounds}");
        FCapture(h, "7_bulle_f11");
        Anim.Figer();
        h.FinDeVie();
        int m = FImages(() => !h.Visible, 30);
        Anim.Liberer();
        FC("… elle sort en 160 ms (10 images) après ses 3 s", m >= 9 && m <= 11 && !h.Visible, $"{m} images");
        // vidéo en plein écran : la même bulle (Échap)
        PageFullscreenChanged(true);
        bool meme = fsHint == h && h.Visible && h.Message.Contains("Échap");
        PageFullscreenChanged(false);
        FC("vidéo en plein écran : la même bulle, avec Échap", meme, fsHint?.Message ?? "");
        SetFullscreen(false);
        int etats2 = PleinEcranEtats;
        await Task.Delay(200);
        FC("F11 de nouveau : fenêtre remise à l'identique, un seul changement d'état, bulle partie", !fullscreen && Bounds == avant && WindowState == etatAvant && etats2 <= 1 && !(fsHint is { Visible: true }), $"{Bounds} (avant {avant}), {etats2} changement(s)");
        // moins d'animations : fondu de 120 ms sans glisser
        Anim.Force(false);
        Anim.Figer();
        SetFullscreen(true);
        int rdy = fsHint.Final.Y - fsHint.Top;
        int rn = FImages(() => fsHint.Opacity >= 1, 30);
        Anim.Liberer();
        FC("F11, moins d'animations : la bulle en fondu de 120 ms, sans glisser", rdy == 0 && rn >= 7 && rn <= 8, $"{rdy} px, {rn} images");
        SetFullscreen(false);
        Anim.Force(null);
        await Task.Delay(500);
    }

    // ---------- Propositions de la barre d'adresse ----------
    async Task Finition_Propositions()
    {
        var stamp = history.Count;
        foreach (var (t, u) in new[] { ("Gentle Mates – Site officiel", "https://www.gentlemates.com/fr"), ("Gentle Mates – Boutique", "https://shop.gentlemates.com/") })
            history.Add((t, u));
        bool sgWas = searchSuggest; searchSuggest = false; // suggestions simulées : aucune requête au moteur pendant ce test
        omniTest = true;
        try
        {
            void Saisir(string x) { omniTyped = ""; settingAddress = true; addr.Box.Text = x; addr.Box.SelectionStart = x.Length; settingAddress = false; omniNoInline = true; OmniTyped(); }
            Saisir("gentle");
            var champ = addr.RectangleToScreen(addr.ClientRectangle);
            FC("propositions collées au champ (2 px dessous, même largeur)", omni.Visible && omni.Top == champ.Bottom + S(2) && omni.Left == champ.Left && omni.Width == champ.Width, $"{omni.Bounds} / champ {champ}");
            var avant = omni.Rows.Select(r => r.Kind + "|" + r.Title).ToList();
            int h0 = omni.Height;
            // les suggestions du moteur arrivent : les lignes déjà là ne bougent pas, la hauteur glisse
            Anim.Figer();
            omniSuggest = SuggestionsStables(SuggestionsMontrees(), new List<string> { "gentle mates", "gentle mates fortnite", "gentle mates valorant" }, 5);
            OmniRefresh();
            var apres = omni.Rows.Select(r => r.Kind + "|" + r.Title).ToList();
            var hs = new List<int> { omni.Height };
            int n = 0;
            for (; n < 30 && (omni.Height != OmniFin.Height || Anim.Anime((omni, "hauteur"))); n++) { Anim.Avancer(16); hs.Add(omni.Height); }
            Anim.Liberer();
            bool memes = avant.Count > 0 && apres.Take(avant.Count).SequenceEqual(avant);
            FC("suggestions du moteur reçues : les lignes déjà montrées gardent leur place", memes && apres.Count > avant.Count, $"{avant.Count} → {apres.Count} lignes");
            bool monte = hs.Zip(hs.Skip(1)).All(z => z.Second >= z.First);
            FC("… la hauteur glisse en 140 ms (9 images), sans retour en arrière, jusqu'à la bonne hauteur", hs[0] == h0 && n >= 8 && n <= 10 && monte && omni.Height == omni.PreferredHeight, $"{h0} → {omni.Height} px en {n} images");
            // nouvelle liste du moteur dans un autre ordre : les suggestions déjà montrées restent sur leur ligne
            var montrees = SuggestionsMontrees();
            var re = SuggestionsStables(montrees, new List<string> { "gentle mates valorant", "gentle mates shop", "gentle mates fortnite" }, 5);
            FC("suggestions dans un autre ordre : celles montrées gardent leur rang, la nouvelle s'ajoute à la fin",
                re.SequenceEqual(montrees.Where(m => m != "gentle mates").Concat(new[] { "gentle mates shop" })), string.Join(" · ", re));
            FCapture(omni, "8_propositions");
            // interruption : la liste se raccourcit pendant qu'elle grandit → repart de la hauteur courante
            Anim.Figer();
            omniSuggest = new();
            Saisir("gentle m");
            omniSuggest = new List<string> { "gentle mates", "gentle mates fortnite", "gentle mates valorant" };
            OmniRefresh();
            Anim.Avancer(48);
            int mi = omni.Height;
            omniSuggest = new();
            OmniRefresh();
            int juste = omni.Height;
            for (int i = 0; i < 30 && Anim.Anime((omni, "hauteur")); i++) Anim.Avancer(16);
            Anim.Liberer();
            FC("interrompue, la hauteur repart de là où elle est (aucun saut)", juste == mi && omni.Height == omni.PreferredHeight, $"{mi} → {juste} → {omni.Height}");
            // moins d'animations : la hauteur change d'un coup
            Anim.Force(false);
            omniSuggest = new List<string> { "gentle mates", "gentle mates fortnite" };
            OmniRefresh();
            FC("moins d'animations : la hauteur change d'un coup", omni.Height == omni.PreferredHeight && !Anim.Anime((omni, "hauteur")), $"{omni.Height} / {omni.PreferredHeight}");
            Anim.Force(null);
        }
        finally
        {
            HideOmni();
            omniTest = false; searchSuggest = sgWas; omniSuggest = new();
            settingAddress = true; addr.Box.Text = Cur?.View.CoreWebView2?.Source ?? ""; settingAddress = false;
            addrEdited = false;
            history.RemoveRange(stamp, history.Count - stamp);
        }
        await Task.Delay(100);
    }

    // ---------- Pages d'erreur sans éclair, rechargement au retour du réseau ----------
    async Task Finition_Erreurs()
    {
        await FNav("https://example.com/");
        var sain = Cur;
        await NewTab("https://lb-finition-introuvable.invalid/");
        var mort = Cur;
        var core = mort.View.CoreWebView2;
        async Task<string> JsA(string x) { try { return await core.ExecuteScriptAsync(x); } catch (Exception e) { return e.Message; } }
        bool repeinte = false;
        for (int i = 0; i < 80 && !repeinte; i++) { await Task.Delay(100); repeinte = await JsA("!!document.getElementById('lb-error')") == "true"; }
        var masque = await JsA("window.__lbMasque===1");
        var vis = await JsA("getComputedStyle(document.documentElement).visibility");
        var texte = await JsA("document.body.innerText");
        FC("page d'erreur : masquée dès sa création (avant le premier dessin), puis repeinte et visible", repeinte && masque == "true" && vis == "\"visible\"", $"repeinte {repeinte}, masquée au départ {masque}, visibilité {vis}");
        FC("… elle dit qu'elle se rechargera seule quand la connexion reviendra", texte.Contains("se rechargera seule"), texte.Length > 160 ? texte[..160] : texte);
        try { using var fs = System.IO.File.Create(System.IO.Path.Combine(ShotsDir, finNom + "_9_erreur.png")); await core.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png, fs); } catch { }
        // retour du réseau : seule la page inaccessible se recharge
        int departsMort = 0, departsSain = 0;
        void M(object o, Microsoft.Web.WebView2.Core.CoreWebView2NavigationStartingEventArgs e) => departsMort++;
        void Sn(object o, Microsoft.Web.WebView2.Core.CoreWebView2NavigationStartingEventArgs e) => departsSain++;
        core.NavigationStarting += M;
        var cs = sain.View.CoreWebView2; if (cs != null) cs.NavigationStarting += Sn;
        int n = ReseauRevenu();
        await FUntil(() => departsMort > 0, 3000);
        core.NavigationStarting -= M; if (cs != null) cs.NavigationStarting -= Sn;
        FC("réseau revenu : la page inaccessible se recharge seule, les autres onglets ne bougent pas", n >= 1 && departsMort >= 1 && departsSain == 0, $"{n} rechargée(s), départs {departsMort} / onglet sain {departsSain}");
        await Task.Delay(1500);
        CloseTab(tabs.IndexOf(mort));
        await Task.Delay(300);
    }

    // ---------- Épingler / désépingler animés ----------
    async Task Finition_Epingle()
    {
        int n0 = tabs.Count;
        await NewTab("https://example.com/?e1"); await NewTab("https://example.com/?e2"); await NewTab("https://example.com/?e3");
        await Task.Delay(1500);
        var t = tabs[^2]; int i = tabs.IndexOf(t);
        var voisin = tabs[^1];
        var r0 = strip.TabBounds(i); var v0 = strip.TabBounds(tabs.IndexOf(voisin));
        Anim.Figer();
        TogglePin(t);
        int j = tabs.IndexOf(t);
        var r1 = strip.TabBounds(j); var v1 = strip.TabBounds(tabs.IndexOf(voisin));
        var ws = new List<int> { r1.Width };
        int n = FImages(() => { ws.Add(strip.TabBounds(tabs.IndexOf(t)).Width); return strip.Epinglage.Tab == null; }, 40);
        for (int k = 0; k < 60 && Anim.Running > 0; k++) Anim.Avancer(16);
        var rf = strip.TabBounds(tabs.IndexOf(t)); var vf = strip.TabBounds(tabs.IndexOf(voisin));
        Anim.Liberer();
        FC("épingler : l'onglet part de là où il était dessiné (aucun saut)", t.Pinned && Math.Abs(r1.X - r0.X) <= 1 && Math.Abs(r1.Width - r0.Width) <= 1, $"avant {r0}, 1re image {r1}");
        FC("… sa largeur se resserre en 220 ms (14 images), sans retour en arrière, jusqu'à 40 px", n >= 13 && n <= 15 && ws.Zip(ws.Skip(1)).All(z => z.Second <= z.First) && rf.Width == S(40), $"{n} images, {r0.Width} → {rf.Width} px");
        FC("… le voisin qui change de place glisse depuis la sienne", Math.Abs(v1.X - v0.X) <= 1 && vf.X != v0.X, $"voisin {v0.X} → 1re image {v1.X} → {vf.X}");
        // désépingler, interrompu par un nouvel épinglage à mi-chemin : repart de ce qui est dessiné
        Anim.Figer();
        TogglePin(t);
        for (int k = 0; k < 6; k++) Anim.Avancer(16);
        var mi = strip.TabBounds(tabs.IndexOf(t));
        TogglePin(t);
        var re = strip.TabBounds(tabs.IndexOf(t));
        for (int k = 0; k < 60 && Anim.Running > 0; k++) Anim.Avancer(16);
        var fin = strip.TabBounds(tabs.IndexOf(t));
        Anim.Liberer();
        FC("désépingler puis réépingler en route : repart de la place dessinée, finit à 40 px", Math.Abs(re.X - mi.X) <= 1 && Math.Abs(re.Width - mi.Width) <= 1 && t.Pinned && fin.Width == S(40), $"en route {mi}, reprise {re}, fin {fin}");
        // moins d'animations : d'un coup
        Anim.Force(false);
        TogglePin(t);
        FC("moins d'animations : désépinglé d'un coup", !t.Pinned && strip.Epinglage.Tab == null && strip.TabBounds(tabs.IndexOf(t)).Width > S(40), $"{strip.TabBounds(tabs.IndexOf(t))}");
        Anim.Force(null);
        while (tabs.Count > n0) CloseTab(tabs.Count - 1);
        await Task.Delay(500);
    }

    // ---------- Rattacher une fenêtre : repère d'insertion ----------
    async Task Finition_Rattacher()
    {
        int n0 = tabs.Count;
        await NewTab("https://example.com/?r1"); await NewTab("https://example.com/?r2"); await NewTab("https://example.com/?r3");
        await Task.Delay(1200);
        var t = tabs[^1];
        DetachTab(tabs.Count - 1);
        await Task.Delay(600);
        var w = detached.LastOrDefault(x => x.Tab == t);
        FC("fenêtre sortie pour le test (hors écran)", w != null && !tabs.Contains(t), w == null ? "aucune" : w.Location.ToString());
        if (w == null) { while (tabs.Count > n0) CloseTab(tabs.Count - 1); return; }
        Point Entre(int i) { var a = strip.TabBounds(i); return strip.PointToScreen(new Point(a.Right - 2, a.Top + a.Height / 2)); } // fin de l'onglet i : le repère se pose après lui
        int cible = tabs.Count - 2; // lâché vers la fin de l'avant-dernier onglet : il revient après lui
        Anim.Figer();
        RepereSuivre(w, Entre(cible));
        var r1 = strip.Repere;
        int na = FImages(() => strip.Repere.A >= 1, 30);
        float xAttendu = strip.TabBounds(r1.Index ?? 0).Left;
        FC("au-dessus de la barre : le repère apparaît là où l'onglet reviendra, en fondu de 120 ms (8 images)", r1.Index == cible + 1 && Math.Abs(strip.Repere.X - xAttendu) <= 1 && na >= 7 && na <= 8, $"place {r1.Index}, x {strip.Repere.X} / {xAttendu}, {na} images");
        // il glisse vers une autre place
        RepereSuivre(w, Entre(0));
        float x0 = strip.Repere.X;
        int ng = FImages(() => !Anim.Anime((strip, "repere-x")), 30);
        FC("… il glisse vers une autre place en 100 ms (7 images), depuis sa position", Math.Abs(x0 - xAttendu) <= 1 && ng >= 6 && ng <= 7 && Math.Abs(strip.Repere.X - strip.TabBounds(1).Left) <= 1, $"{x0} → {strip.Repere.X} en {ng} images");
        // hors de la barre : il s'efface
        RepereSuivre(w, new Point(strip.PointToScreen(Point.Empty).X + 50, strip.PointToScreen(Point.Empty).Y + S(200)));
        int ns = FImages(() => strip.Repere.A <= 0, 30);
        FC("hors de la barre : le repère s'efface en 120 ms", strip.Repere.Index == null && ns >= 7 && ns <= 8, $"{ns} images");
        Anim.Liberer();
        // lâché sur la barre : l'onglet revient exactement à la place montrée
        RepereSuivre(w, Entre(cible));
        int montre = strip.Repere.Index ?? -1;
        strip.RepereInsertion(null);
        ReattachAt(w, Entre(cible));
        await Task.Delay(400);
        FC("lâchée : l'onglet revient à la place montrée par le repère", tabs.IndexOf(t) == montre, $"montré {montre}, rangé {tabs.IndexOf(t)}");
        // moins d'animations : il saute de place
        Anim.Force(false);
        Anim.Figer();
        strip.RepereInsertion(1); FImages(() => strip.Repere.A >= 1, 30);
        strip.RepereInsertion(2);
        bool saute = Math.Abs(strip.Repere.X - strip.TabBounds(2).Left) <= 1;
        strip.RepereInsertion(null); FImages(() => strip.Repere.A <= 0, 30);
        Anim.Liberer();
        Anim.Force(null);
        FC("moins d'animations : le repère saute de place (le fondu reste)", saute);
        while (tabs.Count > n0) CloseTab(tabs.Count - 1);
        await Task.Delay(400);
    }

    // ---------- Survol des onglets ----------
    async Task Finition_Survol()
    {
        int n0 = tabs.Count;
        await NewTab("https://example.com/?s1"); await NewTab("https://example.com/?s2"); await NewTab("https://example.com/?s3");
        await Task.Delay(1500);
        int a = tabs.Count - 3, b = tabs.Count - 2;
        tabs[a].Title = "Un titre d'onglet très long, pour voir s'il raccourcit au survol de la souris";
        strip.Invalidate();
        // fin de l'encre du titre (colonne la plus à droite) dans l'onglet a, hors de la croix
        int FinTitre()
        {
            using var bmp = new Bitmap(strip.Width, strip.Height);
            strip.DrawToBitmap(bmp, new Rectangle(Point.Empty, strip.Size));
            var r = strip.TabBounds(a); int cy = r.Top + r.Height / 2, fin = -1;
            for (int x = r.X + S(36); x < r.Right - S(36); x++)
            {
                var re = bmp.GetPixel(x, r.Top + S(4)); int lr = (re.R + re.G + re.B) / 3;
                for (int y = cy - S(5); y <= cy + S(5); y++) { var p = bmp.GetPixel(x, y); if (Math.Abs((p.R + p.G + p.B) / 3 - lr) > 40) { fin = x; break; } }
            }
            return fin;
        }
        int f0 = FinTitre();
        Anim.Figer();
        strip.SimulerSurvolOnglet(a);
        int ni = FImages(() => strip.SurvolDe(a) >= 1, 30);
        int f1 = FinTitre();
        FC("survol d'un onglet : pastille et croix en fondu de 120 ms (8 images)", ni >= 7 && ni <= 8, $"{ni} images");
        FC("… le titre garde sa longueur (place de la croix réservée)", f0 > 0 && Math.Abs(f1 - f0) <= 1, $"fin du titre {f0} → {f1} px");
        // la souris passe à l'onglet voisin : l'ancien s'efface en 180 ms pendant que le nouveau vient
        strip.SimulerSurvolOnglet(b);
        var ks = new List<float>();
        int no = FImages(() => { ks.Add(strip.SurvolDe(a)); return strip.SurvolDe(a) <= 0; }, 30);
        FC("en le quittant : la pastille s'efface en 180 ms (12 images), sans à-coup", no >= 11 && no <= 12 && ks.Zip(ks.Skip(1)).All(z => z.Second <= z.First) && strip.SurvolDe(b) >= 1, $"{no} images, voisin {strip.SurvolDe(b):0.00}");
        // retour en route : repart de ce qui est dessiné
        strip.SimulerSurvolOnglet(a);
        Anim.Avancer(16); Anim.Avancer(16);
        strip.SimulerSurvolOnglet(b);
        Anim.Avancer(32);
        float mi = strip.SurvolDe(a);
        strip.SimulerSurvolOnglet(a);
        float reprise = strip.SurvolDe(a);
        FC("la souris revient en route : le fondu repart de l'état courant (aucun saut)", mi > 0 && mi < 1 && Math.Abs(reprise - mi) < .01f, $"{mi:0.00} → {reprise:0.00}");
        strip.SimulerSurvolOnglet(-1);
        FImages(() => strip.SurvolDe(a) <= 0 && strip.SurvolDe(b) <= 0, 30);
        Anim.Liberer();
        // moins d'animations : les fondus restent, rien ne bouge
        Anim.Force(false);
        Anim.Figer();
        strip.SimulerSurvolOnglet(a);
        int nr = FImages(() => strip.SurvolDe(a) >= 1, 30);
        strip.SimulerSurvolOnglet(-1);
        FImages(() => strip.SurvolDe(a) <= 0, 30);
        Anim.Liberer();
        Anim.Force(null);
        FC("moins d'animations : le fondu de 120 ms reste", nr >= 7 && nr <= 8, $"{nr} images");
        while (tabs.Count > n0) CloseTab(tabs.Count - 1);
        await Task.Delay(400);
    }

    // ---------- Bulle de zoom, badge qui s'élargit ----------
    async Task Finition_Zoom()
    {
        await FNav("https://example.net/");
        ZoomStep(Cur, 0); await Task.Delay(300);
        Anim.Figer();
        SiteZoomKey(Keys.Control | Keys.Add);
        var k = CarteZoom;
        string titre1 = k?.Titre;
        var ws = new List<int> { zoomBadge.Width };
        bool champOk = true;
        int n = FImages(() => { ws.Add(zoomBadge.Width); champOk &= addr.Box.Right <= zoomBadge.Left + 1; return !Anim.Anime((zoomBadge, "largeur")); }, 30);
        FC("Ctrl + : la bulle de zoom s'ouvre sous le champ (Zoom : 110 %, −, +, Réinitialiser)", k is { Visible: true } && titre1 == "Zoom : " + LiteCore.SitePrefs.ZoomLabel(Cur.View.ZoomFactor) && k.IndexDe("−") >= 0 && k.IndexDe("+") >= 0 && k.IndexDe("Réinitialiser") >= 0,
            $"« {titre1} »");
        FC("… le badge s'élargit en 160 ms (10 images), le champ le suit à chaque image", ws[0] == 0 && n >= 9 && n <= 11 && ws.Zip(ws.Skip(1)).All(z => z.Second >= z.First) && zoomBadge.Width == zoomBadge.PreferredWidth && champOk, $"{n} images, {ws[0]} → {zoomBadge.Width} px");
        var champ = addr.RectangleToScreen(addr.ClientRectangle);
        FC("… la bulle est sous le champ, alignée à droite", k != null && Math.Abs(k.Right - champ.Right) <= 1 && k.Top >= champ.Bottom, $"{k?.Bounds} / champ {champ}");
        k.Cliquer(k.IndexDe("+"));
        FImages(() => !Anim.Anime((zoomBadge, "largeur")), 30);
        Anim.Liberer();
        FC("« + » dans la bulle : zoom suivant, le pourcentage suit", k.Titre == "Zoom : " + LiteCore.SitePrefs.ZoomLabel(Cur.View.ZoomFactor) && k.Titre != titre1 && zoomBadge.Text == LiteCore.SitePrefs.ZoomLabel(Cur.View.ZoomFactor), k.Titre);
        FCapture(k, "10_zoom");
        k.DelaiEcoule();
        await Task.Delay(300);
        FC("1,5 s sans geste : la bulle se ferme seule", !k.Visible);
        Anim.Figer();
        k.Cliquer(k.IndexDe("Réinitialiser"));
        int ns = FImages(() => !Anim.Anime((zoomBadge, "largeur")), 30);
        Anim.Liberer();
        FC("Réinitialiser : retour à 100 %, le badge se resserre en 120 ms puis part", LiteCore.SitePrefs.IsDefaultZoom(Cur.View.ZoomFactor) && !zoomBadge.Visible && ns >= 7 && ns <= 8, $"{ns} images");
        // moins d'animations : le badge vient d'un coup ; Échap ferme la bulle
        Anim.Force(false);
        SiteZoomKey(Keys.Control | Keys.Add);
        bool coup = zoomBadge.Visible && zoomBadge.Width == zoomBadge.PreferredWidth && !Anim.Anime((zoomBadge, "largeur"));
        bool echap = FinitionEchap() && !k.Visible;
        ZoomStep(Cur, 0);
        Anim.Force(null);
        FC("moins d'animations : le badge vient d'un coup ; Échap ferme la bulle", coup && echap && !zoomBadge.Visible, $"badge {zoomBadge.Width}, Échap {echap}");
        await Task.Delay(300);
    }

    // ---------- Ctrl+Maj+T garde l'historique ----------
    async Task Finition_Reouvrir()
    {
        int n0 = tabs.Count;
        await NewTab("https://example.com/?h1"); await Task.Delay(1500);
        var t = Cur; int place = tabs.IndexOf(t);
        await FNav("https://example.org/");
        await NewTab("https://example.com/?h2"); await Task.Delay(800); // un onglet après lui : la place compte
        SelectTab(place);
        bool retour0 = t.View.CoreWebView2?.CanGoBack == true;
        CloseTab(place);
        await Task.Delay(500);
        bool garde = OngletsGardes.Contains("https://example.org/") && !t.View.IsDisposed && !t.View.Visible;
        FC("onglet fermé : sa page est gardée, cachée (60 s, 3 au plus)", retour0 && garde, $"historique avant {retour0}, gardé {garde}");
        ReopenClosed();
        await Task.Delay(500);
        bool meme = Cur == t && tabs.IndexOf(t) == place && t.View.Visible && t.View.CoreWebView2?.CanGoBack == true && t.View.CoreWebView2.Source.StartsWith("https://example.org");
        FC("Ctrl+Maj+T : l'onglet revient tel quel, à sa place, avec son historique (Précédent marche)", meme && !OngletsGardes.Contains("https://example.org/"),
            $"même onglet {Cur == t}, place {tabs.IndexOf(t)}/{place}, Précédent {t.View.CoreWebView2?.CanGoBack}, {t.View.CoreWebView2?.Source}");
        // au-delà de 60 s : l'adresse seule, comme avant
        CloseTab(tabs.IndexOf(t));
        await Task.Delay(300);
        GardesExpirees();
        bool libere = t.View.IsDisposed;
        ReopenClosed();
        await Task.Delay(1500);
        FC("après 60 s : la page est libérée, Ctrl+Maj+T rouvre l'adresse seule", libere && Cur != t && Core?.Source?.StartsWith("https://example.org") == true, $"libérée {libere}, {Core?.Source}");
        // onglet privé : jamais gardé
        await NewTab("https://example.com/?prive", priv: true); await Task.Delay(1500);
        var p = Cur;
        CloseTab(tabs.IndexOf(p));
        await Task.Delay(300);
        FC("onglet privé : jamais gardé, libéré tout de suite", p.View.IsDisposed && !OngletsGardes.Any(u => u.Contains("prive")));
        while (tabs.Count > n0) CloseTab(tabs.Count - 1);
        GardesExpirees();
        await Task.Delay(300);
    }
}
