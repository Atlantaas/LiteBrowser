// Tests de lecture réels de Nur Live dans LiteBrowser : nombre de tuiles, dispositions, pubs, son, qualité éco.
// Lancement : LITEBROWSER_SHOTS_PAGES="nom=nltest:Lecture" + LITEBROWSER_HORS_ECRAN=1 + LITEBROWSER_DATA neuf.
// Réglages par variables : LECTURE_N (tuiles, 4), LECTURE_OBS (secondes d'observation, 210), LECTURE_SKIP (chaînes en live à sauter),
// LECTURE_LAYOUTS=1 (toutes les dispositions), LECTURE_ECO=1 (éco coupé puis remis), LECTURE_MIX=1 (mixage), LECTURE_CHAT=0 (sans chat).
// Sonde non destructive : ne clique rien, ne relance rien, ne vide pas le mouchard (Nur Live garde sa propre surveillance).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using LiteCore;

class LectTrack
{
    public double LastTAll = -1;
    public double? FirstAny, FirstLive; // secondes depuis l'ouverture
    public double? AdStart; public string AdCd = ""; public string AdPhase = ""; public int AdFrozen;
    public readonly List<string> Ads = new();
    public double? StallStart; public string StallInfo = ""; public string StallPhase = "";
    public readonly List<string> Stalls = new();
    public int Samples, Playing;
}

partial class BrowserForm
{
    static readonly string LectProbe = """
        (() => { try {
          const vids = [...document.querySelectorAll('video')];
          const v = vids.slice().sort((a, b) => (b.videoWidth * b.videoHeight) - (a.videoWidth * a.videoHeight))[0];
          const adEl = document.querySelector('[data-a-target="video-ad-label"],[data-a-target="video-ad-countdown"],.video-ad-label');
          const cd = document.querySelector('[data-a-target="video-ad-countdown"]');
          const txt = (document.body && document.body.innerText || '').slice(0, 4000);
          const ad = !!adEl || /Commercial break|after this ad|après cette publicit/i.test(txt);
          const gate = !!document.querySelector('[data-a-target="content-classification-gate-overlay-start-watching-button"],[data-a-target="player-overlay-mature-accept"],[data-a-target="player-overlay-content-gate-button"]');
          const err = /(?:Erreur|Error)\s*#?\s*\(?(\d{4})/i.exec(txt);
          return { vis: document.visibilityState, ad, cd: cd ? cd.innerText.replace(/\s+/g, ' ').slice(0, 40) : '', gate, err: err ? Number(err[1]) : 0,
            v: vids.map((x) => ({ w: x.videoWidth, h: x.videoHeight, t: Math.round((x.currentTime || 0) * 10) / 10, p: x.paused, m: x.muted, vol: Math.round(x.volume * 100) / 100, r: x.readyState, big: x === v })),
            brief: txt.replace(/\s+/g, ' ').slice(0, 80) };
        } catch (e) { return { fail: String(e) }; } })()
        """;

