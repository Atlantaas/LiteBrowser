// Perf P3 · Motion signature « L'aiguille rejoint la prière » (fiche de Yasmine, 22 déc.).
// L'aiguille rose suit ce que tu regardes. À l'heure de la prière (ou au clic sur « Pause prière »), elle passe la porte
// de l'onglet actif, glisse le long du bas de la tête jusqu'à la pastille prière et la remplit : la tête « se recueille »
// (libellés en gris, icônes à 50 %). À la reprise, la pastille se vide et l'aiguille revient se poser sur l'onglet actif.
// Calcul pur dans Recueil.Logique.cs. Rien n'est créé à chaque image (pinceau et attributs d'image gardés),
// « réduire les animations » pose l'état final d'un coup, et une nouvelle demande interrompt la précédente.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using LiteCore;

partial class TabStrip
{
    RecueilImage recueil = RecueilImage.Normal;
    bool recueilOn;
    SolidBrush recueilBrush;
    ImageAttributes iconAttr;
    readonly ColorMatrix iconMatrix = new();
    float iconAlpha = -1;

    /// Image du recueil en cours (pour la fenêtre et les tests).
    public RecueilImage RecueilEtat => recueil;
    /// L'aiguille a quitté la porte (en route vers la pastille, ou posée dessus).
    public bool Recueilli => recueilOn;

    /// Pose une image du recueil ; on = l'aiguille habituelle n'est pas dessinée sur la porte.
    public void SetRecueil(RecueilImage img, bool on)
    {
        bool tete = img.Dim != recueil.Dim || img.GateA != recueil.GateA || img.GateX != recueil.GateX || img.GateW != recueil.GateW || on != recueilOn;
        recueil = img; recueilOn = on;
        // seul le trait du seuil bouge (temps 2) : on ne redessine que la bande du bas
        if (tete) Invalidate(); else Invalidate(new Rectangle(0, Height - Sc(4), Width, Sc(4)));
    }

    /// Libellés pendant le recueil : vers Sub (contraste 6,6:1 en M8, 4,8:1 en clair : jamais plus bas).
    Color RecueilTexte(Color c) => recueil.Dim <= 0 ? c : G.Mix(c, Theme.Sub, Math.Min(1, recueil.Dim));

    /// Jury J1 · icônes dessinées en glyphe (privé, accueil, pages intégrées, globe, cadran) : 50 % d'opacité pendant le recueil,
    /// comme les favicons (mélange vers le fond de l'onglet : la porte pour l'onglet actif, la bande sinon).
    Color RecueilGlyphe(Color c, bool sel) => recueil.Dim <= 0 ? c : G.Mix(c, sel ? Theme.Bar : Theme.Deep, .5f * Math.Min(1, recueil.Dim));

    // ---------- Jury J1 · dessin à chaque image sans allocation : tracés et pinceaux gardés ----------
    GraphicsPath haloPath, needlePath, doorFill, doorEdge;
    GraphicsPath[] doorBoth;
    SolidBrush j1Brush;
    Pen j1Pen;
    bool j1Hooked;
    void J1Hook() { if (j1Hooked) return; j1Hooked = true; Disposed += (_, _) => { haloPath?.Dispose(); needlePath?.Dispose(); doorFill?.Dispose(); doorEdge?.Dispose(); j1Brush?.Dispose(); j1Pen?.Dispose(); }; }
    GraphicsPath HaloPath { get { J1Hook(); return haloPath ??= new GraphicsPath(); } }
    GraphicsPath NeedlePath { get { J1Hook(); return needlePath ??= new GraphicsPath(); } }
    (GraphicsPath Fill, GraphicsPath Edge) DoorPaths()
    {
        J1Hook();
        if (doorBoth == null) { doorFill = new GraphicsPath(); doorEdge = new GraphicsPath(); doorBoth = new[] { doorFill, doorEdge }; }
        return (doorFill, doorEdge);
    }
    SolidBrush J1Brush(Color c) { J1Hook(); j1Brush ??= new SolidBrush(c); j1Brush.Color = c; return j1Brush; }
    Pen J1Pen(Color c) { J1Hook(); j1Pen ??= new Pen(c); j1Pen.Color = c; return j1Pen; }

    // ---------- Jury J1 · aiguille élastique du retour ----------
    float elastMs = -1;
    int elastD;
    /// Position de l'aiguille élastique : bord avant sur Glisse(d), bord arrière 80 ms plus tard (Recueil.Elastique).
    (float X, float W) ElastiqueNow(float tx, float tw)
    {
        var (l, r) = Recueil.Elastique(elastMs, needleFromX, needleFromW, tx, tw, elastD);
        return (l, Math.Max(0, r - l));
    }
    /// Test hors écran : pose l'aiguille élastique à t ms (rendu « à t », image par image). fromX &lt; 0 : retour à la normale.
    public void ElastiqueA(float fromX, float fromW, float ms)
    {
        Anim.Run(0, null, key: (this, "needle"));
        if (fromX < 0 || ms < 0) { elastMs = -1; needleK = 1; Invalidate(); return; }
        var (dx, dw) = DoorNow(); doorFromX = dx; doorFromW = dw;
        var (tx, tw) = NeedleTarget(PinnedCount());
        needleFromX = fromX; needleFromW = fromW;
        elastD = Recueil.Glisse(tx + tw / 2 - (fromX + fromW / 2));
        elastMs = ms; needleK = ms >= elastD + Recueil.Traine ? 1 : Math.Min(.999f, ms / (elastD + Recueil.Traine));
        Invalidate();
    }

    /// Perf P3 · reprise après la prière (jury J1) : l'aiguille repart d'un point de la bande (au-dessus de la pastille ou du trait)
    /// et s'allonge jusqu'à la porte de l'onglet actif ; la porte, elle, reste où elle est. Aucun dépassement.
    public void WindElastique(float fromX, float fromW)
    {
        var (dx, dw) = DoorNow(); doorFromX = dx; doorFromW = dw;
        var (tx, tw) = NeedleTarget(PinnedCount());
        if (tx < 0) { Wind(fromX, fromW); return; }
        needleFromX = fromX; needleFromW = fromW;
        elastD = Recueil.Glisse(tx + tw / 2 - (fromX + fromW / 2));
        int total = elastD + Recueil.Traine;
        elastMs = 0; needleK = 0;
        Anim.Run(total, k => { elastMs = k * total; needleK = Math.Min(.999f, k); Invalidate(); },
            () => { elastMs = -1; needleK = 1; Invalidate(); }, Anim.Linear, key: (this, "needle"));
    }

    /// Icône de site : opacité 100 % → 50 % pendant le recueil (matrice gardée, changée seulement si la valeur bouge).
    void RecueilIcone(Graphics g, Image img, Rectangle r)
    {
        if (recueil.Dim <= 0) { g.DrawImage(img, r); return; }
        float a = 1 - .5f * Math.Min(1, recueil.Dim);
        if (iconAttr == null) { iconAttr = new ImageAttributes(); Disposed += (_, _) => { iconAttr?.Dispose(); recueilBrush?.Dispose(); }; }
        if (a != iconAlpha) { iconMatrix.Matrix33 = a; iconAttr.SetColorMatrix(iconMatrix); iconAlpha = a; }
        g.DrawImage(img, r, 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, iconAttr);
    }

