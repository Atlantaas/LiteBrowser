// Passe « Inégalable », lot 2 · la signature « la matière de l'onglet » (C1 à C6) et le moteur de la barre.
// Un onglet n'apparaît ni ne disparaît jamais d'un coup : il naît de ce qui l'a créé (le +, ou le bord droit de son parent),
// il se replie quand il part, il revient à son ancienne place avec un filet d'accent qui court, et ses voisins se poussent
// comme de la matière. Tout est mené par des ressorts au temps réel (Features/Ressort.Logique.cs) sur l'horloge unique
// d'Anim, qui ne tourne que tant qu'un ressort bouge. L'état vrai (liste des onglets, onglet affiché, page) est posé tout
// de suite : le mouvement est dessiné par-dessus, la page n'attend jamais.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;
using LiteCore;

partial class TabStrip
{
    // ---------- État ----------
    sealed class Matiere
    {
        public Ressort Grow;          // naissance (C1, C2, C4) : fraction de la largeur, 0 → 1
        public Ressort Decal;         // décalage (px) : voisins qui se poussent, onglet glissé puis lâché (C5)
        public float TitreMs = -1;    // fondu du titre (80 ms), lancé à 60 % de la largeur ; −1 = pas lancé
        public float TitreK = 1;
        public float FiletMs = float.NaN; // C4 : filet d'accent qui court sous l'onglet retrouvé (NaN = aucun)
    }
    readonly Dictionary<BrowserTab, Matiere> matieres = new();
    Matiere Mat(BrowserTab t) { if (!matieres.TryGetValue(t, out var m)) matieres[t] = m = new Matiere(); return m; }

    /// Onglet qui part (C3, C6) : il n'est plus dans la liste, sa pastille se replie à sa place pendant que son contenu s'efface.
    sealed class Fantome
    {
        public int Index;             // il est dessiné juste avant Tabs[Index]
        public Ressort W;             // largeur (px), → 0
        public float AttenteMs;       // cascade du rangement (C6)
        public float ContenuMs;       // fondu du contenu, 90 ms
        public string Titre, Glyphe;
        public Bitmap Icone;
        public bool Prive;
    }
    readonly List<Fantome> fantomes = new();

    public const int TitreFonduMs = 80, ContenuFonduMs = 90, FiletMsTotal = 360, FiletAttenteMs = 220, FonduReduitMs = 120;
    public const int CascadeEcartMs = 35, CascadeMax = 6;

    Ressort largeurR, defilR;
    float largeurEcrite = -1, defilEcrit = float.NaN;
    /// Dernière largeur d'onglet dessinée : point de départ d'un mouvement (ce que l'œil a vu, pas la nouvelle cible).
    float largeurPeinte = -1;
    object cleMoteur;
    object CleMoteur => cleMoteur ??= (this, "matiere");
    /// Un ressort de la barre bouge : l'horloge d'Anim tourne pour lui. Faux au repos (aucun minuteur).
    public bool Animating => Anim.Meut(CleMoteur);

    /// Démarre l'horloge de la barre depuis l'état affiché (sans effet si elle tourne déjà).
    void Reveiller()
    {
        if (IsDisposed) return;
        if (!Anim.Meut(CleMoteur))
        {
            float cible = TabWidth();
            float w0 = largeurPeinte > 0 && Math.Abs(largeurPeinte - cible) < Math.Max(ViewW, Sc(240)) ? largeurPeinte : curW > 0 ? curW : cible;
            (largeurR ??= new Ressort(Ressort.Vif)).Poser(w0);
            curW = largeurEcrite = w0;
            (defilR ??= new Ressort(Ressort.Vif)).Poser(scrollX);
            defilEcrit = scrollX;
            Anim.Mouvoir(CleMoteur, Pas);
        }
        Invalidate();
    }

