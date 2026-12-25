// Mesure (hors écran) : la baie ne retarde jamais la page ouverte.
// Même favori, même page servie sur place (aucune requête vers Internet), accueil classique puis baie, en alternance, 3 fois chacun :
// du clic au premier rendu de la page (first-contentful-paint) et à la fin de la navigation. Médianes comparées.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

partial class BrowserForm
{
    async Task BaieArriveeMesure(string name, bool survol = false)
    {
        var r = new List<string>();
        void Save() { try { File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r); } catch { } }
        void C(string what, bool ok, string d = "") { r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : "")); Save(); }
        void I(string what) { r.Add("INFO  " + what); Save(); }
        async Task<bool> Until(Func<bool> f, int ms) { var w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { if (f()) return true; await Task.Delay(20); } return f(); }
        JsonElement V(string json) => JsonDocument.Parse(json).RootElement.Clone();
        static double Mediane(List<double> l) { var s = l.OrderBy(x => x).ToList(); return s.Count == 0 ? -1 : s[s.Count / 2]; }

        var favAvant = favorites.ToList(); bool showAvant = showFavBar;
        const string page = "<!doctype html><html lang=fr><meta charset=utf-8><title>Page d'essai</title><body style='margin:0;background:#f4f1ea;font:16px sans-serif'><h1 style='margin:40px'>Page d'essai</h1><p style='margin:40px'>Servie sur place pour la mesure.</p></body></html>";
        var fcp = new Dictionary<bool, List<double>> { [false] = new(), [true] = new() };
        var fin = new Dictionary<bool, List<double>> { [false] = new(), [true] = new() };
        try
        {
            if (FocusOn) StopFocus();
            showFavBar = false; RefreshFavBar();
            favorites.Clear(); favorites.Add(("Exemple", "https://example.com/")); SaveList(favPath, favorites); RefreshFavBar();
            foreach (bool on in new[] { false, true, false, true, false, true })
            {
                ApplySetting("accueilBaie", V(on ? "true" : "false"));
                await NewTab();
                var tab = Cur; var core = tab.View.CoreWebView2;
                await Until(() => homeReadyFor(tab), 8000);
                if (on) for (int k = 0; k < 60 && await AccueilJs(core, "String(!!(window.__baie && window.__baie.vue === 'baie'))") != "true"; k++) await Task.Delay(100);
                await Task.Delay(on ? 1200 : 800); // l'accueil est posé (décor composé, ou tuiles)
                core.AddWebResourceRequestedFilter("https://example.com/*", CoreWebView2WebResourceContext.Document);
                void Servir(object s, CoreWebView2WebResourceRequestedEventArgs e)
                {
                    e.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(page)), 200, "OK", "Content-Type: text/html; charset=utf-8");
                }
                bool fini = false, reussi = false;
                void Fin(object s, CoreWebView2NavigationCompletedEventArgs e) { if (core.Source.StartsWith("https://example.com/")) { fini = true; reussi = e.IsSuccess; } }
                core.WebResourceRequested += Servir; core.NavigationCompleted += Fin;
                // Trace (5.3.1) : ce qui se passe entre le clic et le premier rendu de la page d'arrivée. Temps en ms depuis 1970, des deux côtés.
                var ev = new List<(double T, string N, string D)>();
                static double Ms() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                void Msg(object s, CoreWebView2WebMessageReceivedEventArgs e)
                {
                    try { var m = JsonDocument.Parse(e.WebMessageAsJson).RootElement; if (m.ValueKind == JsonValueKind.Object && m.TryGetProperty("type", out var ty) && ty.GetString() == "baieTrace") lock (ev) ev.Add((m.GetProperty("t").GetDouble(), m.GetProperty("n").GetString(), m.TryGetProperty("d", out var d) ? d.ToString() : "")); } catch { }
                }
                void Dep(object s, CoreWebView2NavigationStartingEventArgs e) { lock (ev) ev.Add((Ms(), "NavigationStarting", "")); }
                void Cont(object s, CoreWebView2ContentLoadingEventArgs e) { lock (ev) ev.Add((Ms(), "ContentLoading", "")); }
                core.WebMessageReceived += Msg; core.NavigationStarting += Dep; core.ContentLoading += Cont;
                var lt = await core.AddScriptToExecuteOnDocumentCreatedAsync("if (location.host === 'example.com') { window.__lt = []; try { new PerformanceObserver(l => { for (const e of l.getEntries()) window.__lt.push([performance.timeOrigin + e.startTime, Math.round(e.duration)]); }).observe({ type: 'longtask', buffered: true }); } catch { } }");
                await AccueilJs(core, "(() => { const p = (n, t, d) => chrome.webview.postMessage({ type: 'baieTrace', n, t, d: d == null ? '' : String(d) }); if (window.__baie) window.__baie.traceCb = p; try { new PerformanceObserver(l => { for (const e of l.getEntries()) p('longtask', performance.timeOrigin + e.startTime, Math.round(e.duration)); }).observe({ type: 'longtask' }); } catch { } return 'ok'; })()");
                int lueurs0 = BaieLueurs;
                var sel = on ? "#lieux .lieu[data-fav=\"0\"]" : "#tiles a.tile";
                if (survol) // comme une vraie souris : on passe sur le lieu (ou la tuile) avant de cliquer ; la baie précharge alors le gros plan
                {
                    await AccueilJs(core, "(() => { const a = document.querySelector('" + sel.Replace("\"", "\\\"") + "'); if (a) { a.dispatchEvent(new MouseEvent('mouseover', { bubbles: true })); a.dispatchEvent(new MouseEvent('mouseenter')); } return 'ok'; })()");
                    await Task.Delay(300);
                }
                var t0s = await AccueilJs(core, "(() => { const a = document.querySelector('" + sel.Replace("\"", "\\\"") + "'); if (!a) return 'absent'; const t = performance.timeOrigin + performance.now(); a.click(); return String(t); })()");
                var w = Stopwatch.StartNew();
                await Until(() => fini, 6000);
                double tFin = w.ElapsedMilliseconds;
                await Task.Delay(300);
                var p = await AccueilJs(core, "(() => { const e = performance.getEntriesByName('first-contentful-paint')[0]; return e ? String(performance.timeOrigin + e.startTime) : 'aucun'; })()");
                core.WebResourceRequested -= Servir; core.NavigationCompleted -= Fin;
                var ltA = await AccueilJs(core, "JSON.stringify(window.__lt || [])");
                core.WebMessageReceived -= Msg; core.NavigationStarting -= Dep; core.ContentLoading -= Cont; core.RemoveScriptToExecuteOnDocumentCreated(lt);
                try { foreach (var x in JsonDocument.Parse(ltA.StartsWith("\"") ? JsonSerializer.Deserialize<string>(ltA) : ltA).RootElement.EnumerateArray()) lock (ev) ev.Add((x[0].GetDouble(), "longtask (page d'arrivée)", x[1].ToString())); } catch { }
                if (on && BaieNavigueQuand > 0) lock (ev) ev.Add((BaieNavigueQuand, "Navigate (fenêtre)", ""));
                BaieNavigueQuand = 0;
                if (BaieLueurs > lueurs0) lock (ev) ev.Add((BaieLueurQuand, "lueur de la fenêtre", $"{BaieLueurCoutMs:0.0} ms sur le fil de la fenêtre"));
                if (double.TryParse(t0s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var c0)
                    && double.TryParse(p, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var p0))
                {
                    lock (ev) ev.Add((p0, "premier rendu de la page d'arrivée", ""));
                    List<(double T, string N, string D)> tri; lock (ev) tri = ev.OrderBy(x => x.T).ToList();
                    int images = tri.Count(x => x.N == "image" && x.T <= p0);
                    I($"trace {(on ? "baie" : "classique")}{(survol ? " (survol)" : "")} : " + string.Join(" · ", tri.Where(x => x.N != "image").Select(x => $"{x.T - c0:+0;-0} {x.N}{(x.D.Length > 0 ? " " + x.D : "")}")) + $" · {images} images de plongée avant le premier rendu");
                }
                if (double.TryParse(t0s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var t0)
                    && double.TryParse(p, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var tp) && reussi)
                { fcp[on].Add(tp - t0); fin[on].Add(tFin); I($"{(on ? "baie" : "classique")} : premier rendu {tp - t0:0} ms après le clic, navigation finie ≈ {tFin:0} ms"); }
                else I($"{(on ? "baie" : "classique")} : mesure manquée ({t0s} / {p} / réussi={reussi})");
                { int ix = tabs.IndexOf(tab); if (ix >= 0) CloseTab(ix); }
                await Task.Delay(400);
            }
            double fOff = Mediane(fcp[false]), fOn = Mediane(fcp[true]), nOff = Mediane(fin[false]), nOn = Mediane(fin[true]);
            C("3 mesures de chaque côté", fcp[false].Count == 3 && fcp[true].Count == 3, $"{fcp[false].Count} + {fcp[true].Count}");
            C("la page arrive aussi vite depuis la baie (premier rendu, médiane de 3, marge 40 ms)", fOn >= 0 && fOn <= fOff + 40, $"baie {fOn:0} ms · classique {fOff:0} ms");
            I($"navigation finie (médiane de 3) : baie {nOn:0} ms · classique {nOff:0} ms");
        }
        catch (Exception ex) { C("mesure sans erreur", false, ex.Message); }
        finally
        {
            ApplySetting("accueilBaie", V("false"));
            favorites.Clear(); favorites.AddRange(favAvant); SaveList(favPath, favorites);
            showFavBar = showAvant; RefreshFavBar();
            Save();
        }
    }
}
