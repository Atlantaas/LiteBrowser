// 5.4.0 « finition » : téléchargements dans le style de LiteBrowser, à la place du panneau de WebView2 (dessin d'Edge)
// et d'une notification Windows par fichier.
// - Au premier téléchargement, un bouton apparaît dans la barre d'outils (il s'élargit de 0 à 34 px en 200 ms).
// - Une icône de fichier file de la page vers le bouton (380 ms, en arc, elle rétrécit de 1 à 0,4), puis le bouton
//   fait une petite impulsion (1 → 1,08 → 1 en 180 ms).
// - Le bouton porte un anneau de progression qui suit les octets reçus au temps réel ; à la fin, une coche en fondu (160 ms).
// - Une carte sous le bouton (fichier, avancée, vitesse, Ouvrir, Afficher dans le dossier, Annuler) s'ouvre seule et se
//   referme 4 s après que la souris l'a quittée ; le bouton la rouvre, Ctrl+J aussi.
// - La notification Windows ne reste que si la fenêtre est réduite.
// Moins d'animations : pas d'envol ni d'impulsion, le bouton est posé d'un coup, la carte en fondu, l'anneau posé sans glisser.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

partial class BrowserForm
{
    sealed class Telechargement
    {
        public CoreWebView2DownloadOperation Op;
        public string Nom = "", Chemin = "";
        public long Recu, Total; // Total ≤ 0 : taille inconnue
        public CoreWebView2DownloadState Etat = CoreWebView2DownloadState.InProgress;
        public string Raison;
        public double Vitesse; // octets / s, lissée
        public long RecuAvant; public DateTime MesureAvant = DateTime.UtcNow;
        public float Avancee => Total > 0 ? Math.Clamp(Recu / (float)Total, 0, 1) : -1;
    }

    readonly List<Telechargement> telechargements = new();
    BoutonTelechargement dlBtn;
    float dlBtnK; // largeur du bouton (0 → 1)
    CarteFinition carteDl;
    /// Tests : le bouton, la carte et la liste.
    internal BoutonTelechargement DlBouton => dlBtn;
    internal CarteFinition CarteTelechargements => carteDl;
    internal int TelechargementsVus => telechargements.Count;
    /// Tests : la fenêtre est-elle au premier plan (null = la vraie réponse de Windows) ?
    internal bool? FenetreActiveTest;

    /// La fenêtre principale est au premier plan (ni réduite, ni derrière une autre appli ou une fenêtre détachée).
    bool FenetreActive() => FenetreActiveTest ?? (WindowState != FormWindowState.Minimized && (Form.ActiveForm == this || ContainsFocus));
    internal string DernierTelechargementEtat => telechargements.Count == 0 ? "" : EtatTexte(telechargements[^1]);
    /// Tests : nombre d'images de l'envol et son dernier point (écran).
    internal int EnvolImages; internal PointF EnvolFin; internal bool EnvolVu;

    /// Appelé par DownloadStarting (le panneau de WebView2 est déjà masqué par e.Handled).
    void TelechargementDemarre(CoreWebView2DownloadOperation op, string chemin, BrowserTab depuis = null)
    {
        bool detache = depuis?.Window != null; // lancé depuis une fenêtre détachée : elle n'a ni bouton ni carte
        var d = new Telechargement { Op = op, Chemin = chemin ?? "", Nom = Path.GetFileName(chemin ?? "") };
        try { d.Total = (long)(op.TotalBytesToReceive ?? 0); } catch { }
        telechargements.Add(d);
        if (telechargements.Count > 20) telechargements.RemoveAt(0);
        op.BytesReceivedChanged += (_, _) => { if (!IsDisposed) BeginInvoke(new Action(() => DlAvance(d))); };
        op.StateChanged += (_, _) => { if (!IsDisposed) BeginInvoke(new Action(() => DlEtat(d))); };
        var depart = DlDepart();
        bool nouveau = dlBtn == null || dlBtnK < 1;
        DlBouton_();
        if (nouveau) DlMontrerBouton();
        if (detache)
        {
            // pas d'envol depuis une page qui n'est pas ici : la notification le dit, la fenêtre principale revient si elle était réduite
            Notify("Téléchargement lancé", d.Nom + " – suivi dans la fenêtre principale de LiteBrowser", () => { RestoreFromMinimized(); DlCarte(auto: false); });
            if (WindowState == FormWindowState.Minimized && !Offscreen) RestoreFromMinimized();
            DlPulse();
        }
        else DlEnvol(depart);
        DlAnneau();
        DlCarte(auto: true);
    }

