// Mode lecture (refonte v5) : Alt+L, palette F2 (« lecture »), menu ☰.
// Le texte principal de l'article est repéré DANS la page (script ExtractScript : le bloc qui contient le plus de paragraphes),
// puis affiché dans la page intégrée lecture.html (titres Lora, texte Figtree, taille réglable, temps de lecture).
// Sécurité : lecture.html ne garde qu'une liste fermée de balises, sans aucun attribut sauf liens http(s) et images https,
// et sa politique de contenu interdit tout script venu de l'article. Rien ne quitte le PC.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using LiteCore;

partial class BrowserForm
{
    const string ReaderUrl = "https://litebrowser.home/lecture.html";
    static bool IsReaderPage(string url) => url != null && url.StartsWith(ReaderUrl, StringComparison.OrdinalIgnoreCase);
    /// Article extrait, par onglet (gardé tant que l'onglet vit ; une page de lecture restaurée sans lui propose d'ouvrir l'article).
    readonly ConditionalWeakTable<BrowserTab, string> readerData = new();
    string readerSize = "m", readerFont = "serif";

    /// Repère l'article : titre, site, HTML brut du bloc principal, nombre de mots. { ok:false, why } si rien d'assez long.
    internal const string ExtractScript = @"(() => {
  try {
    const strip = 'form,header'; // retirés du clone seulement : des sites entiers tiennent dans un <form> (ASP.NET)
    const bad = 'script,style,noscript,iframe,button,input,select,textarea,nav,aside,footer,svg,canvas,video,audio,[hidden],.ad,.ads,.advert,.share,.social,.comments,#comments,.related,.newsletter,.mw-editsection,.reference,.navbox,.infobox,.toc,#toc,.metadata,.noprint,.cookie,.paywall';
    const words = t => (t.match(/[\p{L}\p{N}]+/gu) || []).length;
    // mots des paragraphes d'un bloc (paragraphes noyés dans les liens, menus, encadrés : comptés à moitié ou pas)
    const score = el => { let s = 0; for (const p of el.querySelectorAll('p')) { if (p.closest(bad)) continue; const w = words(p.innerText || ''); const lw = [...p.querySelectorAll('a')].reduce((n, a) => n + words(a.innerText || ''), 0); s += lw > w * .5 ? w / 4 : w; } return s; };
    // on part de la page et on descend tant qu'un seul enfant porte presque tout le texte : le plus petit bloc qui contient l'article
    let best = document.querySelector('article, [itemprop=articleBody], main, [role=main]') || document.body;
    if (score(best) < score(document.body) * .5) best = document.body;
    for (let guard = 0; guard < 30; guard++) {
      const total = score(best); if (!total) break;
      let next = null;
      for (const ch of best.children) { if (ch.matches(bad)) continue; if (score(ch) >= total * .85) { next = ch; break; } }
      if (!next) break; best = next;
    }
    const bestScore = score(best);
    if (!best || !bestScore) return JSON.stringify({ ok: false, why: 'aucun texte' });
    const clone = best.cloneNode(true);
    clone.querySelectorAll(bad).forEach(x => x.remove());
    clone.querySelectorAll(strip).forEach(x => { if (words(x.innerText || x.textContent || '') < 60) x.remove(); });
    // images paresseuses : la vraie adresse est souvent dans data-src
    clone.querySelectorAll('img').forEach(i => { const d = i.getAttribute('data-src') || i.getAttribute('data-lazy-src'); if (d) i.setAttribute('src', new URL(d, location.href).href); else if (i.src) i.setAttribute('src', i.src); });
    clone.querySelectorAll('a[href]').forEach(a => a.setAttribute('href', a.href));
    const n = words(clone.innerText || clone.textContent || '');
    const pw = [...clone.querySelectorAll('p, li, blockquote')].reduce((s, p) => s + words(p.textContent || ''), 0); // temps de lecture : le texte courant, pas les tableaux
    const h1 = document.querySelector('h1');
    const h1t = (h1?.innerText || '').trim();
    const title = (h1t.length > 3 && h1t.length < 200 ? h1t : document.querySelector('meta[property=""og:title""]')?.content || document.title || '').trim();
    const site = (document.querySelector('meta[property=""og:site_name""]')?.content || location.hostname.replace(/^www\./, '')).trim();
    if (n < 150) return JSON.stringify({ ok: false, why: 'trop court', words: n });
    return JSON.stringify({ ok: true, title, site, url: location.href, html: clone.innerHTML.slice(0, 600000), words: pw || n, lang: document.documentElement.lang || '' });
  } catch (e) { return JSON.stringify({ ok: false, why: String(e) }); }
})()";

    async Task OpenReader()
    {
        var t = Cur;
        var core = t?.View?.CoreWebView2;
        if (core == null) return;
        if (IsReaderPage(core.Source)) { ReaderExit(core); return; } // Alt+L une 2e fois : retour à la page
        if (!core.Source.StartsWith("http", StringComparison.OrdinalIgnoreCase) || IsLocalPage(core.Source))
        {
            ToolMessage("Mode lecture", "Ouvre d'abord un article (presse, blog, cours en ligne…).");
            return;
        }
        string raw;
        try { raw = JsonSerializer.Deserialize<string>(await core.ExecuteScriptAsync(ExtractScript)); }
        catch { ToolMessage("Mode lecture", "La page ne répond pas. Réessaie quand elle a fini de charger."); return; }
        try
        {
            using var d = JsonDocument.Parse(raw ?? "{}");
            if (!d.RootElement.TryGetProperty("ok", out var ok) || ok.ValueKind != JsonValueKind.True)
            {
                ToolMessage("Mode lecture", "Pas d'article assez long sur cette page (il faut au moins quelques paragraphes).");
                return;
            }
        }
        catch { ToolMessage("Mode lecture", "Impossible de lire cette page."); return; }
        if (!tabs.Contains(t)) return;
        readerData.AddOrUpdate(t, raw);
        Trace($"mode lecture : {core.Source}");
        core.Navigate(ReaderUrl + "#" + Uri.EscapeDataString(core.Source));
    }

    void SendReaderData(BrowserTab t, CoreWebView2 core)
    {
        readerData.TryGetValue(t, out var raw);
        // l'article gardé doit être celui de CETTE page de lecture (retour arrière vers une lecture plus ancienne : rien plutôt qu'un autre)
        try { using var d = JsonDocument.Parse(raw ?? "{}"); if (!(d.RootElement.TryGetProperty("url", out var au) && au.GetString() == ReaderTarget(core.Source))) raw = null; } catch { raw = null; }
        var json = JsonSerializer.Serialize(new
        {
            type = "lecture",
            theme = themeName,
            size = readerSize,
            font = readerFont,
            article = raw, // texte JSON brut, relu et nettoyé par la page
            url = ReaderTarget(core.Source),
        });
        try { core.PostWebMessageAsJson(json); } catch { }
    }

    static string ReaderTarget(string readerUrl)
    {
        int i = (readerUrl ?? "").IndexOf('#');
        if (i < 0) return null;
        try
        {
            var u = Uri.UnescapeDataString(readerUrl[(i + 1)..]);
            return Uri.TryCreate(u, UriKind.Absolute, out var x) && (x.Scheme == "http" || x.Scheme == "https") ? u : null;
        }
        catch { return null; }
    }

    void ReaderExit(CoreWebView2 core)
    {
        try
        {
            if (core.CanGoBack) core.GoBack();
            else if (ReaderTarget(core.Source) is string u) core.Navigate(u);
        }
        catch { }
    }

    bool HandleReaderMessage(CoreWebView2 core, BrowserTab t, string type, JsonElement root)
    {
        if (!IsReaderPage(core.Source)) return false;
        switch (type)
        {
            case "ready": SendReaderData(t, core); return true;
            case "lectureExit": ReaderExit(core); return true;
            case "lectureOpen": if (ReaderTarget(core.Source) is string u) core.Navigate(u); return true;
            case "lecturePrefs":
                if (root.TryGetProperty("size", out var s) && s.GetString() is "s" or "m" or "l" or "xl") readerSize = s.GetString();
                if (root.TryGetProperty("font", out var f) && f.GetString() is "serif" or "sans") readerFont = f.GetString();
                settings["reader.size"] = readerSize; settings["reader.font"] = readerFont;
                SaveSettings();
                return true;
        }
        return true; // la page de lecture n'a droit à rien d'autre
    }

    void ReaderLoadSettings()
    {
        if (settings.TryGetValue("reader.size", out var s) && s is "s" or "m" or "l" or "xl") readerSize = s;
        if (settings.TryGetValue("reader.font", out var f) && f is "serif" or "sans") readerFont = f;
    }

    // ================== Test hors écran : « nom=lecture » ==================

    async Task ReaderTest(string name)
    {
        var r = new List<string>();
        void C(string what, bool ok, string d = "") => r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : ""));
        async Task Wait(Func<bool> cond, int ms = 10000) { for (int i = 0; i < ms / 100 && !cond(); i++) await Task.Delay(100); }
        try
        {
            await NewTab("https://fr.wikipedia.org/wiki/Gentle_Mates");
            var core = Cur.View.CoreWebView2;
            await Wait(() => core.Source.Contains("wikipedia") && !Cur.Loading, 15000);
            await Task.Delay(1000);
            await OpenReader();
            await Wait(() => IsReaderPage(core.Source)); await Task.Delay(1500);
            C("article Wikipédia : le mode lecture s'ouvre", IsReaderPage(core.Source), core.Source);
            var title = await core.ExecuteScriptAsync("document.getElementById('title').textContent");
            C("… avec le titre de l'article", title.Contains("Gentle"), title);
            var info = await core.ExecuteScriptAsync("document.getElementById('meta').textContent");
            C("… le site et le temps de lecture", info.Contains("wikipedia") && info.Contains("min"), info);
            var paras = await core.ExecuteScriptAsync("document.querySelectorAll('#body p').length");
            C("… et ses paragraphes", int.TryParse(paras, out var np) && np >= 3, paras);
            var dirty = await core.ExecuteScriptAsync("document.querySelectorAll('#body script,#body style,#body iframe,#body [onclick],#body [style],#body [class]').length");
            C("aucun script, style ou attribut de l'article ne passe", dirty == "0", dirty);
            await ShotAsync(name + "_wikipedia");
            await core.ExecuteScriptAsync("document.querySelector('[data-size=xl]').click()"); await Task.Delay(300);
            C("taille du texte retenue", readerSize == "xl", readerSize);
            await core.ExecuteScriptAsync("document.querySelector('[data-size=m]').click()"); await Task.Delay(300);
            await core.ExecuteScriptAsync("document.getElementById('exit').click()");
            await Wait(() => core.Source.Contains("wikipedia.org/wiki"));
            C("« Revenir à la page » : retour à l'article d'origine", core.Source.Contains("wikipedia.org/wiki/Gentle"), core.Source);

            // page sans article : message, pas de page de lecture vide
            core.Navigate("https://example.com/");
            await Wait(() => core.Source.Contains("example.com") && !Cur.Loading); await Task.Delay(500);
            lastToolMessage = null;
            await OpenReader(); await Task.Delay(500);
            C("page sans article : message, on reste sur la page", !IsReaderPage(core.Source) && lastToolMessage == "Mode lecture", lastToolMessage ?? "(aucun message)");

            // article piégé : rien de son code ne doit s'exécuter dans la page de lecture (qui parle au navigateur)
            var trap = "<h2>Piège</h2><p onclick=\"window.pwned=3\" style=\"color:red\">Texte <img src=x onerror=\"window.pwned=1\"> <a href=\"javascript:window.pwned=2\">lien piégé</a> <a href=\"https://example.org/\">bon lien</a></p><script>window.pwned=4</script><iframe src=\"https://example.org\"></iframe><svg onload=\"window.pwned=5\"></svg>";
            readerData.AddOrUpdate(Cur, JsonSerializer.Serialize(new { ok = true, title = "<img src=x onerror=window.pwned=6>", site = "piege.test", url = "https://example.com/", html = trap, words = 400 }));
            core.Navigate(ReaderUrl + "#" + Uri.EscapeDataString("https://example.com/"));
            await Wait(() => IsReaderPage(core.Source)); await Task.Delay(1500);
            var pw = await core.ExecuteScriptAsync("String(window.pwned)");
            C("article piégé : aucun de ses scripts ne s'exécute", pw == "\"undefined\"", pw);
            var bad = await core.ExecuteScriptAsync("[...document.querySelectorAll('#body *')].filter(e=>[...e.attributes].some(a=>/^on/i.test(a.name)||a.name==='style')).length + document.querySelectorAll('#body script,#body iframe,#body svg').length + [...document.querySelectorAll('#body a')].filter(a=>!/^https?:/.test(a.getAttribute('href')||'')).length");
            C("… ni attribut on*/style, ni iframe/svg, ni lien javascript:", bad == "0", bad);
            var good = await core.ExecuteScriptAsync("document.querySelectorAll('#body a[href^=\"https://example.org\"]').length");
            C("… le lien normal est gardé", good == "1", good);
        }
        catch (Exception ex) { C("le test a planté", false, ex.ToString()); }
        System.IO.File.WriteAllLines(System.IO.Path.Combine(ShotsDir, name + ".txt"), r);
    }
}
