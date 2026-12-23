// Test hors écran « nurlive-reel » : le flash blanc de Nur Live mesuré avec les VRAIS lecteurs Twitch (et le vrai chat).
// PAS dans la batterie par défaut : il lui faut Internet et des lives en cours. Profil vide (LITEBROWSER_DATA neuf), sans compte.
// NLREEL_IDS = chaînes Twitch candidates, séparées par des virgules (les 3 premières en direct sont prises ; jamais écrites dans le dépôt).
// Étapes : ouverture de Nur Live, un live, changement de live, deux lives, chat, plein écran du live, sortie du plein écran.
// Chaque étape : captures CapturePreviewAsync toutes les ~70 ms, part des pixels presque blancs (≥ 235) sur toute l'image,
// dans les tuiles des lecteurs et dans le chat. Puis : schéma des cadres (lecteurs, chat), politique de sécurité du lecteur,
// un site clair et une page sans style dans un autre onglet, un cadre YouTube dans une page ordinaire (le script ne doit pas s'y appliquer).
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
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LiteCore;
using Microsoft.Web.WebView2.Core;

partial class BrowserForm
{
    /// Ce que dit un cadre de son schéma : feuille « color-scheme: dark » adoptée (script de Nur Live), repli en style en ligne,
    /// schéma calculé de la racine, prefers-color-scheme et fond de la page.
    const string ReelSondeCadre = """
        (() => { try {
          const ad = document.adoptedStyleSheets.some((s) => { try { return [...s.cssRules].some((r) => /color-scheme:\s*dark/.test(r.cssText)); } catch (_) { return false; } });
          const root = document.documentElement, body = document.body || root;
          return JSON.stringify({ hote: location.host, adoptee: ad, enLigne: root.style.colorScheme || "", schema: getComputedStyle(root).colorScheme,
            sombre: matchMedia("(prefers-color-scheme: dark)").matches, fond: getComputedStyle(body).backgroundColor, fondRacine: getComputedStyle(root).backgroundColor });
        } catch (e) { return JSON.stringify({ erreur: String(e) }); } })()
        """;

