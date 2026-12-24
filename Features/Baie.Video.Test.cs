// Vidéos de contrôle de la plongée (hors écran, profil d'essai) : site rapide, site lent, site muet + Échap côté fenêtre.
// La fenêtre est capturée par PrintWindow (rendu complet, sans passer par WebView2 : marche aussi pendant une navigation en attente),
// et la lueur de fin, qui vit dans sa propre fenêtre calque, est recomposée par-dessus avec son opacité du moment.
// Les sites sont servis sur place (aucune requête vers Internet). Images JPEG + temps dans <sorties>/video_<cas>/.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

partial class BrowserForm
{
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

    async Task BaieVideosTest(string name)
    {
        var r = new List<string>();
        void Save() { try { File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r); } catch { } }
        void C(string what, bool ok, string d = "") { r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : "")); Save(); }
        void I(string what) { r.Add("INFO  " + what); Save(); }
        async Task<bool> Until(Func<bool> f, int ms) { var w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { if (f()) return true; await Task.Delay(20); } return f(); }
        JsonElement V(string json) => JsonDocument.Parse(json).RootElement.Clone();

        var favAvant = favorites.ToList(); bool showAvant = showFavBar; var tailleAvant = Size;
        const string page = "<!doctype html><html lang=fr><meta charset=utf-8><title>Exemple</title><body style='margin:0;background:#f4f1ea;color:#222;font:18px sans-serif'><div style='max-width:640px;margin:80px auto'><h1>Exemple</h1><p>Page d'essai servie sur place : elle arrive pendant la plongée.</p><p><a href='#'>Un lien cliquable</a></p></div></body></html>";
        string mode = "rapide"; var tenus = new List<CoreWebView2Deferral>();
        CoreWebView2 core = null;
        async void Servir(object s, CoreWebView2WebResourceRequestedEventArgs e)
        {
            if (mode == "muet") { lock (tenus) tenus.Add(e.GetDeferral()); return; }
            var d = e.GetDeferral();
            if (mode.StartsWith("lent:")) await Task.Delay(int.Parse(mode[5..]));
            try { e.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(page)), 200, "OK", "Content-Type: text/html; charset=utf-8"); } catch { }
            d.Complete();
        }
        void Liberer() { lock (tenus) { foreach (var d in tenus) try { d.Complete(); } catch { } tenus.Clear(); } }

        // ---------- enregistreur : PrintWindow + lueur recomposée, ~30 i/s ----------
        async Task<(int n, double ips)> Filmer(string dossier, int ms, Func<long, Task> pendant)
        {
            Directory.CreateDirectory(dossier);
            foreach (var f in Directory.GetFiles(dossier)) File.Delete(f);
            var jpg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            using var ep = new EncoderParameters(1); ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 86L);
            var w = Stopwatch.StartNew(); int n = 0; bool stop = false;
            var t = new System.Windows.Forms.Timer { Interval = 30 };
            t.Tick += (_, _) =>
            {
                if (stop) return;
                using var bmp = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    var hdc = g.GetHdc(); try { PrintWindow(Handle, hdc, 2); } finally { g.ReleaseHdc(hdc); }
                    if (baieLueur is { Visible: true, Alpha: > 0 } lu)
                    {
                        using var im = lu.Image();
                        if (im != null)
                        {
                            var z = lu.Zone; var cm = new ColorMatrix { Matrix33 = lu.Alpha };
                            using var ia = new ImageAttributes(); ia.SetColorMatrix(cm);
                            g.DrawImage(im, new Rectangle(z.X - Left, z.Y - Top, z.Width, z.Height), 0, 0, z.Width, z.Height, GraphicsUnit.Pixel, ia);
                        }
                    }
                }
                bmp.Save(Path.Combine(dossier, $"{n++:000}.jpg"), jpg, ep);
            };
            t.Start();
            await pendant(0);
            while (w.ElapsedMilliseconds < ms) await Task.Delay(20);
            stop = true; t.Stop(); t.Dispose();
            return (n, n / (w.ElapsedMilliseconds / 1000.0));
        }

        BrowserTab tab = null;
        async Task<bool> Baie() // la baie posée et composée
        {
            if (!IsBaie(core.Source)) { core.Navigate(BaieUrl); await Task.Delay(300); }
            await Until(() => homeReadyFor(tab), 8000);
            for (int k = 0; k < 80; k++) { if (await AccueilJs(core, "String(!!(window.__baie && __baie.vue === 'baie' && !document.body.classList.contains('retour')))") == "true") break; await Task.Delay(100); }
            await Task.Delay(900);
            return await AccueilJs(core, "String(window.__baie && __baie.vue)") == "baie";
        }
        const string clic = "(() => { localStorage.setItem('baie.plongees', '0'); document.querySelector('#lieux .lieu[data-fav=\"0\"]').click(); return 'ok'; })()";
        try
        {
            if (FocusOn) StopFocus();
            showFavBar = false; RefreshFavBar();
            Size = new Size(1440, 900);
            favorites.Clear();
            favorites.AddRange(new (string, string)[] { ("Exemple", "https://example.com/"), ("Wikipédia", "https://fr.wikipedia.org/"), ("Le Monde", "https://www.lemonde.fr/"), ("GitHub", "https://github.com/"),
                ("Twitch", "https://www.twitch.tv/"), ("YouTube", "https://www.youtube.com/"), ("Météo-France", "https://meteofrance.com/"), ("Légifrance", "https://www.legifrance.gouv.fr/") });
            SaveList(favPath, favorites); RefreshFavBar();
            ApplySetting("accueilBaie", V("true"));
            Anim.Force(true);
            await NewTab(); tab = Cur; core = tab.View.CoreWebView2;
            core.AddWebResourceRequestedFilter("https://example.com/*", CoreWebView2WebResourceContext.Document);
            core.WebResourceRequested += Servir;
            C("baie prête", await Baie());

            // 1. site rapide : la page arrive tout de suite, la lueur s'ouvre par-dessus elle
            mode = "rapide"; int l0 = BaieLueurs;
            var v1 = await Filmer(Path.Combine(ShotsDir, "video_rapide"), 1800, async _ => { await Task.Delay(400); await AccueilJs(core, clic); });
            C("vidéo site rapide : la page arrive et la lueur s'ouvre par-dessus", core.Source.StartsWith("https://example.com/") && BaieLueurs == l0 + 1, $"{v1.n} images, {v1.ips:0.0} i/s");
            C("baie prête (retour)", await Baie());

            // 2. site lent (2,5 s) : plongée, « Ouverture de … », puis la page
            mode = "lent:2500";
            var v2 = await Filmer(Path.Combine(ShotsDir, "video_lent"), 4200, async _ => { await Task.Delay(400); await AccueilJs(core, clic); });
            C("vidéo site lent : la page arrive seule", core.Source.StartsWith("https://example.com/"), $"{v2.n} images, {v2.ips:0.0} i/s");
            C("baie prête (retour)", await Baie());

            // 3. site muet : Échap côté fenêtre (même chemin que la touche Échap et Arrêter) au bout de 2,6 s, la baie remonte
            mode = "muet"; bool echap = false;
            var v3 = await Filmer(Path.Combine(ShotsDir, "video_sans_reponse"), 4200, async _ => { await Task.Delay(400); await AccueilJs(core, clic); await Task.Delay(2600); echap = BaieEchap(); });
            Liberer();
            await Task.Delay(400);
            var etat = await AccueilJs(core, "String(!!(window.__baie && !document.body.classList.contains('plonge')))");
            C("vidéo site muet : Échap arrête le chargement, la baie remonte", echap && IsBaie(core.Source) && etat == "true", $"{v3.n} images, {v3.ips:0.0} i/s · {etat}");
        }
        catch (Exception ex) { C("vidéos sans erreur", false, ex.Message); }
        finally
        {
            Liberer();
            if (core != null) core.WebResourceRequested -= Servir;
            Anim.Force(null);
            ApplySetting("accueilBaie", V("false"));
            favorites.Clear(); favorites.AddRange(favAvant); SaveList(favPath, favorites);
            showFavBar = showAvant; RefreshFavBar(); Size = tailleAvant;
            Save();
        }
    }
}
