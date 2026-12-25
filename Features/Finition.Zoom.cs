// 5.4.0 « finition » : bulle de zoom et badge qui s'élargit.
// - Ctrl + / − / 0 ouvre une petite carte sous le champ (Zoom : 125 %, puis −, +, Réinitialiser), comme dans Chrome et Edge ;
//   elle se ferme 1,5 s après le dernier geste si la souris n'est pas dessus, ou avec Échap.
// - Le badge « 125 % » du champ s'élargit (160 ms) au lieu de pousser le champ d'un coup, et se resserre en partant (120 ms).
//   Moins d'animations : il apparaît et part d'un coup.
using System;
using System.Drawing;
using System.Windows.Forms;
using LiteCore;

partial class BrowserForm
{
    CarteFinition zoomCarte;
    BrowserTab zoomOnglet; // onglet dont la carte montre le zoom

    /// Carte de zoom (tests).
    internal CarteFinition CarteZoom => zoomCarte;

    /// Après un zoom au clavier : ouvre (ou met à jour) la carte de zoom.
    void ZoomBulle()
    {
        var t = Cur;
        if (t?.View?.CoreWebView2 == null) return;
        if (zoomCarte == null || zoomCarte.IsDisposed)
        {
            zoomCarte = new CarteFinition(iconFont, "Zoom") { Glyphe = Glyphs.Search, FermeApresMs = 1500, Largeur = 260 };
            zoomCarte.Fermer += FermerZoomBulle;
            LocationChanged += (_, _) => PlacerZoomBulle();
            Resize += (_, _) => { if (WindowState == FormWindowState.Minimized) FermerZoomBulle(); else PlacerZoomBulle(); };
            zoomCarte.Boutons.Add(new CarteFinition.Bouton { Libelle = "−", Faire = () => { ZoomStep(Cur, -1); ZoomBulleMaj(); } });
            zoomCarte.Boutons.Add(new CarteFinition.Bouton { Libelle = "+", Faire = () => { ZoomStep(Cur, 1); ZoomBulleMaj(); } });
            zoomCarte.Boutons.Add(new CarteFinition.Bouton { Libelle = "Réinitialiser", Principal = true, Faire = () => { ZoomStep(Cur, 0); FermerZoomBulle(); } });
        }
        zoomOnglet = t;
        ZoomBulleMaj();
        PlacerZoomBulle();
        var ancre = zoomBadge.Visible ? zoomBadge.RectangleToScreen(zoomBadge.ClientRectangle) : addr.RectangleToScreen(new Rectangle(addr.Width - S(40), 0, S(40), addr.Height));
        zoomCarte.Ouvrir(this, ancre);
    }

    /// Le pourcentage affiché suit le zoom ; la carte reste ouverte 1,5 s de plus.
    void ZoomBulleMaj()
    {
        if (zoomCarte == null) return;
        double z = 1;
        try { if (Cur?.View?.CoreWebView2 != null) z = Cur.View.ZoomFactor; } catch { }
        zoomCarte.Titre = "Zoom : " + SitePrefs.ZoomLabel(z);
        zoomCarte.Poser(theme);
        zoomCarte.Prolonger();
    }

    void PlacerZoomBulle()
    {
        if (zoomCarte == null || zoomCarte.IsDisposed) return;
        zoomCarte.Location = addr.PointToScreen(new Point(addr.Width - zoomCarte.Width, addr.Height + S(8)));
    }

    void FermerZoomBulle() { if (zoomCarte is { Visible: true }) zoomCarte.Cacher(this); }

    // ---------- badge du champ ----------

    /// Montre, cache ou élargit le badge du zoom en glissant (le champ suit à chaque image).
    void ZoomBadgeLargeur(bool montrer, int largeur)
    {
        var cle = (zoomBadge, "largeur");
        int cible = montrer ? largeur : 0;
        if (!Anim.Anime(cle) && (montrer ? zoomBadge.Visible && zoomBadge.Width == cible : !zoomBadge.Visible)) return;
        if (!Anim.On || !IsHandleCreated)
        {
            Anim.Run(0, null, key: cle);
            zoomBadge.Width = largeur; zoomBadge.Visible = montrer; addr.PerformLayout();
            return;
        }
        if (montrer && !zoomBadge.Visible) { zoomBadge.Width = 0; zoomBadge.Visible = true; }
        int w0 = zoomBadge.Width;
        Anim.Run(montrer ? 160 : 120, k =>
        {
            int w = (int)Math.Round(w0 + (cible - w0) * k);
            if (zoomBadge.Width != w) { zoomBadge.Width = w; addr.PerformLayout(); }
        }, () =>
        {
            if (!montrer) { zoomBadge.Visible = false; zoomBadge.Width = largeur; }
            addr.PerformLayout();
        }, Anim.OutCubic, key: cle);
    }
}
