// Passe « Inégalable », lot 3 · test hors écran « continuites » : C7 (apparitions depuis le bouton), C8 (cascade de l'accueil),
// C9 (chiffres qui roulent) et M2 (fin de Bulle Focus). Le temps des animations natives est simulé (Anim.Figer / Avancer) ;
// celui des pages est posé à la main (document.getAnimations(), currentTime). Chaque mouvement est filmé image par image
// (une image toutes les 16 ms) dans <ShotsDir>/continuites, avec films.txt pour planches.py. Mesures en temps réel à la fin.
// Rien ne sort du PC : la page web de la carte QR est servie par le test lui-même (exemple.test).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using LiteCore;
using Microsoft.Web.WebView2.Core;

partial class BrowserForm
{
    async Task ContinuitesTest(string name)
    {
        var r = new List<string>();
        void Save() { try { File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r); } catch { } }
        void C(string what, bool ok, string d = "") { r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : "")); Save(); }
        void I(string what) { r.Add("INFO  " + what); Save(); }
        var dir = Path.Combine(ShotsDir, "continuites");
        Directory.CreateDirectory(dir);
        var films = new List<string>();
        void Film(string mv, int n) { films.Add($"{mv} {n}"); File.WriteAllLines(Path.Combine(dir, "films.txt"), films); }
        async Task<string> Js(CoreWebView2 c, string s) { if (c == null) return ""; var p = c.ExecuteScriptAsync(s); return await Task.WhenAny(p, Task.Delay(5000)) == p ? p.Result.Trim('"') : ""; }
        async Task Until(Func<bool> f, int ms) { var w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms && !f()) await Task.Delay(10); }
        static void Alpha(Graphics g, Image im, int x, int y, double a)
        {
            using var ia = new ImageAttributes();
            ia.SetColorMatrix(new ColorMatrix { Matrix33 = (float)Math.Clamp(a, 0, 1) });
            g.DrawImage(im, new Rectangle(x, y, im.Width, im.Height), 0, 0, im.Width, im.Height, GraphicsUnit.Pixel, ia);
        }
        static double Op(Control c) => c is Form f ? f.Opacity : c is ToolStripDropDown d ? d.Opacity : 1;

        // fond : la fenêtre telle quelle (sans fenêtre flottante), prise avant l'ouverture
        Bitmap fond = null;
        async Task Fond()
        {
            fond?.Dispose();
            var f = Path.Combine(dir, "_fond.png");
            await ShotAsync(null, f);
            using (var tmp = Image.FromFile(f)) fond = new Bitmap(tmp);
            File.Delete(f);
        }
        // une image : le fond, la vraie fenêtre à son opacité, puis ce que montre le fantôme ; zone en coordonnées de l'écran
        void Cadre(Control cible, Rectangle zone, string mv, int f)
        {
            using var img = new Bitmap(zone.Width, zone.Height);
            using (var g = Graphics.FromImage(img))
            {
                g.Clear(theme.Strip);
                if (fond != null) g.DrawImage(fond, Left - zone.X, Top - zone.Y);
                if (cible.Visible && Op(cible) > 0)
                {
                    using var cb = new Bitmap(cible.Width, cible.Height);
                    cible.DrawToBitmap(cb, new Rectangle(Point.Empty, cible.Size));
                    Alpha(g, cb, cible.Left - zone.X, cible.Top - zone.Y, Op(cible));
                }
                using var gh = Apparition.Image(cible);
                if (gh != null) { var b = Apparition.Bornes(cible); Alpha(g, gh, b.X - zone.X, b.Y - zone.Y, Apparition.Montre(cible).A); }
            }
            img.Save(Path.Combine(dir, $"{mv}_{f:000}.png"));
        }
        // filme une ouverture ou une fermeture : image 0, puis toutes les 16 ms simulées jusqu'à l'arrêt
        int Filmer(Control cible, Rectangle zone, string mv, List<(float A, float S, double Op)> suivi = null)
        {
            int f = 0;
            suivi?.Add((Apparition.Montre(cible).A, Apparition.Montre(cible).S, Op(cible)));
            Cadre(cible, zone, mv, f);
            while (f < 20)
            {
                Anim.Avancer(16); f++;
                suivi?.Add((Apparition.Montre(cible).A, Apparition.Montre(cible).S, Op(cible)));
                Cadre(cible, zone, mv, f);
                if (!Apparition.EnCours(cible)) break;
            }
            Film(mv, f + 1);
            return f;
        }
        Rectangle Zone(Rectangle b, int marge) => Rectangle.Inflate(b, marge, marge);

        bool omniAvant = omniTest;
        try
        {
            Apparition.PireImageMs = 0; Apparition.Images = 0;
            // ================= C7 : la palette =================
            await NewTab(HomeUrl);
            await Task.Delay(800);
            omniTest = true;
            await Fond();
            Anim.Figer();
            OpenPalette();
            await Until(() => omni.Visible, 2000);
            C("palette (F2) : la vraie fenêtre est là tout de suite (cliquable), transparente, le fantôme part de 0,96",
                omni.Visible && omni.Opacity == 0 && Apparition.Ouvre(omni) && Math.Abs(Apparition.Montre(omni).S - .96f) < .001f && Apparition.Montre(omni).A == 0,
                $"opacité {omni.Opacity} · fantôme {Apparition.Montre(omni)}");
            var zp = Zone(Rectangle.Union(omni.Bounds, addr.RectangleToScreen(addr.ClientRectangle)), 40);
            var suivi = new List<(float A, float S, double Op)>();
            int fp = Filmer(omni, zp, "C7_palette", suivi);
            C("palette : 180 ms, opacité et échelle montent ensemble, puis la vraie fenêtre reprend (opacité 1, fantôme parti)",
                fp * 16 is >= 176 and <= 192 && omni.Opacity == 1 && !Apparition.EnCours(omni) && suivi.Zip(suivi.Skip(1)).All(p => p.Second.A >= p.First.A - 1e-4 && p.Second.S >= p.First.S - 1e-4),
                $"{fp * 16} ms · " + string.Join(" ", suivi.Take(6).Select(s => $"{s.A:0.00}/{s.S:0.000}")));
            C("… courbe (0.23, 1, 0.32, 1) : à 35 ms déjà plus de la moitié", suivi.Count > 3 && suivi[2].A > .5f, $"{suivi.ElementAtOrDefault(2).A:0.00} à 32 ms");
            // taper ensuite : la palette ne s'anime plus
            addr.Box.Text = ">ca";
            await Task.Delay(50);
            C("palette : taper ne rejoue rien (aucune apparition en cours)", omni.Visible && !Apparition.EnCours(omni) && omni.Opacity == 1);
            // fermeture : 120 ms, opacité seule
            HideOmni();
            var sf = new List<(float A, float S, double Op)>();
            int ff = Filmer(omni, zp, "C7_palette_fermeture", sf);
            C("palette fermée (Échap) : cachée tout de suite, son image s'efface en 120 ms, opacité seule (échelle 1)",
                !omni.Visible && ff * 16 is >= 112 and <= 128 && sf.All(s => s.S == 1) && sf[^1].A == 0, $"{ff * 16} ms · " + string.Join(" ", sf.Take(5).Select(s => $"{s.A:0.00}")));

            // Échap pendant l'ouverture : la fermeture repart de l'état courant
            addr.Box.Text = ""; // F2 remet « > » : le texte doit changer pour rouvrir
            OpenPalette();
            await Until(() => omni.Visible, 2000);
            Anim.Avancer(48);
            var mi = Apparition.Montre(omni);
            HideOmni();
            var apres = Apparition.Montre(omni);
            Anim.Avancer(16);
            var apres16 = Apparition.Montre(omni);
            C("Échap pendant l'ouverture : repart de l'opacité et de l'échelle du moment (pas de saut), puis s'efface",
                Math.Abs(apres.A - mi.A) < .001f && apres.S == mi.S && apres16.A < mi.A && apres16.S == mi.S && !omni.Visible,
                $"{mi.A:0.00}/{mi.S:0.000} → {apres.A:0.00}/{apres.S:0.000} → {apres16.A:0.00}/{apres16.S:0.000}");
            for (int i = 0; i < 12 && Apparition.EnCours(omni); i++) Anim.Avancer(16);
            // taper pendant l'ouverture : l'état final tout de suite
            addr.Box.Text = "";
            OpenPalette();
            await Until(() => omni.Visible, 2000);
            Anim.Avancer(32);
            addr.Box.Text = ">cap";
            await Task.Delay(50);
            C("frappe pendant l'ouverture : la palette se pose aussitôt (opacité 1, fantôme parti)", omni.Visible && omni.Opacity == 1 && !Apparition.EnCours(omni), $"visible {omni.Visible} · opacité {omni.Opacity} · en cours {Apparition.EnCours(omni)} · lignes {omni.Rows.Count} · « {addr.Box.Text} »");
            // suggestions ordinaires (on tape une adresse) : jamais animées
            addr.Box.Text = "exem";
            await Task.Delay(50);
            C("suggestions d'adresse : pas de mouvement (Raycast : rien ne bouge pendant qu'on tape)", !Apparition.EnCours(omni) && (!omni.Visible || omni.Opacity == 1));
            HideOmni();
            for (int i = 0; i < 12 && Apparition.EnCours(omni); i++) Anim.Avancer(16);
            addr.Box.Text = "";

            // ================= C7 : le menu « … » =================
            await Fond();
            ShowMenu();
            await Until(() => lastMenu is { Visible: true }, 2000);
            var menu = lastMenu;
            C("menu « … » : apparition en cours, origine sur le haut (le bouton est au-dessus)", menu != null && Apparition.Ouvre(menu) && menu.Opacity == 0,
                $"bornes {menu?.Bounds} · bouton {menuBtn.RectangleToScreen(menuBtn.ClientRectangle)}");
            var zm = Zone(menu.Bounds, 30); // hors écran, Windows ramène le menu sur l'écran : loin de son bouton
            var sm = new List<(float A, float S, double Op)>();
            int fm = Filmer(menu, zm, "C7_menu", sm);
            C("menu : 180 ms puis opacité 1", fm * 16 is >= 176 and <= 192 && menu.Opacity == 1 && sm[0].S < .97f, $"{fm * 16} ms");
            menu.Close();
            var smf = new List<(float A, float S, double Op)>();
            int fmf = Filmer(menu, zm, "C7_menu_fermeture", smf);
            C("menu fermé : 120 ms, opacité seule", fmf * 16 is >= 112 and <= 128 && smf.All(s => s.S == 1), $"{fmf * 16} ms");

            // ================= C7 : la carte d'onglet =================
            await Fond();
            ShowTabCard(0);
            var tb = strip.RectangleToScreen(strip.TabBounds(0));
            C("carte d'onglet : naît de son onglet (origine en haut, sous l'onglet)", tabCard is { Visible: true } && Apparition.Ouvre(tabCard),
                $"carte {tabCard?.Bounds} · onglet {tb}");
            var zt = Zone(Rectangle.Union(tabCard.Bounds, tb), 30);
            int ft = Filmer(tabCard, zt, "C7_carte_onglet");
            C("carte d'onglet : 180 ms puis opacité 1", ft * 16 is >= 176 and <= 192 && tabCard.Opacity == 1, $"{ft * 16} ms");
            TabHover(-1);
            int ftf = Filmer(tabCard, zt, "C7_carte_onglet_fermeture");
            C("carte d'onglet fermée : cachée tout de suite, image effacée en 120 ms", !tabCard.Visible && ftf * 16 is >= 112 and <= 128, $"{ftf * 16} ms");
            Anim.Liberer();

            // ================= C7 : la carte QR (page servie par le test) =================
            await NewTab("about:blank");
            var cq = Core;
            cq.AddWebResourceRequestedFilter("https://exemple.test/*", CoreWebView2WebResourceContext.All);
            cq.WebResourceRequested += (_, e) =>
            {
                if (!e.Request.Uri.StartsWith("https://exemple.test/", StringComparison.OrdinalIgnoreCase)) return;
                var html = "<!doctype html><meta charset=utf-8><title>Exemple</title><body style=\"background:#101214;color:#E6E2DA;font:16px Figtree,sans-serif;padding:40px\"><h1>Une page d'essai</h1><p>Servie par le test, rien ne sort du PC.</p>";
                e.Response = cq.Environment.CreateWebResourceResponse(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(html)), 200, "OK", "Content-Type: text/html; charset=utf-8");
            };
            cq.Navigate("https://exemple.test/page");
            for (int i = 0; i < 100 && (Cur.Loading || cq.Source != "https://exemple.test/page"); i++) await Task.Delay(50);
            await Task.Delay(300);
            UpdateUi();
            await Fond();
            Anim.Figer();
            ToggleQrCard();
            var qb = addr.Qr.RectangleToScreen(addr.Qr.ClientRectangle);
            C("carte QR : naît de l'icône QR (vraie carte posée, transparente)", qrCard is { Visible: true } && Apparition.Ouvre(qrCard) && qrCard.Opacity == 0, $"carte {qrCard?.Bounds} · icône {qb}");
            var zq = Zone(Rectangle.Union(qrCard.Bounds, qb), 30);
            Anim.Avancer(48);
            var qm = Apparition.Montre(qrCard);
            QrEscape();
            var qa = Apparition.Montre(qrCard);
            C("carte QR : Échap pendant l'ouverture, la fermeture part de l'état courant", !qrCard.Visible && Math.Abs(qa.A - qm.A) < .001f && qa.S == qm.S, $"{qm.A:0.00}/{qm.S:0.000} → {qa.A:0.00}/{qa.S:0.000}");
            for (int i = 0; i < 12 && Apparition.EnCours(qrCard); i++) Anim.Avancer(16);
            ToggleQrCard();
            int fq = Filmer(qrCard, zq, "C7_qr");
            C("carte QR : 180 ms puis opacité 1", fq * 16 is >= 176 and <= 192 && qrCard.Opacity == 1, $"{fq * 16} ms");
            HideQrCard(true);
            int fqf = Filmer(qrCard, zq, "C7_qr_fermeture");
            C("carte QR fermée : 120 ms, opacité seule", !qrCard.Visible && fqf * 16 is >= 112 and <= 128, $"{fqf * 16} ms");

            // réduire les animations : fondu de 120 ms de la vraie fenêtre, sans échelle ni fantôme
            Anim.Force(false);
            ToggleQrCard();
            bool fantome0 = Apparition.Image(qrCard) != null;
            Anim.Avancer(48); double o48 = qrCard.Opacity;
            Anim.Avancer(80); double o128 = qrCard.Opacity;
            C("réduire les animations : fondu de 120 ms, sans échelle", !fantome0 && o48 > 0 && o48 < 1 && o128 == 1, $"{o48:0.00} à 48 ms, {o128:0.00} à 128 ms");
            HideQrCard(true);
            for (int i = 0; i < 12 && Apparition.EnCours(qrCard); i++) Anim.Avancer(16);
            Anim.Force(null);
            Anim.Liberer();
            I($"apparitions : {Apparition.Images} images de fantôme, la plus longue {Apparition.PireImageMs:0.00} ms (copie à l'échelle + mise à l'écran)");

            // ---- mesure : redimensionner la fenêtre à chaque image (l'autre façon de faire une échelle) coûte combien ?
            ShowMenu();
            await Until(() => lastMenu is { Visible: true } && !Apparition.EnCours(lastMenu), 2000);
            await Task.Delay(250);
            var mm = lastMenu; var b0 = mm.Bounds; var cout = new List<double>();
            for (int k = 0; k < 12; k++)
            {
                float s = .96f + .04f * k / 11f; var sw = Stopwatch.StartNew();
                mm.Bounds = new Rectangle(b0.X, b0.Y, (int)(b0.Width * s), (int)(b0.Height * s)); mm.Update();
                cout.Add(sw.Elapsed.TotalMilliseconds);
            }
            mm.Bounds = b0;
            I($"échelle par redimensionnement du menu (refusée) : {cout.Average():0.00} ms par image en moyenne, {cout.Max():0.00} ms au pire, et les lignes sont coupées au lieu de rétrécir");
            mm.Close();
            await Task.Delay(300);

            // budget réel : la palette en vrai temps, écarts entre deux images de l'horloge
            var stamps = new List<double>(); var swp = Stopwatch.StartNew();
            addr.Box.Text = "";
            OpenPalette();
            await Until(() => omni.Visible, 2000);
            Anim.Mouvoir("mesure-c7", _ => { stamps.Add(swp.Elapsed.TotalMilliseconds); return Apparition.EnCours(omni); });
            await Task.Delay(400);
            var gaps = stamps.Zip(stamps.Skip(1), (a, b) => b - a).ToList();
            C("palette en temps réel : aucune image au-delà de 32 ms", gaps.Count >= 5 && gaps.Max() <= 32, $"{gaps.Count} écarts · max {gaps.DefaultIfEmpty().Max():0.0} ms · médian {gaps.OrderBy(x => x).ElementAtOrDefault(gaps.Count / 2):0.0} ms");
            HideOmni();
            await Task.Delay(300);
            addr.Box.Text = "";
            omniTest = omniAvant;

            // ================= C8 : la cascade de l'accueil =================
            await NewTab(HomeUrl);
            var home = Core;
            for (int i = 0; i < 80 && await Js(home, "document.readyState") != "complete"; i++) await Task.Delay(25);
            await Js(home, "localStorage.removeItem('lb.introJour'); 'ok'");
            home.Reload();
            string nr = "0";
            for (int i = 0; i < 200 && nr == "0"; i++) { nr = await Js(home, "String(document.querySelectorAll('.rise').length)"); if (nr == "0") await Task.Delay(5); }
            var c8 = await Js(home, "(() => { const r = [...document.querySelectorAll('.rise')], an = r.flatMap(e => e.getAnimations()).filter(a => a.animationName === 'rise'); an.forEach(a => a.pause());"
                + " const t = an.map(a => a.effect.getComputedTiming()); return JSON.stringify({ n: r.length, champ: !!document.querySelector('.search.rise, #q.rise'), now: !!document.querySelector('#now.rise'),"
                + " focus: document.activeElement && document.activeElement.id, fin: Math.max(...t.map(x => x.delay + x.duration)), dur: t[0] && t[0].duration, ecart: t.length > 1 ? t[1].delay - t[0].delay : 0,"
                + " dy: getComputedStyle(r[0]).getPropertyValue('--i') }); })()");
            C("cascade (1re ouverture du jour) : 4 cartes au plus, ni le champ de recherche ni « Maintenant »", c8.Contains("\\\"champ\\\":false") && c8.Contains("\\\"now\\\":false") && int.TryParse(nr, out var nc) && nc is >= 1 and <= 4, c8);
            C("… 220 ms chacune, 30 ms d'écart, 310 ms en tout au plus", c8.Contains("\\\"dur\\\":220") && (c8.Contains("\\\"ecart\\\":30") || nr == "1") && System.Text.RegularExpressions.Regex.Match(c8, @"fin\\"":(\d+)") is var mf && mf.Success && int.Parse(mf.Groups[1].Value) <= 310, c8);
            C("… le champ de recherche a le focus dès la première image", c8.Contains("\\\"focus\\\":\\\"q\\\""), c8);
            // planche : la page à t (animations arrêtées et posées à la main)
            var dpr = double.TryParse(await Js(home, "String(devicePixelRatio)"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var dd) ? dd : 1;
            async Task PageImage(CoreWebView2 c, string mv, int f, Rectangle? crop = null)
            {
                using var ms = new MemoryStream();
                await c.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
                ms.Position = 0;
                using var im = Image.FromStream(ms);
                if (crop is Rectangle k)
                {
                    k.Intersect(new Rectangle(Point.Empty, im.Size));
                    using var b = new Bitmap(Math.Max(1, k.Width), Math.Max(1, k.Height));
                    using (var g = Graphics.FromImage(b)) g.DrawImage(im, new Rectangle(Point.Empty, b.Size), k, GraphicsUnit.Pixel);
                    b.Save(Path.Combine(dir, $"{mv}_{f:000}.png"));
                }
                else im.Save(Path.Combine(dir, $"{mv}_{f:000}.png"));
            }
            int n8 = 0;
            for (int t = 0; t <= 320; t += 16, n8++)
            {
                await Js(home, $"document.getAnimations().forEach(a => {{ a.pause(); a.currentTime = {t}; }}); 'ok'");
                await PageImage(home, "C8_cascade", n8);
            }
            Film("C8_cascade", n8);
            // une frappe termine la cascade
            await Js(home, "document.getAnimations().forEach(a => { if (a.animationName === 'rise') { a.currentTime = 40; a.play(); } }); 'ok'");
            var tape = await Js(home, "(() => { const q = document.getElementById('q'); q.dispatchEvent(new KeyboardEvent('keydown', { key: 'a', bubbles: true })); q.value = 'a';"
                + " return [document.querySelectorAll('.rise').length ? [...document.querySelectorAll('.rise')].flatMap(e => e.getAnimations()).filter(a => a.animationName === 'rise' && a.playState !== 'finished').length : 0, document.body.classList.contains('intro'), q.value].join('|'); })()");
            C("une frappe dans le champ termine la cascade (et le champ a reçu la lettre)", tape == "0|false|a", tape);
            await Js(home, "document.getElementById('q').value = ''; 'ok'");
            // même jour : rien
            await NewTab(HomeUrl);
            var h2 = Core;
            for (int i = 0; i < 80 && await Js(h2, "document.readyState") != "complete"; i++) await Task.Delay(25);
            var deux = await Js(h2, "String(document.querySelectorAll('.rise').length)");
            C("2e accueil du même jour : pas de cascade", deux == "0", deux);

            // ================= C9 : les chiffres qui roulent =================
            string cdOk = "false";
            for (int i = 0; i < 160 && cdOk != "true"; i++) { cdOk = await Js(h2, "String(!!(document.getElementById('nowCd') && document.getElementById('nowCd').__t))"); if (cdOk != "true") await Task.Delay(50); }
            await Task.Delay(1500); // l'arc déjà posé finit son fondu
            var roule = await Js(h2, "(() => { clearTimeout(cdTimer); cdTimer = 0; const e = document.getElementById('nowCd'), t = e.__t, i = t.search(/\\d(?=\\D*$)/); const n = t.slice(0, i) + ((+t[i] + 9) % 10) + t.slice(i + 1);"
                + " setCd(e, n); const r = e.querySelectorAll('.roll'); const an = e.getAnimations({ subtree: true }).filter(a => (a.animationName || '').startsWith('roll'));"
                + " const b = e.getBoundingClientRect(); window.__cd = [b.left, b.top, b.width, b.height];"
                + " return JSON.stringify({ avant: t, apres: n, lu: e.textContent, roll: r.length, old: r[0] && r[0].dataset.o, noms: an.map(a => a.animationName + ':' + a.effect.getTiming().duration).sort() }); })()");
            C("compte à rebours : seul le chiffre qui change roule, le texte lu reste le nouveau", roule.Contains("\\\"roll\\\":1") && System.Text.RegularExpressions.Regex.Match(roule, @"apres\\"":\\""([^\\]*)\\"",\\""lu\\"":\\""([^\\]*)\\""") is var ml && ml.Success && ml.Groups[1].Value == ml.Groups[2].Value, roule);
            C("… 6 px et fondu croisé, 220 ms (l'ancien monte, le nouveau arrive)", roule.Contains("roll-o:220") && roule.Contains("roll:220"), roule);
            var cdr = (await Js(h2, "window.__cd.join(',')")).Split(',').Select(x => double.TryParse(x, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0).ToArray();
            var cropCd = cdr.Length == 4 ? new Rectangle((int)((cdr[0] - 24) * dpr), (int)((cdr[1] - 16) * dpr), (int)((cdr[2] + 48) * dpr), (int)((cdr[3] + 32) * dpr)) : (Rectangle?)null;
            int n9 = 0;
            for (int t = 0; t <= 224; t += 16, n9++)
            {
                await Js(h2, $"document.getAnimations().filter(a => (a.animationName || '').startsWith('roll')).forEach(a => {{ a.pause(); a.currentTime = {t}; }}); 'ok'");
                await PageImage(h2, "C9_compte_a_rebours", n9, cropCd);
            }
            Film("C9_compte_a_rebours", n9);
            // pubs bloquées
            var pubs = await Js(h2, "(() => { document.getElementById('stats').hidden = false; const e = document.getElementById('stB'); setRoll(e, '1\u202f234', t => t); setRoll(e, '1\u202f235', t => t);"
                + " const b = document.getElementById('stats').getBoundingClientRect(); window.__st = [b.left, b.top, b.width, b.height];"
                + " return e.querySelectorAll('.roll').length + '|' + e.textContent.replace(/\\u202f/g, ' ') + '|' + (e.querySelector('.roll') || {}).dataset?.o; })()");
            C("pubs bloquées : seul le dernier chiffre roule (1 234 → 1 235)", pubs == "1|1 235|4", pubs);
            var str = (await Js(h2, "window.__st.join(',')")).Split(',').Select(x => double.TryParse(x, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0).ToArray();
            var cropSt = str.Length == 4 ? new Rectangle((int)((str[0] - 12) * dpr), (int)((str[1] - 12) * dpr), (int)(Math.Min(str[2], 420) * dpr), (int)((str[3] + 24) * dpr)) : (Rectangle?)null;
            int n9b = 0;
            for (int t = 0; t <= 224; t += 16, n9b++)
            {
                await Js(h2, $"document.getAnimations().filter(a => (a.animationName || '').startsWith('roll')).forEach(a => {{ a.pause(); a.currentTime = {t}; }}); 'ok'");
                await PageImage(h2, "C9_pubs", n9b, cropSt);
            }
            Film("C9_pubs", n9b);
            // réduire les animations : changement direct
            await h2.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia", "{\"features\":[{\"name\":\"prefers-reduced-motion\",\"value\":\"reduce\"}]}");
            var rm = await Js(h2, "(() => { const e = document.getElementById('stB'); setRoll(e, '1\u202f236', t => t); return String(e.querySelectorAll('.roll').length); })()");
            await h2.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia", "{\"features\":[]}");
            C("réduire les animations : le chiffre change sans rouler", rm == "0", rm);

            // temps restant de la Bulle Focus (page de la porte)
            StartFocus(25);
            await NewTab(FocusUrl + "#" + Uri.EscapeDataString("https://www.youtube.com/"));
            var fp2 = Core;
            for (int i = 0; i < 80 && await Js(fp2, "document.readyState") != "complete"; i++) await Task.Delay(25);
            await Task.Delay(400);
            var fl = await Js(fp2, "(() => { clearInterval(timer); timer = 0; setLeft('25 min'); setLeft('24 min'); const e = document.getElementById('left'), r = e.querySelectorAll('.roll');"
                + " const b = e.getBoundingClientRect(); window.__l = [b.left, b.top, b.width, b.height]; return r.length + '|' + e.textContent.replace(/\\u00a0/g, ' ') + '|' + (r[0] ? r[0].dataset.o : ''); })()");
            C("porte de la Bulle Focus : « 25 min » → « 24 min », seul le 5 → 4 roule", fl == "1|24 min|5", fl);
            var lr = (await Js(fp2, "window.__l.join(',')")).Split(',').Select(x => double.TryParse(x, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0).ToArray();
            var cropL = lr.Length == 4 ? new Rectangle((int)((lr[0] - 16) * dpr), (int)((lr[1] - 16) * dpr), (int)(Math.Min(lr[2], 260) * dpr + 32 * dpr), (int)((lr[3] + 32) * dpr)) : (Rectangle?)null;
            int n9c = 0;
            for (int t = 0; t <= 224; t += 16, n9c++)
            {
                await Js(fp2, $"document.getAnimations().filter(a => (a.animationName || '').startsWith('roll')).forEach(a => {{ a.pause(); a.currentTime = {t}; }}); 'ok'");
                await PageImage(fp2, "C9_focus_reste", n9c, cropL);
            }
            Film("C9_focus_reste", n9c);
            StopFocus();
            await Task.Delay(300);
            SelectTab(tabs.IndexOf(tabs.First(t => t.View.CoreWebView2 == h2)));
            await Task.Delay(400);

            // ================= M2 : fin de Bulle Focus =================
            var tacheAvant = (dayTask, dayDone, dayDate);
            dayTask = "Finir le rapport"; dayDone = false; dayDate = TacheDuJour.DayKey(NuitNow());
            void M2Image(string mv, int f)
            {
                var c = focusChip.Bounds;
                var z = new Rectangle(Math.Max(0, c.Left - 220), 0, Math.Min(toolbar.Width - Math.Max(0, c.Left - 220), c.Width + 300), toolbar.Height);
                using var bmp = new Bitmap(toolbar.Width, toolbar.Height);
                toolbar.DrawToBitmap(bmp, new Rectangle(Point.Empty, toolbar.Size));
                using var cut = new Bitmap(z.Width, z.Height);
                using (var g = Graphics.FromImage(cut)) g.DrawImage(bmp, new Rectangle(Point.Empty, z.Size), z, GraphicsUnit.Pixel);
                cut.Save(Path.Combine(dir, $"{mv}_{f:000}.png"));
            }
            StartFocus(25);
            await Task.Delay(200);
            focusStartedAt = DateTime.Now.AddMinutes(-25); // 25 min tenues
            lastToolMessage = null;
            Anim.Figer();
            StopFocus(finished: true);
            C("M2 : la pastille dit la durée réellement tenue, vide au départ, texte pas encore écrit",
                focusChip.Visible && focusChip.Text == "25 min tenues" && focusChip.Pour == 0 && focusChip.Ecrit == 0 && lastToolMessage == null, $"« {focusChip.Text} » · {focusChip.Pour:0.00} / {focusChip.Ecrit:0.00} · visible {focusChip.Visible}");
            var m2 = new List<(int Ms, float P, float E, bool Msg)>();
            int f2 = 0; M2Image("M2_fin_bulle", 0); m2.Add((0, focusChip.Pour, focusChip.Ecrit, lastToolMessage != null));
            while (f2 < 80 && lastToolMessage == null) { Anim.Avancer(16); f2++; M2Image("M2_fin_bulle", f2); m2.Add((f2 * 16, focusChip.Pour, focusChip.Ecrit, lastToolMessage != null)); }
            for (int k = 0; k < 4; k++) { Anim.Avancer(16); f2++; M2Image("M2_fin_bulle", f2); }
            Film("M2_fin_bulle", f2 + 1);
            var at = (Func<int, (int Ms, float P, float E, bool Msg)>)(ms => m2.LastOrDefault(x => x.Ms <= ms));
            C("M2 : la pastille se remplit d'abord (250 ms : plus de la moitié, rien d'écrit)", at(256).P > .5f && at(256).E == 0, $"{at(256).P:0.00} / {at(256).E:0.00}");
            C("… pleine à 500 ms, puis « 25 min tenues » s'écrit (704 ms : en cours, 900 ms : écrit)", at(512).P == 1 && at(704).E > 0 && at(704).E < 1 && at(912).E == 1, $"{at(704).E:0.00}");
            int propose = m2.FirstOrDefault(x => x.Msg).Ms;
            C("… puis la proposition arrive, à 1,2 s (pas avant)", propose is >= 1200 and <= 1216 && lastToolMessage == "Bulle Focus terminée" && toolToast?.ButtonText == "Cocher ta tâche du jour ?", $"à {propose} ms · « {toolToast?.ButtonText} »");
            C("… une seule fois par bulle", !FocusFinPreparer(TimeSpan.FromMinutes(25)));
            Anim.Liberer();
            await Until(() => !FocusFinEnCours, FocusFin.Garder + 1500);
            C("… la pastille s'en va 3 s plus tard (plus rien ne tourne)", !FocusFinEnCours && !focusChip.Visible && Anim.Running == 0, $"en cours {FocusFinEnCours} · visible {focusChip.Visible} · animations {Anim.Running}");

            // M1 en cours : M2 attend la fin du recueil
            StartFocus(25); await Task.Delay(100);
            focusStartedAt = DateTime.Now.AddMinutes(-25);
            lastToolMessage = null;
            Anim.Figer();
            recueilAnime = true;
            StopFocus(finished: true);
            Anim.Avancer(300);
            bool attend = !focusFinLance && lastToolMessage == null && focusChip.Pour == 0;
            recueilAnime = false;
            Anim.Avancer(16);
            await Task.Delay(50);
            C("recueil (M1) en cours : M2 attend sa fin, puis se joue", attend && focusFinLance && FocusFinEnCours, $"attend {attend} · lancé {focusFinLance}");
            Anim.Avancer(160);
            RecueilLancer(32, _ => { }, () => { }); // le recueil part pendant M2 : M2 se pose aussitôt, la proposition n'est pas perdue
            C("le recueil part pendant M2 : M2 se pose aussitôt (M1 prioritaire), la proposition est faite", !FocusFinEnCours && lastToolMessage == "Bulle Focus terminée", lastToolMessage ?? "(rien)");
            for (int i = 0; i < 4; i++) Anim.Avancer(16);
            Anim.Liberer();

            // réduire les animations : texte direct
            Anim.Force(false);
            StartFocus(25); await Task.Delay(100);
            focusStartedAt = DateTime.Now.AddMinutes(-40);
            lastToolMessage = null;
            StopFocus(finished: true);
            C("réduire les animations : « 40 min tenues » tout de suite, pastille pleine, proposition aussitôt",
                focusChip.Text == "40 min tenues" && focusChip.Pour == 1 && focusChip.Ecrit == 1 && lastToolMessage == "Bulle Focus terminée", $"« {focusChip.Text} » {focusChip.Pour}/{focusChip.Ecrit} · {lastToolMessage}");
            Anim.Force(null);
            FocusFinEffacer();

            // budget réel de M2 : aucune image au-delà de 32 ms
            StartFocus(25); await Task.Delay(100);
            focusStartedAt = DateTime.Now.AddMinutes(-25);
            focusFinImages = new List<double>();
            StopFocus(finished: true);
            await Task.Delay(FocusFin.Proposer + 300);
            var mg = focusFinImages.Zip(focusFinImages.Skip(1), (a, b) => b - a).ToList();
            C("M2 en temps réel : aucune image au-delà de 32 ms", mg.Count >= 30 && mg.Max() <= 32, $"{focusFinImages.Count} images · max {mg.DefaultIfEmpty().Max():0.0} ms · médian {mg.OrderBy(x => x).ElementAtOrDefault(mg.Count / 2):0.0} ms");
            focusFinImages = null;
            FocusFinEffacer();
            (dayTask, dayDone, dayDate) = tacheAvant;
        }
        catch (Exception ex) { C("test continuites sans exception", false, ex.ToString()); }
        finally
        {
            Anim.Force(null);
            Anim.Liberer();
            omniTest = omniAvant;
            recueilAnime = false;
            if (FocusOn) StopFocus();
            FocusFinEffacer();
            fond?.Dispose();
        }
        Save();
    }
}
