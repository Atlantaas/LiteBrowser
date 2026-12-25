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
        // 5.4.0 : plus de trotteuse de chargement ici : un seul signe, le cadran de l'onglet (BrowserForm.Tourner)
    }
    // (Zaki L3 · C7 : le glissement des menus est remplacé par l'apparition depuis le bouton, Features/Apparition.cs)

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