    /// Dessine le trait qui voyage et l'aiguille qui s'efface ; vrai = l'aiguille habituelle ne doit pas être dessinée.
    bool RecueilPeint(Graphics g, Rectangle view)
    {
        if (!recueilOn && recueil.GateA >= 1 && recueil.TrailA <= 0) return false;
        if (recueilBrush == null) { recueilBrush = new SolidBrush(Theme.Accent); if (iconAttr == null) Disposed += (_, _) => recueilBrush?.Dispose(); }
        if (recueil.TrailA > 0 && recueil.TrailW > 0)
        {
            // le trait du seuil, toujours rose (la prière n'est pas privée) : 3 px tout en bas de la bande, calé au pixel (jury J1)
            recueilBrush.Color = Color.FromArgb((int)(255 * Math.Min(1, recueil.TrailA)), Theme.Accent);
            int th = Math.Max(3, Sc(3));
            g.FillRectangle(recueilBrush, recueil.TrailX, Height - th, recueil.TrailW, th);
        }
        if (recueil.GateA > 0 && selected >= 0 && selected < Tabs.Count)
        {
            var (x, w) = recueil.GateX >= 0 ? (recueil.GateX, recueil.GateW) : NeedleNow();
            if (x >= 0 && w > 0)
            {
                var t = Tabs[selected];
                if (!t.Pinned) g.SetClip(Rectangle.FromLTRB(view.Left, 0, view.Right, Height));
                recueilBrush.Color = Color.FromArgb((int)(255 * Math.Min(1, recueil.GateA)), t.Private ? Theme.Sub : Theme.Accent);
                g.FillRectangle(recueilBrush, x, Sc(6), w, Math.Max(3, Sc(3)));
                g.ResetClip();
            }
        }
        return recueilOn || recueil.GateA < 1; // le trait qui s'efface seul n'empêche pas l'aiguille de revenir
    }
}

partial class BrowserForm
{
    bool recueilOn, recueilPastille, recueilBranche;
    DateTime recueilDepuis;
    string recueilFait = "";
    System.Windows.Forms.Timer recueilHeure;

    /// La tête se voit-elle ? (réduite, cachée, vidéo en plein écran : on pose l'état final, sans rien animer)
    bool TeteVisible => Visible && WindowState != FormWindowState.Minimized && !fullscreen && strip.Visible && toolbar.Visible;
    int RecueilSeg => strip.LogicalToDeviceUnits(32); // jury J1 : trait de 32 px (24 se voyait à peine)

    /// x d'arrivée du trait dans la bande des onglets (centre de la pastille − 16 px) ; faux si la pastille est masquée.
    (bool Ok, float ToX) RecueilCible()
    {
        if (!prayerChip.Visible || prayerChip.Width <= 0 || !strip.IsHandleCreated || !prayerChip.IsHandleCreated) return (false, 0);
        var p = strip.PointToClient(prayerChip.PointToScreen(new Point(prayerChip.Width / 2, 0)));
        float x = p.X - RecueilSeg / 2f;
        // le + et la liste des onglets sont dessinés dans la bande (pas de contrôle enfant) : rien ne recouvre le seuil
        return (true, Math.Clamp(x, 0, Math.Max(0, strip.Width - RecueilSeg)));
    }

    void RecueilBrancher()
    {
        if (recueilBranche) return;
        recueilBranche = true;
        // clic sur un onglet pendant le recueil sans pause : il navigue, on le respecte (l'aiguille revient sur l'onglet)
        strip.TabSelect += _ => RecueilOngletClique();
    }

    void RecueilOngletClique() { if (recueilOn && !PrayerPaused) RecueilReprendre(); }

    void RecueilPoser(RecueilImage img, bool on, float pourAlpha = 1)
    {
        strip.SetRecueil(img, on);
        if (prayerChip.Pour != img.Pour || prayerChip.PourAlpha != pourAlpha) { prayerChip.Pour = img.Pour; prayerChip.PourAlpha = pourAlpha; prayerChip.Invalidate(); }
    }

    // animation du recueil en cours (pour qu'une interruption reparte du temps restant × 0,8)
    long recueilT0;
    int recueilTotal;
    bool recueilAnime;
    float RecueilRestant => recueilAnime ? Math.Max(0, recueilTotal - (Environment.TickCount64 - recueilT0)) : 0;
    void RecueilLancer(int ms, Action<float> stepMs, Action done, bool fade = false)
    {
        recueilT0 = Environment.TickCount64; recueilTotal = ms; recueilAnime = true;
        FocusFinFinir(); // L3 : le recueil (M1) est prioritaire, la fin de Bulle Focus (M2) se pose tout de suite
        Anim.Run(ms, k => stepMs(k * ms), () => { recueilAnime = false; done(); }, Anim.Linear, key: (strip, "recueil"), fade: fade);
    }
    void RecueilArreter() { recueilAnime = false; Anim.Run(0, null, key: (strip, "recueil")); }

    static readonly RecueilImage SurPlace = new(0, -1, 0, 0, 0, 0, 0, 1);

    /// Le recueil : à l'heure de la prière ou au clic sur « Pause prière ».
    void RecueilDemarrer()
    {
        RecueilBrancher();
        if (recueilOn) return; // déjà recueillie : rien ne rebouge
        recueilOn = true;
        if (recueilDepuis == default || DateTime.Now - recueilDepuis > Recueil.Duree) recueilDepuis = DateTime.Now;
        float restant = RecueilRestant;
        UpdatePrayerChip(); // texte du recueil d'abord (la pastille peut changer de largeur), puis la cible
        var (ok, toX) = RecueilCible();
        recueilPastille = ok;
        var from = strip.RecueilEtat;
        var fin = ok ? RecueilImage.Recueilli : SurPlace;
        if (!TeteVisible) { RecueilArreter(); RecueilPoser(fin, true); return; }
        if (!Anim.On)
        {
            // réduire les animations : l'aiguille saute, mais la pastille (120 ms) et les libellés (150 ms) gardent leur fondu
            float a0 = prayerChip.Pour > 0 ? prayerChip.PourAlpha : 0, d0 = from.Dim;
            RecueilLancer(Recueil.FonduTete, ms => RecueilPoser(new RecueilImage(0, -1, 0, 0, 0, 0, ok ? 1 : 0,
                    d0 + (1 - d0) * Recueil.OutCubic(ms / Recueil.FonduTete)), true, a0 + (1 - a0) * Recueil.OutCubic(ms / Recueil.FonduPastille)),
                () => RecueilPoser(fin, true), fade: true);
            return;
        }
        float seg = RecueilSeg;
        if (restant > 0)
        {
            // interrompue (on revenait) : on repart de l'image courante. Jury J1 : si l'aiguille ou le trait se voient, le trait
            // repart de là et glisse jusqu'à la pastille (Recueil.MixVers) au lieu de rester sur place ; sinon fondu OutCubic.
            var nb0 = strip.NeedleBounds;
            if (ok && (from.GateA > 0 || from.TrailA > 0) && nb0.Width > 0)
            {
                float fx = nb0.X + nb0.Width / 2 - seg / 2;
                float src = from.TrailA > 0 && from.TrailW > 0 ? from.TrailX : fx;
                int dv = Math.Max(Recueil.DureeReprise(restant), Recueil.Glisse(toX - src));
                RecueilLancer(dv, ms => RecueilPoser(Recueil.MixVers(from, fx, toX, seg, ms / dv, nb0.X, nb0.Width), true), () => RecueilPoser(fin, true));
                return;
            }
            int d = Recueil.DureeReprise(restant);
            var f2 = new RecueilImage(from.GateA, -1, 0, from.TrailX, from.TrailW, from.TrailA, from.Pour, from.Dim);
            RecueilLancer(d, ms => RecueilPoser(Recueil.Mix(f2, fin, Recueil.OutCubic(ms / d)), true), () => RecueilPoser(fin, true));
            return;
        }
        var nb = strip.NeedleBounds;
        int total = Recueil.DureeAller(toX - (nb.X + nb.Width / 2 - seg / 2), ok);
        RecueilLancer(total, ms => RecueilPoser(Recueil.Aller(ms, nb.X, nb.Width, toX, seg, ok), true), () => RecueilPoser(fin, true));
    }