    /// Une image du moteur : dt en ms (plafonné à 32 par Anim). Rend vrai tant que quelque chose bouge.
    bool Pas(float dt)
    {
        if (IsDisposed) return false;
        bool reduit = !Anim.On, bouge = false;
        // valeurs posées par ailleurs (fin du gel des fermetures, redimensionnement) : le ressort repart de là, sans saut
        if (curW != largeurEcrite) largeurR.Poser(curW);
        if (scrollX != defilEcrit) defilR.Poser(scrollX);

        float cible = TabWidth();
        if (reduit) largeurR.Poser(cible);
        else { largeurR.Viser(cible); bouge |= largeurR.Avancer(dt); }
        curW = largeurEcrite = Math.Max(1, largeurR.Valeur);

        foreach (var t in Tabs)
        {
            if (!matieres.TryGetValue(t, out var m)) continue;
            if (m.Grow != null)
            {
                m.Grow.Unite = Math.Max(1, curW);
                if (reduit) m.Grow.Poser(1); else bouge |= m.Grow.Avancer(dt);
                t.Grow = Math.Clamp(m.Grow.Valeur, 0, 1);
                if (m.Grow.AuRepos && m.Grow.Valeur >= 1) { m.Grow = null; t.Grow = 1; }
            }
            if (m.TitreMs < 0 && t.Grow >= .6f) m.TitreMs = 0; // C1 : le titre apparaît à 60 % de la largeur
            if (m.TitreMs >= 0 && m.TitreK < 1)
            {
                m.TitreMs += dt;
                m.TitreK = reduit ? 1 : Math.Min(1, m.TitreMs / TitreFonduMs);
                if (m.TitreK < 1) bouge = true;
            }
            if (m.Decal != null && t != tenuTab)
            {
                if (reduit) m.Decal = null;
                else if (!m.Decal.Avancer(dt)) m.Decal = null;
                else bouge = true;
            }
            if (!float.IsNaN(m.FiletMs))
            {
                m.FiletMs += dt;
                if (m.FiletMs >= (reduit ? FonduReduitMs : FiletMsTotal)) m.FiletMs = float.NaN; else bouge = true;
            }
        }

        for (int k = fantomes.Count - 1; k >= 0; k--)
        {
            var f = fantomes[k];
            f.Index = Math.Clamp(f.Index, 0, Tabs.Count);
            if (reduit) { JeterFantome(k); continue; }
            if (f.AttenteMs > 0) { f.AttenteMs -= dt; bouge = true; continue; }
            f.ContenuMs += dt;
            bool w = f.W.Avancer(dt);
            if (!w && f.ContenuMs >= ContenuFonduMs) { JeterFantome(k); continue; }
            bouge = true;
        }

        ClampTarget();
        if (reduit) defilR.Poser(scrollTarget);
        else { defilR.Viser(scrollTarget); bouge |= defilR.Avancer(dt); }
        scrollX = defilEcrit = defilR.Valeur;

        Invalidate();
        if (!bouge) Purger();
        return bouge;
    }

    readonly List<BrowserTab> aPurger = new();
    /// Fin du mouvement : on oublie l'état des onglets partis (fenêtre détachée…) et de ceux qui ne bougent plus.
    void Purger()
    {
        aPurger.Clear();
        foreach (var (t, m) in matieres)
            if (!Tabs.Contains(t) || (m.Grow == null && m.Decal == null && m.TitreK >= 1 && float.IsNaN(m.FiletMs) && t != tenuTab)) aPurger.Add(t);
        foreach (var t in aPurger) matieres.Remove(t);
        aPurger.Clear();
    }

    void JeterFantome(int k) { fantomes[k].Icone?.Dispose(); fantomes.RemoveAt(k); }

    /// Ce qui reste des fantômes avant l'onglet i (place qu'ils tiennent encore dans la bande).
    float FantomesAvant(int i)
    {
        float x = 0;
        foreach (var f in fantomes) if (f.Index <= i) x += Math.Max(0, f.W.Valeur);
        return x;
    }

    /// Décalage dessiné de l'onglet i (voisin qui se pousse, onglet tenu ou lâché).
    float DecalDe(int i)
    {
        if (i < 0 || i >= Tabs.Count || !matieres.TryGetValue(Tabs[i], out var m) || m.Decal == null) return 0;
        return m.Decal.Valeur;
    }

    // ---------- C1 · C2 · naissance ----------

