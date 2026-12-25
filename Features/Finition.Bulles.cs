// 5.4.0 « finition » : info-bulles aux couleurs de la tête, à la place des bulles claires de Windows.
// Même usage que ToolTip (SetToolTip / GetToolTip) : les appels existants n'ont pas changé.
// Une seule petite bulle pour toute l'appli (fenêtre sans focus, transparente aux clics, ombre, coins arrondis de Windows 11,
// Figtree 9). Délai de 450 ms, puis 0 ms en passant d'un bouton à l'autre tant qu'une bulle vient d'être vue (comme Chrome).
// Fondu d'entrée de 120 ms, de sortie de 80 ms (fondus gardés en mouvement réduit, sans déplacement). Un clic la cache.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

sealed class Bulles : IDisposable
{
    /// Couleurs de la tête (posées par BrowserForm.ApplyTheme).
    public static Theme ThemeCourant = Theme.M8;
    public const int Delai = 450, Entree = 120, Sortie = 80, Grace = 400;

    readonly Dictionary<Control, string> textes = new();
    static BulleFenetre fenetre;
    static Control dessus;          // contrôle sous la souris (toutes instances confondues)
    static DateTime vueJusqua;      // une bulle visible jusqu'à cet instant : la suivante vient sans délai
    static readonly Timer attente = new() { Interval = Delai };
    static Bulles attendue;

    static Bulles() { attente.Tick += (_, _) => { attente.Stop(); attendue?.Montrer(); }; }

    public void SetToolTip(Control c, string texte)
    {
        if (c == null) return;
        if (!textes.ContainsKey(c))
        {
            c.MouseEnter += (_, _) => Entrer(c);
            c.MouseLeave += (_, _) => Sortir(c);
            c.MouseDown += (_, _) => { Cacher(); vueJusqua = DateTime.MinValue; };
            c.Disposed += (_, _) => { textes.Remove(c); if (dessus == c) { dessus = null; Cacher(); } };
        }
        textes[c] = texte ?? "";
        if (dessus != c) return;
        // le texte change sous la souris (zones d'un même contrôle : +, son, liste…) : la bulle suit tout de suite
        if (string.IsNullOrEmpty(texte)) { Cacher(); return; }
        if (fenetre is { Visible: true }) Montrer();
        else Programmer(c);
    }

    public string GetToolTip(Control c) => c != null && textes.TryGetValue(c, out var t) ? t : "";

    void Entrer(Control c)
    {
        dessus = c;
        if (string.IsNullOrEmpty(GetToolTip(c))) return;
        Programmer(c);
    }

    void Programmer(Control c)
    {
        attendue = this;
        attente.Stop();
        if (fenetre is { Visible: true } || DateTime.UtcNow < vueJusqua) { Montrer(); return; } // d'un bouton à l'autre : sans délai
        attente.Interval = Delai;
        attente.Start();
    }

    void Sortir(Control c)
    {
        if (dessus != c) return;
        dessus = null;
        attente.Stop();
        if (fenetre is { Visible: true }) vueJusqua = DateTime.UtcNow.AddMilliseconds(Grace);
        Cacher();
    }

    void Montrer()
    {
        var c = dessus;
        if (c == null || c.IsDisposed || !c.IsHandleCreated || !c.Visible) return;
        var texte = GetToolTip(c);
        if (string.IsNullOrEmpty(texte)) return;
        fenetre ??= new BulleFenetre();
        fenetre.Placer(c, texte, ThemeCourant);
        fenetre.Apparaitre();
    }

    static void Cacher() { attente.Stop(); fenetre?.Disparaitre(); }

    /// Tests : la bulle affichée (texte, bornes, opacité) ou null.
    public static (string Texte, Rectangle Bornes, double Opacite)? Affichee => fenetre is { Visible: true } f ? (f.Texte, f.Bounds, f.Opacity) : null;
    /// Tests : simule l'entrée / la sortie de la souris (aucun déplacement réel).
    public void SimulerEntree(Control c) => Entrer(c);
    public void SimulerSortie(Control c) => Sortir(c);
    /// Tests : le délai est écoulé.
    public static void DelaiEcoule() { if (attente.Enabled) { attente.Stop(); attendue?.Montrer(); } }
    public static bool EnAttente => attente.Enabled;

    public void Dispose()
    {
        if (attendue == this) { attente.Stop(); attendue = null; }
        textes.Clear();
    }
}

