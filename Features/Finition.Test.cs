// Test hors écran « nom=finition » (5.4.0) : chaque geste corrigé de la passe « finition d'un vrai navigateur ».
// Pour chaque geste : état final, pas de saut de mise en page, durée et nombre d'images de l'animation (horloge Anim figée,
// pas de 16 ms : le compte ne dépend pas de la charge du PC), et mode « moins d'animations » (Anim.Force(false)).
// Aucune donnée réelle : dossier de test, pages example.*, rien ne bouge la souris (survols simulés sur le contrôle).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

partial class BrowserForm
{
    // aides du test (champs : le test tourne seul, sur le fil de l'interface)
    List<string> finR;
    string finNom;
    void FinSave() { try { File.WriteAllLines(Path.Combine(ShotsDir, finNom + ".txt"), finR); } catch { } }
    void FC(string what, bool ok, string d = "") { finR.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : "")); FinSave(); }
    void FI(string what) { finR.Add("INFO  " + what); FinSave(); }
    static async Task<bool> FUntil(Func<bool> f, int ms) { var w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { if (f()) return true; await Task.Delay(10); } return f(); }
    async Task FNav(string url) { var c = Core; if (c == null) return; c.Navigate(url); await FUntil(() => Cur?.Loading == false && Core?.Source?.StartsWith(url.TrimEnd('/')) == true, 8000); await Task.Delay(150); }
    /// Avance l'horloge figée par images de 16 ms jusqu'à ce que fini() soit vrai ; rend le nombre d'images.
    static int FImages(Func<bool> fini, int limite = 120) { int n = 0; while (!fini() && n < limite) { Anim.Avancer(16); n++; } return n; }
    void FCapture(Control c, string fichier)
    {
        try { using var b = new Bitmap(Math.Max(1, c.Width), Math.Max(1, c.Height)); c.DrawToBitmap(b, new Rectangle(Point.Empty, c.Size)); b.Save(Path.Combine(ShotsDir, finNom + "_" + fichier + ".png")); } catch { }
    }

    async Task FinitionTest(string name)
    {
        finR = new List<string>(); finNom = name;
        try
        {
            await Task.Delay(1500);
            await Finition_Onglets();
            await Finition_Chargement();
            await Finition_Recharger();
            await Finition_Favori();
            await FinitionSuite(); // Features/Finition.Test2.cs
        }
        catch (Exception ex) { FC("test finition sans exception", false, ex.ToString().Split('\n')[0]); }
        finally { Anim.Liberer(); Anim.Force(null); }
        FinSave();
    }

    // ---------- 1. Changement d'onglet sans saut au départ ----------
    async Task Finition_Onglets()
    {
        await NewTab("https://example.com/");
        await FUntil(() => Cur?.Loading == false, 8000);
        await NewTab("https://example.org/");
        await FUntil(() => Cur?.Loading == false, 8000);
        await Task.Delay(400);
        int a = tabs.Count - 2, b = tabs.Count - 1;
        SelectTab(b); await Task.Delay(300);
        Anim.Figer();
        var sw = Stopwatch.StartNew();
        SelectTab(a);
        var ms = sw.Elapsed.TotalMilliseconds;
        float k0 = strip.NeedleK;
        string titreAvant = Text;
        Anim.Avancer(0); // une image « tout de suite » : le travail lourd vient d'avoir lieu, l'aiguille doit partir de 0
        float k1 = strip.NeedleK;
        bool titreApres = Text.StartsWith(Cur.Title) || Text.Contains(Cur.Title);
        var trace = new List<string>(); int n = FImages(() => { trace.Add(strip.NeedleK.ToString("0.00")); return !Anim.Anime((strip, "needle")); }, 120); FI("aiguille image par image : " + string.Join(" ", trace)); // la courbe dépasse 1 en route (3 px au plus) : on attend la pose exacte
        Anim.Liberer();
        FC("onglet : l'aiguille part de 0 à la première image (pas de saut au départ)", k0 == 0 && k1 < .05f, $"{k0:0.00} puis {k1:0.00} · SelectTab {ms:0} ms");
        FC("onglet : l'aiguille se pose en 160 à 260 ms (10 à 17 images de 16 ms), sans dépasser 1 à la fin", n >= 9 && n <= 17 && Math.Abs(strip.NeedleK - 1) < .001f, $"{n} images");
        FC("onglet : titre de la fenêtre et bouclier mis à jour à l'image suivante", titreApres, $"« {titreAvant} » → « {Text} »");
        // moins d'animations : état final tout de suite
        Anim.Force(false);
        SelectTab(b);
        FC("onglet, moins d'animations : aiguille posée tout de suite", strip.NeedleSettled, $"{strip.NeedleK:0.00}");
        Anim.Force(null);
        await Task.Delay(100);
    }

    // ---------- 2. Un seul signe de chargement, fluide, qui ne redessine que sa zone ----------
    async Task Finition_Chargement()
    {
        var t = Cur;
        var zones = new List<Rectangle>();
        void Peint(object s, InvalidateEventArgs e) => zones.Add(e.InvalidRect); // hors écran, Windows ne peint pas : on suit les demandes de dessin
        await Task.Delay(300); // la barre est au repos
        Anim.Figer();
        t.Loading = true; t.Progress = .3f; t.ProgressTarget = .6f; t.ProgressAlpha = 1;
        strip.SpinAngle = 0;
        Tourner();
        strip.Invalidated += Peint;
        Anim.Avancer(16); Application.DoEvents(); zones.Clear();
        for (int i = 0; i < 31; i++) Anim.Avancer(16);
        float angle = strip.SpinAngle;
        strip.Invalidated -= Peint;
        FC("cadran : un tour par seconde, calculé sur le temps (500 ms = 180°)", Math.Abs(angle - (16 + 31 * 16) * .36f) < 1f || Math.Abs(angle - 31 * 16 * .36f) < 6f, $"{angle:0.0}°");
        int big = zones.Count(z => z.Width > S(40) || z.Height > S(40));
        FC("cadran : seule sa zone est redessinée (pas toute la bande)", zones.Count > 0 && big == 0, $"{zones.Count} dessins, {big} plus grands que le cadran · ex. {zones.FirstOrDefault()}");
        FC("cadran : 60 images par seconde (une image par pas de 16 ms)", zones.Count >= 25, $"{zones.Count} dessins en 31 pas");
        // la tête n'a plus de trotteuse : sous la barre d'outils, aucun pixel d'accent pendant le chargement
        var host = favBar.Visible ? (Control)favBar : toolbar;
        int accent = 0;
        using (var bmp = new Bitmap(host.Width, host.Height))
        {
            host.DrawToBitmap(bmp, new Rectangle(Point.Empty, host.Size));
            for (int x = 0; x < bmp.Width; x += 2) for (int y = Math.Max(0, bmp.Height - S(9)); y < bmp.Height; y++)
                { var p = bmp.GetPixel(x, y); if (Math.Abs(p.R - theme.Accent.R) + Math.Abs(p.G - theme.Accent.G) + Math.Abs(p.B - theme.Accent.B) < 60) accent++; }
        }
        FC("un seul signe : plus de trotteuse sous la tête pendant le chargement", accent == 0, $"{accent} pixels d'accent");
        FCapture(strip, "2_cadran");
        // moins d'animations : le cadran reste fixe (aiguille à midi) et rien ne tourne
        Anim.Force(false);
        Anim.Avancer(16);
        float a1 = strip.SpinAngle; Anim.Avancer(160); float a2 = strip.SpinAngle;
        FC("cadran, moins d'animations : fixe, aiguille à midi", a1 == 0 && a2 == 0, $"{a1:0} puis {a2:0}");
        Anim.Force(null);
        t.Loading = false; t.ProgressTarget = 1;
        FImages(() => !SpinOn, 200);
        FC("fin du chargement : plus rien ne tourne", !SpinOn && t.ProgressAlpha == 0, $"cadran {(SpinOn ? "en marche" : "arrêté")}, avancée {t.ProgressAlpha:0.00}");
        Anim.Liberer();
        strip.Invalidate();
        await Task.Delay(100);
    }

    // ---------- 3a. Recharger / arrêter : le bouton fait ce qu'il montrait ----------
    async Task Finition_Recharger()
    {
        var t = Cur;
        int departs = 0;
        void Depart(object s, Microsoft.Web.WebView2.Core.CoreWebView2NavigationStartingEventArgs e) => departs++;
        t.Loading = true; UpdateUi();
        reloadBtn.SimulerSurvol(true);
        bool arretAvant = reloadBtn.Glyph == Glyphs.Stop;
        t.Loading = false; UpdateUi(); // la page finit juste avant le clic
        bool garde = reloadBtn.Glyph == Glyphs.Stop;
        Core.NavigationStarting += Depart;
        InvokeOnClick(reloadBtn, new MouseEventArgs(MouseButtons.Left, 1, 4, 4, 0));
        await Task.Delay(600);
        Core.NavigationStarting -= Depart;
        FC("recharger / arrêter : « Arrêter » reste sous la souris quand la page finit", arretAvant && garde, $"{arretAvant} puis {garde}");
        FC("… et le clic arrête au lieu de relancer la page", departs == 0, $"{departs} navigation(s) lancée(s)");
        reloadBtn.SimulerSurvol(false);
        FC("… la souris partie, le bouton redevient « Actualiser »", reloadBtn.Glyph == Glyphs.Refresh, reloadBtn.Glyph == Glyphs.Refresh ? "Actualiser" : "Arrêter");
        // un clic sur « Actualiser » recharge bien
        departs = 0;
        Core.NavigationStarting += Depart;
        InvokeOnClick(reloadBtn, new MouseEventArgs(MouseButtons.Left, 1, 4, 4, 0));
        await FUntil(() => departs > 0, 3000);
        Core.NavigationStarting -= Depart;
        FC("… et « Actualiser » recharge", departs > 0, $"{departs}");
        await FUntil(() => Cur?.Loading == false, 8000);
    }

    // ---------- 3b. Ctrl+D : carte « Ajouté aux favoris », jamais d'effacement silencieux ----------
    async Task Finition_Favori()
    {
        await FNav("https://example.com/");
        RetirerFavori(Core.Source);
        int n0 = favorites.Count;
        Anim.Figer();
        FavoriGeste();
        Anim.Avancer(112);
        float pic = addr.Star.Echelle;
        int img = 7 + FImages(() => addr.Star.Echelle == 1, 40);
        Anim.Liberer();
        await Task.Delay(250);
        FC("Ctrl+D : la page est ajoutée, l'étoile se remplit", favorites.Count == n0 + 1 && addr.Star.Glyph == Glyphs.StarFill, $"{favorites.Count - n0} ajout(s)");
        FC("… l'étoile pulse (1 → 1,18 → 1) en 220 ms", pic > 1.15f && pic <= 1.181f && img >= 13 && img <= 15 && addr.Star.Echelle == 1, $"pic {pic:0.000}, {img} images");
        FC("… la carte « Ajouté aux favoris » s'ouvre sous l'étoile", CarteFavori is { Visible: true } && CarteFavori.Titre == "Ajouté aux favoris"
            && CarteFavori.IndexDe("Retirer") >= 0 && CarteFavori.IndexDe("Modifier") >= 0, $"« {CarteFavori?.Titre} » · {string.Join(", ", CarteFavori?.Boutons.Select(b => b.Libelle) ?? Array.Empty<string>())}");
        var sous = CarteFavori != null && CarteFavori.Top >= addr.PointToScreen(Point.Empty).Y + addr.Height && Math.Abs(CarteFavori.Right - addr.PointToScreen(new Point(addr.Width, 0)).X) <= 2;
        FC("… collée sous le champ, alignée à droite", sous, CarteFavori?.Bounds.ToString());
        await Task.Delay(250);
        if (CarteFavori != null) FCapture(CarteFavori, "3_favori");
        // Modifier : renommer
        CarteFavori.Cliquer(CarteFavori.IndexDe("Modifier"));
        bool saisie = CarteFavori.Saisie;
        CarteFavori.Champ.Text = "Exemple renommé";
        CarteFavori.ValiderSaisie(); // comme Entrée dans le champ (aucune touche envoyée au système)
        await Task.Delay(300);
        FC("Modifier : le nom se change dans la carte (Entrée valide)", saisie && favorites.Exists(f => f.Url == Core.Source && f.Title == "Exemple renommé") && CarteFavori is not { Visible: true },
            favorites.FirstOrDefault(f => f.Url == Core.Source).Title);
        // Ctrl+D sur un favori : la carte, jamais l'effacement
        FavoriGeste();
        await Task.Delay(250);
        FC("Ctrl+D sur un favori : rien n'est effacé, la carte « Dans tes favoris » s'ouvre", favorites.Count == n0 + 1 && CarteFavori is { Visible: true } && CarteFavori.Titre == "Dans tes favoris", $"{favorites.Count - n0} · « {CarteFavori?.Titre} »");
        CarteFavori.Cliquer(CarteFavori.IndexDe("Retirer"));
        await Task.Delay(250);
        FC("… « Retirer » l'enlève et ferme la carte", favorites.Count == n0 && CarteFavori is not { Visible: true } && addr.Star.Glyph == Glyphs.Star, $"{favorites.Count - n0}");
        // fermeture seule après 4 s sans la souris
        FavoriGeste();
        await Task.Delay(200);
        CarteFavori.DelaiEcoule();
        await Task.Delay(250);
        FC("la carte se ferme seule quand la souris ne vient pas", CarteFavori is not { Visible: true });
        // moins d'animations : pas d'impulsion
        RetirerFavori(Core.Source);
        Anim.Force(false);
        FavoriGeste();
        FC("moins d'animations : l'étoile se remplit sans impulsion", addr.Star.Echelle == 1 && favorites.Exists(f => f.Url == Core.Source), $"{addr.Star.Echelle:0.00}");
        Anim.Force(null);
        FinitionEchap();
        FC("Échap ferme la carte", CarteFavori is not { Visible: true });
        RetirerFavori(Core.Source);
        await Task.Delay(200);
    }
}