    /// Un onglet vient d'être ajouté : sa pastille s'étire depuis 0 là où il a été créé (le + pour Ctrl+T, le bord droit de son
    /// parent pour un lien) ; ses voisins se resserrent ; le titre apparaît en fondu à 60 % de la largeur.
    public void AnimateOpen(BrowserTab t)
    {
        EndCloseFreeze();
        int idx = Tabs.IndexOf(t);
        foreach (var f in fantomes) if (idx >= 0 && f.Index >= idx) f.Index++;
        if (!Anim.On || t.Pinned) { t.Grow = 1; matieres.Remove(t); Invalidate(); return; } // mouvement réduit : apparition directe
        var m = Mat(t);
        t.Grow = 0;
        m.Grow = new Ressort(Ressort.Vif, 0, Math.Max(1, largeurPeinte > 0 ? largeurPeinte : TabWidth()));
        m.Grow.Viser(1);
        m.TitreMs = -1; m.TitreK = 0;
        Reveiller();
    }

    /// L'onglet i naît et devient l'onglet affiché : la porte et l'aiguille naissent avec lui (elles ne traversent pas la barre
    /// depuis l'ancien onglet). Une aiguille en route est posée.
    bool NaissanceAffichee(int i)
    {
        if (i < 0 || i >= Tabs.Count || !matieres.TryGetValue(Tabs[i], out var m) || m.Grow == null) return false;
        Anim.Run(0, null, key: (this, "needle"));
        needleK = 1; elastMs = -1;
        return true;
    }

    // ---------- C3 · C6 · départ ----------

    long cascadeDebut;
    /// À appeler juste avant de retirer l'onglet i : sa pastille se replie (contenu effacé en 90 ms), les suivants comblent le
    /// vide. rang ≥ 0 : rangement en cascade (35 ms d'écart, 6 animés au plus ; au-delà, d'un coup).
    public void AnimateClose(int i, int rang = -1)
    {
        if (i < PinnedCount() || i >= Tabs.Count) return;
        var t = Tabs[i];
        var r = TabRect(i);
        foreach (var f in fantomes) if (f.Index > i) f.Index--;
        matieres.Remove(t);
        if (tenuTab == t) tenuTab = null;
        if (dessus == t) dessus = null;
        if (!Anim.On || rang >= CascadeMax || r.Width <= 0) { Invalidate(); return; } // mouvement réduit : disparition directe
        long now = Anim.Ms;
        if (rang == 0) cascadeDebut = now;
        var fa = new Fantome
        {
            Index = i,
            W = new Ressort(Ressort.Vif, r.Width),
            AttenteMs = rang > 0 ? Math.Max(0, cascadeDebut + rang * CascadeEcartMs - now) : 0,
            Titre = t.Title, Prive = t.Private,
            Glyphe = t.Private ? Glyphs.Private : t.IsHome ? Glyphs.Home : t.LocalGlyph ?? (t.Icon == null ? Glyphs.Globe : null),
        };
        // l'icône du site est libérée avec l'onglet : une petite copie (une seule fois, pas à chaque image)
        if (fa.Glyphe == null && t.Icon != null) try { int s = Sc(16); fa.Icone = new Bitmap(t.Icon, s, s); } catch { fa.Glyphe = Glyphs.Globe; }
        fa.W.Viser(0);
        fantomes.Add(fa);
        Reveiller();
    }

    // ---------- C4 · retrouvé ----------

    /// Onglet rouvert (Ctrl+Maj+T, Historique, « Rouvrir » du rangement) : il renaît à son ancienne place, puis un filet d'accent
    /// de 2 px court sous lui et s'efface. La page, elle, se charge tout de suite. Mouvement réduit : le filet seul, en fondu.
    public void Retrouve(BrowserTab t, int retardMs = 0)
    {
        if (t == null || !Tabs.Contains(t)) return;
        var m = Mat(t);
        m.FiletMs = Anim.On ? -(FiletAttenteMs + Math.Max(0, retardMs)) : 0;
        Reveiller();
    }
    public bool FiletEnCours(BrowserTab t) => t != null && matieres.TryGetValue(t, out var m) && !float.IsNaN(m.FiletMs);

    // ---------- C5 · glisser au pixel ----------

    BrowserTab tenuTab, dessus;
    /// Onglet dessiné devant les autres : celui qu'on tient, puis celui qu'on vient de lâcher, jusqu'à ce qu'il soit posé.
    int IndexDessus()
    {
        if (EpingleDessus() is int ep and >= 0) return ep; // 5.4.0 : l'onglet qui s'épingle passe devant (Features/Finition.Epingle.cs)
        if (dessus != null && dessus != tenuTab && (!matieres.TryGetValue(dessus, out var m) || m.Decal == null)) dessus = null;
        return dessus == null ? -1 : Tabs.IndexOf(dessus);
    }
    float prise, gesteV, gesteX;
    long gesteT;
    /// Onglet tenu à la souris (null = aucun).
    public BrowserTab Tenu => tenuTab;