    async Task NurLiveReelTest(string name)
    {
        var r = new List<string>();
        void C(string what, bool ok, string d = "") { r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : "")); Save(); }
        void I(string what) { r.Add("INFO  " + what); Save(); }
        void Save() { try { File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r); } catch { } }
        var csv = new StringBuilder("etape;ms;blanc_total%;blanc_lecteurs%;blanc_chat%\n");
        var framesDir = Path.Combine(ShotsDir, name + "_images");
        Directory.CreateDirectory(framesDir);
        int nImg = 0;
        var cts = new CancellationTokenSource();
        TcpListener ecoute = null;
        try
        {
            Size = new Size(1600, 900);
            var cand = (Environment.GetEnvironmentVariable("NLREEL_IDS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (cand.Length == 0) { C("NLREEL_IDS donné (chaînes candidates)", false); return; }
            var pool = cand.Select(k => new Channel { Platform = "twitch", Key = k.ToLowerInvariant(), Label = k }).ToList();
            var st = await LiveStatus.FetchAsync(pool);
            var ids = pool.Select(c => c.Id).Where(id => st.TryGetValue(id, out var x) && x.Live == true).Take(3).ToList();
            C("3 lives Twitch en direct", ids.Count == 3, string.Join(", ", ids));
            if (ids.Count < 3) return;

            // ---- A. ouverture de Nur Live (scène vide)
            BrowserTab nlTab = null;
            var cadres = new Dictionary<CoreWebView2Frame, string>(); // tous les cadres directs de la page Nur Live (lecteurs + chat)
            OpenMulti(new List<string>(), chat: false);
            var sw = Stopwatch.StartNew();
            while (nlTab == null && sw.ElapsedMilliseconds < 20000)
            {
                nlTab = tabs.FirstOrDefault(x => x.View.CoreWebView2 != null && IsNurLivePage(x.View.CoreWebView2.Source));
                if (nlTab == null) await Task.Delay(10);
            }
            if (nlTab == null) { C("onglet Nur Live ouvert", false); return; }
            var nl = nlTab.View.CoreWebView2;
            nl.FrameCreated += (_, e) =>
            {
                var f = e.Frame;
                f.NavigationStarting += (_, n) => cadres[f] = n.Uri;
                f.Destroyed += (_, _) => cadres.Remove(f);
            };
            var bilan = new List<string>();
            await Etape("ouverture", 3500);
            C("Nur Live ouvert", nl.Source != null && IsNurLivePage(nl.Source));

            async Task Js(string code) { try { await nl.ExecuteScriptAsync(code); } catch { } }
            void Regarder(params string[] liste) { try { nl.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "nlWatch", ids = liste, chat = false })); } catch { } }

            // ---- B à G
            Regarder(ids[0]); await Etape("live", 8000);
            Regarder(ids[1]); await Etape("changement", 8000);
            Regarder(ids[1], ids[2]); await Etape("deux_lives", 8000);
            await Js("window.nlShortcut('c')"); await Etape("chat", 7000);
            await Js("window.nlShortcut('f')"); await Etape("plein_ecran", 5000);
            I("plein écran de la fenêtre pendant l'étape : " + fullscreen);
            await Js("window.nlShortcut('Escape')"); await Etape("sortie_plein_ecran", 5000);
            I("plein écran de la fenêtre après la sortie : " + fullscreen);
            File.WriteAllText(Path.Combine(ShotsDir, name + "_mesures.csv"), csv.ToString());
            foreach (var b in bilan) I(b);
            await ShotAsync(name + "_nurlive");

            // ---- cadres de Nur Live : lecteurs et chat
            int lecteursSombres = 0, lecteurs = 0;
            bool chatVu = false;
            foreach (var kv in cadres.ToList())
            {
                string res;
                try
                {
                    var run = kv.Key.ExecuteScriptAsync(ReelSondeCadre);
                    res = await Task.WhenAny(run, Task.Delay(3000)) == run ? JsonSerializer.Deserialize<string>(run.Result) : "{\"erreur\":\"pas de réponse\"}";
                }
                catch (Exception ex) { res = "{\"erreur\":" + JsonSerializer.Serialize(ex.Message) + "}"; }
                using var j = JsonDocument.Parse(res);
                var o = j.RootElement;
                bool estLecteur = NurLive.PlayerKind(kv.Value) == "twitch";
                bool estChat = kv.Value.Contains("/chat", StringComparison.OrdinalIgnoreCase);
                if (!estLecteur && !estChat) continue;
                I((estLecteur ? "lecteur " : "chat ") + res);
                if (o.TryGetProperty("erreur", out _)) continue;
                bool feuille = o.GetProperty("adoptee").GetBoolean(), repli = o.GetProperty("enLigne").GetString() == "dark";
                string schema = o.GetProperty("schema").GetString();
                bool pcsSombre = o.GetProperty("sombre").GetBoolean();
                var fond = Lum(o.GetProperty("fond").GetString());
                if (estLecteur)
                {
                    lecteurs++;
                    C("lecteur : schéma sombre posé (feuille adoptée, pas refusée par la politique de sécurité)", feuille, $"repli en ligne {repli}, schéma calculé « {schema} »");
                    C("lecteur : prefers-color-scheme reste sombre", pcsSombre);
                    if (feuille && pcsSombre && fond < 80) lecteursSombres++;
                    C("lecteur : fond de page sombre", fond < 80, $"luminance {fond:0}");
                }
                else
                {
                    chatVu = true;
                    C("chat (darkpopout) : fond sombre", fond < 80, $"luminance {fond:0} · schéma « {schema} » · feuille {feuille}");
                }
            }
            C("lecteurs sondés", lecteurs >= 1, $"{lecteursSombres}/{lecteurs} sombres");
            C("chat sondé", chatVu);

            // ---- politique de sécurité du lecteur Twitch (en-tête de la page du lecteur, lu par le lecteur lui-même)
            var lect = cadres.FirstOrDefault(kv => NurLive.PlayerKind(kv.Value) == "twitch").Key;
            if (lect != null)
            {
                try
                {
                    await lect.ExecuteScriptAsync("window.__cspNur = null; fetch(location.href, { cache: 'no-store', credentials: 'omit' }).then((x) => { window.__cspNur = x.headers.get('content-security-policy') || '(aucune)'; }).catch((e) => { window.__cspNur = 'erreur ' + e; })");
                    string csp = "";
                    for (int i = 0; i < 40 && (csp == "" || csp == "null"); i++) { await Task.Delay(150); csp = await lect.ExecuteScriptAsync("window.__cspNur"); }
                    csp = csp == "null" ? "" : JsonSerializer.Deserialize<string>(csp);
                    var style = csp.Split(';').Select(x => x.Trim()).FirstOrDefault(x => x.StartsWith("style-src")) ?? "(pas de style-src)";
                    I("politique de sécurité du lecteur : " + (csp.Length > 300 ? csp[..300] + "…" : csp));
                    I("style-src du lecteur : " + style);
                    // Une feuille construite n'est pas soumise à style-src : on le prouve dans le lecteur lui-même
                    var essai = await lect.ExecuteScriptAsync("(() => { try { const s = new CSSStyleSheet(); s.replaceSync(':root{--nur-essai:1}'); document.adoptedStyleSheets = [...document.adoptedStyleSheets, s]; const ok = getComputedStyle(document.documentElement).getPropertyValue('--nur-essai').trim() === '1'; document.adoptedStyleSheets = document.adoptedStyleSheets.filter((x) => x !== s); return ok; } catch (e) { return String(e); } })()");
                    C("une feuille construite s'applique dans le lecteur malgré sa politique de sécurité", essai == "true", essai);
                }
                catch (Exception ex) { C("politique de sécurité du lecteur lue", false, ex.Message); }
            }

            // ---- pages ordinaires servies en local : une page sans aucun style (fond = couleur de canevas) et une page avec un cadre YouTube
            ecoute = new TcpListener(IPAddress.Loopback, 0);
            ecoute.Start();
            int port = ((IPEndPoint)ecoute.LocalEndpoint).Port;
            _ = Task.Run(() => PageAvecCadre(ecoute, cts.Token));

            // ---- sites clairs dans un autre onglet, Nur Live toujours ouvert : un vrai site clair, et une page sans schéma ni fond
            foreach (var url in new[] { "https://fr.wikipedia.org/wiki/Lumi%C3%A8re", $"http://127.0.0.1:{port}/clair" })
            {
                await NewTab(url);
                var t = Cur;
                for (int i = 0; i < 80 && (t.Loading || t.View.CoreWebView2?.Source?.StartsWith(url[..12]) != true); i++) await Task.Delay(150);
                await Task.Delay(2500);
                var core = t.View.CoreWebView2;
                var etat = JsonSerializer.Deserialize<string>(await core.ExecuteScriptAsync(ReelSondeCadre));
                double clair = await PartClaire(core);
                var hote = new Uri(url).Host == "127.0.0.1" ? "page_sans_style" : new Uri(url).Host;
                I($"site clair {hote} : {etat}");
                // La page sans style n'a pas de fond : elle montre le fond de la vue (couleur de la barre du thème, comme en 5.2.0).
                // Ce qui compte pour elle : son schéma reste « normal », personne ne l'a mise en sombre.
                if (hote == "page_sans_style") I($"page sans style : {clair * 100:0.0} % de pixels presque blancs (fond de la vue)");
                else C($"site clair {hote} : fond clair", clair > .4, $"{clair * 100:0.0} % de pixels presque blancs");
                C($"site clair {hote} : pas de feuille « color-scheme: dark » posée, schéma de la page gardé", !etat.Contains("\"adoptee\":true") && !etat.Contains("\"enLigne\":\"dark\"") && !etat.Contains("\"schema\":\"dark\""));
                await ShotAsync(name + "_clair_" + hote.Replace('.', '_'));
            }

            // ---- cadre YouTube dans une page ordinaire (servie en local), hors de Nur Live
            await NewTab($"http://127.0.0.1:{port}/");
            var yt = Cur;
            for (int i = 0; i < 80 && yt.PlayerFrames.Count == 0; i++) await Task.Delay(150);
            await Task.Delay(3000);
            var ytCadre = yt.PlayerFrames.Keys.FirstOrDefault();
            if (ytCadre == null) C("cadre YouTube chargé dans la page ordinaire", false);
            else
            {
                var etat = JsonSerializer.Deserialize<string>(await ytCadre.ExecuteScriptAsync(ReelSondeCadre));
                I("cadre YouTube hors Nur Live : " + etat);
                C("cadre YouTube hors Nur Live : le script de Nur Live ne s'y applique pas", !etat.Contains("\"adoptee\":true") && !etat.Contains("\"enLigne\":\"dark\""));
            }
            var hoteEtat = JsonSerializer.Deserialize<string>(await yt.View.CoreWebView2.ExecuteScriptAsync(ReelSondeCadre));
            I("page ordinaire qui porte le cadre : " + hoteEtat);
            await ShotAsync(name + "_cadre_youtube");

            async Task Etape(string label, int duree)
            {
                double pire = 0, pireLect = 0, pireChat = 0; long tPire = -1;
                int n = 0, flashs = 0; long debutFlash = -1, finFlash = -1;
                double scale = 0;
                var e = Stopwatch.StartNew();
                while (e.ElapsedMilliseconds < duree)
                {
                    var core = nlTab.View.CoreWebView2;
                    long ms = e.ElapsedMilliseconds;
                    Bitmap bmp;
                    try
                    {
                        using var mem = new MemoryStream();
                        await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, mem);
                        mem.Position = 0;
                        bmp = new Bitmap(mem);
                    }
                    catch { await Task.Delay(20); continue; }
                    using (bmp)
                    {
                        List<RectangleF> tuiles = new(), chat = new();
                        try
                        {
                            var z = JsonSerializer.Deserialize<string>(await core.ExecuteScriptAsync("JSON.stringify({ w: innerWidth, t: [...document.querySelectorAll('.tile-media')].map((x) => { const b = x.getBoundingClientRect(); return [b.left, b.top, b.width, b.height]; }), c: [...document.querySelectorAll('.chat')].map((x) => { const b = x.getBoundingClientRect(); return [b.left, b.top, b.width, b.height]; }) })"));
                            using var zj = JsonDocument.Parse(z);
                            scale = bmp.Width / zj.RootElement.GetProperty("w").GetDouble();
                            RectangleF R(JsonElement a) => new((float)a[0].GetDouble(), (float)a[1].GetDouble(), (float)a[2].GetDouble(), (float)a[3].GetDouble());
                            tuiles = zj.RootElement.GetProperty("t").EnumerateArray().Select(R).ToList();
                            chat = zj.RootElement.GetProperty("c").EnumerateArray().Select(R).ToList();
                        }
                        catch { if (scale == 0) scale = 1; }
                        var (blanc, _) = Mesure(bmp);
                        double bl = BlancDans(bmp, tuiles, scale), bc = BlancDans(bmp, chat, scale);
                        if (blanc > pire) { pire = blanc; tPire = ms; }
                        pireLect = Math.Max(pireLect, bl); pireChat = Math.Max(pireChat, bc);
                        // flash = tuiles des lecteurs presque entièrement blanches (le fond opaque peint 100 %) ; une vidéo claire
                        // (pub sur fond blanc, explosion) monte vers 20-55 % et n'est pas un flash
                        if (bl > .9) { flashs++; if (debutFlash < 0) debutFlash = ms; finFlash = ms; }
                        csv.Append($"{label};{ms};{blanc * 100:0.0};{(bl < 0 ? "" : (bl * 100).ToString("0.0"))};{(bc < 0 ? "" : (bc * 100).ToString("0.0"))}\n");
                        bmp.Save(Path.Combine(framesDir, $"{nImg++:0000}_{label}_{ms:0000}ms.png"), ImageFormat.Png);
                        n++;
                    }
                    await Task.Delay(40);
                }
                bilan.Add($"étape {label} : {n} images · blanc max total {pire * 100:0.0} % à {tPire} ms · tuiles {pireLect * 100:0.0} % · chat {pireChat * 100:0.0} % · images « flash » (tuiles > 90 % blanches) {flashs}" +
                          (flashs > 0 ? $" de {debutFlash} à {finFlash} ms" : ""));
                C($"étape {label} : aucune tuile de lecteur blanche", flashs == 0, $"{flashs} images");
            }
        }
        catch (Exception ex) { C("exception", false, ex.ToString().Split('\n')[0]); }
        finally
        {
            cts.Cancel();
            try { ecoute?.Stop(); } catch { }
            try { File.WriteAllText(Path.Combine(ShotsDir, name + "_mesures.csv"), csv.ToString()); } catch { }
            Save();
        }
    }

    /// Luminance (0-255) d'une couleur CSS « rgb(r, g, b) » ou « rgba(r, g, b, a) » ; transparent = -1.
    static double Lum(string css)
    {
        try
        {
            var p = css[(css.IndexOf('(') + 1)..css.IndexOf(')')].Split(',').Select(x => double.Parse(x.Trim(), System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            if (p.Length == 4 && p[3] == 0) return -1;
            return .2126 * p[0] + .7152 * p[1] + .0722 * p[2];
        }
        catch { return -1; }
    }

    /// Part des pixels presque blancs dans une page capturée.
    static async Task<double> PartClaire(CoreWebView2 core)
    {
        using var mem = new MemoryStream();
        await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, mem);
        mem.Position = 0;
        using var bmp = new Bitmap(mem);
        return Mesure(bmp).Blanc;
    }

    /// Part des pixels presque blancs (≥ 235) dans des zones données en pixels CSS ; -1 si aucune zone.
    static double BlancDans(Bitmap bmp, List<RectangleF> zones, double scale)
    {
        var img = new Rectangle(0, 0, bmp.Width, bmp.Height);
        var rects = zones.Select(z => Rectangle.Intersect(img, new Rectangle((int)(z.X * scale), (int)(z.Y * scale), (int)(z.Width * scale), (int)(z.Height * scale))))
                         .Where(z => z.Width > 0 && z.Height > 0).ToList();
        if (rects.Count == 0) return -1;
        var d = bmp.LockBits(img, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[d.Stride];
            long blanc = 0, total = 0;
            foreach (var z in rects)
                for (int y = z.Top; y < z.Bottom; y += 2)
                {
                    System.Runtime.InteropServices.Marshal.Copy(d.Scan0 + y * d.Stride, row, 0, d.Stride);
                    for (int x = z.Left; x < z.Right; x += 2)
                    {
                        total++;
                        if (row[x * 4] >= 235 && row[x * 4 + 1] >= 235 && row[x * 4 + 2] >= 235) blanc++;
                    }
                }
            return total == 0 ? -1 : blanc / (double)total;
        }
        finally { bmp.UnlockBits(d); }
    }

    /// Pages ordinaires (hors Nur Live) : « / » porte un cadre YouTube, « /clair » n'a ni style ni schéma (fond = canevas).
    /// Le script de schéma de Nur Live ne doit s'appliquer à aucune des deux.
    static async Task PageAvecCadre(TcpListener ecoute, CancellationToken stop)
    {
        const string clair = "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>Page sans style</title></head><body>" +
                             "<h1>Page sans style</h1><p>Aucune feuille de style, aucun schéma de couleurs : le fond est celui du canevas.</p></body></html>";
        const string page = "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>Page avec un cadre</title></head><body style=\"margin:0\">" +
                            "<iframe width=\"640\" height=\"360\" style=\"border:0\" src=\"https://www.youtube-nocookie.com/embed/jNQXAC9IVRw\"></iframe></body></html>";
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
                        var chemin = req.ToString().Split(' ').ElementAtOrDefault(1) ?? "/";
                        bool racine = chemin == "/" || chemin == "/clair";
                        var bytes = Encoding.UTF8.GetBytes(chemin == "/" ? page : chemin == "/clair" ? clair : "");
                        var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {(racine ? "200 OK" : "404 Not Found")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
                        await s.WriteAsync(head, stop);
                        await s.WriteAsync(bytes, stop);
                    }
                    catch { }
            });
        }
    }
}
