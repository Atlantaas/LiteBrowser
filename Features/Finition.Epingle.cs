// 5.4.0 « finition » : épingler et désépingler animés.
// Avant : l'onglet passait d'un coup de sa largeur (jusqu'à 240 px) à 40 px, et ses voisins sautaient de place.
// Maintenant : l'onglet glisse et change de largeur depuis l'endroit où il était dessiné (220 ms, OutCubic), par-dessus ses
// voisins ; les voisins qui changent de place glissent avec le ressort des onglets (Zaki L2). Un nouveau geste repart de ce
// qui est dessiné. Moins d'animations : tout se pose d'un coup, comme avant.
using System.Collections.Generic;
using System.Drawing;
using LiteCore;

partial class TabStrip
{
    BrowserTab pinMorph;
    RectangleF pinDe;
    float pinK = 1;
    /// Épinglés qui glissent d'une case (un onglet désépinglé avant eux libère sa place).
    readonly HashSet<BrowserTab> pinGlisse = new();

    /// Place dessinée de l'onglet i : celle de la mise en page, sauf pour l'onglet qui s'épingle ou se désépingle.
    Rectangle TabRect(int i)
    {
        var r = TabRectBase(i);
        if (pinGlisse.Count > 0 && i >= 0 && i < Tabs.Count && Tabs[i].Pinned && pinGlisse.Contains(Tabs[i]))
        {
            float d = DecalDe(i);
            if (System.Math.Abs(d) < .5f && pinK >= 1) pinGlisse.Remove(Tabs[i]); else r.X += (int)System.Math.Round(d);
        }
        if (pinMorph == null || pinK >= 1 || i < 0 || i >= Tabs.Count || Tabs[i] != pinMorph) return r;
        return Rectangle.Round(new RectangleF(Anim.Lerp(pinDe.X, r.X, pinK), r.Y, Anim.Lerp(pinDe.Width, r.Width, pinK), r.Height));
    }

    /// Onglet en train de s'épingler : dessiné devant ses voisins (null si aucun).
    int EpingleDessus() => pinMorph != null && pinK < 1 ? Tabs.IndexOf(pinMorph) : -1;

    /// Places dessinées de tous les onglets, juste avant d'épingler ou de désépingler.
    public Dictionary<BrowserTab, RectangleF> PlacesDessinees()
    {
        var d = new Dictionary<BrowserTab, RectangleF>();
        for (int i = 0; i < Tabs.Count; i++) d[Tabs[i]] = TabRect(i);
        return d;
    }

    /// Après le changement : l'onglet part de sa place dessinée, les voisins déplacés glissent vers leur case.
    public void AnimerEpingle(BrowserTab t, Dictionary<BrowserTab, RectangleF> avant)
    {
        Anim.Run(0, null, key: (this, "needle")); needleK = 1; // la porte suit l'onglet dessiné (pas d'aiguille en plus)
        if (!Anim.On || !avant.TryGetValue(t, out var de)) { pinMorph = null; pinK = 1; Anim.Run(0, null, key: (this, "pin")); Invalidate(); return; }
        bool lance = false;
        for (int k = 0; k < Tabs.Count; k++)
        {
            var x = Tabs[k];
            if (x == t || !avant.TryGetValue(x, out var vu)) continue;
            float d = vu.X - (x.Pinned ? TabRectBase(k).X : TabLeft(k));
            if (x.Pinned && System.Math.Abs(d) >= .5f) pinGlisse.Add(x);
            if (System.Math.Abs(d) < .5f) continue;
            var m = Mat(x);
            m.Decal ??= new Ressort(Ressort.Vif);
            m.Decal.Reglage = Ressort.Vif;
            m.Decal.Tenir(d, m.Decal.Vitesse);
            m.Decal.Viser(0);
            lance = true;
        }
        if (matieres.TryGetValue(t, out var mt)) mt.Decal = null; // l'onglet lui-même suit sa propre courbe
        pinMorph = t; pinDe = de; pinK = 0;
        Anim.Run(220, k => { pinK = k; Invalidate(); }, () => { pinK = 1; pinMorph = null; Invalidate(); }, Anim.OutCubic, key: (this, "pin"));
        if (lance) Reveiller();
        Invalidate();
    }

    /// Tests : l'onglet en train de s'épingler et sa progression.
    public (BrowserTab Tab, float K) Epinglage => (pinMorph, pinK);
}
