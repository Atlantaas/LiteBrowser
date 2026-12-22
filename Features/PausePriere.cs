// Test hors écran « nom=pausepriere » (Zaki B4, Perf P1) : une vidéo à durée finie est mise en pause puis reprend au même
// moment, aussi dans une iframe ; un direct (durée infinie) est seulement muet ; une vidéo lancée PENDANT la pause est
// seulement muette (jamais figée) ; un onglet sorti dans sa fenêtre est traité comme les autres.
// Pages locales écrites dans le dossier du test, vidéos toujours en sourdine.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using LiteCore;

partial class BrowserForm
{
    /// Petite vidéo de test (20 s, sans son) faite par ffmpeg s'il est installé ; sinon null (la page fabrique un son WAV muet).
    static async Task<string> PausePriereVideo(string dir)
    {
        var file = Path.Combine(dir, "pausepriere.webm");
        try
        {
            var psi = new ProcessStartInfo("ffmpeg", $"-y -loglevel error -f lavfi -i testsrc=size=320x180:rate=15 -t 20 -c:v libvpx -b:v 200k -an \"{file}\"")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            using var p = Process.Start(psi);
            if (p == null) return null;
            var done = p.WaitForExitAsync();
            if (await Task.WhenAny(done, Task.Delay(20000)) != done) { try { p.Kill(); } catch { } return null; }
            return p.ExitCode == 0 && File.Exists(file) && new FileInfo(file).Length > 1000 ? file : null;
        }
        catch { return null; }
    }