    void DlAvance(Telechargement d)
    {
        try { d.Recu = d.Op.BytesReceived; d.Total = (long)(d.Op.TotalBytesToReceive ?? 0); } catch { return; }
        var now = DateTime.UtcNow; double s = (now - d.MesureAvant).TotalSeconds;
        if (s >= .5) { double v = (d.Recu - d.RecuAvant) / s; d.Vitesse = d.Vitesse <= 0 ? v : d.Vitesse * .6 + v * .4; d.RecuAvant = d.Recu; d.MesureAvant = now; }
        DlAnneau();
        if (carteDl is { Visible: true }) carteDl.Invalidate();
    }

    void DlEtat(Telechargement d)
    {
        try
        {
            d.Etat = d.Op.State;
            d.Recu = d.Op.BytesReceived; d.Total = (long)(d.Op.TotalBytesToReceive ?? 0);
            if (!string.IsNullOrEmpty(d.Op.ResultFilePath)) { d.Chemin = d.Op.ResultFilePath; d.Nom = Path.GetFileName(d.Chemin); }
            if (d.Etat == CoreWebView2DownloadState.Interrupted) d.Raison = DownloadReason(d.Op.InterruptReason);
        }
        catch { }
        DlAnneau();
        if (d.Etat == CoreWebView2DownloadState.Completed) dlBtn?.Coche();
        bool annule = d.Etat == CoreWebView2DownloadState.Interrupted && d.Op.InterruptReason is CoreWebView2DownloadInterruptReason.UserCanceled or CoreWebView2DownloadInterruptReason.UserShutdown;
        if (d.Etat != CoreWebView2DownloadState.InProgress && !annule)
        {
            // fenêtre réduite, ou derrière une autre appli (ou une fenêtre détachée) : la notification de Windows le signale ;
            // la carte se rouvre aussi sur le résultat dès que la fenêtre est à l'écran
            if (!FenetreActive())
            {
                if (d.Etat == CoreWebView2DownloadState.Completed) Notify("Téléchargement terminé", d.Nom, () => DlAfficherDossier(d));
                else Notify("Téléchargement interrompu", d.Nom + " – " + d.Raison);
            }
            if (WindowState != FormWindowState.Minimized) DlCarte(auto: true);
        }
        DlRafraichir();
    }

    // ---------- Bouton ----------

    void DlBouton_()
    {
        if (dlBtn != null) return;
        dlBtn = new BoutonTelechargement(iconFont) { Theme = theme, BackColor = toolbar.BackColor, AccessibleName = "Téléchargements" };
        tip.SetToolTip(dlBtn, "Téléchargements (Ctrl+J)");
        dlBtn.Click += (_, _) => { if (carteDl is { Visible: true }) DlFermerCarte(); else DlCarte(auto: false); };
        toolbar.Controls.Add(dlBtn);
        toolbar.BackColorChanged += (_, _) => { dlBtn.Theme = theme; dlBtn.BackColor = toolbar.BackColor; dlBtn.Invalidate(); };
    }

    void DlMontrerBouton()
    {
        float from = dlBtnK;
        Anim.Run(200, k => { dlBtnK = from + (1 - from) * k; LayoutToolbar(); }, () => { dlBtnK = 1; LayoutToolbar(); }, Apparition.Courbe, key: (this, "dl-bouton"));
    }

    /// Place le bouton à gauche de « droite » (barre d'outils) ; rend le nouveau bord droit libre pour le champ.
    int PlaceDlBtn(int droite, int y, int b)
    {
        if (dlBtn == null || dlBtnK <= 0) { if (dlBtn != null) dlBtn.Visible = false; return droite; }
        int w = Math.Max(1, (int)Math.Round(b * dlBtnK));
        dlBtn.SetBounds(droite - S(2) - w, y, w, b);
        if (!dlBtn.Visible) dlBtn.Visible = true;
        return dlBtn.Left;
    }

