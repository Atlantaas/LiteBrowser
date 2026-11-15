// Tests de lecture réels de Nur Live : la fenêtre et la durée.
// Lancement : LITEBROWSER_SHOTS_PAGES="fenetre=nltest:Fenetre" + LITEBROWSER_HORS_ECRAN=1 + LITEBROWSER_DATA neuf.
// Scénarios : changement d'onglet, fenêtre réduite, « veille » (fenêtre cachée 5 min), cinéma (+ survol du haut),
// plein écran (bouton, Échap dans la page, Échap avec le clavier dans un lecteur), live agrandi puis « Revenir à la scène »,
// chat (fermer/ouvrir, onglets, colonnes, fusionné, élargir), menu ⋯ et dialogue au-dessus de la scène,
// et mémoire WebView2 relevée chaque minute pendant toute la durée (4 lives, au moins 20 min).
// Rendu : <shots>\<nom>.txt (tableau), <nom>_detail.txt (sondes), <nom>_memoire.csv (une ligne par minute).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using LiteCore;

partial class BrowserForm
{
    async Task NlTest_Fenetre(string name)
    {
        var r = new List<string>();
        var detail = new List<string>();
        var mem = new List<string> { "minute;moment;processus;ws_total_Mo;prive_total_Mo;par_type(prive Mo);litebrowser_prive_Mo;page(tas JS Mo, noeuds, iframes, lignes chat)" };
        var spyAll = new List<string>();
        void Check(string what, bool ok, string d = "") { r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : "")); Save(); }
        void Info(string what, string d = "") { r.Add("INFO  " + what + (d.Length > 0 ? " · " + d : "")); Save(); }
        void Save()
        {
            try
            {
                File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r);
                File.WriteAllLines(Path.Combine(ShotsDir, name + "_detail.txt"), detail);
                File.WriteAllLines(Path.Combine(ShotsDir, name + "_memoire.csv"), mem);
                File.WriteAllLines(Path.Combine(ShotsDir, name + "_mouchard.txt"), spyAll);
            }
            catch { }
        }
        var started = DateTime.Now;
        int step = 0;
        bool stopMem = false;
        CoreWebView2 nl = null;
        DateTime livesAt = DateTime.Now;
        try
        {
            for (int i = 0; i < 40 && !liveStatus.Values.Any(v => v.Live == true); i++) await Task.Delay(1000);
            var pool = new[] { "otplol_", "kamet0", "ibai", "gotaga", "squeezie", "zerator", "locklear", "mystk", "doigby", "domingo", "jltomy", "aminematue", "kameto", "inoxtag", "rivenzi", "skyyart", "chowh1", "anyme023", "maghla", "sardoche", "kotei", "lck", "lec", "riotgames", "eslcs", "valorant", "auronplay", "elxokas", "rubius", "kaicenat", "xqc", "caseoh_", "jynxzi", "tarik", "shroud", "summit1g", "zackrawrr", "hasanabi", "loltyler1" }
                .Select(k => new Channel { Platform = "twitch", Key = k, Label = k }).ToList();
            var ids = (await LiveStatus.FetchAsync(pool)).Where(kv => kv.Value.Live == true).Select(kv => kv.Key).Take(4).ToList();
            Check("lives Twitch en cours", ids.Count >= 4, string.Join(", ", ids));
            if (ids.Count < 2) return;
            OpenMulti(ids, chat: true);
            livesAt = DateTime.Now;
            await Task.Delay(35_000); // pub d'ouverture comprise
            nl = Core;
            var nlTab = Cur;
            var core = nl;

            // ---------------- outils ----------------
            Task<string> JsN(string code) => core.ExecuteScriptAsync(code);
            string Q(string s) => JsonSerializer.Serialize(s);
            async Task Shot(string label) { try { if (Visible && WindowState != FormWindowState.Minimized) await ShotAsync($"{name}_{++step:00}_{label}"); } catch { } }
            async Task Mouse(double x, double y, string type = "mouseMoved", bool held = false) =>
                await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", JsonSerializer.Serialize(new
                { type, x, y, button = type == "mouseMoved" && !held ? "none" : "left", buttons = type == "mouseReleased" || (type == "mouseMoved" && !held) ? 0 : 1, clickCount = type == "mouseMoved" ? 0 : 1 }));
            async Task<double[]> Center(string sel)
            {
                var j = await JsN($"(() => {{ const e = document.querySelector({Q(sel)}); if (!e) return null; const b = e.getBoundingClientRect(); return [b.x + b.width / 2, b.y + b.height / 2, b.x, b.y, b.width, b.height]; }})()");
                return j == "null" ? null : JsonSerializer.Deserialize<double[]>(j);
            }
            async Task<bool> Button(string title) =>
                await JsN($"(() => {{ const b = [...document.querySelectorAll('button')].find(x => x.offsetParent !== null && ((x.title || '').startsWith({Q(title)}) || x.textContent.trim() === {Q(title)})); if (!b) return false; b.click(); return true; }})()") == "true";
            async Task PageKey(string k) => await JsN($"window.dispatchEvent(new KeyboardEvent('keydown', {{ key: {Q(k)}, bubbles: true }}))");
            async Task CdpKey(string key, int vk)
            {
                await core.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", JsonSerializer.Serialize(new { type = "rawKeyDown", key, code = key, windowsVirtualKeyCode = vk, nativeVirtualKeyCode = vk }));
                await core.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", JsonSerializer.Serialize(new { type = "keyUp", key, code = key, windowsVirtualKeyCode = vk, nativeVirtualKeyCode = vk }));
            }
            async Task<string> Tiles() => await JsN("JSON.stringify([...document.querySelectorAll('.tile')].map(t => { const b = t.getBoundingClientRect(); return (t.classList.contains('is-hidden') ? 'caché ' : '') + Math.round(b.x) + ',' + Math.round(b.y) + ' ' + Math.round(b.width) + 'x' + Math.round(b.height); }))");
            List<string> LogSince(DateTime t0)
            {
                var f = Path.Combine(dataDir, "nurlive.log");
                if (!File.Exists(f)) return new List<string>();
                try
                {
                    using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var sr = new StreamReader(fs);
                    var key = t0.ToString("yyyy-MM-dd HH:mm:ss");
                    return sr.ReadToEnd().Split('\n').Where(l => l.Length > 19 && string.CompareOrdinal(l[..19], key) >= 0).ToList();
                }
                catch { return new List<string>(); }
            }
            static string Short(string s, int n = 190) => s.Length > n ? s[..n] : s;

            // ---------------- mémoire, chaque minute ----------------
            async Task SampleMem(string tag)
            {
                try
                {
                    var infos = core.Environment.GetProcessInfos();
                    long ws = 0, priv = 0;
                    var kinds = new SortedDictionary<string, (long p, int n)>();
                    foreach (var pi in infos)
                    {
                        try
                        {
                            using var p = Process.GetProcessById(pi.ProcessId);
                            p.Refresh();
                            ws += p.WorkingSet64; priv += p.PrivateMemorySize64;
                            var k = pi.Kind.ToString();
                            kinds[k] = kinds.TryGetValue(k, out var v) ? (v.p + p.PrivateMemorySize64, v.n + 1) : (p.PrivateMemorySize64, 1);
                        }
                        catch { }
                    }
                    var self = Process.GetCurrentProcess(); self.Refresh();
                    string page;
                    try
                    {
                        var run = JsN("JSON.stringify([performance.memory ? Math.round(performance.memory.usedJSHeapSize / 1048576) : -1, document.getElementsByTagName('*').length, document.querySelectorAll('iframe').length, document.querySelectorAll('.merged-list > *').length])");
                        page = await Task.WhenAny(run, Task.Delay(3000)) == run ? run.Result : "pas de réponse";
                    }
                    catch (Exception ex) { page = "erreur " + ex.Message; }
                    const double MB = 1048576.0;
                    mem.Add($"{(DateTime.Now - livesAt).TotalMinutes:0.0};{tag};{infos.Count};{ws / MB:0};{priv / MB:0};{string.Join(" ", kinds.Select(k => $"{k.Key}={k.Value.p / MB:0}({k.Value.n})"))};{self.PrivateMemorySize64 / MB:0};{page}");
                    Save();
                }
                catch (Exception ex) { mem.Add($"{(DateTime.Now - livesAt).TotalMinutes:0.0};{tag};erreur {ex.Message}"); }
            }
            string phase = "départ";
            async Task MemLoop()
            {
                while (!stopMem)
                {
                    await SampleMem(phase);
                    for (int i = 0; i < 60 && !stopMem; i++) await Task.Delay(1000);
                }
            }
            var memTask = MemLoop();

            // ---------------- sondes ----------------
            async Task<Dictionary<string, JsonNode>> Snap()
            {
                var list = await ProbePlayers(core, new HashSet<string>());
                var d = new Dictionary<string, JsonNode>();
                foreach (var p in list)
                {
                    var id = ((string)p["id"] ?? "?").Replace("twitch:", "");
                    if (p["spy"] is JsonArray sp && sp.Count > 0) foreach (var s in sp) spyAll.Add($"{DateTime.Now:HH:mm:ss} [{phase}] {id} : {s}");
                    d[id] = p;
                }
                return d;
            }
            // Regarde la lecture pendant « seconds » secondes, une sonde toutes les « every » s.
            // Un live est « arrêté » sur un intervalle si son temps a avancé de moins de 30 % du temps écoulé.
            async Task<(bool ok, string txt, Dictionary<string, double> maxStall)> Watch(string label, int seconds, int every = 5, bool quiet = false)
            {
                phase = label;
                var sw = Stopwatch.StartNew();
                var prev = await Snap();
                double prevAt = 0;
                var stall = new Dictionary<string, double>(); var cur = new Dictionary<string, double>(); var max = new Dictionary<string, double>();
                var adv = new Dictionary<string, double>(); var ads = new HashSet<string>(); var visSeen = new Dictionary<string, HashSet<string>>();
                var resets = new Dictionary<string, int>(); var soundMax = 0; var soundMin = 99; var unreach = new HashSet<string>();
                var pausedFlags = new Dictionary<string, int>();
                while (sw.Elapsed.TotalSeconds < seconds)
                {
                    await Task.Delay(every * 1000);
                    var now = await Snap();
                    double at = sw.Elapsed.TotalSeconds, dt = at - prevAt;
                    int sound = 0;
                    foreach (var (id, p) in now)
                    {
                        double ta = p["tAll"]?.GetValue<double>() ?? 0, tb = prev.TryGetValue(id, out var pp) ? pp["tAll"]?.GetValue<double>() ?? 0 : 0;
                        double d = ta - tb;
                        if (d < -1) resets[id] = resets.GetValueOrDefault(id) + 1;
                        adv[id] = adv.GetValueOrDefault(id) + Math.Max(0, d);
                        if (d < dt * 0.3) { stall[id] = stall.GetValueOrDefault(id) + dt; cur[id] = cur.GetValueOrDefault(id) + dt; }
                        else cur[id] = 0;
                        max[id] = Math.Max(max.GetValueOrDefault(id), cur.GetValueOrDefault(id));
                        if (p["ad"]?.GetValue<bool>() == true) ads.Add(id);
                        if (p["unreachable"]?.GetValue<bool>() == true) unreach.Add(id);
                        if (p["paused"]?.GetValue<bool>() == true) pausedFlags[id] = pausedFlags.GetValueOrDefault(id) + 1;
                        if (!visSeen.ContainsKey(id)) visSeen[id] = new HashSet<string>();
                        visSeen[id].Add((string)p["vis"] ?? "?");
                        if (p["muted"]?.GetValue<bool>() == false) sound++;
                        if (!quiet) detail.Add($"{DateTime.Now:HH:mm:ss} [{label}] {id} +{d:0.0}/{dt:0.0}s t={p["t"]?.GetValue<double>() ?? 0:0} {(p["paused"]?.GetValue<bool>() == true ? "PAUSE " : "")}{(p["ad"]?.GetValue<bool>() == true ? "PUB " : "")}{(p["muted"]?.GetValue<bool>() == false ? "son " : "")}vis={p["vis"]} {(p["unreachable"]?.GetValue<bool>() == true ? "INJOIGNABLE" : "")} « {Short((string)p["brief"] ?? "", 60)} »");
                    }
                    soundMax = Math.Max(soundMax, sound); soundMin = Math.Min(soundMin, sound);
                    prev = now; prevAt = at;
                }
                double total = sw.Elapsed.TotalSeconds;
                bool ok = max.Count > 0 && max.Values.All(v => v <= every + 0.5) && unreach.Count == 0;
                var txt = string.Join(" | ", max.Keys.OrderBy(k => k).Select(id =>
                    $"{id} {(max[id] <= every + 0.5 ? "▶" : "■")} {adv.GetValueOrDefault(id) / Math.Max(1, total) * 100:0}% arrêt max {max[id]:0}s{(resets.ContainsKey(id) ? $" remis à 0 ×{resets[id]}" : "")}{(ads.Contains(id) ? " pub" : "")}{(pausedFlags.ContainsKey(id) ? $" pause×{pausedFlags[id]}" : "")}{(visSeen.TryGetValue(id, out var vs) && vs.Any(v => v != "visible") ? " vis=" + string.Join("/", vs) : "")}{(unreach.Contains(id) ? " injoignable" : "")}"));
                txt += $" · son {soundMin}–{soundMax}";
                if (!quiet) detail.Add($"== {label} : {(ok ? "OK" : "ARRÊT")} · {txt}");
                Save();
                return (ok, txt, max);
            }
            // Après un retour : secondes jusqu'à ce que TOUS les lives avancent de nouveau (max « limit » s).
            async Task<(double sec, string who)> UntilAllPlay(int limit = 90)
            {
                var sw = Stopwatch.StartNew();
                var prev = await Snap();
                var since = new Dictionary<string, double>();
                while (sw.Elapsed.TotalSeconds < limit)
                {
                    await Task.Delay(2000);
                    var now = await Snap();
                    foreach (var (id, p) in now)
                    {
                        double d = (p["tAll"]?.GetValue<double>() ?? 0) - (prev.TryGetValue(id, out var pp) ? pp["tAll"]?.GetValue<double>() ?? 0 : 0);
                        if (d > 0.6 && !since.ContainsKey(id)) since[id] = sw.Elapsed.TotalSeconds;
                    }
                    prev = now;
                    if (now.Count > 0 && now.Keys.All(since.ContainsKey)) return (sw.Elapsed.TotalSeconds, string.Join(" ", since.Select(kv => $"{kv.Key}@{kv.Value:0}s")));
                }
                return (-1, string.Join(" ", prev.Keys.Select(k => since.ContainsKey(k) ? $"{k}@{since[k]:0}s" : $"{k} JAMAIS")));
            }
            string LogSummary(DateTime t0)
            {
                var lines = LogSince(t0);
                var bad = lines.Where(l => l.Contains(" relance ") || l.Contains("rebuild") || l.Contains("figé") || l.Contains(" abandon ") || l.Contains("erreur ui") || l.Contains("not met") || l.Contains("pause() demandé") || l.Contains("mouchard")).ToList();
                foreach (var l in bad) detail.Add("   journal : " + Short(l.TrimEnd(), 400));
                int relances = lines.Count(l => l.Contains(" relance ") || l.Contains("figé après") || l.Contains("nouvel essai"));
                int notMet = lines.Count(l => l.Contains("not met"));
                int pauses = lines.Count(l => l.Contains("pause() demandé"));
                return $"journal : {relances} relance(s), {notMet} « not met », {pauses} pause() demandée(s)";
            }
            async Task Scenario(string title, Func<Task> act, int during, Func<Task> undo, int after = 30, int every = 5, bool pauseExpected = false, Func<Task> mid = null)
            {
                var t0 = DateTime.Now;
                try
                {
                    var b = await Watch(title + " · avant", 10, 5);
                    await act();
                    var d = await Watch(title + " · pendant", during, every);
                    if (mid != null) await mid();
                    if (undo != null) await undo();
                    var back = await UntilAllPlay(60);
                    var a = await Watch(title + " · après", after, 5);
                    bool ok = a.ok && (pauseExpected || d.ok) && back.sec >= 0 && back.sec < 15;
                    Check(title, ok, $"avant {(b.ok ? "OK" : "arrêt")} · pendant [{d.txt}] · reprise de tous en {(back.sec < 0 ? "JAMAIS (60 s)" : back.sec.ToString("0") + " s")} ({back.who}) · après [{a.txt}] · {LogSummary(t0)}");
                }
                catch (Exception ex) { Check(title + " (interrompu)", false, ex.Message); }
            }

            // ---------------- départ ----------------
            await Shot("depart");
            Info("tuiles au départ", await Tiles());
            var start = await Watch("départ", 20, 5);
            Check("lecture au départ (4 lives, chat ouvert)", start.ok, start.txt);

            // 1. Changement d'onglet 60 s
            await Scenario("Onglet : autre onglet 60 s puis retour", async () => { await NewTab("https://example.com/"); await Task.Delay(1500); await Shot("autre_onglet"); },
                60, async () => { SelectTab(tabs.IndexOf(nlTab)); await Task.Delay(500); await Shot("retour_onglet"); });
            int exTab = tabs.FindIndex(x => x.View.CoreWebView2?.Source?.Contains("example.com") == true);

            // 2. Onglets en rafale (6 aller-retour en 6 s)
            await Scenario("Onglet : 6 aller-retour rapides", async () =>
            {
                for (int i = 0; i < 6; i++) { SelectTab(exTab); await Task.Delay(500); SelectTab(tabs.IndexOf(nlTab)); await Task.Delay(500); }
            }, 10, null);

            // 3. Fenêtre réduite 60 s (sans activation : SW_SHOWMINNOACTIVE / SW_SHOWNOACTIVATE)
            string visMin = "";
            await Scenario("Fenêtre réduite 60 s puis rouverte", async () =>
            {
                ShowWindow(Handle, 7);
                await Task.Delay(2000);
                visMin = $"WindowState={WindowState}, page vis={await JsN("document.visibilityState")}, __nlUnder={await JsN("String(window.__nlUnder)")}";
            }, 60, async () =>
            {
                ShowWindow(Handle, 4);
                await Task.Delay(800);
                Info("fenêtre réduite : état vu", visMin + $" ; après retour WindowState={WindowState}, vis={await JsN("document.visibilityState")}");
                await Shot("apres_reduction");
            }, pauseExpected: true);

            // 4. « Veille » : fenêtre cachée 5 min
            string visHide = "";
            await Scenario("Veille : fenêtre cachée 5 min puis réaffichée", async () =>
            {
                Hide();
                await Task.Delay(2000);
                visHide = $"Visible={Visible}, page vis={await JsN("document.visibilityState")}";
            }, 300, async () =>
            {
                Show();
                await Task.Delay(800);
                Info("veille : état vu", visHide + $" ; après retour vis={await JsN("document.visibilityState")}");
                await Shot("apres_veille");
            }, every: 15, pauseExpected: true);

            // 5. Mode cinéma + survol du haut
            await Scenario("Cinéma : entrer, survol du haut, sortir", async () =>
            {
                await PageKey("t");
                await Task.Delay(2500);
                await Shot("cinema");
            }, 20, async () =>
            {
                await PageKey("t");
                await Task.Delay(1500);
            }, mid: async () =>
            {
                var m = await Center(".tile.is-main");
                var before = await Tiles();
                await Mouse(m[0], 3); await Task.Delay(1500);
                var during = await Tiles();
                var bar = await JsN("(() => { const b = document.querySelector('.cine-bar'); if (!b) return 'absente'; const r = b.getBoundingClientRect(); return Math.round(r.height) + ' px, ' + getComputedStyle(b).display; })()");
                await Shot("cinema_survol_haut");
                var w = await Watch("cinéma · barre du haut ouverte", 15, 5);
                // 5 passages rapides en haut (comme une souris qui va vers les onglets)
                for (int i = 0; i < 5; i++) { await Mouse(m[0], m[1]); await Task.Delay(300); await Mouse(m[0], 3); await Task.Delay(250); }
                await Mouse(m[0], m[1]); await Task.Delay(3500);
                var after = await Tiles();
                Check("cinéma : survol du haut sans pause", w.ok, $"barre {bar} · tuiles avant {before} · barre ouverte {during} · après {after} · [{w.txt}]");
            });

            // 6. Plein écran : bouton puis Échap (dans la page)
            await Scenario("Plein écran : bouton puis Échap (page)", async () =>
            {
                var b0 = Bounds;
                bool clicked = await Button("Plein écran (F)");
                await Task.Delay(2500);
                Info("plein écran (bouton)", $"bouton trouvé {clicked}, LiteBrowser plein écran={fullscreen}, fenêtre {b0.Size} → {Bounds.Size}, classe page={await JsN("document.body.classList.contains('fullscreen')")}");
                await Shot("plein_ecran");
            }, 20, async () =>
            {
                await CdpKey("Escape", 27);
                await Task.Delay(2500);
                Info("Échap (clavier, page focalisée)", $"LiteBrowser plein écran={fullscreen}, fenêtre {Bounds.Size}, classe page={await JsN("document.body.classList.contains('fullscreen')")}");
                if (fullscreen) { SetFullscreen(false); await Task.Delay(1500); }
            });

            // 6b. Plein écran, focus dans un lecteur Twitch, puis Échap (vrai cas : on a cliqué sur le live)
            {
                var t0 = DateTime.Now;
                await Button("Plein écran (F)");
                await Task.Delay(2500);
                await JsN("(() => { const f = document.querySelector('.tile.is-main iframe'); if (f) f.focus(); return document.activeElement && document.activeElement.tagName; })()");
                var focused = await JsN("document.activeElement && document.activeElement.tagName");
                await CdpKey("Escape", 27);
                await Task.Delay(2500);
                bool stillFs = fullscreen;
                await CdpKey("F11", 122);
                await Task.Delay(1500);
                bool afterF11 = fullscreen;
                Check("plein écran : Échap avec le focus dans un lecteur Twitch", !stillFs, $"focus sur {focused}, après Échap plein écran={stillFs}, après F11 plein écran={afterF11} · {LogSummary(t0)}");
                if (fullscreen) { SetFullscreen(false); await Task.Delay(1500); }
                await Mouse(5, 300); await Task.Delay(500);
                var w = await Watch("après plein écran (focus lecteur)", 15, 5);
                Check("lecture après plein écran (focus lecteur)", w.ok, w.txt);
            }

            // 7. Live agrandi puis « Revenir à la scène »
            await Scenario("Live agrandi 20 s puis « Revenir à la scène »", async () =>
            {
                await JsN("document.querySelector('.tile:not(.is-main) .tile-more').click()"); await Task.Delay(400);
                await JsN("document.querySelector('.top-ctx .ctx-act[title^=\"Agrandir\"]').click()");
                await Task.Delay(2500);
                await Shot("live_agrandi");
                Info("agrandi : tuiles", await Tiles() + " · état " + await JsN("document.querySelector('.status') ? document.querySelector('.status').textContent.trim().slice(0, 90) : ''"));
            }, 20, async () =>
            {
                bool b = await Button("Revenir à la scène");
                await Task.Delay(500);
                Info("« Revenir à la scène »", $"bouton trouvé {b}, zoom={await JsN("document.querySelectorAll('.tile.is-hidden').length")} tuile(s) encore cachée(s)");
                await Shot("revenu_scene");
            }, pauseExpected: true);

            // 8. Chat : fermer / ouvrir, puis les 4 chats en onglets, colonnes, fusionné, puis élargir
            await Scenario("Chat : fermer 15 s puis rouvrir", async () => { await Button("Chat (C)"); await Task.Delay(2000); Info("chat fermé : tuiles", await Tiles()); }, 15,
                async () => { await PageKey("c"); await Task.Delay(2000); Info("chat rouvert : tuiles", await Tiles()); await Shot("chat_rouvert"); });
            var chips = await JsN("(() => { const c = [...document.querySelectorAll('.chat-picker .chip')]; c.filter(x => !x.classList.contains('on') && !x.classList.contains('current')).forEach(x => x.click()); return c.length; })()");
            await Task.Delay(1500);
            Info("chat : puces cliquées pour afficher tous les chats", chips + " puce(s), " + await JsN("JSON.stringify([...document.querySelectorAll('.chat-picker .chip')].map(c => c.textContent + ' ' + c.className))"));
            foreach (var mode in new[] { "Onglets", "Côte à côte", "Fusionné" })
            {
                await Scenario("Chat : mode " + mode, async () =>
                {
                    await JsN($"[...document.querySelectorAll('.chat-modes button')].find(b => b.textContent.trim() === {Q(mode)}).click()");
                    await Task.Delay(3000);
                    Info("chat " + mode, $"largeur {await JsN("Math.round(document.querySelector('.chat').getBoundingClientRect().width)")} px, iframes chat visibles {await JsN("[...document.querySelectorAll('.chat iframe')].filter(f => f.offsetParent).length")}, lignes fusionnées {await JsN("document.querySelectorAll('.merged-list > *').length")} · tuiles {await Tiles()}");
                    await Shot("chat_" + mode);
                }, 20, null, after: 15);
            }
            await Scenario("Chat : élargir de 300 px (glisser la poignée)", async () =>
            {
                var h = await Center(".chat-resize");
                if (h == null) { Info("poignée du chat absente"); return; }
                await Mouse(h[0], h[1]); await Mouse(h[0], h[1], "mousePressed");
                for (int i = 1; i <= 10; i++) { await Mouse(h[0] - 30 * i, h[1], held: true); await Task.Delay(60); } // bouton tenu pendant le glisser
                await Mouse(h[0] - 300, h[1], "mouseReleased");
                await Task.Delay(2500);
                Info("chat élargi", $"largeur {await JsN("Math.round(document.querySelector('.chat').getBoundingClientRect().width)")} px · tuiles {await Tiles()}");
                await Shot("chat_elargi");
            }, 20, null, after: 15);
            await JsN("[...document.querySelectorAll('.chat-modes button')].find(b => b.textContent.trim() === 'Onglets').click()");

            // 9. Menu ⋯ ouvert 20 s au-dessus de la scène
            await Scenario("Menu ⋯ ouvert 20 s", async () =>
            {
                var m = await Center(".tile.is-main");
                await Mouse(m[0], m[1]); await Task.Delay(500);
                var dots = await Center(".tile.is-main .tbtn[title='Plus']");
                if (dots != null) { await Mouse(dots[0], dots[1]); await Mouse(dots[0], dots[1], "mousePressed"); await Mouse(dots[0], dots[1], "mouseReleased"); }
                await Task.Delay(800);
                Info("menu ⋯", $"bouton {(dots != null ? "trouvé" : "ABSENT")}, barre de la tuile ouverte {await JsN("!!document.querySelector('.top-ctx')")}, menu flottant {await JsN("!!document.querySelector('.menu:not([hidden])')")}");
                await Shot("menu_ouvert");
            }, 20, async () => { await CdpKey("Escape", 27); await Mouse(5, 300); await Mouse(5, 300, "mousePressed"); await Mouse(5, 300, "mouseReleased"); await Task.Delay(800); Info("barre de la tuile fermée", await JsN("!document.querySelector('.top-ctx')") ); });

            // 10. Dialogue (« Renommer le plateau ») ouvert 20 s
            await Scenario("Dialogue ouvert 20 s (Renommer le plateau)", async () =>
            {
                await JsN("[...document.querySelectorAll('.nav-btn')].find(b => b.title === 'Plateaux').click()");
                await Task.Delay(1500);
                await Button("Enregistrer comme plateau"); await Task.Delay(500);
                await JsN("(() => { const i = document.activeElement && document.activeElement.tagName === 'INPUT' ? document.activeElement : [...document.querySelectorAll('.panel-view input.inline-input')].find(x => x.offsetParent); if (i) { i.value = 'Test fenêtre'; i.dispatchEvent(new Event('input', { bubbles: true })); i.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true })); } })()");
                await Task.Delay(1500);
                var ok = await JsN("(() => { const b = [...document.querySelectorAll('button[title=\"Renommer\"]')].find(x => x.offsetParent); if (!b) return false; b.click(); return true; })()");
                await Task.Delay(1000);
                Info("dialogue", $"Renommer trouvé {ok}, dialogue ouvert {await JsN("!!document.querySelector('.modal-back')")}, champ sur place {await JsN("!![...document.querySelectorAll('.panel-view input')].find(x => x.offsetParent && document.activeElement === x)")} · tuiles {await Tiles()}");
                await Shot("dialogue");
            }, 20, async () =>
            {
                await JsN("(() => { const i = document.activeElement; if (i && i.tagName === 'INPUT') i.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true })); })()");
                await Task.Delay(500);
                await JsN("[...document.querySelectorAll('.nav-btn')].find(b => b.title === 'Lives').click()");
                await Task.Delay(1500);
                Info("dialogue fermé + panneau Lives", $"modal {await JsN("!!document.querySelector('.modal-back')")} · tuiles {await Tiles()}");
            });

            // 11. Endurance : rien ne bouge, jusqu'à 24 min de lecture au total
            var left = 24 * 60 - (DateTime.Now - livesAt).TotalSeconds;
            var tE = DateTime.Now;
            if (left > 60)
            {
                var e = await Watch("endurance", (int)left, 10, quiet: false);
                Check($"endurance {left / 60:0} min sans rien toucher", e.ok, e.txt + " · " + LogSummary(tE));
            }
            await Shot("fin");
            await SampleMem("fin");
            var all = LogSince(started);
            Info("journal complet du test", LogSummary(started) + $" · {all.Count} ligne(s)");
            Info("mouchard (pause()/console des lecteurs, capté par la sonde)", $"{spyAll.Count} entrée(s)");
        }
        catch (Exception ex) { Check("test interrompu", false, ex.ToString()); }
        stopMem = true;
        Save();
    }
    /// Mémoire seule : 4 lives (fenêtre 1920x1080 hors écran), 22 min sans rien toucher, relevé chaque minute.
    async Task NlTest_Memoire(string name)
    {
        var r = new List<string>();
        var mem = new List<string> { "minute;processus;ws_total_Mo;prive_total_Mo;par_type(prive Mo);litebrowser_prive_Mo;page[tasJS Mo,noeuds,iframes];lecture(id:+s sur la minute)" };
        void Save() { try { File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r); File.WriteAllLines(Path.Combine(ShotsDir, name + "_memoire.csv"), mem); } catch { } }
        try
        {
            Size = new Size(1920, 1080);
            for (int i = 0; i < 40 && !liveStatus.Values.Any(v => v.Live == true); i++) await Task.Delay(1000);
            var pool = new[] { "otplol_", "kamet0", "ibai", "gotaga", "squeezie", "zerator", "locklear", "mystk", "doigby", "domingo", "jltomy", "aminematue", "inoxtag", "rivenzi", "anyme023", "maghla", "sardoche", "kotei", "fanta", "bichouu", "lck", "lec", "riotgames", "eslcs", "valorant", "auronplay", "elxokas", "rubius", "illojuan", "thegrefg", "kaicenat", "xqc", "caseoh_", "jynxzi", "tarik", "shroud", "summit1g", "zackrawrr", "hasanabi", "loltyler1" }
                .Select(k => new Channel { Platform = "twitch", Key = k, Label = k }).ToList();
            var ids = (await LiveStatus.FetchAsync(pool)).Where(kv => kv.Value.Live == true).Select(kv => kv.Key).Take(4).ToList();
            r.Add("lives : " + string.Join(", ", ids)); Save();
            OpenMulti(ids, chat: true);
            var t0 = DateTime.Now;
            await Task.Delay(30_000);
            var core = Core;
            r.Add("tuiles : " + await core.ExecuteScriptAsync("JSON.stringify([...document.querySelectorAll('.tile')].map(t => { const b = t.getBoundingClientRect(); return (t.classList.contains('is-hidden') ? 'caché ' : '') + Math.round(b.width) + 'x' + Math.round(b.height); }))"));
            await ShotAsync(name + "_depart");
            var prevT = new Dictionary<string, double>();
            for (int minute = 0; minute <= 22; minute++)
            {
                var infos = core.Environment.GetProcessInfos();
                long ws = 0, priv = 0; var kinds = new SortedDictionary<string, (long p, int n)>();
                foreach (var pi in infos) { try { using var p = Process.GetProcessById(pi.ProcessId); p.Refresh(); ws += p.WorkingSet64; priv += p.PrivateMemorySize64; var k = pi.Kind.ToString(); kinds[k] = kinds.TryGetValue(k, out var v) ? (v.p + p.PrivateMemorySize64, v.n + 1) : (p.PrivateMemorySize64, 1); } catch { } }
                var self = Process.GetCurrentProcess(); self.Refresh();
                string page = "?"; try { page = await core.ExecuteScriptAsync("JSON.stringify([performance.memory ? Math.round(performance.memory.usedJSHeapSize / 1048576) : -1, document.getElementsByTagName('*').length, document.querySelectorAll('iframe').length])"); } catch { }
                var pr = await ProbePlayers(core, new HashSet<string>());
                var play = string.Join(" ", pr.Select(p => { var id = ((string)p["id"] ?? "?").Replace("twitch:", ""); double t = p["tAll"]?.GetValue<double>() ?? 0; var d = t - prevT.GetValueOrDefault(id); prevT[id] = t; return $"{id}:+{d:0}{(p["paused"]?.GetValue<bool>() == true ? "P" : "")}{(p["ad"]?.GetValue<bool>() == true ? "pub" : "")}"; }));
                const double MB = 1048576.0;
                mem.Add($"{(DateTime.Now - t0).TotalMinutes:0.0};{infos.Count};{ws / MB:0};{priv / MB:0};{string.Join(" ", kinds.Select(k => $"{k.Key}={k.Value.p / MB:0}({k.Value.n})"))};{self.PrivateMemorySize64 / MB:0};{page};{play}");
                Save();
                if (minute == 11) await ShotAsync(name + "_milieu");
                if (minute < 22) await Task.Delay(60_000);
            }
            await ShotAsync(name + "_fin");
            var f = Path.Combine(dataDir, "nurlive.log");
            if (File.Exists(f)) { using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); using var sr = new StreamReader(fs); var all = sr.ReadToEnd().Split((char)10); r.Add($"journal : {all.Count(l => l.Contains(" relance ") || l.Contains("figé après") || l.Contains("nouvel essai"))} relance(s), {all.Count(l => l.Contains("not met"))} not met"); }
        }
        catch (Exception ex) { r.Add("interrompu " + ex); }
        Save();
    }
    /// Échap / F11 envoyés comme de vraies touches (PcPageKey : messages clavier à la fenêtre du moteur), focus dans la page puis dans un lecteur Twitch.
    async Task NlTest_Echap(string name)
    {
        var r = new List<string>();
        void C(string what, bool ok, string d = "") { r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : "")); try { File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r); } catch { } }
        try
        {
            for (int i = 0; i < 40 && !liveStatus.Values.Any(v => v.Live == true); i++) await Task.Delay(1000);
            var pool = new[] { "otplol_", "mystk", "eslcs", "kamet0", "gotaga", "zerator" }.Select(k => new Channel { Platform = "twitch", Key = k, Label = k }).ToList();
            var ids = (await LiveStatus.FetchAsync(pool)).Where(kv => kv.Value.Live == true).Select(kv => kv.Key).Take(2).ToList();
            OpenMulti(ids, chat: true);
            await Task.Delay(30_000);
            var core = Core; var view = Cur.View;
            async Task<string> Js(string c) => await core.ExecuteScriptAsync(c);
            async Task Fs() { await Js("[...document.querySelectorAll('button')].find(x => x.offsetParent !== null && (x.title || '').startsWith('Plein écran (F)')).click()"); await Task.Delay(2500); }
            // 1. focus dans la page Nur Live
            view.Focus();
            await Fs();
            await Js("document.activeElement && document.activeElement.blur(); document.body.focus()");
            bool on1 = fullscreen;
            int seen = await PcPageKey(view, Keys.Escape); await Task.Delay(2500);
            C("Échap (vraie touche), focus dans la page Nur Live", on1 && !fullscreen, $"avant {on1}, après {fullscreen}, touche vue par la vue {seen}, actif={await Js("document.activeElement && document.activeElement.tagName")}");
            if (fullscreen) { SetFullscreen(false); await Task.Delay(1500); }
            // 2. focus dans le lecteur Twitch principal
            await Fs();
            await Js("(() => { const f = document.querySelector('.tile.is-main iframe'); if (f) f.focus(); })()");
            await Task.Delay(500);
            var act = await Js("document.activeElement && document.activeElement.tagName");
            bool on2 = fullscreen;
            seen = await PcPageKey(view, Keys.Escape); await Task.Delay(2500);
            C("Échap (vraie touche), focus dans un lecteur Twitch", on2 && !fullscreen, $"avant {on2}, après {fullscreen}, touche vue par la vue {seen}, actif={act}");
            await ShotAsync(name + "_apres_echap_lecteur");
            // 3. F11 avec le focus dans le lecteur
            if (fullscreen)
            {
                seen = await PcPageKey(view, Keys.F11); await Task.Delay(2500);
                C("F11 (vraie touche), focus dans un lecteur Twitch, sort du plein écran", !fullscreen, $"après {fullscreen}, touche vue {seen}");
                if (fullscreen) { SetFullscreen(false); await Task.Delay(1500); }
            }
            // 4. touche F (Nur Live) avec le focus dans le lecteur : entre-t-on en plein écran ?
            await Js("(() => { const f = document.querySelector('.tile.is-main iframe'); if (f) f.focus(); })()");
            seen = await PcPageKey(view, Keys.F); await Task.Delay(2500);
            C("info : touche F avec le focus dans un lecteur (raccourci Nur Live)", true, $"plein écran={fullscreen} (faux = le raccourci n'arrive pas à Nur Live)");
            if (fullscreen) { SetFullscreen(false); await Task.Delay(1500); }
            // 5. touche T (cinéma) et C (chat) avec le focus dans le lecteur
            var cine0 = await Js("document.body.classList.contains('cinema')");
            seen = await PcPageKey(view, Keys.T); await Task.Delay(1500);
            C("info : touche T avec le focus dans un lecteur", true, $"cinéma {cine0} → {await Js("document.body.classList.contains('cinema')")}");
        }
        catch (Exception ex) { C("interrompu", false, ex.ToString()); }
    }
}
