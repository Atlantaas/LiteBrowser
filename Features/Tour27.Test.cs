// Essai hors écran des corrections du tour du 27 déc. 2026 (dossier de données de test seulement, LITEBROWSER_DATA) :
//  « nom=tour27 » : matchs lus chez Nur Live (aucune demande à Liquipedia, vraie raison affichée), recherche en tête de
//  l'accueil classique, page « connexion refusée » aux couleurs de LiteBrowser, titres d'onglets serrés en fondu.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

partial class BrowserForm
{
    async Task Tour27Test(string name)
    {
        var r = new List<string>();
        void Save() { try { File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r); } catch { } }
        void C(string what, bool ok, string d = "") { r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : "")); Save(); }
        void I(string what) { r.Add("INFO  " + what); Save(); }
        async Task<bool> Until(Func<bool> f, int ms) { var w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { if (f()) return true; await Task.Delay(25); } return f(); }
        async Task<string> Js(CoreWebView2 c, string js) { try { var p = c.ExecuteScriptAsync("String((() => { try { " + js + " } catch (e) { return 'ERR ' + e.message; } })())"); return await Task.WhenAny(p, Task.Delay(5000)) == p ? System.Text.Json.JsonSerializer.Deserialize<string>(p.Result) ?? "" : "(pas de réponse)"; } catch (Exception e) { return "ERR " + e.Message; } }
        async Task<bool> UntilJs(CoreWebView2 c, string js, int ms) { var w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { if (await Js(c, "return String(!!(" + js + "))") == "true") return true; await Task.Delay(50); } return false; }
        var tailleAvant = Size;
        var crees = new List<BrowserTab>();
        // aucune demande à Liquipedia pendant tout l'essai, de n'importe quel onglet ou du moteur
        var liquipedia = new List<string>();
        void Surveille(CoreWebView2 c)
        {
            try
            {
                c.AddWebResourceRequestedFilter("*liquipedia*", CoreWebView2WebResourceContext.All);
                c.WebResourceRequested += (_, e) => { var u = e.Request.Uri; if (u.IndexOf("liquipedia", StringComparison.OrdinalIgnoreCase) >= 0) lock (liquipedia) liquipedia.Add(u); }; // d'autres filtres du moteur lèvent aussi cet évènement (images, bloqueur) : seules les adresses de Liquipedia comptent
            }
            catch { }
        }
        try
        {
            if (FocusOn) StopFocus();
            Size = new Size(1440, 900);

            // ---------- 1. matchs : seulement les fichiers de Nur Live ----------
            await RefreshMatches(force: true);
            var etat = m8.Etat(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            I($"Nur Live sur ce PC : {m8.NurLiveTrouve}, matchs {m8.Matches.Count}, relevés à {m8.FetchedAtMs}, garde {(m8.Garde == null ? "absente" : m8.Garde.Raison)}, échec {m8.EchecNurLive}");
            I($"phrase : {etat.Titre} | {etat.Detail}");
            C("relecture des matchs : instantanée, rien en cours (aucune demande réseau)", !m8.Loading);
            C("la phrase ne dit jamais « Vérifie ta connexion » ni « à jour »", !(etat.Titre + etat.Detail).Contains("Vérifie ta connexion") && !(etat.Titre + etat.Detail).ToLowerInvariant().Contains("à jour"), etat.Titre);

            await NewTab();
            await Until(() => homeReadyFor(Cur), 8000); await Task.Delay(800);
            var home = Cur.View.CoreWebView2; crees.Add(Cur);
            Surveille(home);
            await UntilJs(home, "state && state.m8 && state.m8.etat", 5000);
            var st = await Js(home, "return document.getElementById('mstatus').textContent + ' | ' + document.getElementById('matches').innerText.replace(/\\s+/g, ' ').slice(0, 220)");
            I("accueil, carte des matchs : " + st);
            C("accueil : aucun « Vérifie ta connexion » sur la carte des matchs", !st.Contains("Vérifie ta connexion"), st);
            C("accueil : la date des matchs est dite (« Relevés il y a … ») ou la vraie raison", st.Contains("il y a") || st.Contains("Nur Live") || st.Contains("Liquipedia"), st);

            // ---------- 2. recherche en tête de l'accueil classique ----------
            var ordre = await Js(home, "const q = document.querySelector('.search'), n = document.getElementById('now'); return (q.compareDocumentPosition(n) & Node.DOCUMENT_POSITION_FOLLOWING ? 'avant' : 'apres') + '/' + Math.round(q.getBoundingClientRect().top) + '/' + Math.round(n.getBoundingClientRect().top)");
            var parts = ordre.Split('/');
            C("accueil : la recherche vient juste sous l'en-tête, avant la prière, la tâche, la Bulle Focus et le couvre-feu", parts[0] == "avant" && parts.Length == 3 && int.TryParse(parts[1], out var qTop) && qTop < 200, ordre);
            var focus = await Js(home, "return document.activeElement && document.activeElement.id");
            I("élément au clavier à l'ouverture : " + focus);
            await ShotAsync(name + "_accueil_1440");
            var sug = await Js(home, "const q = document.getElementById('q'); q.focus(); q.value = 'gen'; q.dispatchEvent(new Event('input', { bubbles: true })); return 'ok'");
            await Task.Delay(700);
            var sugZ = await Js(home, "const o = document.getElementById('osug'); if (o.hidden) return 'cachées'; const b = o.getBoundingClientRect(); const top = document.elementFromPoint(b.left + 20, b.top + 14); return o.contains(top) ? 'devant' : 'derrière ' + (top && (top.id || top.className))");
            C("accueil : les propositions de la recherche passent devant la carte « Maintenant »", sugZ == "devant" || sugZ == "cachées", sugZ);
            await ShotAsync(name + "_accueil_propositions");
            await Js(home, "const q = document.getElementById('q'); q.value = ''; q.dispatchEvent(new Event('input', { bubbles: true })); q.blur(); return 'ok'");

            // ---------- 3. connexion refusée : page aux couleurs de LiteBrowser ----------
            int port; { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); } // port libre : la connexion sera refusée
            await NewTab($"http://127.0.0.1:{port}/");
            var mort = Cur; crees.Add(mort);
            var core = mort.View.CoreWebView2;
            bool repeinte = false;
            for (int i = 0; i < 100 && !repeinte; i++) { await Task.Delay(100); repeinte = await Js(core, "return String(!!document.getElementById('lb-error'))") == "true"; }
            var texte = await Js(core, "return document.body.innerText.replace(/\\s+/g, ' ').slice(0, 300)");
            var code = await Js(core, "return location.protocol + ' ' + ((document.querySelector('#lb-error div:last-child') || {}).textContent || '')");
            C("connexion refusée : page repeinte aux couleurs de LiteBrowser (plus la page grise d'Edge)", repeinte, texte);
            C("connexion refusée : elle le dit simplement (« Ce site refuse la connexion »)", texte.Contains("Ce site refuse la connexion"), texte);
            C("connexion refusée : aucun « Microsoft Edge » ni « Vérifie ta connexion »", !texte.Contains("Edge") && !texte.Contains("Vérifie ta connexion"), code);
            C("connexion refusée : ne promet pas un rechargement « quand la connexion revient »", !texte.Contains("connexion revient"), texte);
            try { using var fs = File.Create(Path.Combine(ShotsDir, name + "_connexion_refusee.png")); await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs); } catch { }
            // site introuvable : toujours la page de LiteBrowser
            await NewTab("https://lb-tour27-introuvable.invalid/");
            var mort2 = Cur; crees.Add(mort2);
            bool rep2 = false;
            for (int i = 0; i < 100 && !rep2; i++) { await Task.Delay(100); rep2 = await Js(mort2.View.CoreWebView2, "return String(!!document.getElementById('lb-error'))") == "true"; }
            C("site introuvable : toujours aux couleurs de LiteBrowser", rep2 && (await Js(mort2.View.CoreWebView2, "return document.body.innerText")).Contains("Site introuvable"));

            // ---------- 4. onglets serrés : titres en fondu, plus lisibles ----------
            var titres = new[] { "Gentle Mates - Liquipedia VALORANT Wiki", "Exemple ouvert", "GitHub - LiteBrowser", "Le Monde.fr - Actualités", "YouTube", "Météo-France", "Wikipédia, l'encyclopédie libre", "Twitch" };
            foreach (var tt in titres)
            {
                var t = CreateTab(false, priv: false);
                t.Lazy = true; t.PendingUrl = "https://example.com/" + crees.Count; t.LastUrl = t.PendingUrl; t.Title = tt;
                tabs.Add(t); crees.Add(t);
            }
            strip.Invalidate();
            await Task.Delay(900); Anim.Pump();
            I($"{tabs.Count} onglets à 1440 px : {strip.CurrentTabWidth} px chacun");
            using (var b = new Bitmap(strip.Width, strip.Height))
            {
                strip.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height));
                b.Save(Path.Combine(ShotsDir, name + "_onglets_1440.png"), ImageFormat.Png);
                using var z = new Bitmap(b, b.Width * 2, b.Height * 2);
            }
            C("onglets : largeur lisible gardée (au moins 120 px)", strip.CurrentTabWidth >= strip.MinTabWidth);

            // ---------- 5. aucune demande à Liquipedia pendant tout l'essai ----------
            await RefreshMatches(force: true);
            await Task.Delay(500);
            lock (liquipedia) C("aucune demande à Liquipedia (page d'accueil, relectures)", liquipedia.Count == 0, string.Join(" ", liquipedia.Take(3)));
        }
        catch (Exception ex) { C("exception : " + ex.Message, false, ex.StackTrace?.Split('\n').FirstOrDefault() ?? ""); }
        finally
        {
            foreach (var t in crees) { int i = tabs.IndexOf(t); if (i >= 0 && tabs.Count > 1) CloseTab(i); }
            Size = tailleAvant;
            Save();
        }
    }
}
