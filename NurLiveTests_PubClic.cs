// Tests réels de Nur Live : clic sur une pub en plein écran, et choix du principal en mode cinéma.
// Lancement : LITEBROWSER_SHOTS_PAGES="pubclic=nltest:PubClic" + LITEBROWSER_HORS_ECRAN=1 + LITEBROWSER_DATA neuf.
// 1. Plein écran (F11) : un lecteur Twitch ouvre une page (comme un clic sur la pub) → onglet à côté, Nur Live reste affiché,
//    le plein écran reste, la zone d'état le dit, les lives jouent toujours.
// 2. Hors Nur Live : un nouvel onglet affiché en plein écran fait sortir du plein écran (barre d'onglets visible, jamais coincé).
// 3. Cinéma : les boutons de la barre du cinéma changent le live principal (et le son).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using LiteCore;

partial class BrowserForm
{
    async Task NlTest_PubClic(string name)
    {
        var r = new List<string>();
        void Save() { try { File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r); } catch { } }
        void Check(string what, bool ok, string d = "") { r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : "")); Save(); }
        void Info(string what, string d = "") { r.Add("INFO  " + what + (d.Length > 0 ? " · " + d : "")); Save(); }
        try
        {
            for (int i = 0; i < 40 && !liveStatus.Values.Any(v => v.Live == true); i++) await Task.Delay(1000);
            var pool = new[] { "otplol_", "kamet0", "ibai", "gotaga", "squeezie", "zerator", "mystk", "doigby", "chowh1", "antoinedaniel", "eslcs", "lck", "lec", "riotgames", "valorant", "auronplay", "elxokas", "kaicenat", "xqc", "tarik", "shroud", "summit1g", "hasanabi" }
                .Select(k => new Channel { Platform = "twitch", Key = k, Label = k }).ToList();
            var ids = (await LiveStatus.FetchAsync(pool)).Where(kv => kv.Value.Live == true).Select(kv => kv.Key).Take(2).ToList();
            Check("2 lives Twitch en cours", ids.Count == 2, string.Join(", ", ids));
            if (ids.Count < 2) return;
            OpenMulti(ids, chat: false);
            await Task.Delay(30_000); // pub d'ouverture comprise
            var nlTab = Cur;
            var core = Core;
            Task<string> JsN(string code) => core.ExecuteScriptAsync(code);
            async Task<double> Played()
            {
                var a = await ProbePlayers(core, new HashSet<string>());
                await Task.Delay(4000);
                var b = await ProbePlayers(core, new HashSet<string>());
                return b.Select(p => (p["tAll"]?.GetValue<double>() ?? 0) - (a.FirstOrDefault(x => (string)x["id"] == (string)p["id"])?["tAll"]?.GetValue<double>() ?? 0)).DefaultIfEmpty(0).Min();
            }

            // 1. Plein écran + page ouverte par un lecteur
            SetFullscreen(true);
            await Task.Delay(1500);
            int before = tabs.Count;
            var frame = nlTab.PlayerFrames.Keys.FirstOrDefault();
            Check("lecteur Twitch trouvé", frame != null);
            if (frame != null) await frame.ExecuteScriptAsync("window.open('https://www.twitch.tv/', '_blank')");
            await Task.Delay(3000);
            Check("page de pub : un onglet de plus", tabs.Count == before + 1, $"{before} → {tabs.Count}");
            Check("page de pub : Nur Live reste affiché", Cur == nlTab, Cur?.Title ?? "");
            Check("page de pub : le plein écran reste", fullscreen);
            var st = await JsN("(document.querySelector('.status') || {}).textContent || ''");
            Check("page de pub : la zone d'état le dit", st.Contains("onglet à côté"), st);
            var d1 = await Played();
            Check("page de pub : les lives jouent toujours", d1 > 2, $"au moins +{d1:0.0} s en 4 s");

            // 2. Ailleurs : un onglet affiché en plein écran fait sortir du plein écran
            int extra = tabs.FindIndex(x => x != nlTab);
            await NewTab("https://www.twitch.tv/directory");
            await Task.Delay(2500);
            Check("nouvel onglet affiché en plein écran : sortie du plein écran", !fullscreen);
            SelectTab(tabs.IndexOf(nlTab));
            await Task.Delay(2000);
            for (int i = tabs.Count - 1; i >= 0; i--) if (tabs[i] != nlTab) CloseTab(i);
            await Task.Delay(2000);

            // 3. Cinéma : changer de principal depuis la barre du cinéma
            await JsN("window.nlShortcut('t')");
            await Task.Delay(2500);
            var chips = await JsN("document.querySelectorAll('.cine-bar .cine-live').length");
            Check("cinéma : un bouton par live", chips == "2", chips);
            var focusBefore = await JsN("(document.querySelector('.cine-bar .cine-live.on') || {}).textContent || ''");
            await JsN("(document.querySelector('.cine-bar .cine-live:not(.on)') || {click(){}}).click()");
            await Task.Delay(2500);
            var focusAfter = await JsN("(document.querySelector('.cine-bar .cine-live.on') || {}).textContent || ''");
            Check("cinéma : le principal a changé", focusAfter != focusBefore && focusAfter.Length > 4, $"{focusBefore} → {focusAfter}");
            var tiles = await JsN("JSON.stringify([...document.querySelectorAll('.stage .tile')].map(t => (t.classList.contains('is-main') ? '*' : '') + Math.round(t.getBoundingClientRect().width) + 'x' + Math.round(t.getBoundingClientRect().height)))");
            Info("cinéma : tuiles", tiles);
            await Task.Delay(8000);
            var d2 = await Played();
            Check("cinéma : les lives jouent après le changement", d2 > 2, $"au moins +{d2:0.0} s en 4 s");
            var a2 = await ProbePlayers(core, new HashSet<string>());
            int heard = a2.Count(p => p["muted"]?.GetValue<bool>() == false);
            Check("cinéma : un seul live avec le son", heard == 1, heard + " live(s) avec le son");
            await ShotAsync(name + "_cinema");
            SetFullscreen(false);
        }
        catch (Exception ex) { Check("test interrompu", false, ex.ToString()); }
        Save();
    }
}
