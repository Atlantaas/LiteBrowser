// Test hors écran « nom=barre » (v5.0.3) : la nouvelle tête Chronographe et son mouvement.
// Aiguille qui glisse puis se pose, adresse lisible (hôte / chemin / puce) qui rend la main à la saisie, halo du focus,
// bulle avec sa trotteuse, menu qui arrive en glissant, et tout qui saute à l'état final avec « réduire les animations ».
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using LiteCore;

partial class BrowserForm
{
    async Task BarreTest(string name)
    {
        var r = new List<string>();
        void C(string what, bool ok, string d = "") => r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : ""));
        try
        {
            Anim.Force(true);
            // ---- adresse lisible
            // des favoris, pour que la barre des favoris soit sur les captures (dossier de test, jamais ceux de l’utilisateur)
            if (favorites.Count == 0)
            {
                foreach (var (t, u) in new[] { ("YouTube", "https://www.youtube.com/"), ("Twitch", "https://www.twitch.tv/"), ("Gentle Mates", "https://gentlemates.com/"),
                    ("Mawaqit", "https://mawaqit.net/"), ("Wikipédia", "https://fr.wikipedia.org/"), ("Météo-France", "https://meteofrance.com/") })
                    favorites.Add((t, u));
                showFavBar = true;
                RefreshFavBar();
                PerformLayout();
            }
            await NewTab("https://example.com/chemin/de/test?x=1");
            for (int i = 0; i < 120 && (Cur.Loading || Core?.Source?.StartsWith("https://example.com") != true); i++) await Task.Delay(50);
            content.Focus();
            await Task.Delay(150);
            UpdateUi();
            C("adresse lisible : l'hôte seul en semi-gras", addr.View.Visible && addr.Host == "example.com", $"visible={addr.View.Visible} hôte={addr.Host}");
            C("… le chemin à côté, en gris", addr.Rest.StartsWith("/chemin"), addr.Rest);
            C("… la vraie saisie garde l'adresse complète", addr.Box.Text.Contains("example.com/chemin"), addr.Box.Text);
            C("… le lecteur d'écran lit l'adresse complète", addr.AccessibleName?.Contains("example.com") == true, addr.AccessibleName ?? "");
            await ShotAsync(name + "_1_adresse");
            addr.Box.Focus();
            await Task.Delay(260);
            C("clic dans le champ : la saisie revient", !addr.View.Visible && addr.Box.Focused);
            C("… halo d'accent en place", addr.FocusAmount > .95f, addr.FocusAmount.ToString("0.00"));
            await ShotAsync(name + "_2_focus");
            content.Focus();
            Cur.View.Focus();
            await Task.Delay(260);
            C("champ quitté : l'adresse lisible revient, sans halo", addr.View.Visible && addr.FocusAmount < .05f, $"{addr.View.Visible} {addr.FocusAmount:0.00}");

            // page intégrée : puce « LiteBrowser » et nom de la page
            await NewTab(SettingsUrl);
            for (int i = 0; i < 80 && Cur.Loading; i++) await Task.Delay(50);
            content.Focus(); Cur.View.Focus();
            await Task.Delay(150);
            UpdateUi();
            C("page intégrée : puce « LiteBrowser » + nom de la page", addr.Chip == "LiteBrowser" && addr.Host == "Réglages", $"{addr.Chip} / {addr.Host}");

            // ---- aiguille
            int a = tabs.IndexOf(Cur), b = a == 0 ? 1 : 0;
            SelectTab(b);
            await Task.Delay(40);
            C("changement d'onglet : l'aiguille part en glissant", !strip.NeedleSettled);
            await ShotAsync(name + "_3_aiguille_en_route");
            await Task.Delay(420);
            var tb = strip.TabBounds(b);
            var nb = strip.NeedleBounds;
            float gap = Math.Abs(nb.X + nb.Width / 2 - (tb.X + tb.Width / 2f));
            C("… puis se pose, centrée sous le nouvel onglet", strip.NeedleSettled && gap <= 1.5f, $"écart {gap:0.0} px");
            await ShotAsync(name + "_4_aiguille_posee");

            Anim.Force(false);
            SelectTab(a);
            C("« réduire les animations » : l'aiguille saute directement", strip.NeedleSettled);
            Anim.Force(true);

            // ---- bulle et sa trotteuse
            ToolMessage("Bulle de test", "La trotteuse du bas se vide en 6 secondes.");
            await Task.Delay(900);
            float left = toolToast?.LifeLeft ?? 1;
            C("bulle : la trotteuse avance", left < .95f && left > .6f, left.ToString("0.00"));
            await ShotAsync(name + "_5_bulle");
            toolToast?.Hide();

            // ---- menu qui glisse
            ShowMenu();
            await Task.Delay(40);
            var early = lastMenu?.Location.Y ?? 0;
            await ShotAsync(name + "_6_menu");
            await Task.Delay(300);
            var late = lastMenu?.Location.Y ?? 0;
            C("menu : il arrive en glissant puis se pose", lastMenu?.Visible == true && early <= late, $"{early} → {late}");
            lastMenu?.Close();

            // ---- démarrage : mise à l'heure
            strip.Wind();
            await Task.Delay(30);
            C("mise à l'heure : l'aiguille repart du bord gauche", !strip.NeedleSettled);
            await Task.Delay(600);
            C("… et se pose sous l'onglet actif", strip.NeedleSettled);
        }
        catch (Exception ex) { C("test barre sans exception", false, ex.Message); }
        finally { Anim.Force(null); }
        System.IO.File.WriteAllLines(System.IO.Path.Combine(ShotsDir, name + ".txt"), r);
    }

    // Test hors écran « nom=nlpont » (sans son) : le pont LiteBrowser ↔ Nur Live refait (rediffusion d'un temps fort, durée des lives, touches relayées).
    async Task NlPontTest(string name)
    {
        var r = new List<string>();
        void C(string what, bool ok, string d = "") => r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : ""));
        try
        {
            C("touches relayées depuis un lecteur : P, B, W, F, M, G, R, H et Maj (par le caractère : juste en AZERTY)", NurLive.KeyRelayScript.Contains("[tcpbwfmgrh]") && NurLive.KeyRelayScript.Contains("e.key.toLowerCase()") && NurLive.KeyRelayScript.Contains("shift: e.shiftKey"));
            await NewTab(NurLive.Url);
            var core = Core;
            string has = "false";
            for (int i = 0; i < 60 && has != "true"; i++) { await Task.Delay(250); try { has = await core.ExecuteScriptAsync("!!(window.nur && window.nur.vodAt)"); } catch { } }
            C("window.nur.vodAt existe", has == "true", has);
            // ExecuteScriptAsync ne suit pas les promesses : on relit le résultat posé dans la page
            await core.ExecuteScriptAsync("window.nur.vodAt('gentlemates', Date.now() - 3600000).then(v => window.__vod = JSON.stringify(v))");
            string got = "null";
            for (int i = 0; i < 40 && (got == "null" || got == "undefined"); i++) { await Task.Delay(250); got = await core.ExecuteScriptAsync("window.__vod"); }
            got = System.Text.Json.JsonSerializer.Deserialize<string>(got) ?? "";
            C("rediffusion d'un temps fort : une adresse Twitch (exacte ou la liste des rediffusions)", got.Contains("https://www.twitch.tv/") && got.Contains("\"exact\""), got);
            await RefreshStatus();
            var live = liveStatus.Where(kv => kv.Value.Live == true).ToList();
            C("durée du live : début connu pour chaque chaîne Twitch en live", live.Where(kv => kv.Key.StartsWith("twitch:")).All(kv => kv.Value.Since > 0),
                live.Count == 0 ? "aucune chaîne en live en ce moment (rien à mesurer)" : string.Join(", ", live.Select(kv => kv.Key + "=" + kv.Value.Since)));
            await ShotAsync(name + "_nurlive");
        }
        catch (Exception ex) { C("test du pont Nur Live sans exception", false, ex.Message); }
        System.IO.File.WriteAllLines(System.IO.Path.Combine(ShotsDir, name + ".txt"), r);
    }

    // Test hors écran « nom=priere » : vraie page Mawaqit (illisible depuis déc. 2026) → horaires lus dans le calendrier
    // de mosquée gardé sur le disque (LITEBROWSER_PRIERE_CAL), jamais un calcul ni une carte vide.
    async Task PriereTest(string name)
    {
        var r = new List<string>();
        void C(string what, bool ok, string d = "") => r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : ""));
        try
        {
            prayerSource = "mosque";
            // la mosquée du calendrier de test (son nom court est lu dans le fichier, rien n’est écrit ici)
            string calSlug = null;
            try { var cp = Environment.GetEnvironmentVariable("LITEBROWSER_PRIERE_CAL"); if (cp != null && System.IO.File.Exists(cp)) calSlug = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(cp)).RootElement.GetProperty("slug").GetString(); } catch { }
            prayerMosque = "https://mawaqit.net/fr/" + (calSlug ?? "mosquee-exemple");
            prayerOffsets = "";
            await RefreshPrayers();
            for (int i = 0; i < 80 && prayerBusy; i++) await Task.Delay(250);
            C("horaires de la mosquée affichés (pas de carte vide)", prayerDay != null && prayerError == null, prayerError ?? "");
            C("source : calendrier Mawaqit de Sanctuary (ou Mawaqit en direct s'il redevient lisible)",
                prayerDay != null && (prayerDay.Source.Contains("calendrier Mawaqit") || !prayerDay.Source.Contains("·")), prayerDay?.Source ?? "");
            var dh = prayerDay?.Times.FirstOrDefault(t => t.Key == "Dhuhr").Time;
            C("Dhuhr fixé par la mosquée (13:00 en hiver), pas un calcul", dh == new TimeSpan(13, 0, 0), dh?.ToString() ?? "");
            C("pastille de la barre remplie", (prayerChip.Tag as string) == "on" && prayerChip.Text.Contains(":"), prayerChip.Text);
            C("date hégirienne présente", (prayerDay?.Hijri ?? "").Length > 4, prayerDay?.Hijri ?? "");
            await NewTab();
            await Task.Delay(2500);
            await ShotAsync(name + "_accueil");
        }
        catch (Exception ex) { C("test des prières sans exception", false, ex.Message); }
        System.IO.File.WriteAllLines(System.IO.Path.Combine(ShotsDir, name + ".txt"), r);
    }
}
