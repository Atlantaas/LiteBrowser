// Moteur d'animation de la barre et des fenêtres (v5.0.3).
// Une seule horloge (~60 i/s) qui ne tourne que tant qu'une animation est en cours ; courbes « Chronographe » (sorties douces,
// un léger dépassement pour les arrivées) ; tout est coupé quand Windows demande moins d'animations
// (Paramètres › Accessibilité › Effets d'animation = SPI_GETCLIENTAREAANIMATION) : l'état final est alors posé d'un coup.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class Anim
{
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool SystemParametersInfo(uint action, uint param, ref bool value, uint ini);
    const uint SPI_GETCLIENTAREAANIMATION = 0x1042;

    static bool? forced;
    static DateTime checkedAt;
    static bool cached = true;
    /// Les animations sont-elles permises ? (relu au plus toutes les 5 s : l'utilisateur peut changer le réglage à chaud)
    public static bool On
    {
        get
        {
            if (forced is bool f) return f;
            if (DateTime.UtcNow - checkedAt > TimeSpan.FromSeconds(5))
            {
                checkedAt = DateTime.UtcNow;
                bool v = true;
                try { if (!SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, ref v, 0)) v = true; } catch { v = true; }
                cached = v && SystemInformation.UIEffectsEnabled;
            }
            return cached;
        }
    }
    /// Pour les tests hors écran : forcer avec / sans animations (null = suivre Windows).
    public static void Force(bool? on) { forced = on; checkedAt = default; }

    // ---------- Courbes ----------
    public static float Linear(float t) => t;
    public static float OutCubic(float t) { t = 1 - t; return 1 - t * t * t; }
    public static float InOutCubic(float t) => t < .5f ? 4 * t * t * t : 1 - MathF.Pow(-2 * t + 2, 3) / 2;
    public static float OutExpo(float t) => t >= 1 ? 1 : 1 - MathF.Pow(2, -10 * t);
    /// Arrivée avec un léger dépassement (s = 1.2 : discret ; 1.7 : marqué).
    public static float OutBack(float t, float s = 1.2f) { t -= 1; return t * t * ((s + 1) * t + s) + 1; }
    public static float Lerp(float a, float b, float t) => a + (b - a) * t;
    /// Courbe CSS cubic-bezier(x1, y1, x2, y2) évaluée à t (calculée, sans allocation ; Features/Recueil.Logique.cs).
    public static float Bezier(float x1, float y1, float x2, float y2, float t) => LiteCore.Courbes.Bezier(x1, y1, x2, y2, t);
    /// Courbe de l'aiguille (Perf P3) : léger dépassement plafonné à 3 px. s = 1,0 jusqu'à 80 px, 0,5 jusqu'à 375 px, OutCubic au-delà.
    public static float Needle(float t, float distance) => LiteCore.Courbes.Aiguille(t, distance);

    // ---------- Horloge ----------
    public sealed class Tween
    {
        internal long Start;
        internal int Duration, Delay;
        internal Func<float, float> Ease;
        internal Action<float> Step;
        internal Action Done;
        internal object Key;
        /// 5.4.0 : départ pris à la première image (pas à la création) : un travail lourd juste après Run ne mange pas le début.
        internal bool Differe;
        public bool Finished { get; internal set; }
        /// Arrête l'animation (sans appeler Done) : un nouvel état la remplace.
        public void Cancel() { Finished = true; tweens.Remove(this); }
    }

    static readonly List<Tween> tweens = new();
    static readonly Stopwatch watch = Stopwatch.StartNew();
    static Timer clock;
    public static int Running => tweens.Count + moteurs.Count + suivantes.Count;

    // ---------- Travail remis à l'image suivante (5.4.0) ----------
    // Un changement d'onglet bloquait 30 à 60 ms d'un coup (mesure onglets-mesures) : ce qui ne se voit pas tout de suite
    // (titre de la fenêtre, bouclier, info-bulles) passe après la première image. WM_PAINT passe avant WM_TIMER : la nouvelle
    // page et l'aiguille sont dessinées avant que ce travail ne tourne. Une même clé n'est faite qu'une fois.
    static readonly List<(object Key, Action Faire)> suivantes = new();
    public static void ImageSuivante(object key, Action faire)
    {
        for (int i = suivantes.Count - 1; i >= 0; i--) if (Equals(suivantes[i].Key, key)) suivantes.RemoveAt(i);
        if (faire == null) return; // null : annule ce qui attendait (fait tout de suite par l'appelant)
        suivantes.Add((key, faire));
        Demarrer();
    }
    /// Fait tout de suite ce qui attend l'image suivante (tests, fermeture).
    public static void FaireSuivantes()
    {
        if (suivantes.Count == 0) return;
        var l = suivantes.ToArray(); suivantes.Clear();
        foreach (var s in l) { try { s.Faire(); } catch (ObjectDisposedException) { } catch (Exception ex) { try { CrashLog.Write("travail différé", ex); } catch { } } }
    }

    // ---------- Moteurs au temps réel (L2 : ressorts de la barre d'onglets) ----------
    // Un moteur reçoit à chaque image le temps écoulé depuis sa dernière image (ms, mesuré sur la même horloge que les
    // animations, donc figé / avancé avec elle dans les tests) et rend vrai tant qu'il bouge. Une seule horloge pour tout :
    // elle s'arrête quand plus rien ne bouge.
    sealed class Moteur { internal object Key; internal Func<float, bool> Pas; internal long Dernier; internal bool Premier = true; }
    static readonly List<Moteur> moteurs = new();
    /// Lance (ou garde) le moteur de clé key. Sans effet s'il tourne déjà.
    public static void Mouvoir(object key, Func<float, bool> pas)
    {
        foreach (var m in moteurs) if (Equals(m.Key, key)) return;
        moteurs.Add(new Moteur { Key = key, Pas = pas, Dernier = Maintenant });
        Demarrer();
    }
    /// Une animation (Run) de clé key est-elle en cours ?
    public static bool Anime(object key) { foreach (var t in tweens) if (!t.Finished && Equals(t.Key, key)) return true; return false; }
    public static bool Meut(object key) { foreach (var m in moteurs) if (Equals(m.Key, key)) return true; return false; }
    /// Arrête le moteur de clé key (l'état posé par l'appelant reste).
    public static void Arreter(object key) { moteurs.RemoveAll(m => Equals(m.Key, key)); if (tweens.Count == 0 && moteurs.Count == 0 && suivantes.Count == 0) clock?.Stop(); }
    static void Demarrer()
    {
        if (clock == null)
        {
            clock = new Timer { Interval = 15 };
            clock.Tick += (_, _) => Tick();
        }
        clock.Start();
    }

    // ---------- Horloge simulée (tests hors écran, L1) ----------
    // Un test qui mesure une animation avec des Task.Delay dépend de la charge du PC (une attente de 60 ms peut durer 200 ms) :
    // le test « recueil » échouait une fois sur deux. Figer() arrête le temps des animations, Avancer(ms) le fait avancer d'un pas
    // exact, Liberer() le rend au temps réel sans saut (l'écart est gardé). Rien de tout ça ne sert hors des tests.
    static long? fige;
    static long decalage;
    static long Maintenant => fige ?? watch.ElapsedMilliseconds + decalage;
    public static bool Fige => fige != null;
    /// Heure des animations (ms) : réelle, ou simulée pendant un test figé.
    public static long Ms => Maintenant;
    public static void Figer() { fige ??= Maintenant; }
    public static void Avancer(int ms) { if (fige is long f) { fige = f + Math.Max(0, ms); if (tweens.Count + moteurs.Count > 0) Tick(); } }
    public static void Liberer() { if (fige is long f) { decalage = f - watch.ElapsedMilliseconds; fige = null; } }

    /// Lance une animation : step(t) reçoit t de 0 à 1 déjà passé dans la courbe ; done à la fin.
    /// key : une nouvelle animation avec la même clé remplace l'ancienne (pas d'empilement).
    /// Sans animations (réglage Windows) : step(1) puis done, tout de suite.
    /// fade = vrai : un fondu court, gardé même avec « réduire les animations » (seuls les déplacements sautent).
    /// departDifere = vrai : l'horloge de l'animation part à sa première image (voir Tween.Differe).
    public static Tween Run(int ms, Action<float> step, Action done = null, Func<float, float> ease = null, int delay = 0, object key = null, bool fade = false, bool departDifere = false)
    {
        if (key != null)
            for (int i = tweens.Count - 1; i >= 0; i--)
                if (Equals(tweens[i].Key, key)) { tweens[i].Finished = true; tweens.RemoveAt(i); }
        var tw = new Tween { Start = Maintenant, Duration = Math.Max(1, ms), Delay = Math.Max(0, delay), Ease = ease ?? OutCubic, Step = step, Done = done, Key = key, Differe = departDifere };
        if ((!On && !fade) || ms <= 0)
        {
            tw.Finished = true;
            try { step?.Invoke(1); done?.Invoke(); } catch (ObjectDisposedException) { }
            return tw;
        }
        try { step?.Invoke(tw.Ease(0)); } catch (ObjectDisposedException) { tw.Finished = true; return tw; }
        tweens.Add(tw);
        Demarrer();
        return tw;
    }

    /// Tests hors écran (jury J1) : avance toutes les animations à l'heure actuelle avant une capture. Sans cela, les captures
    /// en rafale (messages prioritaires) affament le minuteur WM_TIMER et l'image montre une position périmée.
    public static void Pump() { if (tweens.Count + moteurs.Count + suivantes.Count > 0) Tick(); }

    static void Tick()
    {
        FaireSuivantes();
        long now = Maintenant;
        foreach (var tw in tweens.ToArray())
        {
            if (tw.Finished) continue;
            if (tw.Differe) { tw.Differe = false; tw.Start = now; }
            float t = Math.Clamp((now - tw.Start - tw.Delay) / (float)tw.Duration, 0, 1);
            if (now - tw.Start < tw.Delay) continue;
            try { tw.Step?.Invoke(tw.Ease(t)); }
            catch (ObjectDisposedException) { tw.Finished = true; tweens.Remove(tw); continue; }
            catch (Exception ex)
            {
                // une animation en faute s'arrête et n'est notée qu'une fois (jamais 60 fois par seconde)
                tw.Finished = true; tweens.Remove(tw);
                try { CrashLog.Write("animation arrêtée", ex); } catch { }
                continue;
            }
            if (t >= 1)
            {
                tw.Finished = true;
                tweens.Remove(tw);
                try { tw.Done?.Invoke(); } catch (ObjectDisposedException) { }
            }
        }
        foreach (var m in moteurs.ToArray())
        {
            float dt = Math.Min(LiteCore.Ressort.PasMaxMs, Math.Max(0, now - m.Dernier)); // image perdue : 32 ms au plus
            if (m.Premier) { m.Premier = false; dt = Math.Min(dt, 16); } // 5.4.0 : le travail fait juste après le départ ne compte pas comme du mouvement
            m.Dernier = now;
            bool encore;
            try { encore = m.Pas(dt); }
            catch (ObjectDisposedException) { encore = false; }
            catch (Exception ex) { encore = false; try { CrashLog.Write("mouvement arrêté", ex); } catch { } }
            if (!encore) moteurs.Remove(m);
        }
        if (tweens.Count == 0 && moteurs.Count == 0 && suivantes.Count == 0) clock?.Stop();
    }
}