    /// La reprise : la pastille se vide de bas en haut ; à 100 ms (pendant le vidage), l'aiguille élastique revient se poser
    /// sur l'onglet actif (jury J1 : elle s'allonge au lieu de sauter).
    void RecueilReprendre()
    {
        if (!recueilOn) return;
        recueilOn = false;
        recueilDepuis = default;
        if (Recueil.Atteinte(prayerDay, DateTime.Now) is { } h) recueilFait = Recueil.Cle(h.At, h.Key); // repris : pas de nouveau recueil pour cette prière
        float restant = RecueilRestant;
        UpdatePrayerChip(); // texte habituel (prochaine prière)
        var from = strip.RecueilEtat;
        var (ok, toX) = RecueilCible();
        bool chip = ok && recueilPastille;
        float seg = RecueilSeg;
        float windX = from.TrailA > 0 && from.TrailW > 0 ? from.TrailX : toX; // interrompu en route : l'aiguille repart d'où est le trait
        if (!TeteVisible) { RecueilArreter(); RecueilPoser(RecueilImage.Normal, false); return; }
        if (!Anim.On)
        {
            // réduire les animations : l'aiguille saute sur la porte ; la pastille et les libellés reviennent en fondu
            float p0 = from.Pour, a0 = prayerChip.PourAlpha, d0 = from.Dim;
            RecueilLancer(Recueil.FonduTete, ms => RecueilPoser(new RecueilImage(1, -1, 0, 0, 0, 0, p0, d0 * (1 - Recueil.OutCubic(ms / Recueil.FonduTete))), false,
                    a0 * (1 - Recueil.OutCubic(ms / Recueil.FonduPastille))),
                () => RecueilPoser(RecueilImage.Normal, false), fade: true);
            return;
        }
        if (restant > 0)
        {
            // interrompue (on partait) : l'aiguille revient tout de suite, le reste suit en OutCubic sur le temps restant × 0,8
            int d = Recueil.DureeReprise(restant);
            bool wind = from.GateA <= 0 || from.TrailA > 0;
            if (wind) strip.WindElastique(windX, seg);
            // jury D9 : l'aiguille se voit tout de suite, là où était le trait, et glisse ; le trait s'efface sur place derrière elle
            var f2 = wind ? new RecueilImage(1, -1, 0, from.TrailX, from.TrailW, from.TrailA, from.Pour, from.Dim) : from;
            RecueilLancer(d, ms => RecueilPoser(Recueil.Mix(f2, RecueilImage.Normal, Recueil.OutCubic(ms / d)), false), () => RecueilPoser(RecueilImage.Normal, false));
            return;
        }
        int total = Recueil.DureeRetour(chip);
        bool wound = false;
        RecueilLancer(total, ms =>
        {
            var i = Recueil.RetourImage(ms, chip);
            float trail = from.TrailA * (1 - Recueil.OutCubic(ms / Recueil.RelaisTrait));
            if (chip && !wound && ms >= Recueil.DebutWind)
            {
                // jury J1 : à 100 ms, pendant le vidage, l'aiguille repart du haut de la bande, au-dessus de la pastille, et s'allonge
                // jusqu'à la porte (bord avant puis bord arrière 80 ms plus tard, sans dépassement)
                wound = true;
                strip.SetRecueil(new RecueilImage(1, -1, 0, 0, 0, 0, 0, from.Dim), false);
                strip.WindElastique(windX, seg);
            }
            bool hidden = chip && !wound;
            RecueilPoser(new RecueilImage(chip ? i.GateA : Math.Max(i.GateA, from.GateA), -1, 0, from.TrailX, from.TrailW, trail,
                from.Pour * i.Pour, from.Dim * i.Dim), hidden);
        }, () =>
        {
            if (chip && !wound) strip.WindElastique(windX, seg);
            RecueilPoser(RecueilImage.Normal, false);
        });
    }

    /// Clic sur la pastille pendant le recueil : lance la pause, ou remet le son. Faux = menu des prières habituel.
    bool RecueilClic()
    {
        if (PrayerPaused) { ResumePrayerPause(); return true; }
        if (recueilOn) { StartPrayerPause(); return true; }
        return false;
    }

    /// Appelé par UpdatePrayerChip (chaque minute et à chaque changement) : trait des 15 min, textes du recueil,
    /// minuteur calé sur l'heure exacte, fin du recueil au bout de 10 min sans pause.
    void RecueilPastille(TimeSpan left)
    {
        var now = DateTime.Now;
        if (recueilOn && !PrayerPaused && recueilDepuis != default && now - recueilDepuis >= Recueil.Duree)
        {
            BeginInvoke(new Action(RecueilReprendre)); // 10 min après l'heure, sans pause : l'aiguille revient
        }
        if (Recueil.Pastille(prayerDay, now, recueilOn, PrayerPaused, prayerPauseAt) is { } p)
        {
            prayerChip.Text = p.Text;
            tip.SetToolTip(prayerChip, p.Tip);
        }
        // trait des 15 dernières minutes (pas pendant le recueil : la pastille est pleine)
        float target = recueilOn ? -1 : Recueil.Progres(left.TotalMinutes);
        float cur = prayerChip.Progress;
        if (target != cur && !(target >= 0 && cur >= 0 && Math.Abs(target - cur) < .001f))
        {
            if (target < 0 || cur < 0 || !Anim.On) { Anim.Run(0, null, key: (prayerChip, "progress")); prayerChip.Progress = target; prayerChip.Invalidate(); }
            else Anim.Run(400, k => { prayerChip.Progress = cur + (target - cur) * k; prayerChip.Invalidate(); },
                () => { prayerChip.Progress = target; prayerChip.Invalidate(); }, Anim.OutCubic, key: (prayerChip, "progress"));
        }
        // l'heure exacte : un minuteur à la milliseconde quand la prochaine prière est à moins de 70 s
        if (left > TimeSpan.Zero && left < TimeSpan.FromSeconds(70))
        {
            if (recueilHeure == null)
            {
                recueilHeure = new System.Windows.Forms.Timer();
                recueilHeure.Tick += (_, _) => { recueilHeure.Stop(); RecueilHeureAtteinte(); };
                Disposed += (_, _) => recueilHeure?.Dispose();
            }
            recueilHeure.Stop();
            recueilHeure.Interval = Math.Max(1, (int)left.TotalMilliseconds + 20);
            recueilHeure.Start();
        }
        // heure atteinte sans que le minuteur ait sonné (veille, démarrage dans les 10 min) : on rattrape une fois.
        // Déjà recueillie (pause lancée avant l'heure) : cette prière compte comme faite, pas de 2e recueil après la reprise.
        if (Recueil.Atteinte(prayerDay, now) is { } h && Recueil.Cle(h.At, h.Key) != recueilFait)
        {
            if (recueilOn) recueilFait = Recueil.Cle(h.At, h.Key);
            else BeginInvoke(new Action(RecueilHeureAtteinte));
        }
    }

