// Test hors écran « nom=onglets-matiere » (passe « Inégalable », lot 2) : la matière de l'onglet (C1 à C6), la réponse au
// toucher (R1 à R5) et le moteur. Le temps des animations est simulé (Anim.Figer / Avancer / Liberer) : chaque image est
// prise après exactement 16 ms (60 i/s), sans dépendre de la charge du PC. Les images de la barre sont gardées dans
// <captures>/matiere/<mouvement>_<image>.png pour les planches et les GIF. Rien de réel : dossier de test, pages example.*.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

partial class BrowserForm
{
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] static extern IntPtr MatiereSend(IntPtr h, int msg, IntPtr w, IntPtr l);
    static IntPtr MatiereLp(int x, int y) => (IntPtr)((y & 0xFFFF) << 16 | (x & 0xFFFF));

    async Task OngletsMatiereTest(string name)
    {
        var r = new List<string>();
        void Save() { try { File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r); } catch { } }
        void C(string what, bool ok, string d = "") { r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : "")); Save(); }
        void I(string what) { r.Add("INFO  " + what); Save(); }
        var dir = Path.Combine(ShotsDir, "matiere");
        Directory.CreateDirectory(dir);
        var films = new List<string>();
        int S(int v) => strip.LogicalToDeviceUnits(v);
        void Image(string mv, int f)
        {
            using var bmp = new Bitmap(strip.Width, strip.Height);
            strip.DrawToBitmap(bmp, new Rectangle(Point.Empty, strip.Size));
            bmp.Save(Path.Combine(dir, $"{mv}_{f:000}.png"));
        }
        // filme un mouvement : image 0, puis une image toutes les 16 ms simulées jusqu'à l'arrêt (ou max images)
        int Film(string mv, Func<bool> fini, Action<int> chaque = null, int max = 60)
        {
            int f = 0; chaque?.Invoke(0); Image(mv, 0);
            while (f < max)
            {
                Anim.Avancer(16); f++;
                chaque?.Invoke(f); Image(mv, f);
                if (fini()) break;
            }
            films.Add($"{mv} {f + 1}");
            File.WriteAllLines(Path.Combine(dir, "films.txt"), films);
            return f;
        }
        bool Repos() => !strip.Animating;
        BrowserTab Paresseux(string url, string title)
        {
            var t = CreateTab(false, priv: false);
            t.Lazy = true; t.PendingUrl = url; t.LastUrl = url; t.Title = title;
            tabs.Add(t);
            return t;
        }
        // bouton gauche « tenu » pour ce fil (WinForms lit l'état du bouton, pas le message) : seulement pendant les glisser du test
        byte[] clavier = null;
        void Bouton(bool bas)
        {
            if (bas) { clavier = new byte[256]; GetKeyboardState(clavier); var st = (byte[])clavier.Clone(); st[0x01] = 0x80; SetKeyboardState(st); }
            else if (clavier != null) { SetKeyboardState(clavier); clavier = null; }
        }
        async Task Pose() { Anim.Liberer(); for (int i = 0; i < 100 && strip.Animating; i++) await Task.Delay(20); strip.MatiereFinir(); await Task.Delay(250); }
        try
        {
            Anim.Force(true);
            await Task.Delay(1500);
            while (tabs.Count > 1) CloseTab(tabs.Count - 1);
            var sites = new[] { ("Exemple", "https://example.com/?m=1"), ("Wikipédia", "https://example.org/?m=2"), ("Mawaqit", "https://example.net/?m=3"), ("Gentle Mates", "https://example.com/?m=4") };
            foreach (var (t, u) in sites) Paresseux(u, t);
            SelectTab(0);
            await Pose();
            I($"barre {strip.Width} px, {tabs.Count} onglets de {strip.CurrentTabWidth} px (60 i/s simulées)");

            // ================= C1 · naissance depuis le + =================
            {
                int n0 = tabs.Count; float wAvant = strip.CurrentTabWidth;
                var plusAvant = strip.PlusBounds;
                Anim.Figer();
                _ = NewTab();
                var nt = tabs[^1];
                var largeurs = new List<int>(); var voisins = new List<int>(); var titres = new List<float>();
                var bornes = new List<Rectangle>(); var plus = new List<Rectangle>();
                int f = Film("C1_naissance", Repos, k => { var b = strip.TabBounds(tabs.IndexOf(nt)); bornes.Add(b); largeurs.Add(b.Width); voisins.Add(strip.TabBounds(1).Width); titres.Add(strip.TitreK(nt)); plus.Add(strip.PlusBounds); });
                C("C1 · Ctrl+T : l'onglet est créé tout de suite, à la fin, affiché (l'état vrai n'attend pas le mouvement)", tabs.Count == n0 + 1 && Cur == nt && !nt.Lazy);
                C("C1 · image 0 : la pastille part du + (largeur 0, collée au +)", largeurs[0] <= 2 && Math.Abs(plus[0].Left - plusAvant.Left) <= S(2) && plus[0].Left - bornes[0].Right <= S(6) + 1,
                    $"largeur {largeurs[0]} px, + à {plus[0].Left} (avant {plusAvant.Left}), écart {plus[0].Left - bornes[0].Right} px");
                bool monte = largeurs.Zip(largeurs.Skip(1), (a, b) => b >= a).All(x => x);
                C("C1 · elle s'étire jusqu'à sa place sans dépasser (ressort vif) et le + la suit", monte && largeurs.Max() <= largeurs[^1] && plus.Zip(bornes, (p, b) => p.Left - b.Right).All(e => e <= S(6) + 1),
                    string.Join(",", largeurs));
                C("C1 · les voisins se resserrent en glissant (pas de saut)", voisins[0] >= voisins[^1] && voisins.Zip(voisins.Skip(1), (a, b) => a - b).Max() < Math.Max(4, (wAvant - voisins[^1]) * .6f),
                    $"{string.Join(",", voisins.Take(8))}… → {voisins[^1]} (avant {wAvant})");
                int k60 = largeurs.FindIndex(w => w >= largeurs[^1] * .6f);
                C("C1 · le titre reste caché sous 60 % de la largeur, puis apparaît en fondu de 80 ms", k60 > 0 && titres.Take(k60).All(t => t == 0) && titres[^1] == 1 && titres.Any(t => t > 0 && t < 1),
                    $"60 % à l'image {k60} · titre {string.Join(",", titres.Select(t => t.ToString("0.0")))}");
                C("C1 · mouvement court : posé en 180 à 330 ms, puis l'horloge s'arrête", f * 16 is >= 180 and <= 330 && !strip.Animating, $"{f * 16} ms");
                await Pose();
                // en temps réel : la page n'attend pas la fin du mouvement
                var sw = Stopwatch.StartNew(); long fin = -1, prete = -1;
                _ = NewTab();
                while (sw.ElapsedMilliseconds < 4000 && (fin < 0 || prete < 0))
                {
                    if (fin < 0 && !strip.Animating) fin = sw.ElapsedMilliseconds;
                    if (prete < 0) { var core = Core; if (core != null) { var p = core.ExecuteScriptAsync("!!document.querySelector('#now .nt, #now .ns')"); if (await Task.WhenAny(p, Task.Delay(500)) == p && p.Result == "true") prete = sw.ElapsedMilliseconds; } }
                    await Task.Delay(5);
                }
                I($"C1 en temps réel : mouvement fini à {fin} ms, accueil rempli à {prete} ms (le chargement part à l'image 0, il ne l'attend pas)");
                C("C1 · temps réel : le mouvement se termine et l'accueil se remplit", fin > 0 && prete > 0, $"{fin} / {prete} ms");
                await Pose();
                CloseTab(tabs.Count - 1); await Pose();
                CloseTab(tabs.Count - 1); await Pose();
            }

            // ================= C2 · un lien naît de son parent =================
            {
                SelectTab(1); await Pose();
                var parent = tabs[1]; var pb = strip.TabBounds(1);
                Anim.Figer();
                _ = NewTab("https://example.com/?lien=1", background: true);
                int ni = tabs.IndexOf(parent) + 1; var nt = tabs[ni];
                var bornes = new List<Rectangle>();
                int f = Film("C2_lien", Repos, k => bornes.Add(strip.TabBounds(tabs.IndexOf(nt))));
                C("C2 · l'onglet de fond s'ouvre juste après son parent, sans quitter la page", Cur == parent && ni == tabs.IndexOf(nt));
                C("C2 · image 0 : il naît au bord droit du parent (largeur 0)", bornes[0].Width <= 2 && Math.Abs(bornes[0].Left - pb.Right) <= S(2), $"x {bornes[0].Left}, bord du parent {pb.Right}");
                C("C2 · il s'étire en ressort vif, sans dépasser", bornes.Zip(bornes.Skip(1), (a, b) => b.Width >= a.Width).All(x => x) && bornes.Max(b => b.Width) <= bornes[^1].Width, string.Join(",", bornes.Select(b => b.Width)));
                C("C2 · posé en moins de 330 ms", f * 16 <= 330 && !strip.Animating, $"{f * 16} ms");
                await Pose();
                CloseTab(tabs.IndexOf(nt)); await Pose();
            }

            // ================= C3 · l'onglet se replie (croix : R2 + C3) =================
            {
                SelectTab(2); await Pose();
                int k = 2; var part = tabs[k]; var suivant = tabs[k + 1];
                var rb = strip.TabBounds(k);
                var croix = new Point(rb.Right - S(8) - S(10), rb.Top + rb.Height / 2);
                int n0 = tabs.Count;
                Anim.Figer();
                MatiereSend(strip.Handle, 0x0201, (IntPtr)1, MatiereLp(croix.X, croix.Y)); // appui sur ✕
                float k0 = strip.CroixK; Anim.Avancer(40); float k40 = strip.CroixK; Anim.Avancer(40); float k80 = strip.CroixK;
                Image("R2_croix_appui", 0);
                C("R2 · appui sur ✕ : rien n'est fermé encore, le fond de la croix se remplit d'accent doux en 80 ms", tabs.Count == n0 && k0 < .05f && k40 is > .5f and < 1 && k80 >= .999f, $"{k0:0.00} → {k40:0.00} → {k80:0.00}");
                MatiereSend(strip.Handle, 0x0202, IntPtr.Zero, MatiereLp(croix.X, croix.Y)); // relâcher : la fermeture part tout de suite
                C("R2 · relâcher sur ✕ : l'onglet est fermé à l'instant (pas d'attente)", tabs.Count == n0 - 1 && !tabs.Contains(part) && strip.Fantomes == 1);
                var xs = new List<int>(); var gw = new List<float>();
                int f = Film("C3_replie", Repos, j => { xs.Add(strip.TabBounds(tabs.IndexOf(suivant)).X); gw.Add(strip.FantomeLargeur); });
                C("C3 · la pastille se replie (largeur → 0) pendant que les suivants comblent le vide, sans saut",
                    gw[0] >= rb.Width - 2 && gw.Zip(gw.Skip(1), (a, b) => b <= a).All(x => x) && xs.Zip(xs.Skip(1), (a, b) => b <= a).All(x => x) && xs[0] - xs[^1] >= rb.Width - S(2) - 1,
                    $"fantôme {string.Join(",", gw.Take(10).Select(x => x.ToString("0")))}… · suivant x {xs[0]} → {xs[^1]}");
                C("C3 · posé en 180 à 330 ms, plus aucun fantôme", f * 16 is >= 150 and <= 330 && strip.Fantomes == 0 && !strip.Animating, $"{f * 16} ms");
                C("C3 · rafale : la largeur reste gelée, la croix suivante arrive sous la souris", strip.CloseFrozen && strip.TabBounds(k).Contains(croix), strip.TabBounds(k).ToString());
                MatiereSend(strip.Handle, 0x02A3, IntPtr.Zero, IntPtr.Zero); // la souris quitte la barre
                await Pose();
                // contenu en fondu de 90 ms (onglet fermé au clavier)
                Anim.Figer();
                CloseTab(tabs.Count - 1);
                float a0 = strip.FantomeContenu; for (int s = 0; s < 3; s++) Anim.Avancer(16);
                float a48 = strip.FantomeContenu; for (int s = 0; s < 3; s++) Anim.Avancer(16);
                float a96 = strip.FantomeContenu;
                C("C3 · Ctrl+W : l'icône et le titre s'effacent en 90 ms", a0 == 1 && a48 is > .3f and < .7f && a96 <= 0, $"{a0:0.00} → {a48:0.00} → {a96:0.00}");
                await Pose();
                Paresseux("https://example.net/?m=5", "Météo");
                Paresseux("https://example.org/?m=6", "Twitch");
                await Pose();
            }

            // ================= C4 · retrouvé =================
            {
                SelectTab(1); await Pose();
                var web = tabs[2]; string url = web.PendingUrl; int place = 2;
                closedTabs.Add(url); RememberClosedPlace(url, place, false);
                tabs.RemoveAt(place); content.Controls.Remove(web.View); web.View.Dispose(); // fermé sans mouvement
                strip.MatiereFinir(); await Pose();
                Anim.Figer();
                ReopenClosed();
                var nt = Cur;
                C("C4 · Ctrl+Maj+T : l'onglet revient à son ancienne place et sa page part tout de suite", tabs.IndexOf(nt) == place && !nt.Lazy, $"place {tabs.IndexOf(nt)}");
                var larg = new List<int>(); var filet = new List<bool>();
                int f = Film("C4_retrouve", () => Repos(), j => { larg.Add(strip.TabBounds(tabs.IndexOf(nt)).Width); filet.Add(strip.FiletEnCours(nt)); }, 70);
                int debut = filet.FindIndex(x => x);
                C("C4 · il renaît comme au + (largeur 0 → sa place)", larg[0] <= 2 && larg[^1] >= strip.CurrentTabWidth - 1, string.Join(",", larg.Take(16)));
                C("C4 · puis le filet d'accent court sous lui (360 ms) et s'efface", filet.Any(x => x) && !filet[^1] && f * 16 is >= 520 and <= 700, $"filet dessiné de l'image {debut} à {filet.FindLastIndex(x => x)} · fin à {f * 16} ms");
                await Pose();
                Anim.Force(false);
                CloseTab(tabs.IndexOf(nt)); ReopenClosed(); nt = Cur;
                Anim.Figer();
                int fr = Film("C4_reduit", Repos, null, 20);
                C("C4 · réduire les animations : apparition directe, le filet seul en fondu de 120 ms", strip.TabBounds(tabs.IndexOf(nt)).Width >= strip.CurrentTabWidth - 1 && fr * 16 is >= 112 and <= 144, $"{fr * 16} ms");
                Anim.Force(true);
                await Pose();
            }

            // ================= C5 · glisser au pixel =================
            {
                SelectTab(1); await Pose();
                var tenu = tabs[1]; var tb = strip.TabBounds(1);
                int y = tb.Top + tb.Height / 2, x0 = tb.Left + tb.Width / 3, prise = x0 - tb.Left;
                Anim.Figer();
                Bouton(true);
                MatiereSend(strip.Handle, 0x0201, (IntPtr)1, MatiereLp(x0, y));
                int x = x0, f = 0; var ecarts = new List<int>(); var voisinsX = new List<int>();
                var voisin = tabs[2]; int vAvant = strip.TabBounds(2).X;
                Image("C5_glisse", f);
                for (int s = 0; s < 22; s++)
                {
                    x += S(14);
                    MatiereSend(strip.Handle, 0x0200, (IntPtr)1, MatiereLp(x, y)); // WM_MOUSEMOVE, bouton gauche tenu
                    Anim.Avancer(16); f++; Image("C5_glisse", f);
                    if (strip.Tenu == tenu) ecarts.Add(Math.Abs(strip.TabBounds(tabs.IndexOf(tenu)).X - (x - prise)));
                    voisinsX.Add(strip.TabBounds(tabs.IndexOf(voisin)).X);
                }
                C("C5 · l'onglet suit le pointeur au pixel près pendant le glisser", ecarts.Count >= 20 && ecarts.Max() <= 1, $"écart max {(ecarts.Count > 0 ? ecarts.Max() : -1)} px sur {ecarts.Count} images");
                int sautMax = voisinsX.Zip(voisinsX.Skip(1), (a, b) => Math.Abs(b - a)).DefaultIfEmpty().Max();
                C("C5 · le voisin dépassé s'écarte par ressort (pas un saut d'une case)", tabs.IndexOf(tenu) > 1 && voisinsX[^1] < vAvant && sautMax < tb.Width * .6f, $"place {tabs.IndexOf(tenu)}, voisin {vAvant} → {voisinsX[^1]}, plus grand pas {sautMax} px (case {tb.Width})");
                float vGeste = strip.VitesseGeste;
                int place = tabs.IndexOf(tenu); var decal = new List<float>();
                MatiereSend(strip.Handle, 0x0202, IntPtr.Zero, MatiereLp(x, y));
                Bouton(false);
                float d0 = strip.DecalageDe(tenu);
                int f2 = 0;
                while (f2 < 60) { Anim.Avancer(16); f++; f2++; Image("C5_glisse", f); decal.Add(strip.DecalageDe(tenu)); if (Repos()) break; }
                films.Add($"C5_glisse {f + 1}"); File.WriteAllLines(Path.Combine(dir, "films.txt"), films);
                float depasse = d0 > 0 ? -decal.Min() : decal.Max();
                C("C5 · lâché : il rejoint sa case avec la vitesse du geste (ressort posé), dépassement ≤ 3 px", Math.Abs(vGeste) > 300 && depasse > 0 && depasse <= 3.01f && decal[^1] == 0 && !strip.Animating,
                    $"vitesse {vGeste:0} px/s, décalage au lâcher {d0:0.0} px, dépassement {depasse:0.00} px, posé en {f2 * 16} ms");
                I($"C5 : décalage après le lâcher (px) {string.Join(" ", decal.Select(v => v.ToString("0.0")))}");
                await Pose();
                // reprendre l'onglet pendant son retour : il repart de là où il est
                tb = strip.TabBounds(place); x0 = tb.Left + tb.Width / 2;
                Anim.Figer();
                Bouton(true);
                MatiereSend(strip.Handle, 0x0201, (IntPtr)1, MatiereLp(x0, y));
                MatiereSend(strip.Handle, 0x0200, (IntPtr)1, MatiereLp(x0 + S(10), y)); Anim.Avancer(16);
                MatiereSend(strip.Handle, 0x0200, (IntPtr)1, MatiereLp(x0 + S(40), y)); Anim.Avancer(16);
                MatiereSend(strip.Handle, 0x0202, IntPtr.Zero, MatiereLp(x0 + S(40), y));
                Anim.Avancer(32);
                float enRoute = strip.DecalageDe(tenu); var vu = strip.TabBounds(tabs.IndexOf(tenu)).X;
                MatiereSend(strip.Handle, 0x0201, (IntPtr)1, MatiereLp(x0 + S(30), y));
                MatiereSend(strip.Handle, 0x0200, (IntPtr)1, MatiereLp(x0 + S(30) + S(8), y)); Anim.Avancer(16);
                MatiereSend(strip.Handle, 0x0200, (IntPtr)1, MatiereLp(x0 + S(30) + S(9), y));
                var repris = strip.TabBounds(tabs.IndexOf(tenu)).X;
                C("C5 · reprendre l'onglet pendant son retour : il repart de sa position (pas de saut)", Math.Abs(repris - (vu + S(9))) <= 2, $"vu à {vu}, repris à {repris} (pointeur +{S(9)} px), décalage en route {enRoute:0.0}");
                MatiereSend(strip.Handle, 0x0202, IntPtr.Zero, MatiereLp(x0 + S(39), y));
                Bouton(false);
                await Pose();
                // mouvement réduit : pas de suivi, il saute de case comme avant
                Anim.Force(false);
                tb = strip.TabBounds(1); var t1 = tabs[1];
                Bouton(true);
                MatiereSend(strip.Handle, 0x0201, (IntPtr)1, MatiereLp(tb.Left + S(20), y));
                MatiereSend(strip.Handle, 0x0200, (IntPtr)1, MatiereLp(tb.Left + S(30), y));
                MatiereSend(strip.Handle, 0x0200, (IntPtr)1, MatiereLp(tb.Right + S(20), y));
                C("C5 · réduire les animations : pas de suivi au pixel, l'onglet saute de case", strip.Tenu == null && tabs.IndexOf(t1) == 2 && strip.DecalageDe(t1) == 0, $"place {tabs.IndexOf(t1)}");
                MatiereSend(strip.Handle, 0x0202, IntPtr.Zero, MatiereLp(tb.Right + S(20), y));
                Bouton(false);
                Anim.Force(true);
                await Pose();
            }

            // ================= C6 · cascade du rangement =================
            {
                SelectTab(0); await Pose();
                for (int i = 0; i < 6; i++) Paresseux("https://example.com/?range=" + i, "Rangé " + (i + 1));
                await Pose();
                int n0 = tabs.Count;
                Anim.Figer();
                var aRanger = tabs.Skip(1).Take(8).ToList();
                int rang = 0; foreach (var t in aRanger) TidyRemove(t, rang++);
                C("C6 · les 8 onglets sont rangés tout de suite (l'état est vrai avant le mouvement)", tabs.Count == n0 - 8);
                C("C6 · 6 replis animés au plus, au-delà d'un coup", strip.Fantomes == 6, $"{strip.Fantomes} fantômes");
                var nb = new List<int>(); var larg0 = new List<float>(); var larg5 = new List<float>(); int vu = -1;
                int f = Film("C6_cascade", Repos, j => { nb.Add(strip.Fantomes); larg0.Add(strip.FantomeLargeurDe(0)); larg5.Add(strip.FantomeLargeurDe(5)); if (vu < 0 && strip.FantomesVisibles(2) == 0) vu = j; });
                int part5 = larg5.FindIndex(w => w < larg5[0] - .5f), part0 = larg0.FindIndex(w => w < larg0[0] - .5f);
                C("C6 · en cascade : 35 ms d'écart (le 6e part environ 175 ms après le 1er)", part5 - part0 is >= 10 and <= 12, $"1er à l'image {part0}, 6e à l'image {part5}");
                C("C6 · tout est replié à l'œil en 420 ms au plus (pastilles sous 2 px, contenus effacés), puis l'horloge s'arrête", vu > 0 && vu * 16 <= 420 && strip.Fantomes == 0 && !strip.Animating,
                    $"replié à {vu * 16} ms, arrêt complet des ressorts (0,5 px) à {f * 16} ms"); 
                await Pose();
            }

            // ================= R1 · R3 · réponse au toucher (natif) =================
            {
                Anim.Figer();
                var rb = reloadBtn;
                MatiereSend(rb.Handle, 0x0201, (IntPtr)1, MatiereLp(4, 4));
                float b0 = rb.PresseK; Anim.Avancer(40); float b40 = rb.PresseK; Anim.Avancer(40); float b80 = rb.PresseK;
                using (var bmp = new Bitmap(toolbar.Width, toolbar.Height)) { toolbar.DrawToBitmap(bmp, new Rectangle(Point.Empty, toolbar.Size)); bmp.Save(Path.Combine(dir, "R1_barre_appui.png")); }
                MatiereSend(rb.Handle, 0x0202, IntPtr.Zero, MatiereLp(-200, -200)); // relâché hors du bouton : aucun clic
                Anim.Avancer(70); float r70 = rb.PresseK; Anim.Avancer(70); float r140 = rb.PresseK;
                C("R1 · bouton de la barre : appui 0 → 40 → 80 ms (OutCubic), retour en 140 ms", b0 < .05f && Math.Abs(b40 - .875f) < .03f && b80 >= .999f && r70 is > .05f and < .3f && r140 <= .001f,
                    $"appui {b0:0.00} / {b40:0.00} / {b80:0.00} · retour {r70:0.00} / {r140:0.00}");
                using (var bmp = new Bitmap(toolbar.Width, toolbar.Height)) { toolbar.DrawToBitmap(bmp, new Rectangle(Point.Empty, toolbar.Size)); bmp.Save(Path.Combine(dir, "R1_barre_relache.png")); }
                var bouton = new BoutonTheme(theme, principal: true) { Text = "Valider", Size = new Size(S(120), S(34)), Location = new Point(S(20), S(4)) };
                toolbar.Controls.Add(bouton); bouton.BringToFront(); bouton.CreateControl();
                var fond0 = bouton.Couleurs().Fond;
                MatiereSend(bouton.Handle, 0x0201, (IntPtr)1, MatiereLp(10, 10));
                for (int t = 0; t <= 80; t += 40)
                {
                    using var bb = new Bitmap(bouton.Width, bouton.Height); bouton.DrawToBitmap(bb, new Rectangle(Point.Empty, bouton.Size)); bb.Save(Path.Combine(dir, $"R3_bouton_{t:000}ms.png"));
                    if (t < 80) Anim.Avancer(40);
                }
                var fond80 = bouton.Couleurs().Fond;
                C("R3 · bouton de la fenêtre de saisie : fond et texte enfoncé de 1 px en 80 ms", bouton.Presse.K >= .999f && bouton.Presse.Decalage == 1 && fond80 != fond0, $"{fond0} → {fond80}");
                MatiereSend(bouton.Handle, 0x0202, IntPtr.Zero, MatiereLp(-200, -200));
                Anim.Force(false);
                MatiereSend(bouton.Handle, 0x0201, (IntPtr)1, MatiereLp(10, 10)); Anim.Avancer(80);
                C("R1 · R3 · réduire les animations : le fond change, rien ne se déplace", bouton.Presse.K >= .999f && bouton.Presse.Decalage == 0);
                MatiereSend(bouton.Handle, 0x0202, IntPtr.Zero, MatiereLp(-200, -200)); Anim.Avancer(200);
                Anim.Force(true);
                toolbar.Controls.Remove(bouton); bouton.Dispose();
                Anim.Liberer();
            }

            // ================= R4 · R5 · pages =================
            {
                SelectTab(0); await Task.Delay(300);
                var core = Core;
                async Task<string> Js(string s) { var p = core.ExecuteScriptAsync(s); return await Task.WhenAny(p, Task.Delay(4000)) == p ? p.Result : ""; }
                // :active forcé par le protocole du moteur (comme le panneau des outils de développement) : aucun clic, aucune action
                async Task<string> Appui(string sel)
                {
                    var ok = (await Js($"(()=>{{document.querySelectorAll('[data-presse]').forEach(x=>x.removeAttribute('data-presse'));const b=[...document.querySelectorAll('{sel}')].find(x=>x.offsetParent&&!x.disabled);if(!b)return false;b.setAttribute('data-presse','1');return true;}})()"));
                    if (ok != "true") return "(bouton absent)";
                    await core.CallDevToolsProtocolMethodAsync("DOM.enable", "{}");
                    await core.CallDevToolsProtocolMethodAsync("CSS.enable", "{}");
                    var doc = System.Text.Json.JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("DOM.getDocument", "{\"depth\":0}"));
                    int root = doc.RootElement.GetProperty("root").GetProperty("nodeId").GetInt32();
                    var q = System.Text.Json.JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("DOM.querySelector", $"{{\"nodeId\":{root},\"selector\":\"[data-presse]\"}}"));
                    int node = q.RootElement.GetProperty("nodeId").GetInt32();
                    await core.CallDevToolsProtocolMethodAsync("CSS.forcePseudoState", $"{{\"nodeId\":{node},\"forcedPseudoClasses\":[\"active\"]}}");
                    await Task.Delay(220);
                    var st = (await Js("(()=>{const b=document.querySelector('[data-presse]');const c=getComputedStyle(b);return c.translate+' | '+(c.boxShadow.includes('inset')?'fond':'sans fond')+' | '+c.animationName+' '+c.animationDuration;})()")).Trim('"');
                    await core.CallDevToolsProtocolMethodAsync("CSS.forcePseudoState", $"{{\"nodeId\":{node},\"forcedPseudoClasses\":[]}}");
                    await Task.Delay(60);
                    return st;
                }
                string sel = "button";
                var appui = await Appui(sel);
                var repos = (await Js("getComputedStyle(document.querySelector('[data-presse]')).translate")).Trim('"');
                C("R4 · accueil : un bouton appuyé descend de 1 px et prend un fond d'accent (80 ms, CSS)", appui.StartsWith("0px 1px") && appui.Contains("| fond") && (repos == "none" || repos == "0px"), $"appuyé « {appui} », relâché « {repos} »");
                await core.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia", "{\"features\":[{\"name\":\"prefers-reduced-motion\",\"value\":\"reduce\"}]}");
                var reduit = await Appui(sel);
                await core.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia", "{\"features\":[]}");
                C("R4 · réduire les animations : le fond seulement, sans déplacement", !reduit.StartsWith("0px 1px") && reduit.Contains("| fond"), reduit);
                await NewTab(SettingsUrl);
                for (int i = 0; i < 80 && (Cur.Loading || Core == null); i++) await Task.Delay(50);
                await Task.Delay(400);
                core = Core;
                var sw = (await Js("(()=>{const s=document.querySelector('.sw span');if(!s)return '';const c=getComputedStyle(s,'::after');return c.transitionProperty+' | '+c.transitionDuration+' | '+c.transitionTimingFunction;})()")).Trim('"');
                C("R5 · interrupteurs des Réglages : le rond glisse en 160 ms (0.23, 1, 0.32, 1)", sw.Contains("transform") && sw.Contains("0.16s") && sw.Contains("cubic-bezier(0.23, 1, 0.32, 1)"), sw);
                var appuiR = await Appui(".btn");
                C("R4 · Réglages : même réponse au toucher", appuiR.StartsWith("0px 1px") && appuiR.Contains("| fond"), appuiR);
                await core.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia", "{\"features\":[{\"name\":\"prefers-reduced-motion\",\"value\":\"reduce\"}]}");
                var swR = (await Js("(()=>{const s=document.querySelector('.sw span');const c=getComputedStyle(s,'::after');return c.transitionProperty+' | '+c.transitionDuration;})()")).Trim('"');
                await core.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia", "{\"features\":[]}");
                C("R5 · réduire les animations : fondu seul, le rond ne glisse plus", !swR.Contains("transform") && swR.Contains("background"), swR);
                CloseTab(tabs.Count - 1);
                await Pose();
            }

            // ================= repos : rien ne tourne =================
            await Task.Delay(1200);
            C("repos : l'horloge de la barre est arrêtée (aucun ressort), aucune animation C#", !strip.Animating && Anim.Running == 0, $"Anim.Running {Anim.Running}");
            I("films : " + string.Join(" · ", films));
        }
        catch (Exception ex) { C("test onglets-matiere sans exception", false, ex.ToString().Split('\n')[0] + " " + ex.StackTrace?.Split('\n').FirstOrDefault()); }
        finally { Anim.Liberer(); Anim.Force(null); }
        Save();
    }
}