    /// Le glisser commence : l'onglet suit désormais le pointeur au pixel (sauf épinglé ou mouvement réduit : il saute de case).
    void MatiereSaisir(int i, int x)
    {
        if (!Anim.On || i < 0 || i >= Tabs.Count || Tabs[i].Pinned) return;
        tenuTab = dessus = Tabs[i];
        var m = Mat(tenuTab);
        m.Decal ??= new Ressort(Ressort.Vif);
        m.Decal.Reglage = Ressort.Vif;
        prise = x - (TabLeft(i) + m.Decal.Valeur); // reprendre l'onglet pendant son retour : il repart de là où il est
        gesteV = 0; gesteX = x; gesteT = Anim.Ms;
    }

    /// Le pointeur bouge : l'onglet tenu reste sous lui (dans la zone des onglets), la vitesse du geste est suivie.
    void MatiereTenir(int x)
    {
        int i = tenuTab == null ? -1 : Tabs.IndexOf(tenuTab);
        if (i < 0) { tenuTab = null; return; }
        long now = Anim.Ms;
        float dtms = Math.Max(1, now - gesteT);
        float inst = (x - gesteX) / dtms * 1000f;
        gesteV = dtms > 100 ? inst : gesteV * .5f + inst * .5f;
        gesteX = x; gesteT = now;
        float w = CurWidth() * tenuTab.Grow;
        float left = Math.Clamp(x - prise, ViewLeft, Math.Max(ViewLeft, ViewRight - w));
        Mat(tenuTab).Decal.Tenir(left - TabLeft(i), gesteV);
        Invalidate();
    }

    /// Case où l'onglet tenu doit se ranger : celle qui contient son centre (pas le pointeur : on ne saute plus d'une case).
    int MatiereCase(int x)
    {
        int i = tenuTab == null ? -1 : Tabs.IndexOf(tenuTab);
        if (i < 0) return -1;
        int pc = PinnedCount();
        float w = CurWidth();
        float centre = TabLeft(i) + DecalDe(i) + w * tenuTab.Grow / 2;
        for (int k = pc; k < Tabs.Count; k++)
        {
            float l = TabLeft(k), rr = l + w * Tabs[k].Grow;
            if (centre >= l && centre < rr) return k;
        }
        return centre < TabLeft(pc) ? pc : Tabs.Count - 1;
    }

    readonly Dictionary<BrowserTab, float> avantDeplacement = new();
    /// Avant un changement de place pendant le glisser : où chaque onglet est dessiné.
    void MatiereAvant()
    {
        avantDeplacement.Clear();
        for (int k = 0; k < Tabs.Count; k++) avantDeplacement[Tabs[k]] = TabLeft(k) + DecalDe(k);
    }
    /// Après : les voisins qui ont changé de case repartent de là où ils étaient dessinés (ressort vif vers leur case) ;
    /// l'onglet tenu est recalé sous le pointeur.
    void MatiereApres(int x)
    {
        if (!Anim.On) { avantDeplacement.Clear(); return; } // mouvement réduit : les onglets sautent de case, comme avant
        bool lance = false;
        for (int k = 0; k < Tabs.Count; k++)
        {
            var t = Tabs[k];
            if (t == tenuTab || !avantDeplacement.TryGetValue(t, out var vu)) continue;
            float d = vu - TabLeft(k);
            if (Math.Abs(d) < .5f) continue;
            var m = Mat(t);
            m.Decal ??= new Ressort(Ressort.Vif);
            m.Decal.Reglage = Ressort.Vif;
            m.Decal.Tenir(d, m.Decal.Vitesse);
            m.Decal.Viser(0);
            lance = true;
        }
        avantDeplacement.Clear();
        if (tenuTab != null) MatiereTenir(x);
        // la porte et l'aiguille restent sur l'onglet tenu (le changement de case ne les fait pas repartir de l'ancienne case)
        if (tenuTab != null && selected >= 0 && selected < Tabs.Count && Tabs[selected] == tenuTab) { Anim.Run(0, null, key: (this, "needle")); needleK = 1; }
        if (lance) Reveiller();
    }