    void RecueilHeureAtteinte()
    {
        if (IsDisposed || recueilOn) { UpdatePrayerChip(); return; }
        var hit = Recueil.Atteinte(prayerDay, DateTime.Now);
        if (hit is not { } h || Recueil.Cle(h.At, h.Key) == recueilFait) { UpdatePrayerChip(); return; }
        recueilFait = Recueil.Cle(h.At, h.Key);
        recueilDepuis = h.At;
        RecueilDemarrer();
    }

    // ================== Fin de Bulle Focus : « Cocher ta tâche du jour ? » ==================

    /// Bouton proposé à la fin d'une Bulle Focus, seulement si une tâche du jour existe et n'est pas faite.
    string FocusTacheBouton(bool finished) => finished && dayTask.Length > 0 && !dayDone ? "Cocher ta tâche du jour ?" : null;

    /// Ouvre l'accueil sur la carte de la tâche (onglet d'accueil déjà ouvert de préférence).
    void OuvrirTacheDuJour()
    {
        int i = tabs.FindIndex(t => IsHome(t.View?.CoreWebView2?.Source));
        if (i >= 0)
        {
            SelectTab(i);
            try { tabs[i].View.CoreWebView2.PostWebMessageAsJson("{\"type\":\"goTask\"}"); } catch { }
        }
        else _ = NewTab(HomeUrl + "#tache");
    }

    // ================== Tests hors écran ==================

    /// Capture de la tête seule (bande des onglets + barre d'outils), sans la page : rapide, pour suivre un mouvement.
    Bitmap TeteBitmap()
    {
        var o = strip.PointToScreen(Point.Empty);
        int top = o.Y - Top, h = strip.Height + toolbar.Height;
        using var full = new Bitmap(Width, Height);
        DrawToBitmap(full, new Rectangle(Point.Empty, Size));
        return full.Clone(new Rectangle(Math.Max(0, o.X - Left), Math.Max(0, top), Math.Min(full.Width - Math.Max(0, o.X - Left), strip.Width), Math.Min(h, full.Height - Math.Max(0, top))), full.PixelFormat);
    }
    void TeteShot(string name) { try { using var b = TeteBitmap(); b.Save(System.IO.Path.Combine(ShotsDir, name + ".png"), ImageFormat.Png); } catch (Exception ex) { CrashLog.Write("Capture " + name, ex); } }

