// Test hors écran « nom=onglets-mesures » (passe « Inégalable », lot 2) : mesures avant / après du moteur de la barre.
// Méthode reprise de la testeuse (rapport du 23 déc.) pour pouvoir comparer :
//  a. images perdues : une sonde Anim.Run de 4 s pendant ouvrir / changer / fermer / ouvrir un onglet (2 passages) ;
//  b. Ctrl+T → accueil rempli (carte « Maintenant » présente), 3 fois ;
//  c. changement d'onglet (SelectTab → vue visible), 6 fois ;
//  d. repos 30 s, fenêtre immobile : processeur de LiteBrowser, animations C# et CSS en cours (fichiers *_repos_debut/fin.flag
//     pour la mesure processus par processus faite à côté).
// Aucune donnée réelle : dossier de test, pages example.*, son coupé.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

partial class BrowserForm
{
    async Task OngletsMesuresTest(string name)
    {
        var r = new List<string>();
        void Save() { try { File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r); } catch { } }
        void I(string what) { r.Add("INFO  " + what); Save(); }
        void C(string what, bool ok, string d = "") { r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : "")); Save(); }
        async Task<string> Js(CoreWebView2 c, string s) { if (c == null) return ""; var p = c.ExecuteScriptAsync(s); return await Task.WhenAny(p, Task.Delay(5000)) == p ? p.Result : ""; }
        async Task<bool> Until(Func<bool> f, int ms) { var w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { if (f()) return true; await Task.Delay(10); } return f(); }
        try
        {
            await Task.Delay(2500); // démarrage posé
            // ---- a. images perdues
            // 5.4.0 : 5 passages (avant / après comparables), bilan des 5 à la fin
            var tousGaps = new List<long>();
            for (int pass = 1; pass <= 5; pass++)
            {
                var sw = Stopwatch.StartNew(); var stamps = new List<long>();
                var marques = new List<string>();
                void M(string quoi, Action a) { long t0 = sw.ElapsedMilliseconds; a(); marques.Add($"{quoi}@{t0}+{sw.ElapsedMilliseconds - t0}"); }
                async Task MA(string quoi, Func<Task> a) { long t0 = sw.ElapsedMilliseconds; var tk = a(); marques.Add($"{quoi}@{t0}+{sw.ElapsedMilliseconds - t0}(sync)"); await tk; marques.Add($"{quoi}.fin@{sw.ElapsedMilliseconds}"); }
                // 5.4.0 : avancée de l'aiguille aux 3 images qui suivent chaque changement d'onglet (le départ ne doit plus sauter)
                var aig = new List<string>(); int suivre = 0; long tChg = 0;
                Anim.Run(4000, _ =>
                {
                    stamps.Add(sw.ElapsedMilliseconds);
                    if (suivre > 0) { aig.Add($"{strip.NeedleK:0.00}@+{sw.ElapsedMilliseconds - tChg}"); if (--suivre == 0) aig.Add("/"); }
                }, key: "mesure-sonde");
                void Changer(int k) { tChg = sw.ElapsedMilliseconds; SelectTab(k); suivre = 3; }
                await MA("ouvrir", () => NewTab("https://example.com/")); await Task.Delay(300); M("changer", () => Changer(0)); await Task.Delay(300); M("fermer", () => CloseTab(tabs.Count - 1)); await Task.Delay(300);
                await MA("ouvrir2", () => NewTab()); await Task.Delay(300); M("changer2", () => Changer(0)); await Task.Delay(2500);
                var gaps = stamps.Zip(stamps.Skip(1), (x, y) => y - x).ToList();
                I($"  écarts > 32 ms (fin à t ms) : {string.Join(" ", stamps.Zip(stamps.Skip(1), (x, y) => (y - x, y)).Where(p => p.Item1 > 32).Select(p => $"{p.Item1}@{p.y}"))} · actions : {string.Join(" ", marques)}");
                I($"images perdues, passage {pass} : {stamps.Count} images en {(stamps.Count > 1 ? stamps[^1] - stamps[0] : 0)} ms · écart médian {gaps.OrderBy(x => x).ElementAtOrDefault(gaps.Count / 2)} ms · max {gaps.DefaultIfEmpty().Max()} ms · >32 ms : {gaps.Count(x => x > 32)} · >50 ms : {gaps.Count(x => x > 50)} · liste>32 : {string.Join(",", gaps.Where(x => x > 32))}");
                tousGaps.AddRange(gaps);
                I($"  aiguille aux 3 images après chaque changement (avancée@ms depuis le geste) : {string.Join(" ", aig)}");
                while (tabs.Count > 1) CloseTab(tabs.Count - 1);
                await Task.Delay(800);
            }
            I($"bilan des 5 passages : >32 ms : {tousGaps.Count(x => x > 32)} · >50 ms : {tousGaps.Count(x => x > 50)} · pire {tousGaps.DefaultIfEmpty().Max()} ms · médian {tousGaps.OrderBy(x => x).ElementAtOrDefault(tousGaps.Count / 2)} ms");

            // ---- b. Ctrl+T → accueil rempli
            var ct = new List<long>();
            for (int k = 0; k < 3; k++)
            {
                var sw = Stopwatch.StartNew();
                _ = NewTab();
                await Until(() => Cur?.IsHome == true && Core != null, 4000);
                bool ok = false;
                while (sw.ElapsedMilliseconds < 6000 && !ok) { ok = await Js(Core, "!!document.querySelector('#now .nt, #now .ns')") == "true"; if (!ok) await Task.Delay(10); }
                ct.Add(ok ? sw.ElapsedMilliseconds : -1);
                await Task.Delay(700);
            }
            I("Ctrl+T → accueil rempli : " + string.Join(", ", ct) + " ms");
            C("Ctrl+T : l'accueil se remplit à chaque fois", ct.All(x => x > 0), string.Join(", ", ct));

            // ---- c. changement d'onglet
            var times = new List<long>();
            for (int k = 0; k < 6; k++)
            {
                int to = k % 2 == 0 ? 1 : tabs.Count - 1;
                var sw = Stopwatch.StartNew(); SelectTab(to);
                await Until(() => sel == to && Cur.View.Visible, 3000); Application.DoEvents();
                times.Add(sw.ElapsedMilliseconds); await Task.Delay(400);
            }
            I("changement d'onglet (SelectTab → vue visible) : " + string.Join(", ", times) + " ms");

            // ---- d. repos 30 s
            await Task.Delay(3000);
            File.WriteAllText(Path.Combine(ShotsDir, name + "_repos_debut.flag"), DateTime.Now.ToString("O"));
            var p = Process.GetCurrentProcess(); p.Refresh(); var cpu0 = p.TotalProcessorTime; var w0 = Stopwatch.StartNew();
            int animMax = 0; bool stripMax = false;
            for (int i = 0; i < 60; i++) { animMax = Math.Max(animMax, Anim.Running); stripMax |= strip.Animating; await Task.Delay(500); }
            p.Refresh(); var cpu = (p.TotalProcessorTime - cpu0).TotalMilliseconds / w0.ElapsedMilliseconds * 100;
            File.WriteAllText(Path.Combine(ShotsDir, name + "_repos_fin.flag"), DateTime.Now.ToString("O"));
            var running = await Js(Core, "JSON.stringify(document.getAnimations().filter(a=>a.playState==='running').map(a=>(a.animationName||'trans')+':'+a.effect.getComputedTiming().iterations))");
            I($"repos 30 s : processus LiteBrowser {cpu:0.00} % d'un cœur · animations C# en cours max {animMax} · barre en mouvement : {stripMax} · animations CSS en cours {running}");
            C("repos : aucune animation C# ni minuteur de la barre", animMax == 0 && !stripMax, $"Anim.Running max {animMax}, barre {stripMax}");
        }
        catch (Exception ex) { C("mesures sans exception", false, ex.ToString().Split('\n')[0]); }
        Save();
    }
}

