// Test réel de « Points » : la vraie page twitch.tv à la place de la tuile du principal.
// Lancement : LITEBROWSER_SHOTS_PAGES="points=nltest:Points" + LITEBROWSER_HORS_ECRAN=1 + LITEBROWSER_DATA neuf.
// Sans compte (profil vierge) : le gain de points lui-même ne peut pas être vérifié ici.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using LiteCore;

partial class BrowserForm
{
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "PrintWindow")] static extern bool PointsPrintWindow(IntPtr h, IntPtr dc, uint flags);

    async Task NlTest_Points(string name)
    {
        var r = new List<string>();
        void Save() { try { File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r); } catch { } }
        void Check(string what, bool ok, string d = "") { r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : "")); Save(); }
        void Info(string what, string d = "") { r.Add("INFO  " + what + (d.Length > 0 ? " · " + d : "")); Save(); }
        try
        {
            Size = new Size(1920, 1080);
            for (int i = 0; i < 40 && !liveStatus.Values.Any(v => v.Live == true); i++) await Task.Delay(1000);
            var pool = new[] { "otplol_", "kamet0", "ibai", "gotaga", "squeezie", "zerator", "mystk", "doigby", "chowh1", "antoinedaniel", "lck", "lec", "riotgames", "valorant", "auronplay", "elxokas", "rubius", "illojuan", "kaicenat", "xqc", "caseoh_", "jynxzi", "tarik", "shroud", "summit1g", "zackrawrr", "hasanabi", "loltyler1", "monstercat", "bobross", "esl_dota2", "relaxbeats" }
                .Select(k => new Channel { Platform = "twitch", Key = k, Label = k }).ToList();
            var ids = (await LiveStatus.FetchAsync(pool)).Where(kv => kv.Value.Live == true).Select(kv => kv.Key).Take(3).ToList();
            Check("3 lives en cours", ids.Count == 3, string.Join(", ", ids));
            if (ids.Count < 2) return;
            OpenMulti(ids, chat: true);
            await Task.Delay(30_000);
            var tab = Cur; var core = Core;
            Task<string> JsN(string c) => core.ExecuteScriptAsync(c);
            RealTwitch R() => realTwitch.TryGetValue(tab, out var x) ? x : null;
            async Task<string> JsR(string c) => R()?.View.CoreWebView2 is CoreWebView2 rc ? await rc.ExecuteScriptAsync(c) : "null";
            async Task<double> T() => double.TryParse(await JsR("(() => { const v = [...document.querySelectorAll('video')].sort((a, b) => b.videoWidth - a.videoWidth)[0]; return v ? v.currentTime : -1; })()"), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : -1;
            async Task RealPlays(string when)
            {
                // écran « contenu mature » : un clic de Ryan en vrai, fait ici par le test
                if (await JsR("(() => { const g = document.querySelector('[data-a-target=\"content-classification-gate-overlay-start-watching-button\"],[data-a-target=\"player-overlay-mature-accept\"]'); if (g) g.click(); return !!g; })()") == "true") { Info("écran contenu mature passé", when); await Task.Delay(9000); }
                var a = await T(); await Task.Delay(5000); var b = await T();
                Check("vraie page : la vidéo défile · " + when, b - a > 2 || (a > 20 && b >= 0 && b < a), $"{a:0.0} → {b:0.0} s");
            }
            async Task OthersPlay(string when, int count)
            {
                var a = await ProbePlayers(core, new HashSet<string>()); await Task.Delay(5000); var b = await ProbePlayers(core, new HashSet<string>());
                var d = b.Select(p => ((string)p["id"], (p["tAll"]?.GetValue<double>() ?? 0) - (a.FirstOrDefault(x => (string)x["id"] == (string)p["id"])?["tAll"]?.GetValue<double>() ?? 0))).ToList();
                Check("les autres lives jouent · " + when, d.Count == count && d.All(x => x.Item2 > 2), string.Join(" | ", d.Select(x => $"{x.Item1} +{x.Item2:0.0}")));
            }
            async Task SameBox(string when)
            {
                var j = JsonDocument.Parse(await JsN("(() => { const b = document.querySelector('.tile.is-main .tile-media').getBoundingClientRect(), k = devicePixelRatio; return [b.left * k, b.top * k, b.width * k, b.height * k].map(Math.round); })()")).RootElement;
                var w = new Rectangle(j[0].GetInt32(), j[1].GetInt32(), j[2].GetInt32(), j[3].GetInt32());
                Check("la vraie page est exactement sur la tuile · " + when, R() != null && R().View.Bounds == w && R().View.Visible, $"tuile {w} · page {R()?.View.Bounds}");
            }
            async Task Shot(string label)
            {
                await ShotAsync(name + "_" + label);
                try
                {
                    // la fenêtre telle qu'elle est composée (les deux pages ensemble)
                    using var bmp = new Bitmap(Width, Height);
                    using (var g = Graphics.FromImage(bmp)) { var dc = g.GetHdc(); PointsPrintWindow(Handle, dc, 2); g.ReleaseHdc(dc); }
                    bmp.Save(Path.Combine(ShotsDir, name + "_" + label + "_fenetre.png"));
                }
                catch { }
                if (R()?.View.CoreWebView2 == null) return;
                using var fs = File.Create(Path.Combine(ShotsDir, name + "_" + label + "_twitch.png"));
                try { await R().View.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs); } catch { }
            }
            async Task Points() { await JsN("[...document.querySelectorAll('.top-btn')].find(b => b.textContent.trim() === 'Points').click()"); }

            string first = ids[0][7..];
            await Points();
            await Task.Delay(3000);
            Check("bouton Points : vraie page ouverte", R() != null && R().Channel == first, R()?.Channel ?? "aucune");
            Check("plus de lecteur intégré pour ce live", await JsN("document.querySelectorAll('.tile.is-main iframe').length") == "0");
            Check("le chat de Nur Live laisse sa place", await JsN("document.querySelector('.chat').hidden") == "true");
            Info("sans compte : message", await JsN("(document.querySelector('.status') || {}).textContent || ''"));
            await Task.Delay(35_000);
            Check("adresse : vrai twitch.tv, pas un lecteur intégré", R()?.View.CoreWebView2?.Source?.StartsWith("https://www.twitch.tv/" + first) == true, R()?.View.CoreWebView2?.Source ?? "");
            await SameBox("départ");
            var wide = await JsR("(() => { const v = document.querySelector('video'); if (!v) return 'pas de vidéo'; const b = v.getBoundingClientRect(); return [b.left, b.top, b.width, b.height].map(Math.round).join(','); })()");
            Check("mode théâtre actif (sans les menus de Twitch)", wide.StartsWith("\"0,0,"), wide);
            Info("chat", await JsR("!!document.querySelector('.persistent-player--theatre') + ' · chat visible ' + !!document.querySelector('[data-a-target=\"chat-input\"], .chat-input')"));
            await RealPlays("départ"); await OthersPlay("départ", ids.Count - 1);
            await Shot("actif");

            // Onglet : Nur Live passe dessous, la page continue, et elle ne recouvre pas l'autre onglet
            await NewTab("https://example.com"); await Task.Delay(8000);
            Check("autre onglet : la page Twitch reste dans Nur Live", R() != null && R().View.Parent == tab.View);
            await RealPlays("sous un autre onglet");
            int k = tabs.FindIndex(x => x.View.CoreWebView2?.Source?.Contains("example.com") == true); if (k >= 0) CloseTab(k);
            SelectTab(tabs.IndexOf(tab)); await Task.Delay(2500);
            await SameBox("retour sur l'onglet");

            // Changer de principal : la vraie page suit, l'ancien reprend son lecteur intégré
            await JsN("window.nlShortcut('2')"); await Task.Delay(35_000);
            string second = ids[1][7..];
            Check("nouveau principal : la page suit", R()?.Channel == second && R().View.CoreWebView2.Source.Contains("/" + second), R()?.View.CoreWebView2?.Source ?? "");
            await SameBox("nouveau principal");
            await RealPlays("nouveau principal"); await OthersPlay("nouveau principal", ids.Count - 1);

            await JsN("window.nlShortcut('t')"); await Task.Delay(3000);
            await SameBox("cinéma"); await RealPlays("cinéma"); await Shot("cinema");
            await JsN("window.nlShortcut('t')"); await Task.Delay(2000);

            core.Reload(); await Task.Delay(30_000);
            Check("F5 : la vraie page revient toute seule", R()?.Channel == second, R()?.Channel ?? "aucune");
            await SameBox("après F5");

            // Nur Live cache la tuile (prière, vue Lives) : { shown:false } → page cachée ET vidéo en pause, puis reprise
            async Task SendReal(bool shown)
            {
                var b = R().View.Bounds; var sp = tab.View.PointToScreen(b.Location);
                await JsN($"window.nur.twitchReal({{channel:'{second}', x:{b.X}, y:{b.Y}, w:{b.Width}, h:{b.Height}, muted:true, shown:{(shown ? "true" : "false")}}})");
                await Task.Delay(2500);
            }
            await SendReal(false);
            var hid = (await RealTwitchState(tab)).Replace("\\", "");
            Check("shown:false : la vraie page est cachée", R() != null && !R().View.Visible, hid);
            Check("shown:false : sa vidéo est en pause (pas seulement muette)", hid.Contains("\"paused\":true") && !hid.Contains("\"paused\":false"), hid);
            var t1 = await T(); await Task.Delay(4000); var t2 = await T();
            Check("… et le temps de la vidéo n'avance plus", t1 >= 0 && Math.Abs(t2 - t1) < 0.5, $"{t1:0.0} → {t2:0.0} s");
            await SendReal(true);
            Check("shown:true : la page revient sur la tuile", R() != null && R().View.Visible, await RealTwitchState(tab));
            await RealPlays("après la pause (shown:true)");

            await Points(); await Task.Delay(30_000);
            Check("Points coupé : la vraie page est partie", R() == null && tab.View.Controls.Count == 0);
            Check("Points coupé : le chat de Nur Live est rouvert", await JsN("document.querySelector('.chat').hidden") == "false");
            await OthersPlay("retour au lecteur normal", ids.Count);
            await Shot("coupe");
        }
        catch (Exception ex) { Check("test interrompu", false, ex.ToString()); }
        Save();
    }
}