    /// Lâcher : l'onglet rejoint sa case avec la vitesse du geste (ressort « posé », dépassement ≤ 3 px).
    void MatiereLacher()
    {
        if (tenuTab == null) return;
        var t = tenuTab; tenuTab = null;
        if (!matieres.TryGetValue(t, out var m) || m.Decal == null) { Invalidate(); return; }
        if (Anim.Ms - gesteT > 80) gesteV = 0; // le geste s'était arrêté avant le lâcher
        m.Decal.Reglage = Ressort.Pose;
        m.Decal.Viser(0);
        m.Decal.Lancer(gesteV);
        if (m.Decal.AuRepos) m.Decal = null;
        Reveiller();
    }

    /// Onglet tiré hors de la barre : il n'est plus tenu (il part dans sa fenêtre).
    void MatiereAbandon() { if (tenuTab != null && matieres.TryGetValue(tenuTab, out var m)) m.Decal = null; tenuTab = dessus = null; Invalidate(); }

    /// Tests : vitesse et décalage de l'onglet glissé.
    public float DecalageDe(BrowserTab t) => t != null && matieres.TryGetValue(t, out var m) && m.Decal != null ? m.Decal.Valeur : 0;
    public float VitesseGeste => gesteV;

    // ---------- R2 · croix d'onglet ----------
    Presse croixPresse;
    Presse CroixPresse => croixPresse ??= new Presse(this);
    BrowserTab croixTab;
    bool croixArme;
    public float CroixK => croixPresse?.K ?? 0;
    void CroixAppui(BrowserTab t) { croixTab = t; croixArme = true; CroixPresse.Appui(); }
    void CroixAnnule() { if (!croixArme) return; croixArme = false; CroixPresse.Relache(); }
    /// Relâcher sur la croix appuyée : l'onglet se ferme tout de suite (le gel de largeur garde la croix suivante sous la souris).
    void CroixRelache(MouseEventArgs e)
    {
        if (!croixArme) return;
        croixArme = false;
        CroixPresse.Relache();
        int i = Tabs.IndexOf(croixTab);
        if (e.Button == MouseButtons.Left && i >= 0 && CloseRect(TabRect(i)).Contains(e.Location)) { FreezeForClose(i); TabClose?.Invoke(i); }
    }

