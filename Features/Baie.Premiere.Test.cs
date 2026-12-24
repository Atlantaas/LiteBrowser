// Diagnostic (hors écran) : qu'est-ce qui retarde la première image de l'accueil ?
// Charge 5 fois l'accueil classique puis 5 fois la baie dans un onglet neuf, avec un observateur posé avant tout script :
// DOMContentLoaded, première image (first-contentful-paint), tâches longues (> 50 ms) avant la première image, premier message de l'appli.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

partial class BrowserForm
{
    async Task BaiePremiereTest(string name)
    {
        var r = new List<string>();
        void Save() { try { File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r); } catch { } }
        void C(string what, bool ok, string d = "") { r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : "")); Save(); }
        void I(string what) { r.Add("INFO  " + what); Save(); }
        JsonElement V(string json) => JsonDocument.Parse(json).RootElement.Clone();
        const string sonde = @"(() => { const t = window.__sonde = { longues: [], msg: -1 };
  try { new PerformanceObserver(l => { for (const e of l.getEntries()) t.longues.push(Math.round(e.startTime) + '+' + Math.round(e.duration)); }).observe({ type: 'longtask', buffered: true }); } catch { }
  try { chrome.webview.addEventListener('message', () => { if (t.msg < 0) t.msg = Math.round(performance.now()); }); } catch { }
})();";
        string id = null;
        var res = new Dictionary<bool, List<(double dcl, double fcp)>> { [false] = new(), [true] = new() };
        try
        {
            if (FocusOn) StopFocus();
            foreach (bool on in new[] { false, true })
            {
                ApplySetting("accueilBaie", V(on ? "true" : "false"));
                for (int k = 0; k < 5; k++)
                {
                    await NewTab(); var tab = Cur; var core = tab.View.CoreWebView2;
                    id = await core.AddScriptToExecuteOnDocumentCreatedAsync(sonde);
                    core.Navigate(HomeUrl);
                    await Task.Delay(400);
                    for (int w = 0; w < 80 && !homeReadyFor(tab); w++) await Task.Delay(50);
                    await Task.Delay(1500);
                    var j = await AccueilJs(core, @"JSON.stringify((() => { const n = performance.getEntriesByType('navigation')[0] || {}, p = Object.fromEntries(performance.getEntriesByType('paint').map(e => [e.name, Math.round(e.startTime)]));
                      const rs = performance.getEntriesByType('resource').filter(e => e.startTime < (p['first-contentful-paint'] || 1e9)).map(e => e.name.split('/').pop().split('?')[0] + ' ' + Math.round(e.startTime) + '→' + Math.round(e.responseEnd));
                      return { dcl: Math.round(n.domContentLoadedEventEnd || -1), fp: p['first-paint'] ?? -1, fcp: p['first-contentful-paint'] ?? -1, longues: (window.__sonde || {}).longues || [], msg: (window.__sonde || {}).msg, res: rs }; })())");
                    using (var d = JsonDocument.Parse(j))
                    {
                        var e = d.RootElement; double dcl = e.GetProperty("dcl").GetDouble(), fcp = e.GetProperty("fcp").GetDouble();
                        res[on].Add((dcl, fcp));
                        I($"{(on ? "baie" : "classique")} {k + 1} : DOMContentLoaded {dcl:0} · première image {fcp:0} · 1er message {e.GetProperty("msg")} · tâches longues {string.Join(" ", e.GetProperty("longues").EnumerateArray())} · ressources avant {string.Join(", ", e.GetProperty("res").EnumerateArray())}");
                    }
                    try { core.RemoveScriptToExecuteOnDocumentCreated(id); } catch { }
                    { int ix = tabs.IndexOf(tab); if (ix >= 0) CloseTab(ix); }
                    await Task.Delay(300);
                }
            }
            double M(bool on, Func<(double dcl, double fcp), double> f) { var l = res[on].Select(f).OrderBy(x => x).ToList(); return l[l.Count / 2]; }
            I($"médianes : classique DCL {M(false, x => x.dcl):0} / 1re image {M(false, x => x.fcp):0} · baie DCL {M(true, x => x.dcl):0} / 1re image {M(true, x => x.fcp):0} (ms depuis le début de la navigation)");
            C("5 chargements de chaque", res[false].Count == 5 && res[true].Count == 5);
        }
        catch (Exception ex) { C("diagnostic sans erreur", false, ex.Message); }
        finally { ApplySetting("accueilBaie", V("false")); Save(); }
    }
}
