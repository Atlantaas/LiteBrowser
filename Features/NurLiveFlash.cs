// Test hors écran « nurlive-flash » : un live qui s'ouvre dans Nur Live ne montre jamais de blanc.
// Cause prouvée (déc. 2026) : la page Nur Live est en color-scheme dark (balise meta + « color-scheme: dark » posé sur
// l'iframe du lecteur dans css/chrono.css). Le document du lecteur Twitch, lui, ne déclare aucun color-scheme (clair).
// Quand l'iframe et son document ne sont pas dans le même schéma, le moteur peint sous le lecteur un fond OPAQUE à la
// couleur de canevas du document (blanc), par-dessus le fond sombre de l'iframe, jusqu'à ce que la feuille de style de
// Twitch arrive (environ 1 s). Remède : NurLive.IframeSchemeScript (M8.cs), qui met le document du lecteur en sombre.
// Le test rejoue la scène sans réseau : un faux Nur Live (mêmes règles CSS que le vrai) et un faux lecteur servi en local
// dont la feuille de style arrive 1 s après le premier rendu, comme chez Twitch. Captures toutes les ~40 ms.
// Puis un cadre ordinaire, dans une page qui n'est pas Nur Live : le script ne doit jamais s'y appliquer.
// Même mesure avec les vrais lecteurs Twitch : test « nurlive-reel » (Features/NurLiveReel.cs, hors batterie).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LiteCore;
using Microsoft.Web.WebView2.Core;

