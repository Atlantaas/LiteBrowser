// 5.4.0 « finition » : Ctrl+D et l'étoile comme dans un vrai navigateur.
// Avant : Ctrl+D sur une page déjà en favori l'effaçait sans rien dire. Maintenant : l'étoile se remplit avec une petite
// impulsion et une carte « Ajouté aux favoris » s'ouvre sous elle (Retirer, Modifier le nom, Terminé). Sur une page déjà
// en favori, Ctrl+D et l'étoile rouvrent la même carte : on retire seulement par le bouton « Retirer » (ou l'entrée explicite
// « Retirer cette page des favoris » du menu). Moins d'animations : l'étoile se remplit sans impulsion, la carte en fondu.
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using LiteCore;

partial class BrowserForm
{
    CarteFinition carteFavori;
    string carteFavoriUrl;
    /// Tests : la carte du favori (ou null).
    internal CarteFinition CarteFavori => carteFavori;

    /// Ctrl+D, clic sur l'étoile, commande « favorite » : ajoute la page si besoin, puis montre la carte.
    void FavoriGeste()
    {
        var c = Core;
        if (c == null || Cur.IsHome || string.IsNullOrEmpty(c.Source) || IsLocalPage(c.Source)) return; // pas d'étoile sur les pages de LiteBrowser : pas de favori invisible
        var url = c.Source;
        bool deja = favorites.Exists(f => f.Url == url);
        if (deja && carteFavori is { Visible: true } && carteFavoriUrl == url) { FermerCarteFavori(); return; } // re-clic : referme, comme un menu
        if (!deja)
        {
            favorites.Add((Clean(c.DocumentTitle is { Length: > 0 } t ? t : url), url));
            AddSuggestion(url);
            SaveList(favPath, favorites);
            RefreshFavBar();
            UpdateUi();
            RefreshHomeTabs();
            PulserEtoile();
        }
        MontrerCarteFavori(url, deja);
    }

    /// Retire la page des favoris (bouton « Retirer » de la carte, entrée explicite du menu).
    void RetirerFavori(string url)
    {
        int i = favorites.FindIndex(f => f.Url == url);
        if (i < 0) return;
        favorites.RemoveAt(i);
        SaveList(favPath, favorites);
        RefreshFavBar();
        UpdateUi();
        RefreshHomeTabs();
    }

    void RenommerFavori(string url, string nom)
    {
        nom = (nom ?? "").Trim();
        int i = favorites.FindIndex(f => f.Url == url);
        if (i < 0 || nom.Length == 0) return;
        favorites[i] = (Clean(nom), url);
        SaveList(favPath, favorites);
        RefreshFavBar();
        RefreshHomeTabs();
    }

    /// Étoile : échelle 1 → 1,18 → 1 en 220 ms (OutBack). Moins d'animations : rien (elle est déjà pleine).
    void PulserEtoile()
    {
        if (!Anim.On) { addr.Star.Echelle = 1; addr.Star.Invalidate(); return; }
        Anim.Run(220, k => { addr.Star.Echelle = 1 + .18f * MathF.Sin(MathF.PI * Math.Clamp(k, 0, 1)); addr.Star.Invalidate(); },
            () => { addr.Star.Echelle = 1; addr.Star.Invalidate(); }, Anim.Linear, key: (addr.Star, "pulse"));
    }

    void MontrerCarteFavori(string url, bool deja)
    {
        if (carteFavori == null || carteFavori.IsDisposed)
        {
            carteFavori = new CarteFinition(iconFont, "Favori") { Glyphe = Glyphs.StarFill };
            carteFavori.Fermer += FermerCarteFavori;
            carteFavori.Valide += nom => { RenommerFavori(carteFavoriUrl, nom); FermerCarteFavori(); };
            Deactivate += (_, _) => { if (carteFavori is { Visible: true, Saisie: false } && !carteFavori.ContainsFocus) BeginInvoke(new Action(() => { if (!carteFavori.ContainsFocus) FermerCarteFavori(); })); };
            LocationChanged += (_, _) => PlacerCarteFavori();
            Resize += (_, _) => { if (WindowState == FormWindowState.Minimized) FermerCarteFavori(); else PlacerCarteFavori(); };
        }
        carteFavoriUrl = url;
        var fav = favorites.FirstOrDefault(f => f.Url == url);
        var k = carteFavori;
        k.Titre = deja ? "Dans tes favoris" : "Ajouté aux favoris";
        k.Texte = fav.Title ?? url;
        k.Note = SiteList.Host(url) ?? "";
        k.Boutons.Clear();
        k.Boutons.Add(new CarteFinition.Bouton { Libelle = "Retirer", Faire = () => { RetirerFavori(carteFavoriUrl); FermerCarteFavori(); } });
        k.Boutons.Add(new CarteFinition.Bouton { Libelle = "Modifier", Faire = () => carteFavori.Modifier(favorites.FirstOrDefault(f => f.Url == carteFavoriUrl).Title ?? "") });
        k.Boutons.Add(new CarteFinition.Bouton { Libelle = "Terminé", Principal = true, Faire = FermerCarteFavori });
        k.Poser(theme);
        PlacerCarteFavori();
        addr.Star.Open = true;
        k.Ouvrir(this, addr.Star.RectangleToScreen(addr.Star.ClientRectangle));
    }

    void PlacerCarteFavori()
    {
        if (carteFavori is not { Visible: true } && carteFavoriUrl == null) return;
        if (carteFavori == null || carteFavori.IsDisposed) return;
        // sous l'étoile, aligné à droite sur la fin du champ
        carteFavori.Location = addr.PointToScreen(new Point(addr.Width - carteFavori.Width, addr.Height + S(8)));
    }

    void FermerCarteFavori()
    {
        addr.Star.Open = false;
        if (carteFavori is not { Visible: true }) return;
        bool avaitClavier = carteFavori.ContainsFocus;
        carteFavori.Cacher(this);
        if (avaitClavier && Cur?.View is { IsDisposed: false } v && !Cur.IsHome) { try { v.Focus(); } catch { } }
    }

    /// Échap : ferme la carte du favori. Changement d'onglet ou de page : elle se referme aussi.
    bool FinitionEchap()
    {
        if (carteFavori is { Visible: true }) { FermerCarteFavori(); return true; }
        if (zoomCarte is { Visible: true }) { FermerZoomBulle(); return true; } // Features/Finition.Zoom.cs
        return DlEchap(); // Features/Finition.Telechargements.cs
    }

    void FinitionPageChangee()
    {
        if (carteFavori is { Visible: true } && Core?.Source != carteFavoriUrl) FermerCarteFavori();
        if (zoomCarte is { Visible: true } && Cur != zoomOnglet) FermerZoomBulle(); // autre onglet : son zoom n'est pas celui de la carte
    }
}