    /// Anneau du bouton : avancée du téléchargement le plus récent en cours (ou -1 : taille inconnue, 2 : rien en cours).
    void DlAnneau()
    {
        if (dlBtn == null) return;
        var enCours = telechargements.Where(x => x.Etat == CoreWebView2DownloadState.InProgress).ToList();
        if (enCours.Count == 0) { dlBtn.Viser(telechargements.Count > 0 && telechargements[^1].Etat == CoreWebView2DownloadState.Completed ? 1 : 2); return; }
        long recu = enCours.Sum(x => x.Recu), total = enCours.Sum(x => Math.Max(0, x.Total));
        dlBtn.Viser(enCours.Any(x => x.Total <= 0) ? -1 : Math.Clamp(recu / (float)Math.Max(1, total), 0, 1));
    }

    // ---------- Envol : l'icône file de la page vers le bouton ----------

    EnvolFenetre envol;
    Point DlDepart()
    {
        var c = Cursor.Position; // le clic qui a lancé le téléchargement, s'il était sur la page
        var page = content.RectangleToScreen(content.ClientRectangle);
        return page.Contains(c) ? c : new Point(page.X + page.Width / 2, page.Y + page.Height / 3);
    }

    void DlEnvol(Point depart)
    {
        if (!Anim.On || dlBtn == null) { DlPulse(); return; }
        envol ??= new EnvolFenetre(iconFont, Glyphs.Download);
        envol.Couleur = theme.Accent; envol.Fond = theme.Bar; envol.Bord = theme.Hairline;
        EnvolImages = 0; EnvolVu = true;
        Anim.Run(380, k =>
        {
            if (dlBtn == null || dlBtn.IsDisposed) return;
            var fin = dlBtn.RectangleToScreen(new Rectangle(dlBtn.Width / 2, dlBtn.Height / 2, 0, 0)).Location;
            // arc de Bézier quadratique : le point de contrôle est au-dessus du milieu du trajet
            float cx = (depart.X + fin.X) / 2f, cy = Math.Min(depart.Y, fin.Y) - S(80);
            float u = 1 - k, x = u * u * depart.X + 2 * u * k * cx + k * k * fin.X, y = u * u * depart.Y + 2 * u * k * cy + k * k * fin.Y;
            EnvolFin = new PointF(x, y);
            EnvolImages++;
            envol.Poser(this, x, y, 1 - .6f * k, k < .85f ? 1 : (1 - k) / .15f);
        }, () => { envol?.Cacher(); DlPulse(); }, Anim.InOutCubic, key: (this, "dl-envol"));
    }

    void DlPulse()
    {
        if (dlBtn == null) return;
        if (!Anim.On) { dlBtn.Echelle = 1; dlBtn.Invalidate(); return; }
        Anim.Run(180, k => { dlBtn.Echelle = 1 + .08f * MathF.Sin(MathF.PI * k); dlBtn.Invalidate(); }, () => { dlBtn.Echelle = 1; dlBtn.Invalidate(); }, Anim.Linear, key: (dlBtn, "pulse"));
    }

    // ---------- Carte ----------

    /// Ctrl+J, menu, commande « downloads » : la carte des téléchargements (même vide).
    void MontrerTelechargements() { if (carteDl is { Visible: true }) DlFermerCarte(); else DlCarte(auto: false); }

    const int DlLignes = 3, DlLigneH = 46;

    void DlCarte(bool auto)
    {
        if (carteDl == null || carteDl.IsDisposed)
        {
            carteDl = new CarteFinition(iconFont, "Téléchargements") { Glyphe = Glyphs.Download, Titre = "Téléchargements" };
            carteDl.Fermer += DlFermerCarte;
            carteDl.DessinExtra = DlDessiner;
            Deactivate += (_, _) => { if (carteDl is { Visible: true } && !carteDl.ContainsFocus) DlFermerCarte(); };
            LocationChanged += (_, _) => DlPlacer();
            Resize += (_, _) => { if (WindowState == FormWindowState.Minimized) DlFermerCarte(); else DlPlacer(); };
        }
        carteDl.FermeApresMs = 4000;
        DlRemplir();
        carteDl.Poser(theme);
        DlPlacer();
        var bouton = dlBtn is { Visible: true } ? dlBtn : menuBtn;
        if (bouton is IconButton ib) ib.Open = true;
        carteDl.Ouvrir(this, bouton.RectangleToScreen(bouton.ClientRectangle));
    }

