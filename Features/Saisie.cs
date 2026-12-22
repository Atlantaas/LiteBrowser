// DA K2 · boutons des petites fenêtres (boîte de saisie « Prompt », ajustement des horaires) dessinés aux couleurs du thème,
// à la place des boutons Windows blancs (FlatStyle.System) qui juraient sur l'obsidienne. Coins de 6 px comme PillButton et la
// carte QR. Bouton principal plein accent, secondaire en contour ; survol, appui, focus clavier visible. Ce sont de vrais
// Button : AcceptButton (Entrée), CancelButton (Échap), Espace et DialogResult marchent comme avant.
// Barre de titre de la fenêtre aux couleurs de la tête (Dwm.Head). Test hors écran : « nom=saisie ».
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

sealed class BoutonTheme : Button
{
    readonly Theme t;
    /// Bouton principal (plein accent) ; sinon secondaire (contour).
    public bool Principal { get; }
    bool survol, appui;
    /// Tests hors écran : dessine l'anneau de focus sans que la fenêtre soit affichée.
    public bool FocusPourTest;
    GraphicsPath forme, anneau;

    public BoutonTheme(Theme theme, bool principal)
    {
        t = theme ?? Theme.M8;
        Principal = principal;
        Cursor = Cursors.Hand;
        UseVisualStyleBackColor = false;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    /// Survol (souris dessus) ; réglable par les tests.
    public bool Survol { get => survol; set { if (survol != value) { survol = value; Invalidate(); } } }

    void Jeter() { forme?.Dispose(); forme = null; anneau?.Dispose(); anneau = null; }
    protected override void OnResize(EventArgs e) { Jeter(); base.OnResize(e); }
    protected override void OnDpiChangedAfterParent(EventArgs e) { Jeter(); base.OnDpiChangedAfterParent(e); }
    protected override void Dispose(bool disposing) { if (disposing) Jeter(); base.Dispose(disposing); }

    protected override void OnMouseEnter(EventArgs e) { Survol = true; base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { survol = appui = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { appui = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { if (appui) { appui = false; Invalidate(); } base.OnMouseUp(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    /// Couleurs du moment : fond, contour (vide = aucun), texte.
    public (Color Fond, Color Contour, Color Texte) Couleurs()
    {
        if (Principal)
        {
            var fond = !Enabled ? G.Mix(t.Bar, t.Accent, .45f) : appui ? G.Mix(t.Accent, t.Text, .25f) : survol ? G.Mix(t.Accent, t.Text, .15f) : t.Accent;
            return (fond, Color.Empty, Enabled ? t.OnAccent : G.Mix(fond, t.OnAccent, .6f));
        }
        var f2 = appui ? G.Mix(t.Hover, t.Text, .08f) : survol ? t.Hover : t.Bar;
        var c2 = survol || appui ? G.Mix(t.FieldBorder, t.Text, .3f) : t.FieldBorder;
        return (f2, c2, Enabled ? t.Text : t.Sub);
    }

    public bool AnneauVisible => Enabled && (Focused || FocusPourTest);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? t.Bar);
        int rad = LogicalToDeviceUnits(6);
        forme ??= G.Round(new RectangleF(.5f, .5f, Width - 1.5f, Height - 1.5f), rad);
        var (fond, contour, texte) = Couleurs();
        using (var b = new SolidBrush(fond)) g.FillPath(b, forme);
        bool focus = AnneauVisible;
        if (Principal)
        {
            if (focus)
            {
                // focus clavier : anneau intérieur dans la couleur du texte (lisible sur l'accent), 3 px du bord
                float i = LogicalToDeviceUnits(3);
                anneau ??= G.Round(new RectangleF(i, i, Width - 1 - 2 * i, Height - 1 - 2 * i), Math.Max(2, rad - LogicalToDeviceUnits(2)));
                using var p = new Pen(t.OnAccent, Math.Max(1.5f, LogicalToDeviceUnits(2) * .75f));
                g.DrawPath(p, anneau);
            }
        }
        else
        {
            // contour 1 px ; focus clavier : contour d'accent de 2 px
            using var p = new Pen(focus ? t.Accent : contour, focus ? LogicalToDeviceUnits(2) : 1);
            if (focus) p.Alignment = PenAlignment.Inset;
            g.DrawPath(p, forme);
        }
        var r = ClientRectangle;
        if (appui) r.Offset(0, 1); // le texte s'enfonce d'un pixel
        TextRenderer.DrawText(g, Text, Font, r, texte, G.Center | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }
}

static class Saisie
{
    /// Barre de titre de la petite fenêtre aux couleurs de la tête (sombre sur l'obsidienne, albâtre en clair).
    public static void Habiller(Form f, Theme t)
    {
        f.HandleCreated += (_, _) => Dwm.Head(f, t, true);
        f.Activated += (_, _) => Dwm.Head(f, t, true);
        f.Deactivate += (_, _) => Dwm.Head(f, t, false);
    }
}

partial class BrowserForm
{
    // ================== Test hors écran : « nom=saisie » ==================

    async Task SaisieTest(string name)
    {
        var r = new List<string>();
        void C(string what, bool ok, string d = "") => r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : ""));
        static bool Proche(Color a, Color b, int tol = 6) => Math.Abs(a.R - b.R) <= tol && Math.Abs(a.G - b.G) <= tol && Math.Abs(a.B - b.B) <= tol;
        static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        static double Lum(Color c)
        {
            static double L(int v) { double s = v / 255.0; return s <= .03928 ? s / 12.92 : Math.Pow((s + .055) / 1.055, 2.4); }
            return .2126 * L(c.R) + .7152 * L(c.G) + .0722 * L(c.B);
        }
        static double Contraste(Color a, Color b) { double x = Lum(a), y = Lum(b); return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05); }
        // la fenêtre n'est jamais affichée : chaque contrôle est dessiné à sa place (comme le test « soucis »)
        Bitmap Rendu(Form f)
        {
            var pic = new Bitmap(f.ClientSize.Width, f.ClientSize.Height);
            using (var g = Graphics.FromImage(pic)) g.Clear(f.BackColor);
            foreach (Control c in f.Controls) c.DrawToBitmap(pic, c.Bounds);
            return pic;
        }
        try
        {
            const string ville = "Tape le nom de ta ville (ex. Metz, Paris, Lyon…)";
            foreach (var (th, nom) in new[] { (Theme.M8, "sombre"), (Theme.Light, "clair"), (Theme.Dark, "sombre_gris") })
            {
                using var f = Prompt.Create("Ville pour les horaires de prière", ville, th, "Valider", "Paris");
                f.PerformLayout();
                var btns = f.Controls.OfType<Button>().ToList();
                var ok = btns.OfType<BoutonTheme>().FirstOrDefault(b => b.Principal);
                var no = btns.OfType<BoutonTheme>().FirstOrDefault(b => !b.Principal);
                C($"{nom} · deux boutons dessinés aux couleurs du thème (plus de bouton Windows)", ok != null && no != null && btns.Count == 2 && btns.All(b => b.FlatStyle != FlatStyle.System),
                    string.Join(", ", btns.Select(b => b.GetType().Name + " « " + b.Text + " »")));
                if (ok == null || no == null) continue;
                C($"{nom} · Entrée = « Valider », Échap = « Annuler »", f.AcceptButton == ok && f.CancelButton == no && ok.DialogResult == DialogResult.OK && no.DialogResult == DialogResult.Cancel);

                // repos
                using (var pic = Rendu(f))
                {
                    pic.Save(Path.Combine(ShotsDir, $"{name}_{nom}.png"));
                    Color Px(Control c, int x, int y) => pic.GetPixel(c.Left + x, c.Top + y);
                    var okMid = Px(ok, 6, ok.Height / 2); var noMid = Px(no, 6, no.Height / 2); var noEdge = Px(no, no.Width / 2, 0);
                    C($"{nom} · principal plein accent ({Hex(th.Accent)})", Proche(okMid, th.Accent), Hex(okMid));
                    C($"{nom} · secondaire : fond de la fenêtre, contour 1 px ({Hex(th.FieldBorder)})", Proche(noMid, th.Bar) && Proche(noEdge, th.FieldBorder, 24), $"fond {Hex(noMid)} · contour {Hex(noEdge)}");
                    C($"{nom} · coins arrondis (le coin reste au fond de la fenêtre)", Proche(Px(ok, 0, 0), th.Bar, 30) && Proche(Px(no, 0, 0), th.Bar, 30), $"{Hex(Px(ok, 0, 0))} {Hex(Px(no, 0, 0))}");
                    double cOk = Contraste(th.OnAccent, th.Accent), cNo = Contraste(th.Text, th.Bar);
                    C($"{nom} · texte lisible (contraste ≥ 4,5:1)", cOk >= 4.5 && cNo >= 4.5, $"principal {cOk:0.0}:1 · secondaire {cNo:0.0}:1");
                    // le texte est bien dessiné : des pixels de la couleur du texte au milieu de chaque bouton
                    // encre : pixels qui s'éloignent nettement du fond du bouton vers la couleur du texte
                    int Encre(Control c, Color fond, Color col)
                    {
                        int n = 0;
                        for (int x = 8; x < c.Width - 8; x++) for (int y = 6; y < c.Height - 6; y++)
                        {
                            var p = pic.GetPixel(c.Left + x, c.Top + y);
                            if (Math.Abs(p.R - fond.R) + Math.Abs(p.G - fond.G) + Math.Abs(p.B - fond.B) > 90 && Math.Abs(p.R - col.R) + Math.Abs(p.G - col.G) + Math.Abs(p.B - col.B) < 200) n++;
                        }
                        return n;
                    }
                    int eOk = Encre(ok, th.Accent, th.OnAccent), eNo = Encre(no, th.Bar, th.Text);
                    C($"{nom} · les libellés sont dessinés", eOk > 30 && eNo > 30, $"{eOk} / {eNo} px d'encre");
                }

                // survol + focus clavier
                ok.FocusPourTest = true; no.Survol = true;
                using (var pic = Rendu(f))
                {
                    pic.Save(Path.Combine(ShotsDir, $"{name}_{nom}_survol_focus.png"));
                    var okMid = pic.GetPixel(ok.Left + 6, ok.Top + ok.Height / 2); var noMid = pic.GetPixel(no.Left + 6, no.Top + no.Height / 2);
                    var ring = pic.GetPixel(ok.Left + ok.Width / 2, ok.Top + ok.LogicalToDeviceUnits(3));
                    C($"{nom} · survol du secondaire : fond {Hex(th.Hover)}", Proche(noMid, th.Hover), Hex(noMid));
                    C($"{nom} · focus clavier visible : anneau intérieur sur le principal", Proche(ring, th.OnAccent, 70) && !Proche(ring, th.Accent, 20), Hex(ring));
                }
                ok.FocusPourTest = false; no.Survol = false;
                no.FocusPourTest = true;
                using (var pic = Rendu(f))
                {
                    // le plus proche de l'accent sur les 3 premières lignes (filet anticrénelé)
                    var edge = Enumerable.Range(0, 3).Select(y => pic.GetPixel(no.Left + no.Width / 2, no.Top + y))
                        .OrderBy(c => Math.Abs(c.R - th.Accent.R) + Math.Abs(c.G - th.Accent.G) + Math.Abs(c.B - th.Accent.B)).First();
                    C($"{nom} · focus clavier visible : contour d'accent de 2 px sur le secondaire", Proche(edge, th.Accent, 30), Hex(edge));
                }
                no.FocusPourTest = false;

                // Entrée et Échap appellent AcceptButton / CancelButton (Windows Forms) ; le clic de chaque bouton (Button.OnClick)
                // donne bien OK / Cancel à la fenêtre (la fenêtre n'est pas affichée : on appelle OnClick directement)
                var onClick = typeof(Button).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic);
                f.DialogResult = DialogResult.None;
                onClick.Invoke(f.AcceptButton, new object[] { EventArgs.Empty });
                var dEnter = f.DialogResult;
                f.DialogResult = DialogResult.None;
                onClick.Invoke(f.CancelButton, new object[] { EventArgs.Empty });
                var dEsc = f.DialogResult;
                C($"{nom} · Entrée (bouton par défaut) donne OK, Échap (bouton d'annulation) donne Annuler", dEnter == DialogResult.OK && dEsc == DialogResult.Cancel, $"{dEnter} / {dEsc}");
                f.DialogResult = DialogResult.None;
            }

            // les autres fenêtres qui utilisent la même boîte : rien de coupé, toujours deux boutons du thème
            foreach (var (titre, texte, okT) in new[] { ("Renommer le favori", "Nouveau nom :", "Renommer"), ("Bulle Focus", "Sites qui passent par la porte (séparés par des virgules) :", "Enregistrer"),
                ("Horaires de ta mosquée", "Colle le lien de ta mosquée sur Mawaqit (ex. mawaqit.net/fr/ma-mosquee).\nLaisse vide pour ouvrir Mawaqit et la chercher.", "Valider"),
                ("Ajouter une extension", "Colle le lien de l’extension sur le Chrome Web Store\n(ex. https://chromewebstore.google.com/detail/…)", "Ajouter") })
            {
                using var f = Prompt.Create(titre, texte, theme, okT, "");
                f.PerformLayout();
                var ok = f.Controls.OfType<BoutonTheme>().FirstOrDefault(b => b.Principal);
                int need = ok == null ? 0 : TextRenderer.MeasureText(ok.Text, ok.Font).Width;
                C($"« {titre} » : boutons du thème, libellé « {okT} » entier", ok != null && f.Controls.OfType<BoutonTheme>().Count() == 2 && need <= ok.Width - 8, $"{need} px pour {ok?.Width} px");
            }
            await Task.Yield();
        }
        catch (Exception ex) { C("le test a planté", false, ex.ToString()); }
        File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r);
    }
}
