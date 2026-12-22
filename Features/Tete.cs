// v5.0.3 « Chronographe » : la tête du navigateur ne fait plus qu'un bloc d'obsidienne,
// barre de titre Windows comprise (couleur de légende, texte et liseré teintés par DWM, Windows 11 ; sans effet sous Windows 10).
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class Dwm
{
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    const int BorderColor = 34, CaptionColor = 35, TextColor = 36, CornerPreference = 33;
    static int Ref(Color c) => c.R | c.G << 8 | c.B << 16;

    static void Set(IntPtr h, int attr, int v)
    {
        if (h == IntPtr.Zero) return;
        try { DwmSetWindowAttribute(h, attr, ref v, sizeof(int)); } catch { }
    }

    /// Barre de titre aux couleurs de la tête ; liseré d'accent sourd quand la fenêtre est active.
    public static void Head(Form f, Theme t, bool active)
    {
        if (f == null || !f.IsHandleCreated) return;
        Set(f.Handle, CaptionColor, Ref(t.Deep));
        Set(f.Handle, TextColor, Ref(active ? t.Text : t.Sub));
        Set(f.Handle, BorderColor, Ref(active ? G.Mix(t.Deep, t.Accent, .45f) : t.Hairline));
    }

    /// Coins arrondis de Windows 11 (et ombre du système) pour un menu, une bulle ou une petite fenêtre.
    public static void Round(IntPtr h, bool small = false) => Set(h, CornerPreference, small ? 3 : 2);
}

partial class BrowserForm
{
    bool headActive = true;

    void ApplyHead()
    {
        Dwm.Head(this, theme, headActive);
    }

    protected override void OnActivated(EventArgs e) { base.OnActivated(e); headActive = true; ApplyHead(); }
    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); headActive = false; ApplyHead(); }

    /// La trotteuse (barre de chargement) court sur le filet du bas de la tête : sous les favoris s'ils sont affichés, sinon sous les outils.
    Control HeadBottom => favBar.Visible ? favBar : toolbar;

    void PaintTrotteuse(Graphics g, Control host)
    {
        if (host != HeadBottom) return;
        int W = host.Width, H = host.Height;
        using (var p = new Pen(theme.Hairline)) g.DrawLine(p, 0, H - 1, W, H - 1);
        var t = Cur;
        if (t == null || t.ProgressAlpha <= 0 || t.Progress <= 0) return;
        int a = (int)(255 * Math.Clamp(t.ProgressAlpha, 0, 1));
        // graduations du cadran : un trait tous les 24 px, le long du rail
        {
            int step = S(24), th = S(3);
            using var tp = new Pen(Color.FromArgb(a, G.Mix(theme.Strip, theme.Sub, .45f)));
            for (int x = step; x < W; x += step) g.DrawLine(tp, x, H - 1 - th, x, H - 1);
        }
        int w = (int)(W * Math.Min(1, t.Progress)), h = Math.Max(2, S(2));
        // trait à 55 % : le rose plein reste à l'aiguille de l'onglet et au focus du champ ; seule la tête est pleine
        using (var b = new SolidBrush(Color.FromArgb(a * 55 / 100, theme.Accent))) g.FillRectangle(b, 0, H - h, w, h);
        // tête de l'aiguille : un trait vertical de 2 × 6 px au bout du remplissage
        if (w > S(4) && t.Progress < 0.999f)
            using (var b = new SolidBrush(Color.FromArgb(a, theme.Accent))) g.FillRectangle(b, w - h, H - S(7), h, S(7));
    }

    void InvalidateTrotteuse()
    {
        strip.InvalidateNeedle(); // l'aiguille de l'onglet actif se remplit avec le chargement
        var host = HeadBottom;
        host.Invalidate(new Rectangle(0, host.Height - S(9), host.Width, S(9)));
    }
    /// Un menu arrive en glissant de 6 px vers sa place (140 ms) ; seule la position bouge, jamais la taille.
    static void SlideIn(ToolStripDropDown m)
    {
        m.Opened += (_, _) =>
        {
            if (!Anim.On) return;
            var end = m.Location;
            int dy = m.LogicalToDeviceUnits(6);
            Anim.Run(140, k =>
            {
                if (m.IsDisposed || !m.Visible) return;
                m.Location = new Point(end.X, end.Y - (int)Math.Round(dy * (1 - k)));
            }, () => { if (!m.IsDisposed && m.Visible) m.Location = end; }, Anim.OutCubic, key: (m, "slide"));
        };
    }

    /// Nourrit l'affichage lisible du champ d'adresse (hôte / chemin / puce) à partir de l'adresse de l'onglet.
    void ShowAddress(string src, bool home, bool local)
    {
        string box = addr.Box.Text;
        if (home || string.IsNullOrEmpty(box)) { addr.ShowUrl(box, "", "", null, false); return; }
        if (local)
        {
            var alias = LocalAlias(src) ?? "";
            string name = alias.StartsWith("litebrowser://historique") ? "Historique"
                : alias.StartsWith("litebrowser://favoris") ? "Favoris"
                : alias.StartsWith("litebrowser://multistream") ? "Multistream"
                : alias.StartsWith("litebrowser://reglages") ? "Réglages"
                : alias.Length > 0 ? alias : Cur?.Title ?? "Page intégrée";
            if (name.StartsWith("Bulle Focus", StringComparison.Ordinal) && !FocusOn && CurfewApplies) name = "Couvre-feu" + name[11..]; // même porte, autre raison
            else if (name.StartsWith("Bulle Focus", StringComparison.Ordinal) && !FocusOn && focusAlways) name = "Porte de la journée" + name[11..]; // Jury J2 : même nom que l'onglet de la porte
            string rest = "";
            int dot = name.IndexOf(" · ", StringComparison.Ordinal);
            if (dot > 0) { rest = name[dot..]; name = name[..dot]; }
            addr.ShowUrl(box, name, rest, "LiteBrowser", name == "Couvre-feu"); // couvre-feu : puce ocre (le soir), pas le rose
            return;
        }
        string s = box;
        string chip = null; bool warn = false;
        if (src.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) { chip = "Non sécurisé"; warn = true; }
        else if (src.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) chip = "Fichier";
        else if (!src.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) { addr.ShowUrl(box, "", "", null, false); return; }
        int sch = s.IndexOf("://", StringComparison.Ordinal);
        if (sch >= 0 && sch < 12) s = s[(sch + 3)..];
        int end = s.IndexOfAny(new[] { '/', '?', '#' });
        string host = end < 0 ? s : s[..end], tail = end < 0 ? "" : s[end..];
        if (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) host = host[4..];
        if (tail == "/") tail = "";
        addr.ShowUrl(box, host, tail, chip, warn);
    }
}
