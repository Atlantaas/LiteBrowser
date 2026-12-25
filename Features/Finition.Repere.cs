// 5.4.0 « finition » : rattacher une fenêtre, avec un repère d'insertion.
// Avant : en glissant une fenêtre sortie au-dessus de la barre d'onglets, rien ne disait où l'onglet allait se ranger.
// Maintenant : un trait d'accent (2 px, bouts arrondis) apparaît entre les onglets, là où l'onglet reviendra (fondu de 120 ms),
// glisse d'une place à l'autre (100 ms, OutCubic, repris depuis sa position) et s'efface en 120 ms quand la fenêtre quitte
// la barre ou y est lâchée. La place est la même que celle où l'onglet sera rangé (épinglés avec les épinglés).
// Moins d'animations : le trait saute d'une place à l'autre, le fondu reste.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using LiteCore;

partial class TabStrip
{
    float repereX = -1, repereA;
    int? repereIndex;
    Pen reperePen;

    /// Tests : place visée, position dessinée et opacité du repère.
    public (int? Index, float X, float A) Repere => (repereIndex, repereX, repereA);

    float RepereCible(int i)
    {
        if (Tabs.Count == 0) return ViewLeft;
        return i >= Tabs.Count ? TabRect(Tabs.Count - 1).Right : TabRect(Math.Max(0, i)).Left;
    }

    /// Montre le repère avant l'onglet i (i = nombre d'onglets : à la fin), ou le cache (null).
    public void RepereInsertion(int? i)
    {
        if (i == repereIndex) return;
        var avant = RepereZone();
        repereIndex = i;
        if (i is int idx)
        {
            float cible = RepereCible(idx);
            bool neuf = repereA <= 0 || repereX < 0;
            if (neuf) repereX = cible;
            float x0 = repereX, a0 = repereA;
            if (neuf || !Anim.On) repereX = cible;
            else Anim.Run(100, k => { var z = RepereZone(); repereX = Anim.Lerp(x0, cible, k); Invalider(z); }, null, Anim.OutCubic, key: (this, "repere-x"));
            if (a0 < 1) Anim.Run(Math.Max(1, (int)(120 * (1 - a0))), k => { repereA = a0 + (1 - a0) * k; Invalider(RepereZone()); }, null, Anim.Linear, key: (this, "repere-a"), fade: true);
        }
        else
        {
            float a0 = repereA;
            Anim.Run(0, null, key: (this, "repere-x"));
            Anim.Run(Math.Max(1, (int)(120 * a0)), k => { repereA = a0 * (1 - k); Invalider(RepereZone()); }, () => { repereA = 0; repereX = -1; }, Anim.Linear, key: (this, "repere-a"), fade: true);
        }
        Invalider(avant); Invalider(RepereZone());
    }

    Rectangle RepereZone() => repereX < 0 ? Rectangle.Empty : new Rectangle((int)repereX - Sc(4), 0, Sc(8), Height);
    void Invalider(Rectangle r) { if (!r.IsEmpty) Invalidate(r); }

    void DessinerRepere(Graphics g)
    {
        if (repereA <= 0 || repereX < 0) return;
        var c = Color.FromArgb((int)(255 * Math.Clamp(repereA, 0, 1)), Theme.Accent);
        reperePen ??= new Pen(c, Sc(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round }; // gardé : aucune allocation à chaque image
        reperePen.Color = c;
        g.DrawLine(reperePen, repereX, Sc(10), repereX, Height - Sc(6));
    }
}

partial class BrowserForm
{
    /// Fenêtre sortie glissée : repère d'insertion sur la barre d'onglets tant qu'elle la survole.
    internal void RepereSuivre(DetachedWindow w, Point ecran)
    {
        if (w == null || w.IsDisposed || !OverTabStrip(ecran)) { strip.RepereInsertion(null); return; }
        strip.RepereInsertion(TabPlace.InGroup(DropIndex(ecran), w.Tab.Pinned, tabs.TakeWhile(x => x.Pinned).Count(), tabs.Count));
    }
}