sealed class BulleFenetre : Form
{
    public string Texte { get; private set; } = "";
    Theme theme = Theme.M8;
    Font police;

    public BulleFenetre()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Opacity = 0;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
    }
    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80 | 0x20; cp.ClassStyle |= 0x20000; return cp; } // sans focus, hors Alt+Tab, transparente aux clics, ombre
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); try { Dwm.Round(Handle, small: true); } catch { } }
    protected override void Dispose(bool disposing) { if (disposing) police?.Dispose(); base.Dispose(disposing); }

    const TextFormatFlags Flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.WordBreak;

    /// Police de la bulle à l'échelle d'un écran (9 points à 96 ppp), en pixels : la même sur tous les écrans, à la bonne taille.
    internal static Font PolicePour(int dpi)
    {
        using var b = Polices.Ui(9f);
        return new Font(b.FontFamily, b.SizeInPoints * dpi / 72f, b.Style, GraphicsUnit.Pixel);
    }

    /// Taille de la bulle pour ce texte sur un écran de cette résolution (tests).
    internal static Size TaillePour(string texte, int dpi)
    {
        using var f = PolicePour(dpi);
        int px = 10 * dpi / 96, py = 6 * dpi / 96, max = 320 * dpi / 96;
        var sz = TextRenderer.MeasureText(texte, f, new Size(max, 0), Flags);
        return new Size(sz.Width + 2 * px, sz.Height + 2 * py);
    }

    int dpiPolice, margeX, margeY; // résolution de l'écran du contrôle survolé, et marges à cette échelle

    /// Pose le texte, la taille et la place : sous le contrôle (centrée sur lui, ou sur la souris pour une large bande),
    /// au-dessus s'il n'y a pas la place, toujours dans l'écran.
    public void Placer(Control c, string texte, Theme t)
    {
        theme = t; Texte = texte;
        // police et mesures à l'échelle de l'écran du contrôle (un écran à 150 % à côté d'un écran à 100 %)
        int dpi = c.DeviceDpi;
        if (police == null || dpiPolice != dpi) { police?.Dispose(); police = PolicePour(dpi); dpiPolice = dpi; }
        int px = 10 * dpi / 96, py = 6 * dpi / 96, max = 320 * dpi / 96;
        margeX = px; margeY = py;
        var sz = TextRenderer.MeasureText(texte, police, new Size(max, 0), Flags);
        var taille = new Size(sz.Width + 2 * px, sz.Height + 2 * py);
        var r = c.RectangleToScreen(c.ClientRectangle);
        int cx = r.Width > 3 * r.Height ? Cursor.Position.X : r.X + r.Width / 2;
        var ecran = Screen.FromRectangle(r).WorkingArea;
        int x = cx - taille.Width / 2, y = r.Bottom + c.LogicalToDeviceUnits(6);
        if (ecran.IntersectsWith(r)) // fenêtre hors de tout écran (tests hors écran) : rien à rattraper
        {
            x = Math.Clamp(x, ecran.Left + 4, Math.Max(ecran.Left + 4, ecran.Right - taille.Width - 4));
            if (y + taille.Height > ecran.Bottom) y = r.Top - taille.Height - c.LogicalToDeviceUnits(6);
        }
        Bounds = new Rectangle(x, y, taille.Width, taille.Height);
        BackColor = G.Mix(t.Bar, t.Text, .06f);
        Invalidate();
    }

    public void Apparaitre()
    {
        if (!Visible) { Opacity = 0; Show(); }
        double from = Opacity;
        Anim.Run(Bulles.Entree, k => Opacity = from + (1 - from) * k, () => Opacity = 1, Anim.OutCubic, key: (this, "bulle"), fade: true);
    }

    public void Disparaitre()
    {
        if (!Visible) return;
        double from = Opacity;
        Anim.Run(Math.Max(1, (int)(Bulles.Sortie * from)), k => Opacity = from * (1 - k), () => { Opacity = 0; Hide(); }, Anim.OutCubic, key: (this, "bulle"), fade: true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        using (var p = new Pen(theme.Hairline)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        if (police == null) return;
        TextRenderer.DrawText(g, Texte, police, new Rectangle(margeX, margeY, Width - 2 * margeX, Height - 2 * margeY), theme.Text, Flags);
    }
}
