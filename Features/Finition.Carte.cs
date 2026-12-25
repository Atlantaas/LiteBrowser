// 5.4.0 « finition » : petite carte sous un bouton de la tête (favori ajouté, téléchargements…), dans le style de la tête.
// Fenêtre sans bord qui ne prend pas le focus en s'ouvrant (la page garde le clavier), coins arrondis de Windows 11,
// filet de 1 px, titre en Lora, boutons en pilule. Elle se ferme seule quelques secondes après que la souris l'a quittée,
// sauf pendant une saisie. Apparition depuis le bouton (Apparition.Ouvrir) et sortie en fondu (Apparition.Fermer).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

sealed class CarteFinition : Form
{
    public sealed class Bouton
    {
        public string Libelle; public bool Principal; public Action Faire;
        internal Rectangle Zone;
    }

    public string Titre = "", Texte = "", Note = "";
    /// Glyphe à gauche du titre (police d'icônes), ou null.
    public string Glyphe;
    public readonly List<Bouton> Boutons = new();
    /// Champ de saisie posé à la place du texte (Modifier) ; null tant qu'il n'a pas servi.
    public TextBox Champ { get; private set; }
    public bool Saisie => Champ is { Visible: true };
    /// Fermeture seule : délai après le départ de la souris (ms). 0 = jamais.
    public int FermeApresMs = 4000;
    /// Largeur de la carte (pixels logiques).
    public int Largeur = 320;
    /// Demande de fermeture (délai écoulé, Échap dans le champ…). L'appelant cache la carte.
    public event Action Fermer;
    /// Saisie validée (Entrée) : le nouveau texte.
    public event Action<string> Valide;
    /// Dessin en plus sous le texte (anneau de téléchargement…) : zone réservée de HauteurExtra px logiques.
    public Action<Graphics, Rectangle> DessinExtra;
    public int HauteurExtra;

    readonly Font icones;
    Font fTitre, fTexte, fNote, fBouton;
    Theme theme = Theme.M8;
    int survol = -1;
    readonly Timer garde = new() { Interval = 40 }; // assez vif pour voir un clic dans la page (le moteur ne nous le signale pas)
    /// Tests : état du bouton de la souris et sa place, sans toucher à la vraie souris.
    internal static Func<(bool Bas, Point Pos)> SourisTest;
    DateTime vueDedans = DateTime.UtcNow;
    Rectangle zoneTexte;
    Rectangle ancre;          // le bouton qui a ouvert la carte : un clic dessus est le sien (il la referme lui-même)
    bool basAvant;            // bouton de la souris enfoncé à l'image d'avant
    string texteAvant = "";   // texte du champ quand « Modifier » l'a ouvert

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
    static bool BoutonBas() => (GetAsyncKeyState(0x01) & 0x8000) != 0 || (GetAsyncKeyState(0x02) & 0x8000) != 0 || (GetAsyncKeyState(0x04) & 0x8000) != 0;
    (bool Bas, Point Pos) Souris() => SourisTest?.Invoke() ?? (BoutonBas(), Cursor.Position);

    /// Clic ailleurs (dans la page, une autre fenêtre) ou clavier parti : la carte se ferme, en gardant le texte tapé s'il a changé.
    void Dehors()
    {
        if (!Visible) return;
        if (Saisie && Champ.Text != texteAvant) Valide?.Invoke(Champ.Text);
        else Fermer?.Invoke();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (Saisie) BeginInvoke(new Action(() => { if (Visible && !ContainsFocus) Dehors(); }));
    }

    public CarteFinition(Font icones, string nom)
    {
        this.icones = icones;
        AccessibleName = nom;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        KeyPreview = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Polices_();
        garde.Tick += (_, _) => Garde();
    }