    void DlRemplir()
    {
        var k = carteDl;
        k.Boutons.Clear();
        var der = telechargements.LastOrDefault();
        int n = Math.Min(DlLignes, telechargements.Count);
        k.HauteurExtra = n == 0 ? 0 : n * DlLigneH;
        k.Texte = n == 0 ? "Aucun téléchargement depuis l'ouverture de LiteBrowser." : "";
        if (der == null)
            k.Boutons.Add(new CarteFinition.Bouton { Libelle = "Ouvrir le dossier", Principal = true, Faire = () => { DlFermerCarte(); DlOuvrirDossier(DlDossier()); } });
        else if (der.Etat == CoreWebView2DownloadState.InProgress)
        {
            k.Boutons.Add(new CarteFinition.Bouton { Libelle = "Annuler", Faire = () => { try { der.Op.Cancel(); } catch { } } });
            k.Boutons.Add(new CarteFinition.Bouton { Libelle = "Ouvrir le dossier", Faire = () => { DlFermerCarte(); DlOuvrirDossier(Path.GetDirectoryName(der.Chemin) ?? DlDossier()); } });
        }
        else if (der.Etat == CoreWebView2DownloadState.Completed)
        {
            k.Boutons.Add(new CarteFinition.Bouton { Libelle = "Afficher dans le dossier", Faire = () => { DlFermerCarte(); DlAfficherDossier(der); } });
            k.Boutons.Add(new CarteFinition.Bouton { Libelle = "Ouvrir", Principal = true, Faire = () => { DlFermerCarte(); DlOuvrir(der); } });
        }
        else
        {
            bool reprise = false; try { reprise = der.Op.CanResume; } catch { }
            if (reprise) k.Boutons.Add(new CarteFinition.Bouton { Libelle = "Reprendre", Principal = true, Faire = () => { try { der.Op.Resume(); } catch { } } });
            k.Boutons.Add(new CarteFinition.Bouton { Libelle = "Ouvrir le dossier", Faire = () => { DlFermerCarte(); DlOuvrirDossier(Path.GetDirectoryName(der.Chemin) ?? DlDossier()); } });
        }
    }

    void DlRafraichir()
    {
        if (carteDl is not { Visible: true }) return;
        DlRemplir(); // boutons refaits : leurs zones sont reposées
        carteDl.Poser(theme);
        DlPlacer();
    }

    Font dlNom, dlEtat;
    void DlDessiner(Graphics g, Rectangle zone)
    {
        dlNom ??= Polices.Ui(9.5f, semi: true); dlEtat ??= Polices.Ui(8.5f);
        var liste = telechargements.Skip(Math.Max(0, telechargements.Count - DlLignes)).Reverse().ToList();
        int lh = carteDl.LogicalToDeviceUnits(DlLigneH), y = zone.Y;
        foreach (var d in liste)
        {
            var nom = new Rectangle(zone.X, y, zone.Width, lh / 2 - 2);
            TextRenderer.DrawText(g, d.Nom.Length > 0 ? d.Nom : "Fichier", dlNom, nom, theme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.Bottom | TextFormatFlags.NoPrefix);
            bool ko = d.Etat == CoreWebView2DownloadState.Interrupted;
            TextRenderer.DrawText(g, EtatTexte(d), dlEtat, new Rectangle(zone.X, y + lh / 2, zone.Width, lh / 2 - S(8)), ko ? theme.Warn : theme.Sub, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            if (d.Etat == CoreWebView2DownloadState.InProgress)
            {
                // fine barre d'avancée sous la ligne (taille inconnue : rail seul)
                int by = y + lh - S(5), bw = zone.Width;
                using (var rail = new SolidBrush(G.Mix(theme.Bar, theme.Sub, .25f))) g.FillRectangle(rail, zone.X, by, bw, Math.Max(2, S(2)));
                if (d.Avancee >= 0) using (var plein = new SolidBrush(theme.Accent)) g.FillRectangle(plein, zone.X, by, (int)(bw * d.Avancee), Math.Max(2, S(2)));
            }
            y += lh;
        }
    }

    static string Taille(double o) => o >= 1 << 30 ? $"{o / (1 << 30):0.0} Go" : o >= 1 << 20 ? $"{o / (1 << 20):0.0} Mo" : o >= 1024 ? $"{o / 1024:0} ko" : $"{o:0} o";

    string EtatTexte(Telechargement d) => d.Etat switch
    {
        CoreWebView2DownloadState.Completed => "Terminé · " + Taille(Math.Max(d.Recu, d.Total)),
        CoreWebView2DownloadState.Interrupted => d.Op != null && d.Op.InterruptReason is CoreWebView2DownloadInterruptReason.UserCanceled ? "Annulé" : "Interrompu : " + (d.Raison ?? "raison inconnue"),
        _ => (d.Total > 0 ? $"{Taille(d.Recu)} sur {Taille(d.Total)}" : Taille(d.Recu)) + (d.Vitesse > 0 ? $" · {Taille(d.Vitesse)}/s" : ""),
    };

    void DlPlacer()
    {
        if (carteDl == null || carteDl.IsDisposed) return;
        var b = dlBtn is { Visible: true } ? (Control)dlBtn : menuBtn;
        var p = b.PointToScreen(new Point(b.Width, b.Height + S(6)));
        carteDl.Location = new Point(p.X - carteDl.Width, p.Y);
    }

    void DlFermerCarte()
    {
        if (dlBtn != null) dlBtn.Open = false;
        menuBtn.Open = false;
        carteDl?.Cacher(this);
    }

    bool DlEchap()
    {
        if (carteDl is { Visible: true }) { DlFermerCarte(); return true; }
        return false;
    }

    string DlDossier()
    {
        try { var p = MainCore()?.Profile?.DefaultDownloadFolderPath; if (!string.IsNullOrEmpty(p)) return p; } catch { }
        return WindowsDownloads();
    }
    static void DlOuvrirDossier(string dossier) { try { if (Directory.Exists(dossier)) Process.Start("explorer.exe", "\"" + dossier + "\""); } catch { } }
    static void DlAfficherDossier(Telechargement d) { try { Process.Start("explorer.exe", "/select,\"" + d.Chemin + "\""); } catch { } }
    static void DlOuvrir(Telechargement d) { try { if (File.Exists(d.Chemin)) Process.Start(new ProcessStartInfo(d.Chemin) { UseShellExecute = true }); } catch { } }
}

/// Bouton des téléchargements : l'icône, un anneau d'avancée au temps réel, une coche en fondu à la fin.
sealed class BoutonTelechargement : IconButton
{
    float montre = 2, cible = 2; // 2 : pas d'anneau ; -1 : taille inconnue (arc qui tourne) ; 0..1 : avancée
    float rotation, coche;
    public float AnneauMontre => montre;
    public float CocheK => coche;