partial class BrowserForm
{
    async Task NurLiveFlashTest(string name)
    {
        var r = new List<string>();
        void C(string what, bool ok, string d = "") => r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : ""));
        var cts = new CancellationTokenSource();
        TcpListener ecoute = null;
        try
        {
            ecoute = new TcpListener(IPAddress.Loopback, 0);
            ecoute.Start();
            int port = ((IPEndPoint)ecoute.LocalEndpoint).Port;
            _ = Task.Run(() => FauxLecteur(ecoute, cts.Token));

            // ---- faux Nur Live (dossier du test, jamais celui de l'utilisateur)
            var dir = Path.Combine(ShotsDir, name + "_faux_nurlive");
            Directory.CreateDirectory(Path.Combine(dir, "ui", "js"));
            Directory.CreateDirectory(Path.Combine(dir, "core"));
            File.WriteAllText(Path.Combine(dir, "ui", "js", "app.js"), "const PARENTS = [\"127.0.0.1\", \"localhost\"];\n");
            File.WriteAllText(Path.Combine(dir, "core", "model.js"), "module.exports = { defaultState: () => ({}) };\n");
            File.WriteAllText(Path.Combine(dir, "core", "sources.js"), "module.exports = {};\n");
            File.WriteAllText(Path.Combine(dir, "ui", "index.html"), FauxNurLiveHtml.Replace("PORT", port.ToString()));
            settings["nurlive.path"] = dir;
            Environment.SetEnvironmentVariable("LITEBROWSER_SANS_NURLIVE", null);
            PrepareNurLive();
            C("faux Nur Live préparé (dossier du test)", nurLiveUi != null && settings["nurlive.path"] == dir);

            // ---- ouverture comme depuis le favori Nur Live, captures rapprochées
            var sw = Stopwatch.StartNew();
            OpenMulti(new List<string>(), chat: false);
            var t = Cur;
            var framesDir = Path.Combine(ShotsDir, name + "_images");
            Directory.CreateDirectory(framesDir);
            var log = new StringBuilder("ms;visible;blanc%;centre_tuile\n");
            double pire = 0; long tPage = -1, tLecteur = -1, tPire = -1;
            bool fondSombreVu = false;
            int n = 0, vues = 0;
            double scale = 0;
            while (sw.ElapsedMilliseconds < 3500)
            {
                var core = t.View.CoreWebView2;
                if (core == null || !IsNurLivePage(core.Source)) { await Task.Delay(15); continue; }
                long ms = sw.ElapsedMilliseconds;
                bool visible = t.View.Visible && revealing != t && Cur == t;
                Bitmap bmp;
                try
                {
                    using var mem = new MemoryStream();
                    await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, mem);
                    mem.Position = 0;
                    bmp = new Bitmap(mem);
                }
                catch { await Task.Delay(15); continue; }
                using (bmp)
                {
                    if (scale == 0)
                        try { scale = bmp.Width / double.Parse(await core.ExecuteScriptAsync("innerWidth"), System.Globalization.CultureInfo.InvariantCulture); } catch { scale = 1; }
                    var (blanc, fond) = Mesure(bmp);
                    var centre = bmp.GetPixel(Math.Min(bmp.Width - 1, (int)(360 * scale)), Math.Min(bmp.Height - 1, (int)(220 * scale)));
                    if (visible) vues++;
                    if (visible && blanc > pire) { pire = blanc; tPire = ms; }
                    if (tPage < 0 && visible && fond > .5) tPage = ms;
                    bool noir = centre.R < 8 && centre.G < 8 && centre.B < 8;
                    if (tLecteur < 0 && visible && noir) tLecteur = ms;
                    if (tLecteur < 0 && visible && !noir && Math.Max(centre.R, Math.Max(centre.G, centre.B)) < 40) fondSombreVu = true; // fond de l'iframe ou canevas sombre
                    log.Append($"{ms};{(visible ? 1 : 0)};{blanc * 100:0.0};#{centre.R:X2}{centre.G:X2}{centre.B:X2}\n");
                    bmp.Save(Path.Combine(framesDir, $"{n++:000}_{ms:0000}ms.png"), ImageFormat.Png);
                }
                if (tLecteur >= 0 && sw.ElapsedMilliseconds > tLecteur + 400) break;
                await Task.Delay(25);
            }
            File.WriteAllText(Path.Combine(ShotsDir, name + "_mesures.csv"), log.ToString());
            C("captures prises pendant l'ouverture", vues >= 8, $"{n} images, {vues} affichées");
            C("aucune image affichée avec du blanc (seuil 0,5 %)", pire < .005, $"pire {pire * 100:0.0} % à {tPire} ms");
            C("le fond sombre de la tuile tient en attendant le lecteur", fondSombreVu);
            C("première image utile (page Nur Live peinte)", tPage >= 0, $"{tPage} ms");
            C("le lecteur s'affiche", tLecteur >= 0, $"{tLecteur} ms");
            var pcs = await t.View.CoreWebView2.ExecuteScriptAsync("String(window.__pcs)");
            C("le lecteur voit toujours le thème sombre (prefers-color-scheme: dark)", pcs == "\"true\"", pcs);
            await ShotAsync(name + "_fin");

            // ---- un cadre ordinaire, hors de Nur Live (page locale qui porte un cadre d'une autre origine) : jamais touché
            await NewTab($"http://127.0.0.1:{port}/hote");
            var hote = Cur;
            string cadre = "null";
            for (int i = 0; i < 60 && cadre == "null"; i++) { await Task.Delay(100); try { cadre = await hote.View.CoreWebView2.ExecuteScriptAsync("window.__cadre ? JSON.stringify(window.__cadre) : null"); } catch { } }
            cadre = cadre == "null" ? "" : System.Text.Json.JsonSerializer.Deserialize<string>(cadre);
            C("cadre ordinaire (hors Nur Live) chargé", cadre.Length > 0, cadre);
            C("cadre ordinaire : le script de Nur Live ne s'y applique pas", cadre.Contains("\"adoptee\":false") && cadre.Contains("\"enLigne\":\"\""), cadre);
        }
        catch (Exception ex) { C("exception", false, ex.Message); }
        finally
        {
            cts.Cancel();
            try { ecoute?.Stop(); } catch { }
            File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r);
        }
    }

    /// Part des pixels blancs (≥ 235 sur les trois couches) et part du fond obsidienne de Nur Live (#101214), un pixel sur deux.
    static (double Blanc, double Fond) Mesure(Bitmap bmp)
    {
        var d = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[d.Stride];
            long blanc = 0, fond = 0, total = 0;
            for (int y = 0; y < bmp.Height; y += 2)
            {
                System.Runtime.InteropServices.Marshal.Copy(d.Scan0 + y * d.Stride, row, 0, d.Stride);
                for (int x = 0; x < bmp.Width; x += 2)
                {
                    int b = row[x * 4], g = row[x * 4 + 1], rr = row[x * 4 + 2];
                    total++;
                    if (rr >= 235 && g >= 235 && b >= 235) blanc++;
                    else if (Math.Abs(rr - 0x10) < 5 && Math.Abs(g - 0x12) < 5 && Math.Abs(b - 0x14) < 5) fond++;
                }
            }
            return total == 0 ? (0, 0) : (blanc / (double)total, fond / (double)total);
        }
        finally { bmp.UnlockBits(d); }
    }

    /// Faux lecteur : comme le lecteur Twitch, la page n'a pas de color-scheme et sa feuille de style (fond noir) arrive
    /// environ 1 s après le premier rendu (chargée par script).
    static async Task FauxLecteur(TcpListener ecoute, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            TcpClient c;
            try { c = await ecoute.AcceptTcpClientAsync(stop); } catch { return; }
            _ = Task.Run(async () =>
            {
                using (c)
                    try
                    {
                        var s = c.GetStream();
                        var buf = new byte[4096];
                        var req = new StringBuilder();
                        while (!req.ToString().Contains("\r\n\r\n"))
                        {
                            int k = await s.ReadAsync(buf, stop);
                            if (k <= 0) return;
                            req.Append(Encoding.ASCII.GetString(buf, 0, k));
                        }
                        var path = req.ToString().Split(' ').ElementAtOrDefault(1) ?? "/";
                        string type = "text/html; charset=utf-8", body;
                        if (path.StartsWith("/lent.css"))
                        {
                            await Task.Delay(1000, stop);
                            type = "text/css"; body = "html,body{margin:0;height:100%;background:#000}";
                        }
                        else if (path.StartsWith("/hote"))
                            body = "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>page ordinaire</title></head><body>" +
                                   "<iframe src=\"http://localhost:" + ((IPEndPoint)ecoute.LocalEndpoint).Port + "/cadre\"></iframe>" +
                                   "<script>addEventListener('message',(e)=>{if(e.data&&'adoptee' in e.data)window.__cadre=e.data})</script></body></html>";
                        else if (path.StartsWith("/cadre"))
                            body = "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>cadre</title></head><body><script>" +
                                   "parent.postMessage({adoptee:document.adoptedStyleSheets.some(s=>[...s.cssRules].some(r=>/color-scheme/.test(r.cssText))),enLigne:document.documentElement.style.colorScheme||''},'*')</script></body></html>";
                        else if (path.StartsWith("/lecteur"))
                            body = "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>lecteur</title></head><body><div id=\"root\"></div>" +
                                   "<script>parent.postMessage({pcs:matchMedia('(prefers-color-scheme: dark)').matches},'*');setTimeout(()=>{const l=document.createElement('link');l.rel='stylesheet';l.href='/lent.css';document.head.appendChild(l)},30)</script></body></html>";
                        else { body = ""; type = "text/plain"; }
                        var bytes = Encoding.UTF8.GetBytes(body);
                        var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {(body.Length > 0 ? "200 OK" : "404 Not Found")}\r\nContent-Type: {type}\r\nContent-Length: {bytes.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
                        await s.WriteAsync(head, stop);
                        await s.WriteAsync(bytes, stop);
                    }
                    catch { }
            });
        }
    }

    /// Reprend les règles du vrai Nur Live : meta color-scheme dark, fond obsidienne, et la règle de css/chrono.css:140
    /// (« .tile-media iframe.player { background: var(--bg, #101214); color-scheme: dark; } »).
    const string FauxNurLiveHtml = """
        <!DOCTYPE html>
        <html lang="fr"><head><meta charset="utf-8"><meta name="color-scheme" content="dark"><title>Nur Live</title>
        <style>
        :root { --void: #101214; --bg: #131619; }
        html, body { margin: 0; height: 100%; overflow: hidden; }
        body { background: var(--void); }
        .tile-media { position: absolute; left: 40px; top: 40px; width: 640px; height: 360px; }
        .tile-media iframe.player { position: absolute; inset: 0; width: 100%; height: 100%; border: 0; }
        .tile-media iframe.player { background: var(--bg, #101214); color-scheme: dark; }
        </style></head>
        <body><div class="tile-media" id="m"></div>
        <script>
        const f = document.createElement("iframe");
        f.className = "player"; f.allow = "autoplay";
        f.src = "http://127.0.0.1:PORT/lecteur";
        document.getElementById("m").appendChild(f);
        addEventListener("message", (e) => { if (e.data && "pcs" in e.data) window.__pcs = e.data.pcs; });
        </script></body></html>
        """;
}