    async Task PausePriereTest(string name)
    {
        var r = new List<string>();
        void C(string what, bool ok, string d = "") => r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : ""));
        async Task<string> Run(Func<string, Task<string>> run, string s) { try { var p = run(s); return await Task.WhenAny(p, Task.Delay(4000)) == p ? p.Result : "(pas de réponse)"; } catch (Exception ex) { return "(erreur " + ex.Message + ")"; } }
        Task<string> Js(Microsoft.Web.WebView2.Core.CoreWebView2 c, string s) => Run(c.ExecuteScriptAsync, s);
        async Task<double> NumOf(Func<string, Task<string>> run, string s) => double.TryParse(await Run(run, s), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : double.NaN;
        Task<double> Num(Microsoft.Web.WebView2.Core.CoreWebView2 c, string s) => NumOf(c.ExecuteScriptAsync, s);
        async Task Wait(Func<Task<bool>> cond, int ms = 10000) { for (int i = 0; i < ms / 100 && !await cond(); i++) await Task.Delay(100); }
        try
        {
            var video = await PausePriereVideo(ShotsDir);
            C("source de la vidéo finie", true, video != null ? "fichier webm fait par ffmpeg" : "ffmpeg absent : son WAV fabriqué dans la page (lu par <video>)");
            // Source d'une vidéo à durée finie pour l'élément v (webm de ffmpeg, sinon un WAV silencieux de 60 s fabriqué dans la page)
            string Src(string v) => video != null ? v + ".src='pausepriere.webm';" :
                "{const sr=8000,n=sr*60,b=new ArrayBuffer(44+n),d=new DataView(b),w=(o,s)=>[...s].forEach((c,i)=>d.setUint8(o+i,c.charCodeAt(0)));" +
                "w(0,'RIFF');d.setUint32(4,36+n,true);w(8,'WAVEfmt ');d.setUint32(16,16,true);d.setUint16(20,1,true);d.setUint16(22,1,true);" +
                "d.setUint32(24,sr,true);d.setUint32(28,sr,true);d.setUint16(32,1,true);d.setUint16(34,8,true);w(36,'data');d.setUint32(40,n,true);" +
                "for(let i=0;i<n;i++)d.setUint8(44+i,128);" + v + ".src=URL.createObjectURL(new Blob([b],{type:'audio/wav'}));}";
            const string Body = "<!doctype html><meta charset=utf-8><body style='background:#101214;color:#E6E2DA;font:16px sans-serif'>";
            // Une page de cours avec deux lecteurs (tous deux en sourdine, onglet au premier plan : Chromium met en pause
            // une vidéo muette cachée, ce qui fausserait le test) : #f = vidéo à durée finie, #d = direct (flux de canvas, durée infinie),
            // et une iframe locale (ppf.html) avec sa propre vidéo à durée finie #g (Perf P1).
            File.WriteAllText(Path.Combine(ShotsDir, "ppf.html"), Body + "<title>Vidéo intégrée</title><p style='margin:4px'>Vidéo intégrée (iframe)</p>" +
                "<video id=g muted playsinline width=240></video><script>const g=document.getElementById('g');" + Src("g") + "g.play();</script>");
            File.WriteAllText(Path.Combine(ShotsDir, "pp.html"), Body + "<title>Cours et direct (test)</title>" +
                "<p>Vidéo de cours (durée finie), direct (flux sans fin) et vidéo intégrée dans une iframe, en sourdine</p><video id=f muted playsinline width=320></video> " +
                "<canvas id=c width=320 height=180 hidden></canvas><video id=d muted playsinline width=320></video> " +
                "<iframe src='ppf.html' width=270 height=200 style='border:1px solid #262B30'></iframe><script>" +
                "const f=document.getElementById('f');" + Src("f") +
                "f.play();const c=document.getElementById('c'),x=c.getContext('2d');let k=0;setInterval(()=>{x.fillStyle='#16191C';x.fillRect(0,0,320,180);" +
                "x.fillStyle='#D669D2';x.fillRect((k++*4)%320,80,20,20)},66);const d=document.getElementById('d');d.srcObject=c.captureStream(15);d.play();</script>");
            // Perf P1 : page dont la vidéo ne démarre qu'à la demande (lancée pendant la pause), et page sortie dans sa fenêtre
            File.WriteAllText(Path.Combine(ShotsDir, "pp2.html"), Body + "<title>Récitation lancée pendant la pause</title><p>Lancée pendant la pause</p>" +
                "<video id=f muted playsinline width=320></video><script>const f=document.getElementById('f');" + Src("f") + "</script>");
            File.WriteAllText(Path.Combine(ShotsDir, "pp3.html"), Body + "<title>Fenêtre détachée</title><p>Onglet sorti dans sa fenêtre</p>" +
                "<video id=f muted playsinline width=320></video><script>const f=document.getElementById('f');" + Src("f") + "f.play();</script>");
            const string F = "document.getElementById('f')", D = "document.getElementById('d')", G = "document.getElementById('g')";

            await NewTab(new Uri(Path.Combine(ShotsDir, "pp.html")).AbsoluteUri);
            var a = Cur; var ca = a.View.CoreWebView2;
            await Wait(async () => await Num(ca, F + ".currentTime") > 2 && await Num(ca, D + ".currentTime") > 1);
            var dur = await Js(ca, "String(" + F + ".duration)");
            C("vidéo finie : elle joue (durée finie)", await Num(ca, F + ".currentTime") > 2 && dur != "\"Infinity\"", "durée " + dur);
            C("direct : il joue (durée infinie)", await Js(ca, "String(" + D + ".duration)") == "\"Infinity\"" && await Num(ca, D + ".currentTime") > 1);
            // iframe : suivie par PrayerTrackFrame (branché sur FrameCreated), sa vidéo joue
            Func<string, Task<string>> fr = null;
            await Wait(async () =>
            {
                fr = PrayerFramesOf(a).Where(x => !x.Live).Select(x => (Func<string, Task<string>>)x.Frame.ExecuteScriptAsync).FirstOrDefault();
                return fr != null && await NumOf(fr, G + ".currentTime") > 1;
            });
            C("iframe locale : cadre suivi, sa vidéo finie joue", fr != null && await NumOf(fr, G + ".currentTime") > 1, $"{PrayerFramesOf(a).Count} cadre(s)");
            fr ??= _ => Task.FromResult("null");
            ca.IsMuted = false; a.Audio = true; // l'onglet « joue du son » (les lecteurs restent muets dans la page : rien ne s'entend)

            StartPrayerPause();
            await Task.Delay(2600);
            var t0 = await Num(ca, F + ".currentTime");
            var g0 = await NumOf(fr, G + ".currentTime");
            C("pause prière : la vidéo finie est vraiment en pause", await Js(ca, F + ".paused") == "true", "t=" + t0.ToString("0.0"));
            C("… la vidéo de l'iframe aussi", await Run(fr, G + ".paused") == "true" && await Run(fr, G + ".dataset.lbPrayer !== undefined") == "true", "t=" + g0.ToString("0.0"));
            C("… leur moment est retenu (2 vidéos gardées, 1 direct)", prayerHeld.TryGetValue(a, out var ha) && ha == (2, 1) && await Js(ca, F + ".dataset.lbPrayer !== undefined") == "true", ha.ToString());
            C("… le message le dit", lastToolMessage == "Pause prière" && lastPrayerText.Contains("2 vidéos sont en pause") && lastPrayerText.Contains("Le direct continue"), lastPrayerText);
            var l0 = await Num(ca, D + ".currentTime");
            C("le direct n'est pas mis en pause, seulement muet", await Js(ca, D + ".paused") == "false" && ca.IsMuted);
            await ShotAsync(name + "_1_pause");
            await Task.Delay(2500);
            var t1 = await Num(ca, F + ".currentTime");
            C("pendant la pause, la vidéo finie n'avance pas", Math.Abs(t1 - t0) < 0.05, $"{t0:0.00} → {t1:0.00}");
            C("… celle de l'iframe non plus", Math.Abs(await NumOf(fr, G + ".currentTime") - g0) < 0.05);
            C("pendant la pause, le direct continue", await Num(ca, D + ".currentTime") > l0 + 1);

            ResumePrayerPause();
            await Task.Delay(800);
            var t2 = await Num(ca, F + ".currentTime");
            C("reprise : la vidéo finie rejoue, l'onglet retrouve son son", await Js(ca, F + ".paused") == "false" && !ca.IsMuted);
            C("… au même moment (±1 s)", Math.Abs(t2 - t0) <= 1, $"pause à {t0:0.00}, reprise à {t2:0.00}");
            var g2 = await NumOf(fr, G + ".currentTime");
            C("… la vidéo de l'iframe rejoue au même moment (±1 s)", await Run(fr, G + ".paused") == "false" && Math.Abs(g2 - g0) <= 1, $"{g0:0.00} → {g2:0.00}");
            await Task.Delay(1200);
            C("… puis elle avance", await Num(ca, F + ".currentTime") > t2 + 0.5);
            C("le direct joue toujours", await Js(ca, D + ".paused") == "false");
            C("bulle « Revenir au direct » proposée (2 vidéos reprises, 1 direct)", lastPrayerResume == (2, 1) && lastToolMessage == "Son remis", lastPrayerResume.ToString());
            await ShotAsync(name + "_2_reprise");
            await PrayerBackToLive(new List<BrowserTab> { a });
            C("« Revenir au direct » : seul le direct répond, la vidéo finie n'est pas déplacée", lastToolMessage == "Direct" && await Js(ca, D + ".paused") == "false" && await Num(ca, F + ".currentTime") < 10);

            // vidéo relancée à la main pendant la pause : jamais ramenée en arrière
            ca.IsMuted = false; a.Audio = true;
            StartPrayerPause(); await Task.Delay(2600);
            C("2e pause : la vidéo finie est de nouveau en pause", await Js(ca, F + ".paused") == "true");
            await Js(ca, F + ".play()");
            await Task.Delay(1500);
            var t3 = await Num(ca, F + ".currentTime");
            ResumePrayerPause(); await Task.Delay(800);
            C("vidéo relancée à la main pendant la pause : pas ramenée en arrière", await Num(ca, F + ".currentTime") >= t3 && await Js(ca, F + ".paused") == "false", $"{t3:0.00}");

            // ---- Perf P1 : une vidéo lancée PENDANT la pause (récitation d'Al-Kahf pendant Jumu'a) : muette, jamais figée
            ca.IsMuted = false; a.Audio = true;
            StartPrayerPause(); await Task.Delay(2600);
            await NewTab(new Uri(Path.Combine(ShotsDir, "pp2.html")).AbsoluteUri);
            var b = Cur; var cb = b.View.CoreWebView2;
            await Wait(async () => await Num(cb, F + ".readyState") >= 2, 8000); // page chargée, vidéo prête
            cb.IsMuted = false;
            // comme un clic de l'utilisateur sur « Lecture » (geste utilisateur, sinon Chromium peut refuser play())
            var pr = await cb.CallDevToolsProtocolMethodAsync("Runtime.evaluate", "{\"expression\":\"document.getElementById('f').play().then(()=>'ok',e=>e.name+': '+e.message)\",\"userGesture\":true,\"awaitPromise\":true,\"returnByValue\":true}");
            C("lecture lancée par l'utilisateur pendant la pause", pr.Contains("\"ok\""), pr);
            await Wait(async () => await Num(cb, F + ".currentTime") > 0.5, 5000);
            C("lancée pendant la pause : elle joue", await Num(cb, F + ".currentTime") > 0.5, await Js(cb, "[" + F + ".paused," + F + ".currentTime," + F + ".readyState,String(" + F + ".error&&" + F + ".error.code),document.visibilityState].join()"));
            b.Audio = true; PrayerMute(b); // ce que fait IsDocumentPlayingAudioChanged quand l'onglet se met à jouer
            await Task.Delay(2600);
            var b0 = await Num(cb, F + ".currentTime");
            C("lancée pendant la pause : l'onglet est muet", cb.IsMuted && prayerMuted.Contains(b));
            C("… mais la vidéo n'est pas mise en pause", await Js(cb, F + ".paused") == "false" && await Js(cb, F + ".dataset.lbPrayer === undefined") == "true" && !prayerHeld.ContainsKey(b), "t=" + b0.ToString("0.0"));
            await Task.Delay(1200);
            C("… elle avance", await Num(cb, F + ".currentTime") > b0 + 0.5);
            await ShotAsync(name + "_3_lancee_pendant");
            ResumePrayerPause(); await Task.Delay(800);
            C("reprise : elle retrouve son son et continue", !cb.IsMuted && await Js(cb, F + ".paused") == "false");
            CloseTab(tabs.IndexOf(b)); await Task.Delay(300);

            // ---- Perf P1 : onglet sorti dans sa propre fenêtre (hors écran)
            SelectTab(tabs.IndexOf(a)); await Task.Delay(300);
            await NewTab(new Uri(Path.Combine(ShotsDir, "pp3.html")).AbsoluteUri);
            var w3 = Cur; var cw = w3.View.CoreWebView2;
            await Wait(async () => await Num(cw, F + ".currentTime") > 1);
            DetachTab(tabs.IndexOf(w3), new Point(-3800, -3800)); await Task.Delay(1500);
            var win = detached.FirstOrDefault(z => z.Tab == w3);
            C("onglet sorti dans sa fenêtre, sa vidéo joue", win != null && !tabs.Contains(w3) && await Js(cw, F + ".paused") == "false");
            cw.IsMuted = false; w3.Audio = true;
            StartPrayerPause(); await Task.Delay(2600);
            C("pause prière : la fenêtre détachée est muette", cw.IsMuted && prayerMuted.Contains(w3));
            C("… et sa vidéo est en pause à sa place", await Js(cw, F + ".paused") == "true" && prayerHeld.TryGetValue(w3, out var hw) && hw.Held == 1);
            var w0 = await Num(cw, F + ".currentTime");
            ResumePrayerPause(); await Task.Delay(800);
            C("reprise : la fenêtre détachée retrouve son son et sa vidéo au même moment", !cw.IsMuted && await Js(cw, F + ".paused") == "false" && Math.Abs(await Num(cw, F + ".currentTime") - w0) <= 1);
            win?.Close(); await Task.Delay(500);

            C("message de reprise : textes en français", PausePriere.ResumeText(2, 1, 1) == "2 onglets ont retrouvé leur son, 1 vidéo reprend là où tu l’avais laissée, le direct a continué sans toi.", PausePriere.ResumeText(2, 1, 1));
        }
        catch (Exception ex) { C("test pause prière sans exception", false, ex.Message); }
        File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r);
    }
}