    async Task RecueilTest(string name)
    {
        var r = new List<string>();
        void C(string what, bool ok, string d = "") => r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : ""));
        var savedDay = prayerDay; var savedTry = lastPrayerTry;
        // journée de test : la prochaine prière (Asr) à « dans X », les autres loin ; source « Sanctuary » = aucune notification
        PrayerDay Jour(TimeSpan asrDans)
        {
            var now = DateTime.Now; var d = DateTime.Today;
            TimeSpan T(TimeSpan dans) => now + dans - d;
            return new PrayerDay
            {
                Date = d, City = "Ville de test", Hijri = "", Source = "Sanctuary (test)",
                Times = new() { ("Fajr", "Fajr", T(TimeSpan.FromHours(-6))), ("Sunrise", "Lever", T(TimeSpan.FromHours(-5))), ("Dhuhr", "Dhuhr", T(TimeSpan.FromHours(-3))),
                    ("Asr", "Asr", T(asrDans)), ("Maghrib", "Maghrib", T(asrDans + TimeSpan.FromHours(2))), ("Isha", "Isha", T(asrDans + TimeSpan.FromHours(3))) },
            };
        }
        void Jour2(TimeSpan asrDans) { prayerDay = Jour(asrDans); lastPrayerTry = DateTime.Now; recueilFait = ""; UpdatePrayerChip(); }
        try
        {
            Anim.Force(true);
            if (PrayerPaused) ResumePrayerPause();
            await NewTab("https://example.com/");
            for (int i = 0; i < 100 && Cur.Loading; i++) await Task.Delay(50);
            await NewTab(SettingsUrl);
            for (int i = 0; i < 80 && Cur.Loading; i++) await Task.Delay(50);
            content.Focus();
            await Task.Delay(500);

            // ---- 1a · trait des 15 dernières minutes
            Jour2(TimeSpan.FromMinutes(20));
            C("à 20 min : pas de trait, pastille discrète", prayerChip.Progress < 0 && prayerChip.Subtle && prayerChip.Pour == 0, $"progrès {prayerChip.Progress:0.00}");
            Jour2(TimeSpan.FromMinutes(14.5));
            C("à 15 min : le trait apparaît, vide (rien de fait)", prayerChip.Progress == 0, $"{prayerChip.Progress:0.00}");
            Jour2(TimeSpan.FromMinutes(8.5));
            await Task.Delay(80);
            C("à 9 min : le trait avance en glissant (400 ms)", prayerChip.Progress > 0 && prayerChip.Progress < .4f - .01f, $"{prayerChip.Progress:0.00}");
            await Task.Delay(450);
            C("… puis se pose à 6/15 (et la pastille reste discrète)", Math.Abs(prayerChip.Progress - .4f) < .001f && prayerChip.Subtle && !strip.Recueilli,
                $"{prayerChip.Progress:0.000} · « {prayerChip.Text} »");
            C("texte inchangé : « ☼  Asr HH:mm · 8 min » à 8 min 30 (soleil sobre le jour, jury 13 ; L1 : arrondi vers le bas comme l'accueil)", prayerChip.Text.StartsWith("☼  Asr ") && prayerChip.Text.EndsWith("· 8 min"), prayerChip.Text);
            int w9 = prayerChip.Width;
            TeteShot(name + "_1_trait_9min");

            // ---- 1b · à l'heure exacte : le recueil, image par image
            var tabA = tabs.IndexOf(Cur);
            // L1 : horloge des animations figée, avancée par pas exacts de 8 ms : le mouvement est relevé à l'identique quelle que soit
            // la charge du PC (avant, une attente de 15 ms pouvait en durer 100 et le trait était manqué). Le départ, lui, reste en temps réel.
            Anim.Figer();
            Jour2(TimeSpan.FromSeconds(1.2));
            var due = DateTime.Now.AddSeconds(1.2);
            var (okCible, toX) = RecueilCible();
            C("pastille visible : le trait ira jusqu'à elle", okCible, $"x d'arrivée {toX:0}");
            var frames = new List<(int Ms, Bitmap Img, RecueilImage St)>();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            DateTime startedAt = default;
            float maxTrail = -1; bool sawTrail = false, sawGateFade = false, sawPour = false;
            int simMs = 0;
            while (sw.ElapsedMilliseconds < 4500)
            {
                if (startedAt == default)
                {
                    await Task.Delay(15);
                    if (strip.Recueilli) startedAt = DateTime.Now;
                    continue;
                }
                Anim.Avancer(8); simMs += 8;
                var st = strip.RecueilEtat;
                if (st.TrailA > 0 && st.TrailW >= RecueilSeg - .01f) sawTrail = true; // trait entier (temps 2)
                if (st.TrailA > 0 && st.TrailW > 0) maxTrail = Math.Max(maxTrail, st.TrailX + st.TrailW / 2 - RecueilSeg / 2f); // centre du trait (il se résorbe sur la pastille)
                if (st.GateA > 0 && st.GateA < 1) sawGateFade = true;
                if (st.Pour > 0 && st.Pour < 1) sawPour = true;
                if (frames.Count < 60 && (frames.Count == 0 || simMs - frames[^1].Ms >= 12)) // jury J1 : une image tous les 16 ms d'animation
                    frames.Add((simMs, TeteBitmap(), strip.RecueilEtat));
                if (simMs > 1300) break;
            }
            Anim.Liberer();
            C("le recueil part à l'heure exacte (minuteur calé, pas la minute suivante)", startedAt != default && Math.Abs((startedAt - due).TotalMilliseconds) < 400,
                startedAt == default ? "jamais parti" : $"écart {(startedAt - due).TotalMilliseconds:0} ms");
            C("temps 1 : l'aiguille du haut s'efface en passant la porte", sawGateFade);
            C("temps 2 : un trait glisse au seuil jusqu'à la pastille", sawTrail && Math.Abs(maxTrail - toX) < 2, $"x max {maxTrail:0.0} / cible {toX:0.0}");
            C("temps 3 : la pastille se remplit de haut en bas", sawPour);
            for (int i = 0; i < frames.Count; i++)
            {
                frames[i].Img.Save(System.IO.Path.Combine(ShotsDir, $"{name}_2_aller_{i:00}_{frames[i].Ms:0000}ms.png"), ImageFormat.Png);
                frames[i].Img.Dispose();
            }
            C("suite de captures du mouvement (au moins 6 images)", frames.Count >= 6, $"{frames.Count} images : " + string.Join(" ", frames.Select(f => $"{f.Ms}ms(porte {f.St.GateA:0.0} trait {f.St.TrailX:0}/{f.St.TrailA:0.0} pastille {f.St.Pour:0.0} tête {f.St.Dim:0.0})")));
            var fin = strip.RecueilEtat;
            C("à l'heure : l'aiguille est sur la pastille (pleine), plus sur la porte", strip.Recueilli && fin.GateA == 0 && prayerChip.Pour == 1, $"porte {fin.GateA} pastille {prayerChip.Pour}");
            C("… les onglets sont atténués (libellés en Sub, icônes à 50 %)", fin.Dim == 1, $"{fin.Dim}");
            C("… texte « ☼  Asr · maintenant » et infobulle de la pause", prayerChip.Text == "☼  Asr · maintenant" && (tip.GetToolTip(prayerChip) ?? "").Contains("pause prière"), prayerChip.Text);
            C("jury 13 · la pastille garde sa largeur (compte à rebours → maintenant) : la barre d'adresse ne saute pas", prayerChip.Width == w9, $"{w9} → {prayerChip.Width} px");
            TeteShot(name + "_3_recueillie");

            // ---- changement d'onglet pendant le recueil (pause en cours : le recueil tient)
            StartPrayerPause();
            await Task.Delay(100);
            C("pause pendant le recueil : rien ne rebouge, le texte reste « maintenant »", strip.Recueilli && prayerChip.Pour == 1 && prayerChip.Text.Contains("maintenant"), prayerChip.Text);
            int tabB = tabA == 0 ? 1 : 0;
            Anim.Figer(); // L1 : 60 ms d'animation exactement (une attente de 60 ms pouvait durer plus que le glissement entier)
            SelectTab(tabB);
            await Task.Delay(30);
            Anim.Avancer(60);
            C("changement d'onglet : la porte se déplace, sans aiguille", strip.Recueilli && strip.RecueilEtat.GateA == 0 && !strip.NeedleSettled);
            TeteShot(name + "_4_onglet_change_en_route");
            Anim.Avancer(400);
            Anim.Liberer();
            C("… le nouvel onglet actif reste en Sub, l'aiguille ne quitte pas la pastille", strip.Recueilli && strip.RecueilEtat.Dim == 1 && prayerChip.Pour == 1);
            TeteShot(name + "_5_onglet_change");

            // ---- 1c · reprise : la pastille se vide, puis Wind depuis la pastille jusqu'à la porte du nouvel onglet
            Anim.Figer(); // L1 : reprise relevée pas à pas (8 ms d'animation par pas)
            ResumePrayerPause();
            await Task.Delay(20); // ce que la reprise lance plus tard (BeginInvoke) part à l'instant figé
            var back = new List<(int Ms, Bitmap Img)>();
            float firstWindX = -1; bool sawEmpty = false; int firstWindAt = -1;
            for (int simR = 8; simR <= 1200; simR += 8)
            {
                Anim.Avancer(8);
                if (prayerChip.Pour > 0 && prayerChip.Pour < 1) sawEmpty = true;
                if (!strip.Recueilli && firstWindX < 0 && !strip.NeedleSettled) { firstWindX = strip.NeedleBounds.X; firstWindAt = simR; }
                if (back.Count < 60 && simR < 900 && (back.Count == 0 || simR - back[^1].Ms >= 12)) back.Add((simR, TeteBitmap()));
            }
            Anim.Liberer();
            for (int i = 0; i < back.Count; i++) { back[i].Img.Save(System.IO.Path.Combine(ShotsDir, $"{name}_6_retour_{i:00}_{back[i].Ms:0000}ms.png"), ImageFormat.Png); back[i].Img.Dispose(); }
            C("reprise : la pastille se vide (200 ms)", sawEmpty && prayerChip.Pour == 0);
            C("jury D2 · l'aiguille repart pendant le vidage (dès 100 ms)", firstWindAt is > 0 and < 200, $"{firstWindAt} ms");
            C("… l'aiguille repart d'au-dessus de la pastille (Wind)", firstWindX >= 0 && Math.Abs(firstWindX - toX) < strip.Width * .25f, $"départ {firstWindX:0} · pastille {toX:0}");
            var tb = strip.TabBounds(tabB); var nb = strip.NeedleBounds;
            float gap = Math.Abs(nb.X + nb.Width / 2 - (tb.X + tb.Width / 2f));
            C("… et se pose sur la porte de l'onglet actif à ce moment-là", strip.NeedleSettled && !strip.Recueilli && gap <= 1.5f, $"écart {gap:0.0} px");
            C("… libellés et icônes revenus", strip.RecueilEtat.Dim == 0, $"{strip.RecueilEtat.Dim}");
            C("… texte habituel de la pastille", !prayerChip.Text.Contains("maintenant") && !prayerChip.Text.Contains("pause"), prayerChip.Text);
            TeteShot(name + "_7_reprise");

            // ---- jury J1 · rendu « à t » à 60 i/s (aucune image perdue par la capture) : aller puis retour élastique
            {
                var (okT, toT) = RecueilCible();
                float seg = RecueilSeg; var nbT = strip.NeedleBounds;
                int totT = Recueil.DureeAller(toT - (nbT.X + nbT.Width / 2 - seg / 2), okT);
                int k = 0;
                for (float ms = 0; ms <= totT + 1; ms += 1000f / 60, k++)
                {
                    RecueilPoser(Recueil.Aller(ms, nbT.X, nbT.Width, toT, seg, okT), true);
                    TeteShot($"{name}_at_aller_{k:00}_{ms:0000}ms");
                }
                RecueilPoser(RecueilImage.Recueilli, true);
                int dRet = Recueil.DureeElastique(nbT.X + nbT.Width / 2 - (toT + seg / 2)) + Recueil.DebutWind;
                k = 0;
                for (float ms = 0; ms <= dRet + 1; ms += 1000f / 60, k++)
                {
                    var i = Recueil.RetourImage(Math.Min(ms, Recueil.DureeRetour(true)), true);
                    bool on = ms < Recueil.DebutWind;
                    RecueilPoser(on ? i : new RecueilImage(1, -1, 0, 0, 0, 0, i.Pour, i.Dim), on);
                    if (!on) strip.ElastiqueA(toT, seg, ms - Recueil.DebutWind);
                    TeteShot($"{name}_at_retour_{k:00}_{ms:0000}ms");
                }
                strip.ElastiqueA(-1, 0, -1);
                RecueilPoser(RecueilImage.Normal, false);
                C("jury J1 · rendu à t : aller et retour image par image à 60 i/s", k > 20, $"{k} images de retour");
            }

            // ---- clic sur un onglet pendant un recueil sans pause : fin du recueil
            recueilFait = ""; RecueilDemarrer();
            await Task.Delay(1200);
            RecueilOngletClique();
            await Task.Delay(900); // jury D2 : 100 ms + Glisse(d) + 80 ms
            C("recueil sans pause + clic sur un onglet : l'aiguille revient", !strip.Recueilli && strip.NeedleSettled && strip.RecueilEtat.Dim == 0);

            // ---- jury D9 · interruption en vol : aller à 250 ms, clic sur un onglet, puis jusqu'à +300 ms (6 images)
            var volLog = new List<string>();
            async Task Vol(string tag, Action interrompre)
            {
                var sv = System.Diagnostics.Stopwatch.StartNew();
                interrompre();
                int n = 0;
                while (n < 6)
                {
                    int at = 10 + n * 58;
                    if (sv.ElapsedMilliseconds < at) await Task.Delay((int)(at - sv.ElapsedMilliseconds));
                    Anim.Pump();
                    var nbv = strip.NeedleBounds; var sv2 = strip.RecueilEtat;
                    volLog.Add($"{tag} {sv.ElapsedMilliseconds}ms aiguille {nbv.X:0}+{nbv.Width:0} porte {sv2.GateA:0.0} trait {sv2.TrailX:0}/{sv2.TrailA:0.0}");
                    TeteShot($"{name}_vol_{tag}_{n:00}_{sv.ElapsedMilliseconds:0000}ms");
                    n++;
                }
            }
            recueilFait = ""; RecueilDemarrer();
            await Task.Delay(250);
            var avantClic = strip.RecueilEtat;
            int autre = tabs.IndexOf(Cur) == 0 ? 1 : 0;
            await Vol("aller_clic", () => { RecueilOngletClique(); SelectTab(autre); });
            C("jury D9 · aller interrompu à 250 ms par un clic d'onglet : l'aiguille revient en glissant, sans saut", !strip.Recueilli, $"trait {avantClic.TrailX:0}/{avantClic.TrailA:0.0} · " + string.Join(" | ", volLog));
            await Task.Delay(700);
            C("… et se pose sur l'onglet cliqué", !strip.Recueilli && strip.NeedleSettled && strip.RecueilEtat.Dim == 0);
            StartPrayerPause();
            await Task.Delay(1300);
            ResumePrayerPause();
            await Task.Delay(250);
            var milieu = strip.NeedleBounds;
            await Vol("retour_relance", StartPrayerPause);
            var vu = strip.RecueilEtat;
            C("jury D9 · recueil relancé pendant un retour : le trait glisse vers la pastille (il ne reste pas sur place)", strip.Recueilli && (vu.TrailX > milieu.X + 20 || vu.Pour > .5f), $"aiguille à {milieu.X:0} · trait {vu.TrailX:0} · pastille {vu.Pour:0.00}");
            await Task.Delay(800);
            C("… et la pastille finit pleine", strip.Recueilli && prayerChip.Pour == 1 && strip.RecueilEtat.TrailA == 0);
            ResumePrayerPause();
            await Task.Delay(900);

            // ---- pause lancée avant l'heure
            Jour2(TimeSpan.FromMinutes(30));
            StartPrayerPause();
            await Task.Delay(1300);
            C("pause avant l'heure : recueil + « ☼  Asr HH:mm · en pause »", strip.Recueilli && prayerChip.Pour == 1 && prayerChip.Text.StartsWith("☼  Asr ") && prayerChip.Text.EndsWith("· en pause"), prayerChip.Text);
            C("… infobulle « Clique pour remettre le son. »", tip.GetToolTip(prayerChip) == "Clique pour remettre le son.");
            C("… pas de trait des 15 min pendant le recueil", prayerChip.Progress < 0);
            ResumePrayerPause();
            await Task.Delay(800);

            // ---- interruption : reprise au milieu de l'aller, la nouvelle animation repart de la position courante
            Anim.Figer(); // L1 : 330 ms puis 30 ms d'animation exactement
            StartPrayerPause();
            await Task.Delay(20);
            Anim.Avancer(330);
            var mid = strip.RecueilEtat;
            ResumePrayerPause();
            await Task.Delay(20);
            Anim.Avancer(30);
            var after = strip.RecueilEtat;
            Anim.Liberer();
            C("animation interruptible : la reprise part de l'image courante (pas de saut)", Math.Abs(after.Dim - mid.Dim) < .25f && after.Pour <= mid.Pour + .01f, $"tête {mid.Dim:0.00}→{after.Dim:0.00}");
            await Task.Delay(900);
            C("… et retombe sur l'état normal", !strip.Recueilli && strip.NeedleSettled && strip.RecueilEtat.Dim == 0 && prayerChip.Pour == 0);

            // ---- « réduire les animations » : saut direct
            Anim.Force(false);
            Anim.Figer(); // L1 : 60 ms puis 200 ms de fondu exactement
            StartPrayerPause();
            C("réduire les animations : l'aiguille saute (plus sur la porte, aucun trait)", strip.Recueilli && strip.RecueilEtat.GateA == 0 && strip.RecueilEtat.TrailA == 0 && prayerChip.Pour == 1);
            await Task.Delay(20);
            Anim.Avancer(60);
            C("… mais la pastille et les libellés gardent un fondu court (120 / 150 ms)", prayerChip.PourAlpha > 0 && prayerChip.PourAlpha < 1 && strip.RecueilEtat.Dim > 0 && strip.RecueilEtat.Dim < 1,
                $"pastille {prayerChip.PourAlpha:0.00} · tête {strip.RecueilEtat.Dim:0.00}");
            Anim.Avancer(200);
            Anim.Liberer();
            C("… puis l'état final", prayerChip.PourAlpha == 1 && strip.RecueilEtat.Dim == 1);
            TeteShot(name + "_8_sans_animation");
            ResumePrayerPause();
            C("… retour : l'aiguille saute sur la porte", !strip.Recueilli && strip.NeedleSettled && strip.RecueilEtat.GateA == 1);
            await Task.Delay(220);
            C("… pastille et libellés revenus en fondu", strip.RecueilEtat.Dim == 0 && prayerChip.Pour == 0);
            Jour2(TimeSpan.FromMinutes(6.5));
            Jour2(TimeSpan.FromMinutes(5.5));
            C("… le trait des 15 min saute d'un cran", Math.Abs(prayerChip.Progress - 9 / 15f) < .001f, $"{prayerChip.Progress:0.000}");
            Anim.Force(true);

            // ---- pastille masquée (pas d'horaires) : l'aiguille s'efface sur place
            prayerDay = null; UpdatePrayerChip();
            StartPrayerPause();
            await Task.Delay(120);
            var ins = strip.RecueilEtat;
            C("sans horaires : l'aiguille s'efface sur place (pas de trait)", strip.Recueilli && ins.GateA > 0 && ins.GateA < 1 && ins.TrailA == 0, $"porte {ins.GateA:0.00}");
            await Task.Delay(700);
            C("… et la tête s'atténue quand même", strip.RecueilEtat.GateA == 0 && strip.RecueilEtat.Dim == 1 && prayerChip.Pour == 0);
            TeteShot(name + "_9_sans_pastille");
            ResumePrayerPause();
            await Task.Delay(450);
            C("… à la reprise, elle réapparaît sur place", !strip.Recueilli && strip.RecueilEtat.GateA >= 1 && strip.RecueilEtat.Dim == 0);
        }
        catch (Exception ex) { C("test du recueil sans exception", false, ex.Message); }
        finally
        {
            Anim.Liberer(); // L1 : jamais d'horloge figée après le test
            if (PrayerPaused) ResumePrayerPause();
            Anim.Force(null);
            prayerDay = savedDay; lastPrayerTry = savedTry; UpdatePrayerChip();
        }
        System.IO.File.WriteAllLines(System.IO.Path.Combine(ShotsDir, name + ".txt"), r);
    }

    /// Test hors écran « accueilnuit » : accueil à 2 h 34 (horloge de la page avancée), tâche du jour cochée, fin de Bulle Focus.
    async Task AccueilNuitTest(string name)
    {
        var r = new List<string>();
        void C(string what, bool ok, string d = "") => r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : ""));
        async Task Wait(Func<bool> cond, int ms = 8000) { for (int i = 0; i < ms / 100 && !cond(); i++) await Task.Delay(100); }
        async Task<string> Js(Microsoft.Web.WebView2.Core.CoreWebView2 c, string s)
        {
            var p = c.ExecuteScriptAsync(s);
            var v = await Task.WhenAny(p, Task.Delay(4000)) == p ? p.Result : "\"(pas de réponse)\"";
            try { return System.Text.Json.JsonSerializer.Deserialize<string>(v) ?? ""; } catch { return v; }
        }
        // horloge de la page seulement (l'accueil lit Date) : rien n'est changé côté LiteBrowser
        string Clock(DateTime at) => "(() => { const R = window.__R || Date; window.__R = R; const off = " +
            (long)(at - DateTime.Now).TotalMilliseconds + "; class D extends R { constructor(...a) { if (a.length) super(...a); else super(R.now() + off); } static now() { return R.now() + off; } }" +
            " window.Date = D; nowDrawn = true; arcIntroAt = 0; tick(); return 'ok'; })()";
        bool wasDone = dayDone; string wasTask = dayTask, wasDate = dayDate, wasPrev = dayPrevious; bool wasOn = curfewOn;
        try
        {
            if (FocusOn) StopFocus();
            await Wait(() => prayerDay != null, 15000);
            C("horaires chargés (hub de test)", prayerDay != null, prayerDay?.Source ?? "aucun");
            dayTask = "Réviser le chapitre 3"; dayDone = false; dayPrevious = ""; dayDate = TacheDuJour.DayKey(NuitNow()); curfewOn = false;
            await NewTab(HomeUrl);
            await Wait(() => homeReadyFor(Cur));
            await Task.Delay(1500);
            var home = Cur.View.CoreWebView2;
            NuitRefreshPages();
            await Task.Delay(400);
            var fajr = prayerDay.Times.First(t => t.Key == "Fajr").Time;

            // ---- 2 h 34 : « Il est tard », compte à rebours en heures, repère Départ
            var at = DateTime.Today + new TimeSpan(2, 34, 30);
            await Js(home, Clock(at));
            await Task.Delay(300);
            var hello = await Js(home, "document.getElementById('hello').textContent");
            C("0 h – 4 h : « Il est tard »", hello == "Il est tard", hello);
            var cd = (await Js(home, "document.getElementById('nowCd').textContent")).Replace('\u00a0', ' ');
            var exp = fajr - at.TimeOfDay;
            string expTxt = $"{(int)exp.TotalHours} h {exp.Minutes:00}";
            C($"compte à rebours en heures : « {expTxt} » (espaces insécables)", cd == expTxt && (await Js(home, "document.getElementById('nowCd').textContent")).Contains('\u00a0'), cd);
            var aria = await Js(home, "document.getElementById('nowCd').getAttribute('aria-label')");
            C("aria-label parlé : « Temps restant : … heures … minutes »", aria.StartsWith("Temps restant : ") && aria.Contains("heure") && aria.Contains("minutes"), aria);
            var dep = await Js(home, "(document.querySelector('.now .arc .dep text') || {}).textContent || ''");
            C("repère « Départ 05:00 » sur l'arc de nuit", dep == "Départ 05:00", dep);
            var depOrder = await Js(home, "(() => { const d = document.querySelector('.now .arc .dep'), s = document.querySelector('.now .sun'); return d ? String(Math.round(d.transform.baseVal[0].matrix.e)) : '-1'; })()");
            C("… placé sur la traîne de nuit, avant Fajr (à gauche du point lumineux)", int.TryParse(depOrder, out var dx) && dx > 0, depOrder);
            var tour = await Js(home, "[...document.querySelectorAll('.now .ns')].map(e => e.textContent).join('|')");
            C("« Fajr après ton départ » sous le nom de la prière", tour.Contains("Fajr après ton départ"), tour);
            var lnk = await Js(home, "(document.getElementById('helloLnk') || {}).textContent || ''");
            C("lien du couvre-feu à côté de « Il est tard »", lnk == "Activer le couvre-feu", lnk);
            var tk = await Js(home, "getComputedStyle(document.querySelector('.now .arc .tk text')).fontSize");
            C("libellés de l'arc en 12 px", tk == "12px", tk);
            await ShotAsync(name + "_1_nuit_0234");

            // 32 min et 9:42
            await Js(home, Clock(DateTime.Today + fajr - TimeSpan.FromMinutes(32.5)));
            await Task.Delay(200);
            cd = (await Js(home, "document.getElementById('nowCd').textContent")).Replace('\u00a0', ' ');
            C("10 à 59 min : « 32 min »", cd == "32 min", cd);
            await Js(home, Clock(DateTime.Today + fajr - new TimeSpan(0, 9, 42) - TimeSpan.FromMilliseconds(400)));
            await Task.Delay(150);
            cd = await Js(home, "document.getElementById('nowCd').textContent");
            C("moins de 10 min : « 9:42 » (m:ss)", cd == "9:42", cd);
            await Js(home, Clock(DateTime.Today + new TimeSpan(14, 0, 0)));
            await Task.Delay(150);
            hello = await Js(home, "document.getElementById('hello').textContent");
            C("l'après-midi : « Bonjour », sans lien du couvre-feu", hello == "Bonjour" && (await Js(home, "String(!!document.getElementById('helloLnk') && !document.getElementById('helloLnk').hidden)")) == "false", hello);
            await Js(home, "(() => { if (window.__R) window.Date = window.__R; tick(); return 'ok'; })()");

            // ---- retraits : « Rien de bloqué », aide :yt
            var zero = await Js(home, "String(document.querySelectorAll('#stats .zero').length)");
            C("plus de ligne « Rien de bloqué »", zero == "0", zero);
            var seen = await Js(home, "localStorage.getItem('lb.qhelpSeen') || ''");
            C("aide :yt comptée une fois par ouverture", seen == "1" || seen == "2" || seen == "3", seen);

            // ---- tâche du jour cochée : coche qui s'encre, trait barré, un seul salut
            await Js(home, "document.getElementById('dtask').scrollIntoView({block:'center'}); 'ok'");
            await Task.Delay(300);
            var swk = System.Diagnostics.Stopwatch.StartNew();
            await Js(home, "document.querySelector('[data-day-done]').click(); 'ok'");
            int shotN = 0;
            foreach (int ms in new[] { 60, 200, 380, 560, 800, 1200, 1800 })
            {
                int wait = ms - (int)swk.ElapsedMilliseconds;
                if (wait > 0) await Task.Delay(wait);
                await ShotAsync($"{name}_2_tache_{shotN++:00}_{swk.ElapsedMilliseconds:0000}ms");
            }
            C("suite de captures de la coche (7 images)", shotN == 7);
            await Wait(() => dayDone, 3000);
            C("coche enregistrée côté LiteBrowser", dayDone);
            var anim = await Js(home, "(() => { const b = document.getElementById('dtask'); const x = b.querySelector('.dtx'); return [b.classList.contains('done'), !!b.querySelector('.ck svg path'), getComputedStyle(x, '::after').transform, b.querySelector('.dl').textContent].join('|'); })()");
            C("tâche faite : coche SVG, trait posé, « Faite aujourd’hui »", anim.StartsWith("true|true|") && anim.EndsWith("Faite aujourd’hui") && !anim.Contains("|none|"), anim);
            var live = await Js(home, "(document.getElementById('dtLive') || {}).textContent || ''");
            C("lecteur d'écran : « Tâche du jour faite. »", live == "Tâche du jour faite.", live);
            var sweeps = await Js(home, "String(document.getAnimations().filter(a => a.animationName === 'sweep' && a.playState === 'running').length)");
            C("plus aucune animation qui tourne après le salut (aucune boucle)", sweeps == "0", sweeps);
            // décocher : pas d'animation
            await Js(home, "document.querySelector('[data-day-done]').click(); 'ok'");
            await Wait(() => !dayDone, 3000);
            await Task.Delay(100);
            var un = await Js(home, "(() => { const b = document.getElementById('dtask'); return [b.classList.contains('done'), b.classList.contains('just')].join('|'); })()");
            C("décocher : tout disparaît aussitôt, sans animation", !dayDone && un == "false|false", un);

            // ---- fin de Bulle Focus : « Cocher ta tâche du jour ? »
            StartFocus(25);
            StopFocus(finished: true);
            await Wait(() => toolToast?.ButtonText == "Cocher ta tâche du jour ?", 3000); // L3 · M2 : proposée à la fin du moment (1,2 s)
            C("fin de Bulle Focus : « Cocher ta tâche du jour ? » proposé", toolToast?.ButtonText == "Cocher ta tâche du jour ?" && toolToast.HasAction, toolToast?.ButtonText ?? "(aucun bouton)");
            int before = tabs.Count;
            SelectTab(0);
            OuvrirTacheDuJour();
            await Task.Delay(1500);
            var focused = await Js(Cur.View.CoreWebView2, "document.activeElement && document.activeElement.matches('[data-day-done]') ? 'oui' : 'non'");
            C("… le clic ouvre l'accueil sur la carte de la tâche", homeReadyFor(Cur) && tabs.Count == before && focused == "oui", $"onglets {before}→{tabs.Count} · coche focalisée : {focused}");
            await ShotAsync(name + "_3_focus_tache");
            dayDone = true;
            lastToolMessage = null;
            StartFocus(25);
            StopFocus(finished: true);
            await Wait(() => lastToolMessage == "Bulle Focus terminée", 3000); // L3 · M2
            C("tâche déjà faite : pas de bouton", toolToast?.ButtonText == null || toolToast.ButtonText == "", toolToast?.ButtonText ?? "");
        }
        catch (Exception ex) { C("test de l'accueil de nuit sans exception", false, ex.Message); }
        finally
        {
            if (FocusOn) StopFocus();
            dayDone = wasDone; dayTask = wasTask; dayDate = wasDate; dayPrevious = wasPrev; curfewOn = wasOn; NuitSave(); NuitRefreshPages();
        }
        System.IO.File.WriteAllLines(System.IO.Path.Combine(ShotsDir, name + ".txt"), r);
    }
}
