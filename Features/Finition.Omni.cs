// 5.4.0 « finition » : propositions de la barre d'adresse.
// - collées au champ (2 px dessous, même largeur), coins arrondis par Windows 11 (ombre comprise) ;
// - la hauteur glisse (140 ms, OutCubic) quand le nombre de lignes change, reprise depuis la hauteur courante ;
//   moins d'animations : la hauteur change d'un coup ;
// - quand les suggestions du moteur arrivent, les lignes déjà montrées gardent leur place (plus de lignes qui sautent sous la souris).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

partial class BrowserForm
{
    Rectangle omniFin;

    /// Place finale de la liste (tests).
    internal Rectangle OmniFin => omniFin;

    /// Pose la liste : glisse vers la nouvelle hauteur si elle est déjà à l'écran, sinon s'y pose tout de suite.
    void OmniPoser(Rectangle fin)
    {
        omniFin = fin;
        var cle = (omni, "hauteur");
        bool glisse = omni.Visible && Anim.On && omni.Width == fin.Width && (omni.Height != fin.Height || Anim.Anime(cle));
        if (!glisse) { Anim.Run(0, null, key: cle); if (omni.Bounds != fin) omni.Bounds = fin; return; }
        int h0 = omni.Height;
        if (omni.Location != fin.Location) omni.Location = fin.Location;
        Anim.Run(140, k =>
        {
            if (omni.IsDisposed) return;
            int h = (int)Math.Round(h0 + (omniFin.Height - h0) * k);
            if (omni.Height != h) omni.Height = h;
        }, () => { if (!omni.IsDisposed && omni.Bounds != omniFin) omni.Bounds = omniFin; }, Anim.OutCubic, key: cle);
    }

    /// Suggestions du moteur qui arrivent : celles déjà montrées gardent leur ordre (donc leur ligne), les nouvelles suivent.
    internal static List<string> SuggestionsStables(IList<string> montrees, IList<string> nouvelles, int max)
    {
        var res = new List<string>();
        foreach (var s in montrees)
            if (nouvelles.Any(n => n.Equals(s, StringComparison.OrdinalIgnoreCase)) && !res.Contains(s, StringComparer.OrdinalIgnoreCase)) res.Add(s);
        foreach (var n in nouvelles)
            if (!res.Contains(n, StringComparer.OrdinalIgnoreCase)) res.Add(n);
        return res.Take(max).ToList();
    }

    List<string> SuggestionsMontrees() => omni.Rows.Where(r => r.Kind == "suggest").Select(r => r.Title).ToList();
}
