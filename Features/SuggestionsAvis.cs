// DA K1 : bandeau unique de l'accueil « Les suggestions de recherche Google sont coupées » (logique dans
// SuggestionsAvis.Logique.cs). « Les remettre » rallume les suggestions, « Garder coupées » ferme le bandeau pour toujours ;
// changer le réglage dans Réglages > Général compte aussi comme un choix.
using System;
using System.IO;
using System.Threading.Tasks;
using LiteCore;

partial class BrowserForm
{
    /// Au chargement des réglages (après la lecture de omni.suggest).
    void SuggestNoticeLoad()
    {
        var (on, notice) = SuggestionsAvis.Decide(settings.Count > 0,
            settings.TryGetValue("omni.suggest", out var s) ? s : null,
            settings.TryGetValue(SuggestionsAvis.Key, out var n) ? n : null);
        searchSuggest = on;
        settings[SuggestionsAvis.Key] = notice;
    }

    bool SuggestNoticeAsk => SuggestionsAvis.Ask(settings.TryGetValue(SuggestionsAvis.Key, out var n) ? n : null);

    /// Choix fait sur le bandeau de l'accueil (message « suggestNotice »).
    void SuggestNoticeChoose(bool on)
    {
        (searchSuggest, settings[SuggestionsAvis.Key]) = SuggestionsAvis.Choose(on);
        SaveSettings();
        RefreshLocalPages();
    }

    /// Test hors écran (appelé par BraveTest) : le bandeau apparaît, « Les remettre » allume les suggestions, il ne revient pas.
    async Task SuggestNoticeChecks(string name, Action<string, bool, string> check, Func<Microsoft.Web.WebView2.Core.CoreWebView2, string, Task<string>> js)
    {
        bool sgWas = searchSuggest;
        settings.TryGetValue(SuggestionsAvis.Key, out var noticeWas);
        try
        {
            searchSuggest = false; settings[SuggestionsAvis.Key] = "0"; // comme juste après la mise à jour
            await NewTab();
            await Task.Delay(2500);
            var home = Core;
            var st = await js(home, "JSON.stringify({on:!document.getElementById('sgb').hidden,t:document.getElementById('sgb').innerText})");
            check("suggestions : bandeau affiché après la mise à jour", st.Contains("\\\"on\\\":true") && st.Contains("coupées") && st.Contains("Les remettre") && st.Contains("Garder coupées"), st);
            await ShotAsync(name + "_suggestions");
            await js(home, "document.getElementById('sgOn').click()");
            await Task.Delay(1200);
            var saved = File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : "";
            check("« Les remettre » : suggestions allumées et enregistrées", searchSuggest && saved.Contains("omni.suggest=1") && saved.Contains(SuggestionsAvis.Key + "=1"),
                $"{searchSuggest} · {(saved.Contains(SuggestionsAvis.Key + "=1") ? "avis enregistré" : "avis absent du fichier")}");
            var gone = await js(home, "String(document.getElementById('sgb').hidden)");
            check("… le bandeau se ferme", gone == "\"true\"", gone);
            await NewTab();
            await Task.Delay(2500);
            var again = await js(Core, "String(document.getElementById('sgb').hidden)");
            check("… et ne revient pas sur un nouvel accueil", again == "\"true\"" && !SuggestNoticeAsk, again);

            searchSuggest = true; settings[SuggestionsAvis.Key] = "0"; // « Garder coupées »
            RefreshLocalPages(); await Task.Delay(800);
            await js(Core, "document.getElementById('sgOff').click()");
            await Task.Delay(1200);
            check("« Garder coupées » : suggestions coupées, avis fermé pour toujours", !searchSuggest && !SuggestNoticeAsk, "");

            var cases = new (bool had, string s, string n, bool on, string notice)[]
            {
                (false, null, null, false, "1"), (true, "0", null, false, "1"), (true, "1", null, false, "0"), (true, null, null, false, "0"), (true, "1", "1", true, "1"),
            };
            bool all = true;
            foreach (var c in cases) all &= SuggestionsAvis.Decide(c.had, c.s, c.n) == (c.on, c.notice);
            check("décision au démarrage : neuve = rien, « 0 » d'avant = rien, « 1 » d'avant = avis", all, "");
        }
        catch (Exception ex) { check("suggestions : pas d'erreur", false, ex.Message); }
        searchSuggest = sgWas;
        if (noticeWas != null) settings[SuggestionsAvis.Key] = noticeWas; else settings.Remove(SuggestionsAvis.Key);
        SaveSettings();
        RefreshLocalPages();
    }
}