    public BoutonTelechargement(Font f) : base(Glyphs.Download, f) { }

    int Sc(int v) => LogicalToDeviceUnits(v);

    public void Viser(float v)
    {
        if (v == cible) return;
        cible = v;
        if (v == -1) { montre = -1; Anim.Mouvoir((this, "rotation"), dt => { rotation = (rotation + dt * .36f) % 360; Invalidate(); return cible == -1 && Anim.On && !IsDisposed; }); return; }
        if (v == 2 || montre < 0 || montre == 2 || !Anim.On) { Anim.Run(0, null, key: (this, "anneau")); montre = v; Invalidate(); return; }
        float from = montre;
        Anim.Run(240, k => { montre = from + (v - from) * k; Invalidate(); }, () => { montre = v; Invalidate(); }, Anim.OutCubic, key: (this, "anneau"));
    }

    /// Fin : la coche apparaît en 160 ms, reste 2,5 s, puis l'icône revient (fondus gardés en mouvement réduit).
    public void Coche()
    {
        float from = coche;
        Anim.Run(160, k => { Coche_(from + (1 - from) * k); }, () =>
        {
            Coche_(1);
            Anim.Run(160, k => Coche_(1 - k), () => { Coche_(0); cible = montre = 2; Invalidate(); }, Anim.OutCubic, delay: 2500, key: (this, "coche"), fade: true);
        }, Anim.OutCubic, key: (this, "coche"), fade: true);
    }
    void Coche_(float v)
    {
        coche = v;
        Substitut = v >= .5f ? Glyphs.Check : null; // fondu enchaîné : l'icône passe à la coche à mi-chemin, l'anneau plein s'éteint
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (montre == 2 && coche <= 0) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float d = Math.Min(Width, Height) - Sc(6), x = (Width - d) / 2f, y = (Height - d) / 2f;
        if (d <= 4) return;
        var r = new RectangleF(x, y, d, d);
        float w = Math.Max(1.5f, Sc(2) * .9f);
        using (var rail = new Pen(Color.FromArgb(70, Theme.Sub), w)) g.DrawEllipse(rail, r);
        using var p = new Pen(Theme.Accent, w) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        if (montre == -1) g.DrawArc(p, r, rotation - 90, 90);
        else if (montre >= 0 && montre <= 1) { if (montre > .005f) g.DrawArc(p, r, -90, 360 * montre); }
        else if (coche > 0) { p.Color = Color.FromArgb((int)(255 * coche), Theme.Accent); g.DrawEllipse(p, r); }
    }
}

/// Petite fenêtre en calque qui porte l'icône pendant l'envol (transparente aux clics, sans focus, sans allocation par image).
sealed class EnvolFenetre : Form
{
    [StructLayout(LayoutKind.Sequential)] struct PT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct SZ { public int W, H; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLEND { public byte Op, Flags, Alpha, Format; }
    [StructLayout(LayoutKind.Sequential)] struct BIH { public int Size, Width, Height; public short Planes, Bits; public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant; }
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref PT dst, ref SZ size, IntPtr hdcSrc, ref PT src, int key, ref BLEND blend, int flags);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr hdc, ref BIH bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);

