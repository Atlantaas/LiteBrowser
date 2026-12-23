// Passe « Inégalable », lot 3 : continuités et moment de fin.
// - C7 : la palette (barre d'adresse en mode « > ») naît de la barre ; elle ne s'anime plus dès qu'on tape (Features/Apparition.cs).
// - M2 « tu l'as fait » : à la fin naturelle d'une Bulle Focus, la pastille Focus se remplit jusqu'au bout, « 25 min tenues »
//   s'écrit (durée réellement tenue), puis la proposition (« Cocher ta tâche du jour ? ») arrive, à 1,2 s. Une seule fois par
//   bulle. Jamais pendant le recueil (M1) : si le recueil bouge, M2 attend qu'il ait fini ; si le recueil part pendant M2, M2 se
//   pose aussitôt (M1 est prioritaire). Réduire les animations : la pastille pleine et le texte tout de suite.
//   Rien n'est créé à chaque image : deux nombres changent (Pour, Ecrit) et la pastille réutilise sa forme et son pinceau.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Forms;
using LiteCore;

partial class BrowserForm
{
    // ================== C7 · la palette ==================
    bool PaletteMode => omni.Rows.Count > 0 && omni.Rows[0].Kind == "cmd";

    /// Première apparition des propositions : la palette naît de la barre d'adresse ; les suggestions ordinaires (on tape une
    /// adresse) apparaissent sans mouvement.
    void PaletteOuvrir()
    {
        bool palette = PaletteMode;
        omni.Opacity = palette ? 0 : 1;
        omni.Show(this);
        if (palette) Apparition.Ouvrir(omni, addr.RectangleToScreen(addr.ClientRectangle), this, 0);
    }

    void PaletteFermer() { if (PaletteMode || Apparition.EnCours(omni)) Apparition.Fermer(omni, this); }

    // ================== M2 · fin de Bulle Focus ==================
    string focusFinTexte;      // « 25 min tenues » tant que le moment est à l'écran
    bool focusFinLance;        // la pastille du moment est montrée (après l'attente du recueil)
    long focusFinBulle;        // bulle déjà saluée (heure de départ) : une seule fois par bulle
    Action focusFinProposer;   // la proposition, faite une seule fois
    Timer focusFinGarde;
    /// Test « continuites » : heures (ms) de chaque image du moment, pour le budget (aucune image au-delà de 32 ms).
    internal List<double> focusFinImages;
    public bool FocusFinEnCours => focusFinTexte != null;

    bool FocusFinPreparer(TimeSpan tenu)
    {
        long id = focusStartedAt.Ticks;
        if (focusChip == null || id == focusFinBulle) return false;
        FocusFinFinir();
        focusFinBulle = id;
        focusFinTexte = FocusFin.Texte(tenu);
        focusFinLance = false;
        return true;
    }

    void FocusFinJouer(Action proposer)
    {
        focusFinProposer = proposer;
        if (recueilAnime)
        {
            // le recueil (M1) bouge encore : M2 attend sa fin, image par image sur la même horloge
            Anim.Mouvoir((focusChip, "fin-attend"), _ =>
            {
                if (recueilAnime) return true;
                BeginInvoke(new Action(FocusFinLancer));
                return false;
            });
            return;
        }
        FocusFinLancer();
    }

    void FocusFinLancer()
    {
        if (focusFinTexte == null || IsDisposed) return; // posé ou annulé entre-temps
        focusFinLance = true;
        focusChip.PourGauche = true; focusChip.PourAlpha = 1; focusChip.Pour = 0; focusChip.Ecrit = 0;
        UpdateFocusChip(); // « 25 min tenues » : la pastille prend sa largeur une seule fois, vide, texte pas encore écrit
        if (!Anim.On || !focusChip.Visible || !toolbar.Visible)
        {
            // réduire les animations, ou pas de place pour la pastille : le texte et la proposition tout de suite
            FocusFinPoser(1, 1);
            FocusFinProposerMaintenant();
            FocusFinGarder();
            return;
        }
        var sw = focusFinImages != null ? Stopwatch.StartNew() : null;
        Anim.Run(FocusFin.Proposer, k =>
        {
            if (sw != null) focusFinImages.Add(sw.Elapsed.TotalMilliseconds);
            var (p, e) = FocusFin.A(k * FocusFin.Proposer);
            FocusFinPoser(p, e);
        }, () => { FocusFinPoser(1, 1); FocusFinProposerMaintenant(); FocusFinGarder(); }, Anim.Linear, key: (focusChip, "fin"));
    }

    void FocusFinPoser(float pour, float ecrit)
    {
        if (focusChip.Pour == pour && focusChip.Ecrit == ecrit) return;
        focusChip.Pour = pour; focusChip.Ecrit = ecrit;
        focusChip.Invalidate();
    }

    void FocusFinProposerMaintenant() { var p = focusFinProposer; focusFinProposer = null; p?.Invoke(); }

    /// La pastille reste 3 s après la proposition, puis s'en va.
    void FocusFinGarder()
    {
        if (focusFinGarde == null)
        {
            focusFinGarde = new Timer { Interval = FocusFin.Garder };
            focusFinGarde.Tick += (_, _) => { focusFinGarde.Stop(); FocusFinEffacer(); };
        }
        focusFinGarde.Stop(); focusFinGarde.Start();
    }

    void FocusFinEffacer()
    {
        focusFinGarde?.Stop();
        if (focusFinTexte == null) return;
        focusFinTexte = null; focusFinLance = false;
        if (focusChip == null) return;
        focusChip.Pour = 0; focusChip.Ecrit = 1; focusChip.PourGauche = false;
        UpdateFocusChip();
    }

    /// Le recueil part, ou une nouvelle bulle commence : le moment se pose tout de suite, la proposition n'est jamais perdue.
    void FocusFinFinir()
    {
        if (focusFinTexte == null) return;
        Anim.Arreter((focusChip, "fin-attend"));
        Anim.Run(0, null, key: (focusChip, "fin")); // arrête l'animation en cours (sans rien rejouer)
        FocusFinProposerMaintenant();
        FocusFinEffacer();
    }

    /// UpdateFocusChip pendant le moment : la pastille dit « 25 min tenues ». Vrai si c'est le cas.
    bool FocusFinPastille()
    {
        if (!focusFinLance || focusFinTexte == null || FocusOn || CurrentPass() != null) return false;
        focusChip.Text = focusFinTexte;
        focusChip.Subtle = true;
        focusChip.Tag = "on";
        focusChip.Theme = theme; focusChip.BackColor = theme.Bar;
        tip.SetToolTip(focusChip, "Bulle Focus terminée : bravo");
        focusChip.Invalidate();
        LayoutToolbar();
        return true;
    }
}
