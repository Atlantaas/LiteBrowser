// La baie de nuit : quand le site arrive pendant (ou après) la plongée, la page de la baie est déjà remplacée et ne peut plus rien
// dessiner. La lueur chaude continue donc par-dessus la page arrivée, dans une fenêtre calque transparente aux clics :
// la page est là et cliquable dès la première image, la lueur s'ouvre et s'efface en 300 ms (sortie douce).
//  - L'image de la lueur est peinte une fois (dégradé radial centré sur la lumière visée) ; à chaque image, seule l'opacité globale
//    change (UpdateLayeredWindow) : aucune allocation, aucun dessin.
//  - Jamais en mouvement réduit (réglage de Windows) ; la page ne l'envoie pas non plus quand elle est en mouvement réduit.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;

partial class BrowserForm
{
    public const int BaieLueurMs = 300;
    LueurCalque baieLueur;
    /// Tests : nombre de lueurs montrées par-dessus une page arrivée, et durée de la dernière.
    public int BaieLueurs, BaieLueurDerniereMs;

    /// Changement d'onglet : la lueur (calque au-dessus de la fenêtre) appartient à l'onglet quitté, elle part tout de suite.
    void BaieLueurCoupe()
    {
        if (baieLueur == null || baieLueur.IsDisposed || !baieLueur.Visible) return;
        Anim.Run(1, _ => { }, () => baieLueur?.Cacher(), key: baieLueur); // même clé : remplace l'effacement en cours
        baieLueur.Cacher();
    }

    /// Montre la lueur par-dessus la vue (centre en px CSS de la page, force de départ 0..1), puis l'efface en 300 ms.
    void BaieLueur(WebView2 vue, double cx, double cy, double force)
    {
        if (vue == null || vue.IsDisposed || !vue.IsHandleCreated || !Anim.On || force <= 0) return;
        var b = vue.RectangleToScreen(vue.ClientRectangle);
        if (b.Width < 8 || b.Height < 8) return;
        double z = vue.ZoomFactor > 0 ? vue.ZoomFactor : 1, dpi = vue.DeviceDpi / 96.0;
        var centre = new PointF((float)(cx * z * dpi), (float)(cy * z * dpi));
        baieLueur ??= new LueurCalque();
        if (!baieLueur.Preparer(b, centre)) return;
        if (!baieLueur.Montrer(this, b)) return;
        float depart = (float)Math.Clamp(force, 0, 1);
        baieLueur.Peindre(depart);
        BaieLueurs++;
        var t0 = Environment.TickCount64;
        Anim.Run(BaieLueurMs, t => baieLueur?.Peindre(depart * (1 - t)),
            () => { BaieLueurDerniereMs = (int)(Environment.TickCount64 - t0); baieLueur?.Cacher(); }, Anim.OutCubic, key: baieLueur);
    }

    sealed class LueurCalque : Form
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
        /// Opacité montrée en ce moment (0 = cachée) : les vidéos de contrôle recomposent la lueur par-dessus la capture de la fenêtre.
        public float Alpha { get; private set; }
        public Rectangle Zone => new(pos, taille);
        public Bitmap Image() => dc == IntPtr.Zero ? null : new Bitmap(taille.Width, taille.Height, taille.Width * 4, PixelFormat.Format32bppPArgb, bits);
        Size taille; Point pos; PointF centrePeint = new(-1, -1);

        public LueurCalque()
        {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; Text = "";
        }
        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x20 | 0x08000000 | 0x80; return cp; } // calque, transparent aux clics, sans focus, hors Alt+Tab
        }
        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e) { }

        /// Peint la lueur une fois pour cette taille et ce centre (ARGB prémultiplié) : cœur crème opaque, halo chaud, bords transparents.
        public bool Preparer(Rectangle b, PointF centre)
        {
            if (taille != b.Size)
            {
                Liberer();
                var bih = new BIH { Size = Marshal.SizeOf<BIH>(), Width = b.Width, Height = -b.Height, Planes = 1, Bits = 32 };
                dc = CreateCompatibleDC(IntPtr.Zero);
                dib = CreateDIBSection(dc, ref bih, 0, out bits, IntPtr.Zero, 0);
                if (dib == IntPtr.Zero) { Liberer(); return false; }
                ancien = SelectObject(dc, dib);
                taille = b.Size; centrePeint = new PointF(-1, -1);
            }
            pos = b.Location;
            if (centrePeint == centre) return true;
            using (var toile = new Bitmap(b.Width, b.Height, b.Width * 4, PixelFormat.Format32bppPArgb, bits))
            using (var g = Graphics.FromImage(toile))
            {
                g.Clear(Color.Transparent);
                float r = (float)Math.Sqrt(Math.Pow(Math.Max(centre.X, b.Width - centre.X), 2) + Math.Pow(Math.Max(centre.Y, b.Height - centre.Y), 2)) * 1.05f;
                using var path = new GraphicsPath();
                path.AddEllipse(centre.X - r, centre.Y - r, 2 * r, 2 * r);
                using var br = new PathGradientBrush(path)
                {
                    CenterPoint = centre,
                    CenterColor = Color.FromArgb(250, 255, 242, 226),
                    InterpolationColors = new ColorBlend
                    {
                        // du bord (0) au centre (1) : la même lueur que la fin de la plongée, crème au cœur, chaude autour
                        Colors = new[] { Color.FromArgb(150, 255, 196, 140), Color.FromArgb(200, 255, 214, 170), Color.FromArgb(235, 255, 232, 206), Color.FromArgb(250, 255, 242, 226) },
                        Positions = new[] { 0f, .35f, .75f, 1f },
                    },
                };
                g.FillRectangle(br, 0, 0, b.Width, b.Height);
            }
            centrePeint = centre;
            return true;
        }

        public bool Montrer(IWin32Window proprio, Rectangle b)
        {
            if (IsDisposed || dc == IntPtr.Zero) return false;
            if (Bounds != b) Bounds = b;
            if (!Visible) try { Show(proprio); } catch { return false; }
            return true;
        }

        public void Peindre(float a)
        {
            if (dc == IntPtr.Zero || !IsHandleCreated) return;
            Alpha = Math.Clamp(a, 0, 1);
            var dst = new PT { X = pos.X, Y = pos.Y };
            var sz = new SZ { W = taille.Width, H = taille.Height };
            var src = new PT();
            var bl = new BLEND { Alpha = (byte)Math.Clamp((int)Math.Round(a * 255), 0, 255), Format = 1 };
            UpdateLayeredWindow(Handle, IntPtr.Zero, ref dst, ref sz, dc, ref src, 0, ref bl, 2);
        }

        public void Cacher() { if (!IsDisposed && Visible) { Peindre(0); Hide(); } }

        void Liberer()
        {
            if (dc != IntPtr.Zero) { if (ancien != IntPtr.Zero) SelectObject(dc, ancien); DeleteDC(dc); dc = IntPtr.Zero; }
            if (dib != IntPtr.Zero) { DeleteObject(dib); dib = IntPtr.Zero; }
            taille = Size.Empty;
        }
        protected override void Dispose(bool disposing) { Liberer(); base.Dispose(disposing); }
    }
}