    async Task NlTest_Lecture(string name)
    {
        var r = new List<string>();
        var tl = new List<string>();
        int Env(string k, int d) => int.TryParse(Environment.GetEnvironmentVariable(k), out var v) ? v : d;
        bool Flag(string k) => Environment.GetEnvironmentVariable(k) == "1";
        void Check(string what, bool ok, string detail = "") => r.Add((ok ? "OK    " : "ÉCHEC ") + what + (detail.Length > 0 ? " · " + detail : ""));
        void Info(string what) => r.Add("INFO  " + what);
        void Save()
        {
            try { File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r); File.WriteAllLines(Path.Combine(ShotsDir, name + "_timeline.txt"), tl); } catch { }
        }
        int n = Env("LECTURE_N", 4), obs = Env("LECTURE_OBS", 210), skip = Env("LECTURE_SKIP", 0);
        var started = DateTime.Now;
        int shots = 0;
        async Task Shot(string label) { if (shots < 40) await ShotAsync($"{name}_{++shots:00}_{label}"); }
        try
        {
            Size = new Size(1920, 1080);
            for (int i = 0; i < 40 && !liveStatus.Values.Any(v => v.Live == true); i++) await Task.Delay(1000);
            var pool = new[] { "otplol_", "kamet0", "ibai", "gotaga", "squeezie", "zerator", "locklear", "mystk", "doigby", "domingo",
                               "sardoche", "maghla", "jltomy", "anyme023", "ponce", "antoinedaniel", "inoxtag", "rebeudeter", "aminematue", "chowh1",
                               "zackrawrr", "kaicenat", "caedrel", "jynxzi", "auronplay", "elmariana", "tarik", "shroud", "summit1g", "xqc" }
                .Select(k => new Channel { Platform = "twitch", Key = k, Label = k }).ToList();
            // LECTURE_IDS : chaînes choisies d'avance (relevé des lives FR du moment), vérifiées quand même
            var forced = (Environment.GetEnvironmentVariable("LECTURE_IDS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (forced.Length > 0) pool = forced.Select(k => new Channel { Platform = "twitch", Key = k.ToLowerInvariant(), Label = k }).ToList();
            var st = await LiveStatus.FetchAsync(pool);
            var live = pool.Select(c => c.Id).Where(id => st.TryGetValue(id, out var x) && x.Live == true).ToList();
            Info("en live : " + string.Join(", ", live.Select(id => $"{id.Replace("twitch:", "")}({st[id].Viewers})")));
            var ids = live.Skip(skip).Take(n).ToList();
            Check($"{n} lives Twitch en cours", ids.Count == n, string.Join(", ", ids));
            if (ids.Count == 0) { Save(); return; }
            n = ids.Count;

            var t0 = DateTime.Now;
            double E() => (DateTime.Now - t0).TotalSeconds;
            OpenMulti(ids, chat: Environment.GetEnvironmentVariable("LECTURE_CHAT") != "0");
            CoreWebView2 nl = null;
            for (int i = 0; i < 40 && nl == null; i++)
            {
                await Task.Delay(500);
                nl = tabs.FirstOrDefault(x => IsNurLivePage(x.View.CoreWebView2?.Source))?.View.CoreWebView2;
            }
            if (nl == null) { Check("onglet Nur Live ouvert", false); Save(); return; }
            var nlTab = tabs.First(x => x.View.CoreWebView2 == nl);

            var track = ids.ToDictionary(id => id, _ => new LectTrack());
            if (Environment.GetEnvironmentVariable("LECTURE_CHAT") == "0")
            {
                // OpenMulti(chat: false) ne ferme pas un chat déjà ouvert : on le ferme par son bouton, comme Ryan
                await Task.Delay(1500);
                var open = await nl.ExecuteScriptAsync("(() => { const b = [...document.querySelectorAll('button')].find(x => (x.title || '').startsWith('Chat (C)')); return b ? b.classList.contains('lit') : null; })()");
                if (open == "true") await nl.ExecuteScriptAsync("[...document.querySelectorAll('button')].find(x => (x.title || '').startsWith('Chat (C)')).click()");
                r.Add("INFO  chat ouvert après OpenMulti(chat: false) : " + open + (open == "true" ? " → fermé par le bouton Chat (C)" : ""));
            }
            string phase = "ouverture";
            string expectSound = "focus";
            var soundBad = new List<string>();
            var hiddenSeen = new List<string>();
            int sampleNo = 0;

            async Task<string> Js(string code) { try { return await nl.ExecuteScriptAsync(code); } catch (Exception ex) { return "null /* " + ex.Message + " */"; } }
            async Task<bool> Button(string title) =>
                await Js($"(() => {{ const b = [...document.querySelectorAll('button')].find(x => (x.title || '').startsWith({JsonSerializer.Serialize(title)}) || x.textContent.trim() === {JsonSerializer.Serialize(title)}); if (!b) return false; b.click(); return true; }})()") == "true";
            async Task<string> State() => await Js("(() => { const lay = document.querySelector('.seg.layouts button.on'); const snd = [...document.querySelectorAll('.top-mid .seg button.on')].map(b => b.textContent).join(''); const eco = [...document.querySelectorAll('button.icon-btn.top')].find(b => (b.title || '').startsWith('Mode éco')); return JSON.stringify({ layout: lay ? lay.title.split(' — ')[0] : '?', sound: snd, eco: eco ? eco.classList.contains('lit') : null, toast: [...document.querySelectorAll('.toast')].map(t => t.innerText).join(' / ').slice(0, 200) }); })()");

            async Task<Dictionary<string, JsonObject>> Probe()
            {
                var res = new Dictionary<string, JsonObject>();
                foreach (var kv in nlTab.PlayerFrames.ToList())
                {
                    var kind = NurLive.PlayerKind(kv.Value);
                    var id = NurLive.ChannelOf(kind, kv.Value);
                    if (res.ContainsKey(id)) continue;
                    try
                    {
                        var run = kv.Key.ExecuteScriptAsync(LectProbe);
                        if (await Task.WhenAny(run, Task.Delay(2000)) == run) res[id] = JsonNode.Parse(await run) as JsonObject;
                        else res[id] = new JsonObject { ["unreachable"] = true };
                    }
                    catch (Exception ex) { res[id] = new JsonObject { ["fail"] = ex.Message }; }
                }
                return res;
            }

            // Une sonde : DOM des tuiles + chaque lecteur. Met à jour les compteurs et écrit une ligne de chronologie.
            async Task Sample()
            {
                sampleNo++;
                var e = E();
                var domJ = await Js("JSON.stringify([...document.querySelectorAll('.tile')].map(t => { const b = t.getBoundingClientRect(); const m = t.querySelector('.tile-media').getBoundingClientRect(); const c = t.querySelector('.tile-cover.show'); return { id: t.dataset.id, main: t.classList.contains('is-main'), hid: t.classList.contains('is-hidden'), w: Math.round(b.width), h: Math.round(b.height), vw: Math.round(m.width), vh: Math.round(m.height), cover: c ? c.innerText.split('\\n')[0] : '' }; }))");
                JsonArray dom = null;
                try { dom = JsonNode.Parse(JsonSerializer.Deserialize<string>(domJ)) as JsonArray; } catch { }
                var probes = await Probe();
                var parts = new List<string>();
                int audible = 0; string audibleIds = "";
                foreach (var id in ids)
                {
                    var tr = track[id];
                    var d = dom?.OfType<JsonObject>().FirstOrDefault(x => (string)x["id"] == id);
                    probes.TryGetValue(id, out var p);
                    string tile = d == null ? "pas de tuile" : $"{d["vw"]}x{d["vh"]}{((bool?)d["main"] == true ? "*" : "")}{((bool?)d["hid"] == true ? " CACHÉE" : "")}{((string)d["cover"] is string cv && cv.Length > 0 ? " [" + cv + "]" : "")}";
                    if ((bool?)d?["hid"] == true && hiddenSeen.Count < 30) hiddenSeen.Add($"{e:0}s {id} ({phase})");
                    if (p == null || p["v"] is not JsonArray vs) { parts.Add($"{id.Replace("twitch:", "")} {tile} sonde:{(p == null ? "aucun cadre" : p.ToJsonString())}"); continue; }
                    tr.Samples++;
                    bool ad = (bool?)p["ad"] == true;
                    double tAll = vs.Sum(x => (double?)x["t"] ?? 0);
                    bool adv = tr.LastTAll >= 0 && tAll - tr.LastTAll > 0.5;
                    var big = vs.OfType<JsonObject>().FirstOrDefault(x => (bool?)x["big"] == true);
                    bool hear = vs.OfType<JsonObject>().Any(x => (bool?)x["p"] == false && (bool?)x["m"] == false && ((double?)x["vol"] ?? 0) > 0);
                    if (hear) { audible++; audibleIds += id.Replace("twitch:", "") + " "; }
                    if (adv) tr.Playing++;
                    if (adv && tr.FirstAny == null) tr.FirstAny = e;
                    if (adv && !ad && tr.FirstLive == null) tr.FirstLive = e;
                    // pubs
                    if (ad && tr.AdStart == null) { tr.AdStart = e; tr.AdCd = (string)p["cd"] ?? ""; tr.AdPhase = phase; tr.AdFrozen = 0; _ = Shot("pub_debut_" + id.Replace("twitch:", "")); }
                    if (ad && !adv && tr.LastTAll >= 0) tr.AdFrozen++;
                    if (!ad && tr.AdStart != null)
                    {
                        tr.Ads.Add($"pub de {tr.AdStart:0}s à {e:0}s (~{e - tr.AdStart:0} s, compte à rebours « {tr.AdCd} », phase {tr.AdPhase}, {tr.AdFrozen} sonde(s) sans avancer) → {(adv ? "le live repart" : "live PAS reparti à la sonde suivante")}");
                        tr.AdStart = null;
                    }
                    // pauses involontaires : après le premier vrai démarrage, hors pub, temps qui n'avance pas
                    if (tr.FirstLive != null && !ad && tr.LastTAll >= 0)
                    {
                        if (!adv && tr.StallStart == null)
                        {
                            tr.StallStart = e; tr.StallPhase = phase;
                            tr.StallInfo = $"paused={big?["p"]} t={big?["t"]} {big?["w"]}x{big?["h"]} readyState={big?["r"]} vis={p["vis"]} tuile {tile} texte « {p["brief"]} »";
                            _ = Shot("arret_" + id.Replace("twitch:", ""));
                        }
                        else if (adv && tr.StallStart != null)
                        {
                            tr.Stalls.Add($"arrêt de {tr.StallStart:0}s à {e:0}s (~{e - tr.StallStart:0} s, phase {tr.StallPhase}) : {tr.StallInfo}");
                            tr.StallStart = null;
                        }
                    }
                    tr.LastTAll = tAll;
                    var q = big == null ? "-" : $"{big["h"]}p";
                    parts.Add($"{id.Replace("twitch:", "")} {(adv ? "▶" : "■")}{(ad ? " PUB«" + p["cd"] + "»" : "")} t={big?["t"]} {q} {(hear ? "SON" : "muet")} vids={vs.Count}{((bool?)p["gate"] == true ? " GATE" : "")}{((int?)p["err"] is int er && er > 0 ? " err" + er : "")} tuile {tile}");
                }
                // son : exactement 1 en « Son principal » (le live principal), tous en « Mixage »
                int want = expectSound == "mix" ? ids.Count(id => !(dom?.OfType<JsonObject>().FirstOrDefault(x => (string)x["id"] == id)?["hid"]?.GetValue<bool>() ?? false)) : 1;
                if (expectSound != "?" && audible != want && sampleNo > 3 && soundBad.Count < 40) soundBad.Add($"{e:0}s ({phase}) : {audible} live(s) audible(s) [{audibleIds.Trim()}], attendu {want}");
                tl.Add($"{e,5:0}s [{phase}] son={audible} | " + string.Join(" | ", parts));
            }

            async Task Observe(string ph, int seconds, int every = 5)
            {
                phase = ph;
                var end = E() + seconds;
                while (E() < end)
                {
                    var tick = Task.Delay(every * 1000);
                    await Sample();
                    // LECTURE_EARLY : pendant les pubs d'ouverture, éco basculé (sondes 2 et 4) ou disposition changée (sondes 2 et 3)
                    if (ph == "ouverture" && Environment.GetEnvironmentVariable("LECTURE_EARLY") is string early && early.Length > 0)
                    {
                        if (early.Contains("eco") && (sampleNo == 2 || sampleNo == 4)) { await Button("Mode éco"); Info($"{E():0}s éco basculé pendant l'ouverture : " + JsonSerializer.Deserialize<string>(await State())); await Shot("eco_pendant_pub_" + sampleNo); }
                        if (early.Contains("lay") && sampleNo == 2) { await Button("2 × 2"); Info($"{E():0}s disposition 2 × 2 pendant l'ouverture"); await Shot("dispo_pendant_pub"); }
                        if (early.Contains("lay") && sampleNo == 3) { await Button("Grand + bande"); Info($"{E():0}s disposition Grand + bande pendant l'ouverture"); }
                    }
                    await tick;
                }
                Save();
            }

            // Pendant l'ouverture, le son n'est vérifié qu'après le démarrage
            await Observe("ouverture", 40);
            await Shot("apres_40s");
            Info("état : " + JsonSerializer.Deserialize<string>(await State()));
            await Observe("observation", Math.Max(0, obs - 40), 10);
            await Shot("fin_observation");

            if (Flag("LECTURE_MIX"))
            {
                Check("bouton Mixage", await Button("Mixage"));
                expectSound = "mix";
                await Task.Delay(1500);
                await Observe("mixage", 30);
                await Shot("mixage");
                await Button("Son principal");
                expectSound = "focus";
                await Task.Delay(1500);
                await Observe("retour son principal", 25);
            }
            if (Flag("LECTURE_LAYOUTS"))
            {
                foreach (var l in new[] { "Grand + bande", "Grand + colonne", "2 × 2", "3 × 3", "Grille auto" })
                {
                    var okB = await Button(l);
                    await Task.Delay(3000);
                    await Shot("disposition_" + l.Replace(" ", "").Replace("×", "x").Replace("+", "_"));
                    Info($"disposition {l} (bouton {(okB ? "trouvé" : "ABSENT")}) : " + JsonSerializer.Deserialize<string>(await State()));
                    await Observe("disposition " + l, 35);
                }
            }
            if (Flag("LECTURE_ECO"))
            {
                Info("éco avant : " + JsonSerializer.Deserialize<string>(await State()));
                await Button("Mode éco");
                await Task.Delay(1000);
                Info("éco après 1er clic : " + JsonSerializer.Deserialize<string>(await State()));
                await Observe("éco basculé (1)", 45);
                await Shot("eco_1");
                await Button("Mode éco");
                await Task.Delay(1000);
                Info("éco après 2e clic : " + JsonSerializer.Deserialize<string>(await State()));
                await Observe("éco basculé (2)", 45);
                await Shot("eco_2");
            }

            // Bilan par live
            foreach (var id in ids)
            {
                var tr = track[id];
                double end = E();
                if (tr.AdStart != null) tr.Ads.Add($"pub commencée à {tr.AdStart:0}s, ENCORE en cours à la fin ({end - tr.AdStart:0} s, « {tr.AdCd} », {tr.AdFrozen} sonde(s) sans avancer)");
                if (tr.StallStart != null) tr.Stalls.Add($"arrêt commencé à {tr.StallStart:0}s, PAS reparti à la fin ({end - tr.StallStart:0} s, phase {tr.StallPhase}) : {tr.StallInfo}");
                Check($"{id} démarre", tr.FirstAny != null, $"1re image (temps qui avance) à {tr.FirstAny:0} s, live (hors pub) à {tr.FirstLive:0} s ; avance sur {tr.Playing}/{tr.Samples} sondes");
                Info($"{id} pubs : {(tr.Ads.Count == 0 ? "aucune" : string.Join(" ‖ ", tr.Ads))}");
                Check($"{id} sans arrêt involontaire", tr.Stalls.Count == 0, string.Join(" ‖ ", tr.Stalls));
            }
            Check("son conforme (1 en Son principal, tous en Mixage)", soundBad.Count == 0, string.Join(" ‖ ", soundBad.Take(15)));
            if (hiddenSeen.Count > 0) Info("tuiles cachées : " + string.Join(", ", hiddenSeen.Take(15)));

            var log = Path.Combine(dataDir, "nurlive.log");
            var lines = File.Exists(log) ? File.ReadAllLines(log).Where(l => string.CompareOrdinal(l, started.ToString("yyyy-MM-dd HH:mm:ss")) >= 0).ToList() : new List<string>();
            foreach (var l in lines.Where(l => l.Contains(" lecture ") && l.Contains(" en "))) Info("journal " + l);
            var bad = lines.Where(l => l.Contains(" relance") || l.Contains(" abandon ") || l.Contains("erreur") || l.Contains("not met") || l.Contains("son coupé")).ToList();
            Check("journal : aucune relance, abandon, son coupé ni « not met »", bad.Count == 0, bad.Count + " ligne(s)");
            foreach (var l in bad.Take(40)) r.Add("      " + (l.Length > 400 ? l[..400] : l));
            foreach (var l in lines.Where(l => l.Contains("mouchard")).Take(25)) r.Add("      " + (l.Length > 400 ? l[..400] : l));
            try { File.WriteAllLines(Path.Combine(ShotsDir, name + "_nurlive.log"), lines); } catch { }
        }
        catch (Exception ex) { Check("test interrompu", false, ex.ToString()); }
        Save();
    }
}
