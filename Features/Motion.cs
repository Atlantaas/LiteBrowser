// Motion de l'accueil (v5.0.1) : test hors écran « nom=motion ».
// Vérifie que l'entrée en cascade, la barre qui se trace, les chiffres qui roulent et le trait de la Bulle Focus
// tournent vraiment, puis que TOUT disparaît avec « réduire les animations » (prefers-reduced-motion émulé par CDP).
// Prend aussi des images en plein mouvement pour les captures.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

partial class BrowserForm
{
    async Task MotionTest(string name)
    {
        var r = new List<string>();
        void C(string what, bool ok, string d = "") => r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : ""));
        const string anims = "JSON.stringify(document.getAnimations().map(a => a.animationName))";
        try
        {
            await NewTab(HomeUrl);
            var core = Cur.View.CoreWebView2;
            await Task.Delay(140);
            var a1 = await core.ExecuteScriptAsync(anims);
            await ShotAsync(name + "_1_entree");
            C("entrée de l'accueil : les blocs montent (animation « rise »)", a1.Contains("rise"), a1);
            C("… en cascade : un délai différent par bloc", (await core.ExecuteScriptAsync(
                "new Set([...document.querySelectorAll('.rise')].map(e => getComputedStyle(e).animationDelay)).size")).Trim('"') is var n && int.TryParse(n, out var k) && k >= 4, n);

            // la carte « Prochaine prière » attend les horaires : jusqu'à 8 s
            string hasBar = "false";
            for (int i = 0; i < 80 && hasBar != "true"; i++) { hasBar = await core.ExecuteScriptAsync("!!document.querySelector('#now .nbar i')"); if (hasBar != "true") await Task.Delay(100); }
            if (hasBar == "true")
            {
                var a2 = await core.ExecuteScriptAsync(anims);
                await Task.Delay(250);
                await ShotAsync(name + "_2_barre");
                C("carte prière : la barre se trace (animation « draw »)", a2.Contains("draw") || (await core.ExecuteScriptAsync("document.querySelector('#now .nbar i').className")).Contains("draw"), a2);
                await Task.Delay(2600);
                var rolls = await core.ExecuteScriptAsync("document.querySelectorAll('#nowCd .d').length + '/' + document.querySelectorAll('#nowCd .roll').length");
                await ShotAsync(name + "_3_chiffres");
                var parts = rolls.Trim('"').Split('/');
                C("compte à rebours : chiffres séparés, seuls ceux qui changent roulent",
                    parts.Length == 2 && int.Parse(parts[0]) >= 6 && int.Parse(parts[1]) >= 1 && int.Parse(parts[1]) < int.Parse(parts[0]), rolls);
            }
            else C("carte prière affichée (horaires reçus)", false, "pas d'horaires en 8 s : barre et chiffres non vérifiés");

            C("après l'entrée : la classe intro est retirée (rien ne rejoue)", (await core.ExecuteScriptAsync("document.body.classList.contains('intro')")) == "false");

            StartFocus(25);
            string lit = "false";
            for (int i = 0; i < 30 && lit != "true"; i++) { await Task.Delay(50); lit = await core.ExecuteScriptAsync("document.getElementById('focus').classList.contains('lit')"); }
            await ShotAsync(name + "_4_focus");
            C("Bulle Focus lancée : un trait d'accent se dessine (« sweep »)", lit == "true", lit);
            StopFocus(false);
            await Task.Delay(1500);
            C("… et s'efface tout seul", (await core.ExecuteScriptAsync("document.getElementById('focus').classList.contains('lit')")) == "false");

            // réduire les animations
            await core.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia", "{\"features\":[{\"name\":\"prefers-reduced-motion\",\"value\":\"reduce\"}]}");
            core.Reload();
            await Task.Delay(1500);
            var a3 = await core.ExecuteScriptAsync(anims);
            C("« réduire les animations » : aucune animation sur l'accueil", a3 == "\"[]\"" || a3 == "[]", a3);
            var cd = await core.ExecuteScriptAsync("(document.getElementById('nowCd') || {}).textContent || ''");
            C("… compte à rebours en minutes seules, sans chiffres qui roulent", !cd.Contains(":") && (await core.ExecuteScriptAsync("document.querySelectorAll('#nowCd .d').length")) == "0", cd);
            await core.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia", "{\"features\":[]}");
        }
        catch (Exception ex) { C("test motion sans exception", false, ex.Message); }
        finally { if (FocusOn) StopFocus(); }
        System.IO.File.WriteAllLines(System.IO.Path.Combine(ShotsDir, name + ".txt"), r);
    }
}