    readonly Font icones; readonly string glyphe;
    public Color Couleur = Color.HotPink, Fond = Color.Black, Bord = Color.Gray;
    IntPtr dc, dib, ancien, bits;
    Bitmap toile, image; Graphics g;
    int cote;

    public EnvolFenetre(Font icones, string glyphe)
    {
        this.icones = icones; this.glyphe = glyphe;
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; Text = "";
    }
    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x20 | 0x08000000 | 0x80; return cp; } }
    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnPaint(PaintEventArgs e) { }

    void Preparer()
    {
        int c = LogicalToDeviceUnits(40);
        if (c == cote && image != null) return;
        Liberer();
        cote = c;
        var bih = new BIH { Size = Marshal.SizeOf<BIH>(), Width = c, Height = -c, Planes = 1, Bits = 32 };
        dc = CreateCompatibleDC(IntPtr.Zero);
        dib = CreateDIBSection(dc, ref bih, 0, out bits, IntPtr.Zero, 0);
        ancien = SelectObject(dc, dib);
        toile = new Bitmap(c, c, c * 4, PixelFormat.Format32bppPArgb, bits);
        g = Graphics.FromImage(toile);
        g.InterpolationMode = InterpolationMode.Bilinear; g.PixelOffsetMode = PixelOffsetMode.Half;
        // l'icône une fois pour toutes : pastille ronde, filet, glyphe d'accent
        image = new Bitmap(c, c, PixelFormat.Format32bppPArgb);
        using var ig = Graphics.FromImage(image);
        ig.SmoothingMode = SmoothingMode.AntiAlias; ig.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using (var b = new SolidBrush(Fond)) ig.FillEllipse(b, 1, 1, c - 2, c - 2);
        using (var p = new Pen(Bord)) ig.DrawEllipse(p, 1, 1, c - 3, c - 3);
        using (var b = new SolidBrush(Couleur))
        using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            ig.DrawString(glyphe, icones, b, new RectangleF(0, 1, c, c), sf);
    }

    /// Centre l'icône sur (x, y) écran, à l'échelle s et à l'opacité a.
    public void Poser(IWin32Window proprio, float x, float y, float s, float a)
    {
        Preparer();
        if (!Visible) { Size = new Size(cote, cote); try { Show(proprio); } catch { return; } }
        g.CompositingMode = CompositingMode.SourceCopy;
        g.Clear(Color.Transparent);
        g.CompositingMode = CompositingMode.SourceOver;
        float w = cote * Math.Clamp(s, .05f, 1);
        g.DrawImage(image, (cote - w) / 2, (cote - w) / 2, w, w);
        var dst = new PT { X = (int)(x - cote / 2f), Y = (int)(y - cote / 2f) };
        var sz = new SZ { W = cote, H = cote }; var src = new PT();
        var bl = new BLEND { Alpha = (byte)Math.Clamp((int)(a * 255), 0, 255), Format = 1 };
        UpdateLayeredWindow(Handle, IntPtr.Zero, ref dst, ref sz, dc, ref src, 0, ref bl, 2);
    }

    public void Cacher() { if (Visible) Hide(); }

    void Liberer()
    {
        g?.Dispose(); g = null; toile?.Dispose(); toile = null; image?.Dispose(); image = null;
        if (dc != IntPtr.Zero) { SelectObject(dc, ancien); DeleteDC(dc); dc = IntPtr.Zero; }
        if (dib != IntPtr.Zero) { DeleteObject(dib); dib = IntPtr.Zero; }
        cote = 0;
    }
    protected override void Dispose(bool disposing) { Liberer(); base.Dispose(disposing); }
}
