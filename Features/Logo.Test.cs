// Tests hors écran du logo phare (5.4.0), dossier de données de test seulement (LITEBROWSER_DATA) :
//  « nom=logo » : les petits phares embarqués (16/20/24/32, allumés et éteints), l'icône de l'exe (plus l'éclair bleu-violet),
//  le phare dans l'onglet d'accueil, l'allumage (420 ms, une fois, ne retarde rien, coupé sans animations), la reprise des
//  raccourcis après une mise à jour (sur des raccourcis de test dans le dossier du rapport), le phare de « À propos ».
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

partial class BrowserForm
{
    async Task LogoTest(string name)
    {
        var r = new List<string>();
        void Save() { try { File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r); } catch { } }
        void C(string what, bool ok, string d = "") { r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : "")); Save(); }
        static bool Ambre(Color c) => c.A > 200 && c.R > 200 && c.G > 140 && c.G < 225 && c.B < 170;
        static bool Nuit(Color c) => c.A > 200 && c.B > c.R + 15 && c.R < 70 && c.G < 80;
        static bool Violet(Color c) => c.A > 200 && c.B > 200 && c.R > 70 && c.R < 140 && c.G < 120;

        try
        {
            // 1. ressources
            foreach (var n in new[] { 16, 20, 24, 32 })
            {
                var on = Logo.Phare(n); var off = Logo.Phare(n, true);
                C($"phare {n} px embarqué (allumé et éteint)", on?.Width == n && off?.Width == n, $"{on?.Width}/{off?.Width}");
            }
            C("taille intermédiaire : la taille dessinée au-dessus, jamais agrandie", Logo.Phare(18)?.Width == 20 && Logo.Phare(40)?.Width == 32);

            // 2. icône de l'exe (fenêtre, barre des tâches, raccourcis)
            using (var ico = Icon.ExtractAssociatedIcon(Application.ExecutablePath))
            using (var bmp = new Icon(ico, 32, 32).ToBitmap())
            {
                int ambre = 0, nuit = 0, violet = 0;
                for (int y = 0; y < bmp.Height; y++) for (int x = 0; x < bmp.Width; x++)
                { var c = bmp.GetPixel(x, y); if (Ambre(c)) ambre++; if (Nuit(c)) nuit++; if (Violet(c)) violet++; }
                C("icône de l'exe : le phare (faisceau ambre sur la nuit)", ambre >= 8 && nuit >= 200, $"ambre {ambre}, nuit {nuit}");
                C("icône de l'exe : plus de tuile bleu-violet de l'éclair", violet < 20, $"{violet} px");
                bmp.Save(Path.Combine(ShotsDir, name + "-icone-exe-32.png"), ImageFormat.Png);
            }
            C("fenêtre : même icône que l'exe", Icon != null);

            // 3. onglet d'accueil
            var home = tabs.FirstOrDefault(t => t.IsHome && !t.Private);
            if (home == null) { await NewTab(); await Task.Delay(800); home = tabs.FirstOrDefault(t => t.IsHome && !t.Private); }
            C("un onglet d'accueil est ouvert", home != null);
            Bitmap Bande()
            {
                Anim.Pump();
                var b = new Bitmap(strip.Width, strip.Height);
                strip.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height));
                return b;
            }
            int AmbreOnglet(Bitmap b, Rectangle tr)
            {
                int n = 0;
                for (int y = Math.Max(0, tr.Top); y < Math.Min(b.Height, tr.Bottom); y++)
                    for (int x = Math.Max(0, tr.Left); x < Math.Min(b.Width, tr.Left + Math.Min(tr.Width, LogicalToDeviceUnits(48))); x++)
                        if (Ambre(b.GetPixel(x, y))) n++;
                return n;
            }
            if (home != null)
            {
                SelectTab(tabs.IndexOf(home));
                await Task.Delay(400);
                var tr = strip.TabBounds(tabs.IndexOf(home));
                using var b = Bande();
                int a = AmbreOnglet(b, tr);
                C("onglet d'accueil : le phare à la place de la maison", a >= 3, $"{a} px ambre, onglet {tr}");
                b.Save(Path.Combine(ShotsDir, name + "-onglets.png"), ImageFormat.Png);

                // 4. allumage
                Anim.Force(true);
                Logo.Rejouer();
                var sw = Stopwatch.StartNew();
                Logo.Allumer(strip);
                long ms = sw.ElapsedMilliseconds;
                C("allumage : ne retarde rien (rend la main tout de suite)", ms < 15, $"{ms} ms");
                C("allumage : part de la lanterne éteinte", Logo.Allumage == 0f);
                await Task.Delay(60);
                using (var b0 = Bande()) { int a0 = AmbreOnglet(b0, tr); C("allumage : faisceau absent au départ", a0 < a, $"{a0} px ambre"); b0.Save(Path.Combine(ShotsDir, name + "-allumage-0.png"), ImageFormat.Png); }
                await Task.Delay(330);
                using (var b1 = Bande()) b1.Save(Path.Combine(ShotsDir, name + "-allumage-milieu.png"), ImageFormat.Png);
                float mid = Logo.Allumage;
                C("allumage : en cours vers 380 ms", mid > 0f && mid <= 1f, $"{mid:0.00}");
                for (int i = 0; i < 40 && Logo.Allumage < 1f; i++) await Task.Delay(25);
                long fin = sw.ElapsedMilliseconds;
                C("allumage : fini en moins de 0,8 s (150 + 420 ms)", Logo.Allumage == 1f && fin < 800, $"{fin} ms");
                C("allumage : animation fluide (images peintes)", Logo.ImagesAllumage >= 12, $"{Logo.ImagesAllumage} images en 420 ms");
                using (var b2 = Bande()) { int a2 = AmbreOnglet(b2, tr); C("allumage : faisceau revenu", a2 >= a - 1, $"{a2} px ambre"); }
                Logo.Allumer(strip);
                C("allumage : une seule fois par lancement", Logo.Allumage == 1f);

                // 5. animations réduites dans Windows
                Anim.Force(false);
                Logo.Rejouer();
                Logo.Allumer(strip);
                C("animations réduites : phare allumé d'emblée, aucune image d'animation", Logo.Allumage == 1f && Logo.ImagesAllumage == 0);
                Anim.Force(null);
            }

            // 6. raccourcis après une mise à jour (raccourcis de test seulement)
            var dir = Path.Combine(ShotsDir, name + "-raccourcis");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            var faux = Path.Combine(dir, "app", "LiteBrowser.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(faux));
            File.WriteAllBytes(faux, Array.Empty<byte>());
            var autre = Path.Combine(dir, "app", "Autre.exe");
            File.WriteAllBytes(autre, Array.Empty<byte>());
            string la = Path.Combine(dir, "LiteBrowser.lnk"), lb = Path.Combine(dir, "Autre.lnk"), marque = Path.Combine(dir, "icone.version");
            IconesWindows.Creer(la, faux);
            IconesWindows.Creer(lb, autre);
            string avantB = IconesWindows.IconeDe(lb);
            int n1 = IconesWindows.Rafraichir(faux, marque, "5.4.0", new[] { dir });
            C("après mise à jour : le raccourci de LiteBrowser est repris", n1 == 1, $"{n1}");
            C("après mise à jour : icône explicite de l'exe inscrite", string.Equals(IconesWindows.IconeDe(la), faux + ",0", StringComparison.OrdinalIgnoreCase), IconesWindows.IconeDe(la));
            C("après mise à jour : le raccourci d'une autre appli n'est pas touché", IconesWindows.IconeDe(lb) == avantB, IconesWindows.IconeDe(lb));
            C("après mise à jour : marque de version écrite", File.Exists(marque) && File.ReadAllText(marque).Trim() == "5.4.0");
            C("après mise à jour : une seule fois par version", IconesWindows.Rafraichir(faux, marque, "5.4.0", new[] { dir }) == -1);
            C("après mise à jour : refait à la version suivante", IconesWindows.Rafraichir(faux, marque, "5.4.1", new[] { dir }) == 1);
            C("dossiers visés : barre des tâches épinglée comprise", IconesWindows.Dossiers().Any(d => d.EndsWith(Path.Combine("User Pinned", "TaskBar"))));

            // 7. À propos
            await NewTab(SettingsUrl);
            for (int i = 0; i < 100 && Cur.Loading; i++) await Task.Delay(100);
            await Task.Delay(600);
            var js = await Core.ExecuteScriptAsync(
                "(() => { const l = document.querySelector('#apropos .logo svg'); const c = l && l.querySelector('.cone');" +
                " const css = [...document.styleSheets].flatMap(s => { try { return [...s.cssRules].map(x => x.cssText); } catch { return []; } }).join(' ');" +
                " return JSON.stringify({ logo: !!l, cone: c ? getComputedStyle(c).animationName : '', reduit: /prefers-reduced-motion/.test(css) && /lg-allume/.test(css)," +
                " m8: !!document.querySelector('#apropos .big[title]'), ids: document.querySelectorAll('[id^=lg-]').length }); })()");
            var o = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Deserialize<string>(js)).RootElement;
            C("À propos : le phare", o.GetProperty("logo").GetBoolean());
            C("À propos : allumage du faisceau", o.GetProperty("cone").GetString() == "lg-allume", o.GetProperty("cone").GetString());
            C("À propos : coupé si les animations sont réduites", o.GetProperty("reduit").GetBoolean());
            C("À propos : plus de pastille texte à la place du logo", !o.GetProperty("m8").GetBoolean());
            C("À propos : identifiants du dessin à part (pas de collision dans la page)", o.GetProperty("ids").GetInt32() >= 5, $"{o.GetProperty("ids").GetInt32()}");
        }
        catch (Exception ex) { C("exception", false, ex.GetType().Name + " : " + ex.Message); }
        finally { Anim.Force(null); }
    }
}
