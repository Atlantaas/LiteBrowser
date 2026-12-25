// 5.4.0 « finition » : survol des onglets.
// Avant : la pastille de survol venait en 120 ms mais disparaissait d'un coup ; la croix surgissait et le titre raccourcissait
// au survol (il changeait de longueur sous la souris).
// Maintenant : entrée en 120 ms, sortie en 180 ms (reprise depuis l'état courant si la souris revient) ; la place de la croix
// est toujours réservée, la croix apparaît et s'efface en fondu avec la pastille ; le titre garde sa longueur.
// Moins d'animations : fondus gardés (120 / 180 ms), rien ne bouge.
using System;
using System.Collections.Generic;

partial class TabStrip
{
    /// Onglets que la souris vient de quitter, avec la force de leur pastille qui s'efface.
    readonly Dictionary<BrowserTab, float> survolSortants = new();

    /// Force du survol de l'onglet i (0 à 1) : celui sous la souris, ou un de ceux qu'elle vient de quitter.
    float SurvolK(BrowserTab t, int i)
    {
        if (i == hover && i >= 0) return hoverK;
        return t != null && survolSortants.TryGetValue(t, out var k) ? k : 0;
    }

    /// La souris arrive sur l'onglet h (ou quitte la barre : h = -1) en venant de l'onglet ancien.
    void SurvolChange(int ancien, int h)
    {
        // la souris revient sur un onglet qui s'efface : on repart de ce qui est dessiné
        float from = h >= 0 && h < Tabs.Count && survolSortants.TryGetValue(Tabs[h], out var kh) ? kh : 0;
        if (h >= 0 && h < Tabs.Count) { Anim.Run(0, null, key: (this, "tabhov-out", Tabs[h])); survolSortants.Remove(Tabs[h]); }
        if (ancien >= 0 && ancien < Tabs.Count && ancien != Selected && ancien != h)
        {
            var t = Tabs[ancien];
            float k0 = hoverK;
            survolSortants[t] = k0;
            Anim.Run(Math.Max(1, (int)(180 * k0)), k => { if (survolSortants.ContainsKey(t)) survolSortants[t] = k0 * (1 - k); Invalidate(); },
                () => survolSortants.Remove(t), Anim.Linear, key: (this, "tabhov-out", t), fade: true);
        }
        if (h >= 0 && h < Tabs.Count && h != Selected)
        {
            hoverK = from;
            Anim.Run(Math.Max(1, (int)(120 * (1 - from))), k => { hoverK = from + (1 - from) * k; Invalidate(); }, null, Anim.Linear, key: (this, "tabhov"), fade: true);
        }
    }

    /// Tests : force du survol de l'onglet i.
    public float SurvolDe(int i) => i >= 0 && i < Tabs.Count ? SurvolK(Tabs[i], i) : 0;
    /// Tests : simule la souris qui passe d'un onglet à l'autre (aucun mouvement réel du pointeur).
    public void SimulerSurvolOnglet(int h)
    {
        if (h == hover) return;
        SurvolChange(hover, h);
        hover = h;
        Invalidate();
    }
}
