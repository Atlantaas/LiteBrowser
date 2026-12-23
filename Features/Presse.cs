// Passe « Inégalable », lot 2 · niveau 1 « la réponse » (R1 à R3) : une seule brique pour tous les boutons dessinés à la main.
// Appui : le fond passe de Hover à AccentSoft et l'icône descend de 1 px en 80 ms ; relâcher : retour en 140 ms (OutCubic),
// depuis la valeur du moment (relâcher pendant l'appui ne saute pas). Avec « réduire les animations », le fond garde son
// fondu mais rien ne se déplace. L'action du bouton ne l'attend jamais : elle part au clic, comme avant.
using System.Drawing;
using System.Windows.Forms;

sealed class Presse
{
    public const int AppuiMs = 80, RelacheMs = 140;
    readonly Control hote;
    readonly object cle;
    public Presse(Control hote) { this.hote = hote; cle = (this, "presse"); }

    /// 0 = repos, 1 = enfoncé (déjà passé dans la courbe).
    public float K { get; private set; }
    public bool Enfonce { get; private set; }

    public void Appui() { Enfonce = true; Vers(1, AppuiMs); }
    public void Relache() { if (!Enfonce && K <= 0) return; Enfonce = false; Vers(0, RelacheMs); }

    void Vers(float cible, int ms)
    {
        float de = K;
        if (de == cible) { Anim.Run(0, _ => K = cible, key: cle); hote.Invalidate(); return; } // un retour en cours est arrêté net
        // fade : le fond reste animé même quand Windows réduit les animations (seul l'enfoncement est coupé)
        Anim.Run(ms, k => { K = Anim.Lerp(de, cible, k); if (!hote.IsDisposed) hote.Invalidate(); }, null, Anim.OutCubic, key: cle, fade: true);
    }

    /// Enfoncement de l'icône ou du texte, en pixels (0 ou 1) ; toujours 0 avec « réduire les animations ».
    public int Decalage => Anim.On && K >= .5f ? 1 : 0;

    /// Fond : de la couleur de repos (survol) vers l'accent doux.
    public Color Fond(Color repos, Color appui) => K <= 0 ? repos : G.Mix(repos, appui, K);
}