    // ---------- Dessin (rien n'est créé à chaque image : pinceaux, crayons et tracés gardés) ----------
    GraphicsPath tmpPath, tmpPath2;
    Pen penLarge, penAiguille;
    LinearGradientBrush sheenBrush, arrowL, arrowR;
    RectangleF sheenRect; Rectangle arrowRectL, arrowRectR; Color arrowCol;
    ImageAttributes fantomeAttr; readonly ColorMatrix fantomeMatrix = new(); float fantomeAlpha = -1;
    bool matHooked;
    void MatHook()
    {
        if (matHooked) return; matHooked = true;
        Disposed += (_, _) =>
        {
            tmpPath?.Dispose(); tmpPath2?.Dispose(); penLarge?.Dispose(); penAiguille?.Dispose(); sheenBrush?.Dispose(); arrowL?.Dispose(); arrowR?.Dispose(); fantomeAttr?.Dispose();
            foreach (var f in fantomes) f.Icone?.Dispose();
            fantomes.Clear();
            Anim.Arreter(CleMoteur);
        };
    }
    GraphicsPath TmpPath { get { MatHook(); return tmpPath ??= new GraphicsPath(); } }
    GraphicsPath TmpPath2 { get { MatHook(); return tmpPath2 ??= new GraphicsPath(); } }
    Pen PenLarge(Color c, float w) { MatHook(); penLarge ??= new Pen(c, w); penLarge.Color = c; penLarge.Width = w; return penLarge; }
    Pen PenAiguille(Color c, float w)
    {
        MatHook();
        penAiguille ??= new Pen(c, w) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        penAiguille.Color = c; penAiguille.Width = w; return penAiguille;
    }
    /// Reflet de l'aiguille : un dégradé gardé, déplacé par transformation.
    LinearGradientBrush SheenBrush(float sw, float h)
    {
        MatHook();
        if (sheenBrush == null || sheenRect.Width != sw || sheenRect.Height != h)
        {
            sheenBrush?.Dispose();
            sheenRect = new RectangleF(0, 0, sw, h);
            sheenBrush = new LinearGradientBrush(sheenRect, Color.FromArgb(0, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 0f)
            {
                InterpolationColors = new ColorBlend { Colors = new[] { Color.FromArgb(0, 255, 255, 255), Color.FromArgb(150, 255, 255, 255), Color.FromArgb(0, 255, 255, 255) }, Positions = new[] { 0f, .5f, 1f } }
            };
        }
        return sheenBrush;
    }
    /// Fondu des bords qui débordent : dégradés gardés tant que la zone et la couleur ne changent pas.
    LinearGradientBrush ArrowFade(Rectangle fr, bool left)
    {
        MatHook();
        var solid = Theme.Deep;
        if (arrowCol != solid) { arrowL?.Dispose(); arrowR?.Dispose(); arrowL = arrowR = null; arrowCol = solid; }
        var clear = Color.FromArgb(0, solid);
        if (left)
        {
            if (arrowL == null || arrowRectL != fr) { arrowL?.Dispose(); arrowRectL = fr; arrowL = new LinearGradientBrush(new Point(fr.Left - 1, 0), new Point(fr.Right + 1, 0), solid, clear); }
            return arrowL;
        }
        if (arrowR == null || arrowRectR != fr) { arrowR?.Dispose(); arrowRectR = fr; arrowR = new LinearGradientBrush(new Point(fr.Left - 1, 0), new Point(fr.Right + 1, 0), clear, solid); }
        return arrowR;
    }
    /// Pastille arrondie dans un tracé gardé.
    GraphicsPath Rond(RectangleF r, float rad) => G.Round(TmpPath, r, rad);

    /// Couleur du titre pendant sa naissance (fondu du fond vers le texte : le texte GDI ne se fond pas).
    Color TitreCouleur(int i, Color c, bool sel)
    {
        if (i < 0 || i >= Tabs.Count || !matieres.TryGetValue(Tabs[i], out var m) || m.TitreK >= 1) return c;
        var fond = sel ? (Tabs[i].Private ? G.Mix(Theme.Bar, Theme.AccentSoft, .6f) : Theme.Bar) : Theme.Deep;
        return G.Mix(fond, c, m.TitreK);
    }

    /// C2 : un onglet de fond qui naît montre sa pastille pendant qu'il s'étire, puis elle s'efface en se posant.
    void DessinerNaissance(Graphics g, int i, Rectangle r, bool sel)
    {
        var t = Tabs[i];
        if (sel || t.Grow >= 1 || r.Width < Sc(4)) return;
        float k = Math.Clamp((1 - t.Grow) * 3, 0, 1);
        var fill = G.Mix(Theme.Deep, Theme.Bar, .55f);
        if (t.Private) fill = G.Mix(fill, Theme.AccentSoft, .5f);
        g.FillPath(J1Brush(G.Mix(Theme.Deep, fill, k)), Rond(PillOf(r), Sc(8)));
    }

    /// C3 · C6 : pastilles qui se replient, contenu qui s'efface.
    void DessinerFantomes(Graphics g, Rectangle view)
    {
        if (fantomes.Count == 0) return;
        const TextFormatFlags cf = G.Center | TextFormatFlags.PreserveGraphicsClipping;
        int isz = Sc(16);
        for (int k = 0; k < fantomes.Count; k++)
        {
            var f = fantomes[k];
            float w = Math.Max(0, f.W.Valeur);
            if (w < 1) continue;
            // les fantômes d'une même place sont rangés dans l'ordre de la liste, juste avant Tabs[Index]
            float x = TabLeft(f.Index);
            for (int j = k; j < fantomes.Count; j++) if (fantomes[j].Index == f.Index) x -= Math.Max(0, fantomes[j].W.Valeur);
            var r = new Rectangle((int)x, Sc(6), (int)Math.Ceiling(w), Height - Sc(6));
            var clip = view; clip.Intersect(new Rectangle(r.X, 0, r.Width, Height));
            if (clip.Width <= 0) continue;
            g.SetClip(clip);
            var fill = G.Mix(Theme.Deep, Theme.Bar, .55f);
            if (f.Prive) fill = G.Mix(fill, Theme.AccentSoft, .5f);
            g.FillPath(J1Brush(fill), Rond(PillOf(r), Sc(8)));
            float a = f.AttenteMs > 0 ? 1 : 1 - Math.Min(1, f.ContenuMs / ContenuFonduMs);
            if (a > 0)
            {
                int cy = r.Top + r.Height / 2;
                var ir = new Rectangle(r.X + Sc(12), cy - isz / 2, isz, isz);
                if (f.Icone != null)
                {
                    fantomeAttr ??= new ImageAttributes();
                    if (a != fantomeAlpha) { fantomeMatrix.Matrix33 = a; fantomeAttr.SetColorMatrix(fantomeMatrix); fantomeAlpha = a; }
                    g.DrawImage(f.Icone, ir, 0, 0, f.Icone.Width, f.Icone.Height, GraphicsUnit.Pixel, fantomeAttr);
                }
                else if (f.Glyphe != null) TextRenderer.DrawText(g, f.Glyphe, icons, ir, G.Mix(fill, Theme.Sub, a), cf);
                int tx = ir.Right + Sc(8);
                var tr = new Rectangle(tx, r.Top, Math.Max(0, r.Right - Sc(10) - tx), r.Height);
                TextRenderer.DrawText(g, f.Titre, Font, tr, G.Mix(fill, Theme.Sub, a),
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping);
            }
        }
        g.ResetClip();
    }

    /// C4 : le filet d'accent qui court sous l'onglet retrouvé (2 px, de gauche à droite, puis il s'efface).
    void DessinerFilets(Graphics g, Rectangle view)
    {
        int pc = PinnedCount();
        for (int i = 0; i < Tabs.Count; i++)
        {
            if (!matieres.TryGetValue(Tabs[i], out var m) || float.IsNaN(m.FiletMs) || m.FiletMs < 0) continue;
            var r = TabRect(i);
            float x0 = r.X + Sc(2), wTot = r.Width - Sc(4);
            float len, a;
            if (!Anim.On) { len = wTot; a = 1 - Math.Min(1, m.FiletMs / FonduReduitMs); }
            else
            {
                float p = Math.Min(1, m.FiletMs / FiletMsTotal);
                len = wTot * Courbes.Bezier(.05f, .7f, .1f, 1, p);
                a = p < .6f ? 1 : 1 - (p - .6f) / .4f;
            }
            if (len < 1 || a <= 0) continue;
            if (i >= pc) g.SetClip(view);
            int h = Math.Max(2, Sc(2));
            g.FillRectangle(J1Brush(Color.FromArgb((int)(255 * Math.Clamp(a, 0, 1)), Theme.Accent)), x0, Height - h, len, h);
            g.ResetClip();
        }
    }

    /// Filet de la porte : 1 px plus clair quand l'onglet est tenu (« légèrement relevé »).
    Color BordPorte() => tenuTab != null && selected >= 0 && selected < Tabs.Count && Tabs[selected] == tenuTab ? G.Mix(Theme.Hairline, Theme.Text, .3f) : Theme.Hairline;

    /// Tests : arrête tout mouvement et pose l'état final (comme « réduire les animations »).
    public void MatiereFinir()
    {
        foreach (var t in Tabs) t.Grow = 1;
        matieres.Clear();
        for (int k = fantomes.Count - 1; k >= 0; k--) JeterFantome(k);
        tenuTab = dessus = null;
        Anim.Arreter(CleMoteur);
        curW = TabWidth(); ClampTarget(); scrollX = scrollTarget;
        Invalidate();
    }
    public int Fantomes => fantomes.Count;
    /// Fantômes encore visibles : pastille plus large que seuil (px) ou contenu pas encore effacé.
    public int FantomesVisibles(float seuil) { int n = 0; foreach (var f in fantomes) if (f.W.Valeur >= seuil || f.AttenteMs > 0 || f.ContenuMs < ContenuFonduMs) n++; return n; }
    public float FantomeLargeur => fantomes.Count > 0 ? Math.Max(0, fantomes[0].W.Valeur) : 0;
    public float FantomeLargeurDe(int k) => k < fantomes.Count ? Math.Max(0, fantomes[k].W.Valeur) : 0;
    public float FantomeContenu => fantomes.Count == 0 ? 0 : fantomes[0].AttenteMs > 0 ? 1 : 1 - Math.Min(1, fantomes[0].ContenuMs / ContenuFonduMs);
    public float TitreK(BrowserTab t) => t != null && matieres.TryGetValue(t, out var m) ? m.TitreK : 1;
}