partial class BrowserForm
{
    // ---------- Défaut 7 de la testeuse : images perdues au changement d'onglet ----------
    // Mesure (onglets-mesures, traces) : un changement d'onglet bloquait l'interface 35 à 48 ms d'un coup : montrer la nouvelle
    // vue (~5 ms), cacher l'ancienne (~14 ms, appel au moteur), mettre la tête à jour (~14 ms)… Une image de 16 ms était perdue
    // à chaque fois. L'ancienne vue est déjà couverte par la nouvelle (mise devant) : la cacher 40 ms plus tard ne change rien
    // à l'écran, et coupe le travail en deux images. Rien n'attend : la nouvelle page est montrée tout de suite, comme avant.
    readonly List<BrowserTab> masquages = new();
    bool masquagePrevu;
    const int MasquageApresMs = 40;

    /// Vrai si le masquage de cette vue est remis à un peu plus tard (vue partagée, vue déjà cachée : tout de suite).
    bool DiffererMasquage(BrowserTab t)
    {
        if (SplitOn || !t.View.Visible || t.View.IsDisposed) return false;
        if (!masquages.Contains(t)) masquages.Add(t);
        if (!masquagePrevu) { masquagePrevu = true; _ = MasquerApres(); }
        return true;
    }

    async Task MasquerApres()
    {
        await Task.Delay(MasquageApresMs);
        masquagePrevu = false;
        var liste = masquages.ToList();
        masquages.Clear();
        foreach (var t in liste)
        {
            // entre-temps : revenu à l'écran, fermé, passé en vue partagée ou devenu un live : on ne le cache pas
            if (IsDisposed || !tabs.Contains(t) || t == Cur || t.View.IsDisposed || SplitShows(t) || KeepsPlaying(t.View.CoreWebView2)) continue;
            MasquerVue(t);
        }
    }
}
