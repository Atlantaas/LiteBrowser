// DA K1 : test hors écran « da-k1 » (LITEBROWSER_SHOTS_PAGES=da-k1=da-k1) : jambages du grand titre de l'accueil (jour, nuit, 1440p),
// champ de la tâche du jour à 44 px en fenêtre étroite, une seule action pleine sur l'accueil avec des matchs (faux flux injecté dans la page).
// Ne touche à aucune donnée réelle : tout passe par le dossier de données des captures et l'état de la page.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

partial class BrowserForm
{
    /// Faux état de l'accueil : « prayer » (Maghrib dans 1 h, matchs lointains), « soon » (match dans 40 min), « live » (match en cours).
    static string DaK1Inject(string mode) => @"(() => {
      const s0 = Math.floor(Date.now() / 1000), mode = '" + mode + @"';
      const mk = (id, sec, opp, live) => Object.assign({ id, ts: s0 + sec, opp, oppShort: opp.slice(0, 3).toUpperCase(), game: 'lol', gameShort: 'LoL', gameLabel: 'League of Legends', tournament: 'Coupe de test', url: '#' }, live ? { status: 'live' } : {});
      const far = [mk('k1b', 26 * 3600, 'Karmine Corp'), mk('k1c', 50 * 3600, 'Team Heretics')];
      const ms = mode === 'live' ? [mk('k1a', -600, 'Vitality', true)].concat(far) : mode === 'soon' ? [mk('k1a', 40 * 60, 'Vitality')].concat(far) : far;
      state.m8 = Object.assign({}, state.m8, { loading: false, error: null, matches: ms });
      const at = m => { const d = new Date(Date.now() + m * 60000); return String(d.getHours()).padStart(2, '0') + ':' + String(d.getMinutes()).padStart(2, '0'); };
      const T = [['Fajr','Fajr',-600],['Sunrise','Lever du soleil',-540],['Dhuhr','Dhuhr',-300],['Asr','Asr',-120],['Maghrib','Maghrib',60],['Isha','Isha',150]];
      state.prayers = Object.assign({}, state.prayers, { city: 'Ville de test', times: T.map(([key, name, m]) => ({ key, name, time: at(m) })), error: null });
      renderMatches(); renderPrayers(); renderNow(); window.scrollTo({ top: 0, behavior: 'instant' });
      return document.querySelector('#now .nt') ? document.querySelector('#now .nt').textContent : 'pas de titre';
    })()";

    /// Hauteur d'encre du titre (ligne de base + jambage le plus bas de « gjpqy ») comparée à la boîte qui coupe (overflow:hidden).
    const string DaK1Title = @"(() => {
      const e = document.querySelector('#now .nt'); if (!e) return 'absent';
      const cs = getComputedStyle(e), c = document.createElement('canvas').getContext('2d');
      c.font = cs.fontWeight + ' ' + cs.fontSize + ' ' + cs.fontFamily;
      const m = c.measureText('Maghrib Fajr gjpqy'), lh = parseFloat(cs.lineHeight);
      const base = (lh - (m.fontBoundingBoxAscent + m.fontBoundingBoxDescent)) / 2 + m.fontBoundingBoxAscent;
      const r = e.getBoundingClientRect();
      return JSON.stringify({ t: e.textContent, need: +(base + m.actualBoundingBoxDescent).toFixed(1), box: e.clientHeight, x: Math.round(r.left), y: Math.round(r.top), w: Math.round(r.width), h: Math.round(r.height), dpr: devicePixelRatio });
    })()";

    const string DaK1Full = @"(() => {
      const vis = [...document.querySelectorAll('.btn.main, #now .go:not(.line)')].filter(b => b.offsetParent !== null && getComputedStyle(b).backgroundColor !== 'rgba(0, 0, 0, 0)');
      return JSON.stringify({ n: vis.length, labels: vis.map(b => b.textContent.trim()), watchLine: document.querySelectorAll('#matches [data-watch].btn.line').length });
    })()";

    async Task DaK1Test(string name)
    {
        var r = new List<string>();
        void C(string what, bool ok, string detail = "") => r.Add((ok ? "OK    " : "ÉCHEC ") + what + (detail.Length > 0 ? " · " + detail : ""));
        async Task<string> Js(CoreWebView2 c, string code) { try { return System.Text.Json.JsonSerializer.Deserialize<string>(await c.ExecuteScriptAsync(code)) ?? ""; } catch (Exception ex) { return "erreur " + ex.Message; } }
        var size = Size; var theme = themeName;
        try
        {
            await NewTab(HomeUrl);
            await Task.Delay(3000);
            var home = Cur.View.CoreWebView2;
            var o = Cur.View.PointToScreen(Point.Empty);
            r.Add($"INFO  décalage de la page dans la capture : {o.X - Location.X},{o.Y - Location.Y}");

            // 1. grand titre : jour, nuit, M8, puis 1440p
            foreach (var th in new[] { "light", "dark", "m8" })
            {
                SetTheme(th); await Task.Delay(900);
                var title = await Js(home, DaK1Inject("prayer")); await Task.Delay(400);
                var m = await Js(home, DaK1Title);
                C($"titre ({th}) : jambages entiers, « {title} »", Fits(m), m);
                await ShotAsync($"{name}_titre_{th}");
            }
            Size = new Size(2560, 1440); await Task.Delay(1200);
            await Js(home, DaK1Inject("prayer")); await Task.Delay(400);
            var big = await Js(home, DaK1Title);
            C("titre 1440p : jambages entiers", Fits(big), big);
            await ShotAsync($"{name}_titre_1440p");
            await Js(home, DaK1Inject("soon")); await Task.Delay(400);
            var vit = await Js(home, DaK1Title);
            C("titre d'un match (« Vitality ») 1440p : jambages entiers", Fits(vit), vit);

            // 2. accueil 1440p avec des matchs : une seule action pleine (Bulle Focus) ; en direct, le bouton de la carte « Maintenant » en plus
            var full = await Js(home, DaK1Full);
            C("1440p, match dans 40 min : une seule action pleine, « Lancer une Bulle Focus »", full.Contains("\"n\":1") && full.Contains("Bulle Focus") && !full.Contains("\"watchLine\":0"), full);
            await ShotAsync($"{name}_matchs_1440p");
            await Js(home, DaK1Inject("live")); await Task.Delay(400);
            var live = await Js(home, DaK1Full);
            C("1440p, match en direct : « Regarder » plein dans « Maintenant » + Bulle Focus, la liste en contour", live.Contains("\"n\":2") && live.Contains("Regarder") && live.Contains("Bulle Focus"), live);
            await ShotAsync($"{name}_matchs_direct_1440p");

            // 3. fenêtre étroite : champ de la tâche du jour à la hauteur du bouton
            Size = new Size(720, 900); await Task.Delay(1200);
            var dt = await Js(home, @"(() => { const i = document.getElementById('dtIn'), k = document.getElementById('dtKeep'); if (!i || !k) return 'pas de champ';
              document.getElementById('dtask').scrollIntoView({ block: 'center', behavior: 'instant' });
              return JSON.stringify({ champ: Math.round(i.getBoundingClientRect().height), bouton: Math.round(k.getBoundingClientRect().height), vw: innerWidth }); })()");
            C("étroite : champ de tâche à 44 px, comme le bouton", dt.Contains("\"champ\":44") && dt.Contains("\"bouton\":44"), dt);
            await Task.Delay(300);
            await ShotAsync($"{name}_etroite_tache");
            Size = size; await Task.Delay(900);
            var wide = await Js(home, "String(Math.round(document.getElementById('dtIn').getBoundingClientRect().height))");
            C("large : le champ garde 32 px", wide == "32", wide);
        }
        catch (Exception ex) { C("pas d'erreur", false, ex.ToString()); }
        Size = size;
        SetTheme(theme);
        File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r);

        static bool Fits(string json)
        {
            var n = System.Text.RegularExpressions.Regex.Match(json, "\"need\":([0-9.]+)");
            var b = System.Text.RegularExpressions.Regex.Match(json, "\"box\":([0-9]+)");
            return n.Success && b.Success && double.Parse(n.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) <= int.Parse(b.Groups[1].Value);
        }
    }
}
