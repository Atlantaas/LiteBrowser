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
            // Jury J2 (D5) : l'entrée complète de l'arc ne se joue qu'au 1er accueil du jour ; les tests d'avant (même dossier de
            // données) ont pu la consommer : on repart d'une journée neuve, puis on recharge
            // L3 : la page décide de l'entrée du jour à son chargement (arc ET cascade) : on attend qu'elle l'ait fait avant d'effacer
            for (int i = 0; i < 80 && (await core.ExecuteScriptAsync("document.readyState")).Trim('"') != "complete"; i++) await Task.Delay(25);
            await core.ExecuteScriptAsync("localStorage.removeItem('lb.introJour')");
            core.Reload();
            for (int i = 0; i < 40 && (await core.ExecuteScriptAsync("document.querySelectorAll('.rise').length")) == "0"; i++) await Task.Delay(25);
            await Task.Delay(60);
            var a1 = await core.ExecuteScriptAsync(anims);
            await ShotAsync(name + "_1_entree");
            C("entrée de l'accueil : les blocs montent (animation « rise »)", a1.Contains("rise"), a1);
            C("… en cascade : un délai différent par bloc", (await core.ExecuteScriptAsync(
                "new Set([...document.querySelectorAll('.rise')].map(e => getComputedStyle(e).animationDelay)).size")).Trim('"') is var n && int.TryParse(n, out var k) && k >= 4, n);

            // la carte « Prochaine prière » attend les horaires : jusqu'à 8 s
            string hasArc = "false";
            for (int i = 0; i < 80 && hasArc != "true"; i++) { hasArc = await core.ExecuteScriptAsync("!!document.querySelector('#now .arc .sun')"); if (hasArc != "true") await Task.Delay(50); }
            if (hasArc == "true")
            {
                // Pellicule : l'arc qui se compose, image par image
                var t0 = DateTime.Now;
                var a2 = await core.ExecuteScriptAsync(anims);
                var first = await core.ExecuteScriptAsync("JSON.stringify({ nt: document.querySelector('#now .nt').getAnimations().length + document.getElementById('now').getAnimations().length, cd: document.getElementById('nowCd').getAnimations().length, op: getComputedStyle(document.querySelector('#now .nt')).opacity })");
                foreach (var (ms, tag) in new[] { (150, "a"), (450, "b"), (750, "c"), (1050, "d"), (1350, "e"), (1700, "f") })
                {
                    var wait = ms - (int)(DateTime.Now - t0).TotalMilliseconds;
                    if (wait > 0) await Task.Delay(wait);
                    await ShotAsync(name + "_arc_" + tag);
                }
                C("arc du jour (1er accueil du jour) : horizon et arc qui s'encrent, repères qui s'allument, point qui voyage",
                    a2.Contains("ink") && a2.Contains("pop") && a2.Contains("travel") && a2.Contains("ripple"), a2);
                C("… nom de la prière et compte à rebours visibles dès la 1re image (aucune animation dessus)",
                    first.Replace("\\", "") is var f1 && f1.Contains("\"nt\":0") && f1.Contains("\"cd\":0") && f1.Contains("\"op\":\"1\"") && !a2.Contains("reveal") && !a2.Contains("cdIn"), first);
                var tim = await core.ExecuteScriptAsync("(() => { const t = document.querySelector('#now .sun').getAnimations().find(a => a.animationName === 'travel'); const ends = [...document.querySelector('#now').getAnimations({ subtree: true })].filter(a => ['ink', 'pop', 'lbl', 'sunIn', 'travel', 'glowIn'].includes(a.animationName)).map(a => { const g = a.effect.getComputedTiming(); return g.endTime - (parseFloat(getComputedStyle(document.querySelector('#now .pw')).getPropertyValue('--el')) || 0); }); return (t ? t.effect.getTiming().duration : -1) + '|' + Math.round(Math.max(...ends)); })()");
                var tp = tim.Trim('"').Split('|');
                C("… entrée courte : trajet du point 900 ms, tout posé avant 1,6 s (l'onde de 600 ms part à 1,3 s)",
                    tp.Length == 2 && tp[0] == "900" && int.TryParse(tp[1], out var endMs) && endMs <= 1600, tim);
                var day = await core.ExecuteScriptAsync("localStorage.getItem('lb.introJour') === new Date().toLocaleDateString('sv')");
                C("… la date du jour est notée (lb.introJour) : les autres onglets du jour ne la rejouent pas", day == "true", day);
                C("… un repère par horaire (lever compris)", (await core.ExecuteScriptAsync("document.querySelectorAll('#now .arc .tk').length")) == "6");
                C("… dessiné en pixels réels (pas étiré)", (await core.ExecuteScriptAsync(
                    "(() => { const a = document.querySelector('#now .arc'), s = a.querySelector('svg'); return Math.abs(+s.getAttribute('width') - a.clientWidth) <= 2; })()")) == "true");
                // redessin pendant l'entrée : l'animation continue (décalage --el) au lieu de repartir de zéro
                var cont = await core.ExecuteScriptAsync("(() => { document.getElementById('nowCd').__t = ''; renderNow(); const w = document.querySelector('#now .pw'); return w.classList.contains('intro') + ' ' + w.style.getPropertyValue('--el'); })()");
                C("… redessinée pendant l'entrée : elle continue là où elle en était", cont.Contains("true -") || cont.Contains("false"), cont);
                await Task.Delay(Math.Max(0, 2000 - (int)(DateTime.Now - t0).TotalMilliseconds));
                var gap = await core.ExecuteScriptAsync(
                    "(() => { const p = document.querySelector('#now .arc .done'), q = p.getPointAtLength(p.getTotalLength()), a = document.querySelector('#now .arc').getBoundingClientRect(), r = document.querySelector('#now .sun').getBoundingClientRect(); return Math.round(Math.hypot(r.left + r.width / 2 - a.left - q.x, r.top + r.height / 2 - a.top - q.y)); })()");
                C("à l'arrivée : le point est exactement au bout du trait parcouru", int.TryParse(gap.Trim('"'), out var g) && g <= 2, gap + " px");
                // En journée (simulé : Dhuhr + 1 h 30) : l'arc se recompose, le point monte sur l'arc, lueur sous le trajet
                var dayJs = "(() => { const pi = prayerInfo(); pi.now = new Date(pi.times.find(t => t.key === 'Dhuhr').d.getTime() + 90 * 60000); pi.next = pi.times.find(t => t.key === 'Asr');"
                    + " const box = document.getElementById('now'), w = box.querySelector('.pw'); w.classList.remove('intro'); void w.offsetWidth;"
                    + " w.querySelector('.arc').outerHTML = dayArc(pi, Math.round(box.clientWidth - 48)); w.style.setProperty('--el', '0ms'); w.classList.add('intro');"
                    + " return !!box.querySelector('.arc .glow') + ' ' + box.querySelectorAll('.arc .tk.past').length; })()";
                var dayRes = await core.ExecuteScriptAsync(dayJs);
                var t1 = DateTime.Now;
                foreach (var (ms, tag) in new[] { (550, "g"), (900, "h"), (1700, "i") })
                {
                    var wait = ms - (int)(DateTime.Now - t1).TotalMilliseconds;
                    if (wait > 0) await Task.Delay(wait);
                    await ShotAsync(name + "_arc_" + tag);
                }
                C("en journée : lueur sous le trajet, Fajr, lever et Dhuhr passés (pleins)", dayRes.Contains("true 3"), dayRes);
                // Jury J2 (D6) : un repère passé s'allume quand le point passe dessus : à l'instant --d, le point est sur le repère
                var pass = await core.ExecuteScriptAsync("(() => { const sun = document.querySelector('#now .sun'), tr = sun.getAnimations().find(a => a.animationName === 'travel'), ar = document.querySelector('#now .arc').getBoundingClientRect();"
                    + " if (!tr) return 'pas de trajet'; const out = [...document.querySelectorAll('#now .arc .tk.past')].map(g => { tr.pause(); tr.currentTime = parseFloat(g.style.getPropertyValue('--d')); const r = sun.getBoundingClientRect(), m = g.transform.baseVal[0].matrix;"
                    + " return Math.round(Math.hypot(r.left + r.width / 2 - ar.left - m.e, r.top + r.height / 2 - ar.top - m.f)); }); tr.finish(); return out.join(','); })()");
                var gaps = pass.Trim('"').Split(',');
                C("repères passés : chacun s'allume au passage du point (écart ≤ 3 px à l'instant où il s'allume)",
                    gaps.Length == 3 && gaps.All(x => int.TryParse(x, out var v) && v <= 3), pass + " px");
                await core.ExecuteScriptAsync("document.getElementById('now').__html = ''; renderNow()");
                await Task.Delay(2200); // le compte à rebours refait un tour : les chiffres qui changent roulent
                // Perf P3 : au-delà de 10 min le compteur ne change qu'à la minute (« 4 h 32 ») : la mécanique est vérifiée sur un passage de minute
                var rolls = await core.ExecuteScriptAsync("(() => { const e = document.createElement('span'); setCd(e, fmtCd(4 * 3600000 + 32 * 60000 + 500)); setCd(e, fmtCd(4 * 3600000 + 33 * 60000 + 500)); return e.querySelectorAll('.d').length + '/' + e.querySelectorAll('.roll').length; })()");
                await ShotAsync(name + "_3_chiffres");
                var parts = rolls.Trim('"').Split('/');
                C("compte à rebours : chiffres séparés, seuls ceux qui changent roulent",
                    parts.Length == 2 && int.Parse(parts[0]) >= 6 && int.Parse(parts[1]) >= 1 && int.Parse(parts[1]) < int.Parse(parts[0]), rolls);
                var running = await core.ExecuteScriptAsync("JSON.stringify(document.getAnimations().filter(a => a.playState === 'running' && !a.animationName.startsWith('roll')).map(a => a.animationName))");
                C("après 4 s : plus rien ne tourne, hormis le chiffre qui roule chaque seconde (pas de boucle hors des 10 dernières minutes)", running.Contains("[]") || running.Contains("breatheSun"), running);
            }
            else C("carte prière affichée (horaires reçus)", false, "pas d'horaires en 8 s : arc et chiffres non vérifiés");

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

            // Jury J2 (D5) : 2e accueil du même jour : l'arc est déjà posé, il apparaît en fondu court
            await NewTab(HomeUrl);
            var c2 = Cur.View.CoreWebView2;
            string arc2 = "false";
            for (int i = 0; i < 80 && arc2 != "true"; i++) { arc2 = await c2.ExecuteScriptAsync("!!document.querySelector('#now .arc .sun')"); if (arc2 != "true") await Task.Delay(25); }
            var q = await c2.ExecuteScriptAsync("(() => { const w = document.querySelector('#now .pw'), an = document.querySelector('#now').getAnimations({ subtree: true }); return w.className + '|' + an.map(a => a.animationName + ':' + a.effect.getTiming().duration).join(','); })()");
            await ShotAsync(name + "_5_deuxieme_onglet");
            C("2e onglet du jour : pas de nouvelle entrée, l'arc déjà posé apparaît en fondu de 180 ms", arc2 == "true" && q.Contains("quick") && q.Contains("arcFade:180") && !q.Contains("travel") && !q.Contains("ink"), q);
        }
        catch (Exception ex) { C("test motion sans exception", false, ex.Message); }
        finally { if (FocusOn) StopFocus(); }
        System.IO.File.WriteAllLines(System.IO.Path.Combine(ShotsDir, name + ".txt"), r);
    }
}
