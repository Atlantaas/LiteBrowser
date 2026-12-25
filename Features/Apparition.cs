// Passe « Inégalable », lot 3 · C7 : la palette, le menu « … » (et tous les menus), la carte QR et la carte d'onglet
// apparaissent depuis leur bouton : opacité et échelle 0,96 → 1, origine sur le bouton, 180 ms (0.23, 1, 0.32, 1).
// Elles se ferment en 120 ms, opacité seule. Échap pendant l'ouverture : la fermeture part de l'état courant.
// Réduire les animations : fondu de 120 ms, sans échelle.
//
// Pourquoi un « fantôme » : une fenêtre WinForms ne sait pas se dessiner à l'échelle. Changer sa taille à chaque image refait
// sa mise en page (les lignes d'un menu ne rétrécissent pas : elles sont coupées) et coûte un redimensionnement de fenêtre par
// image. Ici la vraie fenêtre est posée tout de suite à sa place, vraie et cliquable (la page n'attend jamais), mais
// transparente ; une fenêtre fantôme, transparente aux clics, montre son image à l'échelle (UpdateLayeredWindow, alpha par
// pixel). L'image est prise une fois à l'ouverture ; à chaque image : une copie à l'échelle dans une mémoire gardée, aucune
// allocation. À la fin, la vraie fenêtre reprend son opacité et le fantôme disparaît : l'état final est le même sans mouvement.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class Apparition
{
    public const int Ouverture = 180, Fermeture = 120, Reduit = 120;
    public const float EchelleDepart = .96f;
    /// Courbe d'arrivée (0.23, 1, 0.32, 1) : part vite, se pose en douceur.
    public static float Courbe(float t) => Anim.Bezier(.23f, 1f, .32f, 1f, t);

    sealed class Etat
    {
        public Fantome F;
        public float A, S = 1;   // opacité et échelle montrées
        public PointF O;         // origine de l'échelle, dans la fenêtre
        public bool Ouvre;       // vrai pendant l'ouverture, faux pendant la fermeture
        public Anim.Tween Tw;
        public Rectangle Bornes;
        public int Rayon;
        public float Glisse, Dy; // 5.4.0 : cartes posées sur la page (OuvrirEnfant) : marge du haut et décalage vertical montré
    }
    static readonly Dictionary<Control, Etat> etats = new();

    /// Mesure (test « apparition ») : la plus longue image du fantôme (copie à l'échelle + mise à l'écran), en ms.
    public static double PireImageMs;
    public static int Images;

    static Etat De(Control c)
    {
        if (!etats.TryGetValue(c, out var e))
        {
            etats[c] = e = new Etat();
            c.Disposed += (_, _) => { if (etats.Remove(c, out var x)) { x.Tw?.Cancel(); x.F?.Dispose(); } };
        }
        return e;
    }

    static double Opacite(Control c) => c is Form f ? f.Opacity : c is ToolStripDropDown d ? d.Opacity : 1;
    static void Opacite(Control c, double v)
    {
        if (c.IsDisposed) return;
        if (c is Form f) { if (f.Opacity != v) f.Opacity = v; }
        else if (c is ToolStripDropDown d && d.Opacity != v) d.Opacity = v;
    }

    /// Vrai pendant l'ouverture ou la fermeture (le fantôme est à l'écran).
    public static bool EnCours(Control c) => etats.TryGetValue(c, out var e) && e.Tw is { Finished: false };
    public static bool Ouvre(Control c) => EnCours(c) && etats[c].Ouvre;
    /// Ce que montre le fantôme (tests) : opacité et échelle.
    public static (float A, float S) Montre(Control c) => etats.TryGetValue(c, out var e) ? (e.A, e.S) : (0, 1);

    /// Le point du bord de la fenêtre le plus proche du bouton (coordonnées de la fenêtre).
    public static PointF Origine(Rectangle fenetre, Rectangle bouton)
    {
        float cx = Math.Clamp(bouton.Left + bouton.Width / 2f, fenetre.Left, fenetre.Right) - fenetre.Left;
        float cy = Math.Clamp(bouton.Top + bouton.Height / 2f, fenetre.Top, fenetre.Bottom) - fenetre.Top;
        if (bouton.Bottom <= fenetre.Top + 1) cy = 0;
        else if (bouton.Top >= fenetre.Bottom - 1) cy = fenetre.Height;
        return new PointF(cx, cy);
    }

    /// La fenêtre (déjà à sa place, Visible) apparaît depuis le bouton. rayon : coins arrondis de la fenêtre (px), 0 = carrés.
    public static void Ouvrir(Control cible, Rectangle boutonEcran, IWin32Window proprio, int rayon)
    {
        if (cible == null || cible.IsDisposed || !cible.Visible) return;
        var e = De(cible);
        var b = cible.Bounds; // fenêtre de premier niveau : coordonnées de l'écran
        if (b.Width <= 0 || b.Height <= 0) { Opacite(cible, 1); return; }
        // reprise d'une fermeture en cours : on repart de ce qui se voit
        bool reprise = e.Tw is { Finished: false } && !e.Ouvre && e.F is { Visible: true };
        float a0 = reprise ? e.A : 0, s0 = reprise ? e.S : EchelleDepart;
        e.Tw?.Cancel();
        e.Ouvre = true;
        e.Rayon = rayon;
        Opacite(cible, 0);
        if (!Anim.On)
        {
            // réduire les animations : la vraie fenêtre en fondu de 120 ms, sans échelle
            e.F?.Hide();
            float r0 = reprise ? a0 : 0;
            e.Tw = Anim.Run(Reduit, k => { e.A = r0 + (1 - r0) * k; Opacite(cible, e.A); }, () => { e.A = 1; Opacite(cible, 1); }, Anim.OutCubic, key: (cible, "apparition"), fade: true);
            return;
        }
        if (!reprise || e.Bornes != b)
        {
            var img = new Bitmap(b.Width, b.Height, PixelFormat.Format32bppArgb);
            try { cible.DrawToBitmap(img, new Rectangle(Point.Empty, b.Size)); }
            catch { img.Dispose(); Opacite(cible, 1); return; }
            e.F ??= new Fantome();
            e.F.Preparer(img, b, rayon);
            e.Bornes = b;
        }
        e.Glisse = 0; e.Dy = 0;
        e.O = Origine(b, boutonEcran);
        e.A = a0; e.S = s0;
        if (!e.F.Montrer(proprio, b)) { Opacite(cible, 1); return; }
        e.Tw = Anim.Run(Ouverture, k =>
        {
            if (cible.IsDisposed || !cible.Visible || cible.Bounds != e.Bornes) { Poser(cible, e); return; } // la fenêtre a bougé : état final
            e.A = a0 + (1 - a0) * k; e.S = s0 + (1 - s0) * k;
            Peindre(e);
        }, () => Poser(cible, e), Courbe, key: (cible, "apparition"), fade: true);
    }

    /// L'état final tout de suite (la palette reçoit une frappe : elle ne s'anime plus).
    public static void Finir(Control cible)
    {
        if (cible == null || !etats.TryGetValue(cible, out var e) || e.Tw is not { Finished: false } || !e.Ouvre) return;
        e.Tw.Cancel();
        Poser(cible, e);
    }

    static void Poser(Control cible, Etat e)
    {
        e.Tw?.Cancel();
        e.A = 1; e.S = 1;
        Opacite(cible, 1); // la vraie fenêtre d'abord, puis le fantôme s'en va : aucune image sans rien
        e.F?.Hide();
    }

    /// La fenêtre se ferme (à appeler juste avant ou juste après l'avoir cachée) : son image s'efface en 120 ms, opacité seule,
    /// depuis ce qui se voit (Échap pendant l'ouverture : depuis l'opacité et l'échelle du moment).
    public static void Fermer(Control cible, IWin32Window proprio)
    {
        if (cible == null || cible.IsDisposed) return;
        var e = De(cible);
        bool enCours = e.Tw is { Finished: false } && e.F is { Visible: true };
        float a0, s0 = enCours ? e.S : 1;
        var b = cible.Bounds;
        if (enCours) a0 = e.A;
        else
        {
            a0 = e.Tw is { Finished: false } ? e.A : (float)Opacite(cible); // réduit : le fondu de la vraie fenêtre en cours
            if (a0 <= .02f || b.Width <= 0 || b.Height <= 0) { e.Tw?.Cancel(); return; }
            var img = new Bitmap(b.Width, b.Height, PixelFormat.Format32bppArgb);
            try { cible.DrawToBitmap(img, new Rectangle(Point.Empty, b.Size)); }
            catch { img.Dispose(); e.Tw?.Cancel(); return; }
            e.F ??= new Fantome();
            e.F.Preparer(img, b, e.Rayon);
            e.Bornes = b;
            e.O = new PointF(b.Width / 2f, 0);
            e.Glisse = 0; e.Dy = 0;
        }
        e.Tw?.Cancel();
        e.Ouvre = false;
        e.A = a0; e.S = s0;
        if (!e.F.Montrer(proprio, e.Bornes)) return;
        Peindre(e);
        int ms = Math.Max(1, (int)Math.Round(Fermeture * a0));
        e.Tw = Anim.Run(ms, k => { e.A = a0 * (1 - k); Peindre(e); }, () => { e.A = 0; e.F?.Hide(); }, Anim.OutCubic, key: (cible, "apparition"), fade: true);
    }

    static void Peindre(Etat e)
    {
        if (e.F == null || e.F.IsDisposed) return;
        long t0 = Stopwatch.GetTimestamp();
        e.F.Peindre(e.S, e.A, e.O, e.Glisse + e.Dy);
        double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
        Images++;
        if (ms > PireImageMs) PireImageMs = ms;
    }

    // ---------------- Cartes posées sur la page (5.4.0 : recherche dans la page) ----------------
    // Un contrôle enfant ne sait pas être transparent. Il est posé tout de suite à sa place, vrai, avec le clavier (on peut taper
    // dès la première image), mais derrière la page dans l'ordre des fenêtres ; son fantôme glisse de `glisse` px vers le bas
    // en apparaissant, puis le vrai contrôle passe devant et le fantôme s'en va. Moins d'animations : fondu de 120 ms, sans glisser.
    public static void OuvrirEnfant(Control c, IWin32Window proprio, int rayon, int glisse, int ms)
    {
        if (c == null || c.IsDisposed || !c.Visible) return;
        var e = De(c);
        var b = c.RectangleToScreen(c.ClientRectangle);
        if (b.Width <= 0 || b.Height <= 0) { c.BringToFront(); return; }
        bool reprise = e.Tw is { Finished: false } && !e.Ouvre && e.F is { Visible: true };
        float a0 = reprise ? e.A : 0;
        int g = Anim.On ? Math.Max(0, glisse) : 0;
        float y0 = reprise ? Math.Min(0, e.Glisse + e.Dy - g) : -g;
        e.Tw?.Cancel();
        e.Ouvre = true; e.Rayon = rayon; e.S = 1;
        var img = new Bitmap(b.Width, b.Height, PixelFormat.Format32bppArgb);
        try { c.DrawToBitmap(img, new Rectangle(Point.Empty, b.Size)); }
        catch { img.Dispose(); c.BringToFront(); return; }
        var zone = new Rectangle(b.X, b.Y - g, b.Width, b.Height + g);
        e.F ??= new Fantome();
        e.F.Preparer(img, zone, rayon, b.Size);
        e.Bornes = zone; e.Glisse = g; e.Dy = y0; e.A = a0; e.O = PointF.Empty;
        c.SendToBack();
        if (!e.F.Montrer(proprio, zone)) { PoserEnfant(c, e); return; }
        Peindre(e);
        e.Tw = Anim.Run(Anim.On ? ms : Reduit, k => { e.A = a0 + (1 - a0) * k; e.Dy = y0 * (1 - k); Peindre(e); },
            () => PoserEnfant(c, e), Anim.On ? Courbe : Anim.OutCubic, key: (c, "apparition"), fade: true);
    }

    static void PoserEnfant(Control c, Etat e)
    {
        e.Tw?.Cancel();
        e.A = 1; e.Dy = 0;
        if (!c.IsDisposed && c.Visible) { c.BringToFront(); c.Update(); } // le vrai contrôle d'abord, puis le fantôme s'en va
        e.F?.Hide();
    }

    /// La carte posée sur la page se ferme (à appeler juste avant de la cacher) : opacité seule, ms, depuis ce qui se voit.
    public static void FermerEnfant(Control c, IWin32Window proprio, int ms)
    {
        if (c == null || c.IsDisposed) return;
        var e = De(c);
        bool enCours = e.Tw is { Finished: false } && e.F is { Visible: true };
        float a0 = enCours ? e.A : 1;
        if (!enCours)
        {
            if (!c.Visible) { e.Tw?.Cancel(); return; }
            var b = c.RectangleToScreen(c.ClientRectangle);
            if (b.Width <= 0 || b.Height <= 0) return;
            var img = new Bitmap(b.Width, b.Height, PixelFormat.Format32bppArgb);
            try { c.DrawToBitmap(img, new Rectangle(Point.Empty, b.Size)); }
            catch { img.Dispose(); return; }
            e.F ??= new Fantome();
            e.F.Preparer(img, b, e.Rayon, b.Size);
            e.Bornes = b; e.Glisse = 0; e.Dy = 0; e.S = 1; e.O = PointF.Empty;
        }
        e.Tw?.Cancel();
        e.Ouvre = false;
        e.A = a0;
        if (!e.F.Montrer(proprio, e.Bornes)) return;
        Peindre(e);
        int d = Math.Max(1, (int)Math.Round(ms * a0));
        e.Tw = Anim.Run(d, k => { e.A = a0 * (1 - k); Peindre(e); }, () => { e.A = 0; e.F?.Hide(); }, Anim.OutCubic, key: (c, "apparition"), fade: true);
    }

    /// Tests : opacité et décalage vertical montrés par le fantôme d'une carte posée sur la page.
    public static (float A, float Dy, bool Visible) MontreEnfant(Control c) => etats.TryGetValue(c, out var e) ? (e.A, e.Dy, e.F is { Visible: true }) : (0, 0, false);

    /// Tests : l'image que montre le fantôme (copie), ou null.
    public static Bitmap Image(Control cible) => etats.TryGetValue(cible, out var e) && e.F is { Visible: true } ? e.F.Copie() : null;
    public static Rectangle Bornes(Control cible) => etats.TryGetValue(cible, out var e) ? e.Bornes : Rectangle.Empty;

    // ---------------- Menus ----------------
    /// Menus (Fade.In) : origine sur leur bouton (Tag), sinon sous la souris ; coins de Windows 11 (8 px).
    public static void MenuOuvert(ToolStripDropDown m)
    {
        var bouton = m.Tag is Control c && !c.IsDisposed && c.IsHandleCreated ? c.RectangleToScreen(c.ClientRectangle) : new Rectangle(Cursor.Position, new Size(1, 1));
        Ouvrir(m, bouton, Proprio(m), m.LogicalToDeviceUnits(8));
    }
    public static void MenuFerme(ToolStripDropDown m) => Fermer(m, Proprio(m));
    static IWin32Window Proprio(ToolStripDropDown m) => (m.Tag as Control)?.FindForm() ?? (m as ContextMenuStrip)?.SourceControl?.FindForm() ?? Form.ActiveForm;

    // ---------------- La fenêtre fantôme ----------------
    sealed class Fantome : Form
    {
        [StructLayout(LayoutKind.Sequential)] struct PT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct SZ { public int W, H; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLEND { public byte Op, Flags, Alpha, Format; }
        [StructLayout(LayoutKind.Sequential)]
        struct BIH { public int Size, Width, Height; public short Planes, Bits; public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant; }
        [DllImport("user32.dll", SetLastError = true)] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref PT dst, ref SZ size, IntPtr hdcSrc, ref PT src, int key, ref BLEND blend, int flags);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr hdc, ref BIH bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);

        IntPtr dc, dib, ancien, bits;
        Bitmap toile;      // la mémoire de la fenêtre, vue par GDI+ (ARGB prémultiplié)
        Graphics g;
        Bitmap image;      // l'image de la vraie fenêtre
        TextureBrush pinceau;
        GraphicsPath forme;
        Size taille;
        Point pos;

        public Fantome()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Text = "";
        }
        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80000 | 0x20 | 0x08000000 | 0x80; // calque, transparent aux clics, sans focus, hors Alt+Tab
                return cp;
            }
        }
        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e) { }

        public void Preparer(Bitmap img, Rectangle b, int rayon, Size? formeTaille = null)
        {
            if (taille != b.Size)
            {
                Liberer();
                var bih = new BIH { Size = Marshal.SizeOf<BIH>(), Width = b.Width, Height = -b.Height, Planes = 1, Bits = 32 };
                dc = CreateCompatibleDC(IntPtr.Zero);
                dib = CreateDIBSection(dc, ref bih, 0, out bits, IntPtr.Zero, 0);
                ancien = SelectObject(dc, dib);
                toile = new Bitmap(b.Width, b.Height, b.Width * 4, PixelFormat.Format32bppPArgb, bits);
                g = Graphics.FromImage(toile);
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.CompositingMode = CompositingMode.SourceCopy;
                taille = b.Size;
            }
            image?.Dispose(); pinceau?.Dispose(); forme?.Dispose();
            image = img;
            pinceau = new TextureBrush(image, WrapMode.Clamp);
            var fs = formeTaille ?? b.Size;
            forme = rayon > 0 ? G.Round(new RectangleF(0, 0, fs.Width, fs.Height), rayon) : Rect(fs);
            pos = b.Location;
        }
        static GraphicsPath Rect(Size s) { var p = new GraphicsPath(); p.AddRectangle(new Rectangle(Point.Empty, s)); return p; }

        public bool Montrer(IWin32Window proprio, Rectangle b)
        {
            if (IsDisposed || g == null) return false;
            pos = b.Location;
            if (Bounds != b) Bounds = b;
            if (!Visible)
            {
                try { if (proprio != null) Show(proprio); else Show(); } catch { return false; }
            }
            return true;
        }

        public void Peindre(float s, float a, PointF o, float dy = 0)
        {
            if (g == null || !IsHandleCreated) return;
            g.ResetTransform();
            g.Clear(Color.Transparent);
            if (a > 0)
            {
                g.CompositingMode = CompositingMode.SourceOver;
                g.TranslateTransform(o.X * (1 - s), o.Y * (1 - s) + dy);
                g.ScaleTransform(s, s);
                g.FillPath(pinceau, forme);
                g.CompositingMode = CompositingMode.SourceCopy;
            }
            var dst = new PT { X = pos.X, Y = pos.Y };
            var sz = new SZ { W = taille.Width, H = taille.Height };
            var src = new PT();
            var bl = new BLEND { Op = 0, Flags = 0, Alpha = (byte)Math.Clamp((int)Math.Round(a * 255), 0, 255), Format = 1 };
            UpdateLayeredWindow(Handle, IntPtr.Zero, ref dst, ref sz, dc, ref src, 0, ref bl, 2);
        }

        /// Tests : l'image montrée, opacité comprise (ARGB non prémultiplié).
        public Bitmap Copie()
        {
            if (toile == null) return null;
            var c = new Bitmap(taille.Width, taille.Height, PixelFormat.Format32bppArgb);
            using (var cg = Graphics.FromImage(c)) cg.DrawImageUnscaled(toile, 0, 0);
            return c;
        }

        void Liberer()
        {
            g?.Dispose(); g = null;
            toile?.Dispose(); toile = null;
            if (dc != IntPtr.Zero) { SelectObject(dc, ancien); DeleteDC(dc); dc = IntPtr.Zero; }
            if (dib != IntPtr.Zero) { DeleteObject(dib); dib = IntPtr.Zero; }
            taille = Size.Empty;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { image?.Dispose(); pinceau?.Dispose(); forme?.Dispose(); }
            Liberer();
            base.Dispose(disposing);
        }
    }
}