    void Polices_()
    {
        fTitre = Polices.Titre(11.5f); fTexte = Polices.Ui(9.5f); fNote = Polices.Ui(8.5f); fBouton = Polices.Ui(9f, semi: true);
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x80; cp.ClassStyle |= 0x20000; return cp; } // WS_EX_TOOLWINDOW, CS_DROPSHADOW
    }
    const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;
    protected override void WndProc(ref Message m)
    {
        // un clic sur un bouton ne vole pas le clavier à la page ; seul le champ de saisie active la carte
        if (m.Msg == WM_MOUSEACTIVATE && !Saisie) { m.Result = (IntPtr)MA_NOACTIVATE; return; }
        base.WndProc(ref m);
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); try { Dwm.Round(Handle); } catch { } }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { garde.Dispose(); fTitre?.Dispose(); fTexte?.Dispose(); fNote?.Dispose(); fBouton?.Dispose(); }
        base.Dispose(disposing);
    }

    int Sc(int v) => LogicalToDeviceUnits(v);

    /// Pose le contenu et la taille (à rappeler après un changement de texte ou de boutons).
    public void Poser(Theme t)
    {
        theme = t;
        BackColor = t.Bar;
        int w = Sc(Largeur), pad = Sc(16), y = pad;
        y += Math.Max(TextRenderer.MeasureText("Ag", fTitre).Height, Sc(20)) + Sc(6);
        int th = string.IsNullOrEmpty(Texte) ? 0 : TextRenderer.MeasureText(Texte, fTexte, new Size(w - 2 * pad, 0), TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis).Height;
        th = Math.Min(th, Sc(40));
        zoneTexte = new Rectangle(pad, y, w - 2 * pad, Math.Max(th, Saisie ? Sc(26) : 0));
        y += zoneTexte.Height + (zoneTexte.Height > 0 ? Sc(4) : 0);
        if (!string.IsNullOrEmpty(Note)) y += TextRenderer.MeasureText(Note, fNote).Height + Sc(2);
        if (HauteurExtra > 0) y += Sc(HauteurExtra) + Sc(6);
        y += Sc(10);
        int bh = Sc(30), x = w - pad;
        for (int i = Boutons.Count - 1; i >= 0; i--)
        {
            var b = Boutons[i];
            int bw = TextRenderer.MeasureText(b.Libelle, fBouton).Width + Sc(24);
            x -= bw;
            b.Zone = new Rectangle(x, y, bw, bh);
            x -= Sc(8);
        }
        if (Boutons.Count > 0) y += bh;
        Size = new Size(w, y + pad);
        if (Champ != null) Champ.SetBounds(zoneTexte.X + Sc(8), zoneTexte.Y + (zoneTexte.Height - Champ.PreferredHeight) / 2, zoneTexte.Width - Sc(16), Champ.PreferredHeight);
        Invalidate();
    }

    /// Montre le champ de saisie à la place du texte, rempli et sélectionné, et donne le clavier à la carte.
    public void Modifier(string valeur)
    {
        if (Champ == null)
        {
            Champ = new TextBox { BorderStyle = BorderStyle.None, Font = fTexte, AccessibleName = "Nom du favori" };
            Champ.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Valide?.Invoke(Champ.Text); }
                else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; Fermer?.Invoke(); }
            };
            Controls.Add(Champ);
        }
        Champ.BackColor = theme.Field; Champ.ForeColor = theme.Text;
        Champ.Text = valeur;
        texteAvant = valeur;
        Champ.Visible = true;
        Poser(theme);
        if (Owner != null && (Owner.ContainsFocus || Form.ActiveForm == Owner)) Activate(); // jamais de vol du clavier à une autre appli
        Champ.Focus();
        Champ.SelectAll();
    }

    /// La carte de tête ouverte : une seule à la fois (en ouvrir une ferme l'autre).
    static CarteFinition courante;

    public void Ouvrir(IWin32Window proprio, Rectangle boutonEcran)
    {
        if (courante != null && courante != this && !courante.IsDisposed && courante.Visible) courante.Dehors(); // garde un nom en cours de saisie
        courante = this;
        vueDedans = DateTime.UtcNow;
        ancre = boutonEcran;
        basAvant = Souris().Bas; // un bouton déjà enfoncé (le clic qui ouvre) ne compte pas
        if (Champ != null) Champ.Visible = false;
        Poser(theme);
        if (!Visible)
        {
            Opacity = 0;
            Show(proprio);
            Apparition.Ouvrir(this, boutonEcran, proprio, Sc(8));
        }
        else Invalidate();
        garde.Start();
    }

    public void Cacher(IWin32Window proprio)
    {
        garde.Stop();
        if (!Visible) return;
        Apparition.Fermer(this, proprio);
        Hide();
    }

    void Garde()
    {
        if (!Visible) { garde.Stop(); return; }
        var (bas, pos) = Souris();
        bool clic = bas && !basAvant;
        basAvant = bas;
        if (clic && !Bounds.Contains(pos) && !ancre.Contains(pos)) { Dehors(); return; }
        if (Saisie || Bounds.Contains(pos)) { vueDedans = DateTime.UtcNow; return; }
        if (FermeApresMs > 0 && (DateTime.UtcNow - vueDedans).TotalMilliseconds > FermeApresMs) Fermer?.Invoke();
    }

    /// Comme Entrée dans le champ (tests : aucune touche envoyée au système).
    public void ValiderSaisie() { if (Saisie) Valide?.Invoke(Champ.Text); }

    /// Un geste vient d'avoir lieu : le délai de fermeture repart de maintenant.
    public void Prolonger() => vueDedans = DateTime.UtcNow;

    /// Tests : fait comme si le délai était écoulé.
    public void DelaiEcoule() { vueDedans = DateTime.MinValue; Garde(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(theme.Bar);
        using (var p = new Pen(theme.Hairline)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        int pad = Sc(16), y = pad, x = pad;
        int hTitre = Math.Max(TextRenderer.MeasureText("Ag", fTitre).Height, Sc(20));
        if (Glyphe != null)
        {
            TextRenderer.DrawText(g, Glyphe, icones, new Rectangle(x, y, Sc(20), hTitre), theme.Accent, G.Center);
            x += Sc(26);
        }
        TextRenderer.DrawText(g, Titre, fTitre, new Rectangle(x, y, Width - x - pad, hTitre), theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        if (Saisie)
        {
            using var b = new SolidBrush(theme.Field);
            using var p = new Pen(theme.Accent);
            using var gp = G.Round(new RectangleF(zoneTexte.X + .5f, zoneTexte.Y + .5f, zoneTexte.Width - 1, zoneTexte.Height - 1), Sc(6));
            g.FillPath(b, gp); g.DrawPath(p, gp);
        }
        else if (!string.IsNullOrEmpty(Texte))
            TextRenderer.DrawText(g, Texte, fTexte, zoneTexte, theme.Text, TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        int yn = zoneTexte.Bottom + (zoneTexte.Height > 0 ? Sc(4) : 0);
        if (!string.IsNullOrEmpty(Note))
        {
            int hn = TextRenderer.MeasureText(Note, fNote).Height;
            TextRenderer.DrawText(g, Note, fNote, new Rectangle(pad, yn, Width - 2 * pad, hn), theme.Sub, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            yn += hn + Sc(2);
        }
        if (HauteurExtra > 0) DessinExtra?.Invoke(g, new Rectangle(pad, yn + Sc(2), Width - 2 * pad, Sc(HauteurExtra)));
        for (int i = 0; i < Boutons.Count; i++)
        {
            var bt = Boutons[i];
            var fond = bt.Principal ? (survol == i ? G.Mix(theme.Accent, theme.Text, .12f) : theme.Accent) : (survol == i ? theme.Hover : G.Mix(theme.Bar, theme.Hover, .55f));
            using var b = new SolidBrush(fond);
            using var gp = G.Round(new RectangleF(bt.Zone.X, bt.Zone.Y, bt.Zone.Width, bt.Zone.Height), Sc(8));
            g.FillPath(b, gp);
            TextRenderer.DrawText(g, bt.Libelle, fBouton, bt.Zone, bt.Principal ? theme.OnAccent : theme.Text, G.Center);
        }
    }

    int BoutonEn(Point p) { for (int i = 0; i < Boutons.Count; i++) if (Boutons[i].Zone.Contains(p)) return i; return -1; }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int s = BoutonEn(e.Location);
        Cursor = s >= 0 ? Cursors.Hand : Cursors.Default;
        if (s != survol) { survol = s; Invalidate(); }
    }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (survol != -1) { survol = -1; Invalidate(); } }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        int s = BoutonEn(e.Location);
        if (s >= 0) Cliquer(s);
    }
    /// Actionne le bouton n° i (souris ou tests).
    public void Cliquer(int i) { if (i >= 0 && i < Boutons.Count) Boutons[i].Faire?.Invoke(); }
    public int IndexDe(string libelle) => Boutons.FindIndex(b => b.Libelle == libelle);
}
