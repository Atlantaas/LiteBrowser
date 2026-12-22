// Vendredi (Zaki A3) : du Maghrib du jeudi au Maghrib du vendredi, la carte « Maintenant » de l'accueil montre
// « Vendredi · Sourate Al-Kahf » (lien vers quran.com, aucun texte recopié) et l'heure de Jumu'a (mosquée, sinon Dhuhr).
// Une heure avant Jumu'a, une seule notification par vendredi propose la pause prière (mémorisée dans « vendredi.notif »).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using LiteCore;

partial class BrowserForm
{
    bool vendrediShown;

    TimeSpan? PrayerTimeOf(string key)
    {
        if (prayerDay == null) return null;
        foreach (var t in prayerDay.Times) if (t.Key == key) return t.Time;
        return null;
    }

    TimeSpan? JumuaToday => Vendredi.JumuaTime(prayerDay?.Jumua, PrayerTimeOf("Dhuhr"));

    /// Données de la ligne du vendredi pour l'accueil (null hors de la fenêtre jeudi Maghrib → vendredi Maghrib).
    object VendrediHome()
    {
        var now = NuitNow();
        if (!Vendredi.KahfWindow(now, PrayerTimeOf("Maghrib"))) return null;
        // Perf P1 : le jeudi soir, seule l'heure de la mosquée (jamais le Dhuhr du jeudi) ; sans elle, « Jumu'a demain » sans heure
        var j = Vendredi.HomeJumua(now, prayerDay?.Jumua, PrayerTimeOf("Dhuhr"));
        return new { kahf = Vendredi.KahfUrl, jumua = j is TimeSpan jt ? Vendredi.Hm(jt) : null, demain = now.DayOfWeek == DayOfWeek.Thursday };
    }

    /// Perf P1 : coupure du son programmée par le clic sur la notification de Jumu'a (null = rien de programmé).
    System.Windows.Forms.Timer jumuaTimer;
    DateTime? jumuaPauseAt;

    /// Clic sur « Jumu'a à 13:00 · Clique pour couper le son à 12:45 » : la pause prière est programmée pour 12:45,
    /// ou lancée tout de suite si 12:45 est déjà passé.
    void JumuaNotifClick(TimeSpan jumua)
    {
        CancelJumuaPause();
        var now = NuitNow();
        if (Vendredi.PauseAt(now, jumua) is not DateTime at) { StartPrayerPause(); return; }
        jumuaPauseAt = at;
        jumuaTimer = new System.Windows.Forms.Timer { Interval = (int)Math.Clamp((at - now).TotalMilliseconds, 1, int.MaxValue) };
        jumuaTimer.Tick += (_, _) => JumuaPauseNow();
        jumuaTimer.Start();
        ToolMessage("Jumu'a", Vendredi.ScheduledText(at, jumua), null, "Annuler", () =>
        {
            CancelJumuaPause();
            ToolMessage("Jumu'a", "Coupure annulée : rien ne sera coupé tout seul.");
        });
    }

    /// L'heure programmée est arrivée : pause prière (sans effet si elle est déjà en cours).
    void JumuaPauseNow()
    {
        CancelJumuaPause();
        if (!PrayerPaused) StartPrayerPause();
    }

    void CancelJumuaPause()
    {
        jumuaTimer?.Stop(); jumuaTimer?.Dispose(); jumuaTimer = null;
        jumuaPauseAt = null;
    }

    /// Appelé chaque minute (MinuteTick) : met l'accueil à jour à l'entrée et à la sortie de la fenêtre, et fait la notification.
    void VendrediTick()
    {
        var now = NuitNow();
        bool win = Vendredi.KahfWindow(now, PrayerTimeOf("Maghrib"));
        if (win != vendrediShown) { vendrediShown = win; RefreshLocalPages(); }
        if (prayerDay == null || !prayerNotify) return;
        var j = JumuaToday;
        var last = settings.TryGetValue("vendredi.notif", out var v) ? v : "";
        if (!Vendredi.ShouldRemind(now, j, last) || j is not TimeSpan jt) return;
        settings["vendredi.notif"] = Vendredi.DayKey(now); // une seule fois par vendredi, même après un redémarrage
        SaveSettings();
        Notify(Vendredi.RemindTitle(jt), Vendredi.RemindText(now, jt), () => JumuaNotifClick(jt)); // Perf P1 : le clic programme la coupure
    }

    // ================== Test hors écran « nom=vendredi » (horloge truquée, prières factices, rien de réel) ==================

    async Task VendrediTest(string name)
    {
        var r = new List<string>();
        void C(string what, bool ok, string d = "") => r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : ""));
        async Task<string> Js(Microsoft.Web.WebView2.Core.CoreWebView2 c, string s) { var p = c.ExecuteScriptAsync(s); return await Task.WhenAny(p, Task.Delay(4000)) == p ? p.Result : "(pas de réponse)"; }
        var oldDay = prayerDay; var oldNotify = prayerNotify;
        try
        {
            notifyTest = new List<string>();
            settings.Remove("vendredi.notif");
            prayerNotify = true;
            lastPrayerTry = DateTime.Now; // pas de rechargement des horaires pendant le test
            prayerDay = new PrayerDay
            {
                Date = DateTime.Today, City = "Mosquée de test", Hijri = "", Jumua = "13:00", Source = "Test hors écran",
                Times = { ("Fajr", "Fajr", new TimeSpan(6, 40, 0)), ("Sunrise", "Lever du soleil", new TimeSpan(8, 20, 0)), ("Dhuhr", "Dhuhr", new TimeSpan(12, 40, 0)),
                          ("Asr", "Asr", new TimeSpan(14, 30, 0)), ("Maghrib", "Maghrib", new TimeSpan(16, 50, 0)), ("Isha", "Isha", new TimeSpan(18, 30, 0)) }
            };
            var friday = DateTime.Today; while (friday.DayOfWeek != DayOfWeek.Friday) friday = friday.AddDays(1);
            int Jumuas() => notifyTest.Count(x => x.StartsWith("Jumu'a"));
            await NewTab();
            var home = Core;
            for (int i = 0; i < 80 && Cur.Loading; i++) await Task.Delay(100);
            await Task.Delay(1200);
            async Task<string> Line() => await Js(home, "(() => { const e = document.getElementById('vendredi'); return e ? e.innerText + ' | ' + e.querySelector('[data-kahf]').href : 'absente'; })()");
            async Task At(DateTime t) { nuitClockOffset = t - DateTime.Now; VendrediTick(); SendHomeData(home); await Task.Delay(700); }

            // ---- vendredi 10 h
            await At(friday.AddHours(10));
            var l = await Line();
            C("vendredi 10:00 : ligne « Vendredi · Sourate Al-Kahf » sur la carte Maintenant", l.Contains("Vendredi · Sourate Al-Kahf"), l);
            C("… lien vers quran.com/18 (rien de recopié)", l.Contains("https://quran.com/18"), l);
            C("… heure de Jumu'a de la mosquée", l.Contains("Jumu’a") && l.Contains("13:00") && !l.Contains("demain"), l);
            C("10:00 : pas encore de notification (plus d'une heure avant)", Jumuas() == 0, string.Join(" / ", notifyTest));
            await ShotAsync(name + "_1_vendredi_10h");
            // ---- vendredi 12:05 → une seule notification, même après plusieurs tours et un « redémarrage »
            await At(friday.AddHours(12).AddMinutes(5));
            VendrediTick(); VendrediTick();
            C("12:05 : une seule notification « Jumu'a à 13:00 · Clique pour couper le son à 12:45 »", Jumuas() == 1 && notifyTest.Contains("Jumu'a à 13:00 · Clique pour couper le son à 12:45"), string.Join(" / ", notifyTest));
            C("… mémorisée dans les réglages pour ce vendredi", settings.TryGetValue("vendredi.notif", out var vk) && vk == Vendredi.DayKey(friday), vk ?? "");
            await At(friday.AddHours(12).AddMinutes(30));
            C("12:30 : toujours une seule notification", Jumuas() == 1, Jumuas().ToString());
            // Perf P1 : le clic (12:30) programme la coupure à 12:45, sans rien couper tout de suite
            JumuaNotifClick(new TimeSpan(13, 0, 0)); await Task.Delay(300);
            C("clic à 12:30 : coupure programmée à 12:45, rien de coupé maintenant", !PrayerPaused && jumuaPauseAt == friday.AddHours(12).AddMinutes(45) && jumuaTimer?.Enabled == true,
                jumuaPauseAt?.ToString("HH:mm") ?? "rien");
            C("… le message le confirme, avec « Annuler »", lastToolMessage == "Jumu'a");
            await ShotAsync(name + "_1b_programmee");
            JumuaPauseNow(); await Task.Delay(300); // ce que fait le minuteur à 12:45
            C("12:45 : la pause prière se lance, plus rien de programmé", PrayerPaused && jumuaPauseAt == null && jumuaTimer == null);
            ResumePrayerPause(); await Task.Delay(300);
            // clic tardif (12:50, 12:45 déjà passé) : coupure tout de suite, jamais une heure passée
            await At(friday.AddHours(12).AddMinutes(50));
            JumuaNotifClick(new TimeSpan(13, 0, 0)); await Task.Delay(300);
            C("clic à 12:50 : son coupé tout de suite", PrayerPaused && jumuaPauseAt == null);
            ResumePrayerPause(); await Task.Delay(300);
            C("texte à 12:50 : « Clique pour couper le son maintenant »", Vendredi.RemindText(NuitNow(), new TimeSpan(13, 0, 0)) == "Clique pour couper le son maintenant");
            // ---- Jumu'a inconnue → Dhuhr (le vendredi seulement)
            prayerDay.Jumua = null;
            C("Jumu'a inconnue : on prend Dhuhr (12:40)", JumuaToday == new TimeSpan(12, 40, 0), JumuaToday?.ToString() ?? "");
            await At(friday.AddDays(-1).AddHours(21));
            l = await Line();
            C("jeudi 21:00 sans heure de la mosquée : « Jumu'a demain » sans heure (pas le Dhuhr du jeudi)", l.Contains("Jumu’a demain") && !l.Contains("12:40"), l);
            await ShotAsync(name + "_2b_jeudi_sans_heure");
            prayerDay.Jumua = "13:00";
            // ---- jeudi 21 h
            await At(friday.AddDays(-1).AddHours(21));
            l = await Line();
            C("jeudi 21:00 (après Maghrib) : la ligne est là, « Jumu'a demain »", l.Contains("Sourate Al-Kahf") && l.Contains("demain"), l);
            await ShotAsync(name + "_2_jeudi_21h");
            await At(friday.AddDays(-1).AddHours(15));
            l = await Line();
            C("jeudi 15:00 (avant Maghrib) : pas encore de ligne", l == "\"absente\"", l);
            // ---- vendredi après Maghrib, samedi
            await At(friday.AddHours(17));
            l = await Line();
            C("vendredi 17:00 (après Maghrib) : la ligne est partie", l == "\"absente\"", l);
            await At(friday.AddDays(1).AddHours(12).AddMinutes(5));
            l = await Line();
            C("samedi : rien (ni ligne, ni notification)", l == "\"absente\"" && Jumuas() == 1, l + " / " + Jumuas());
            await ShotAsync(name + "_3_samedi");
        }
        catch (Exception ex) { C("test vendredi sans exception", false, ex.Message); }
        finally { CancelJumuaPause(); nuitClockOffset = TimeSpan.Zero; notifyTest = null; prayerDay = oldDay; prayerNotify = oldNotify; }
        System.IO.File.WriteAllLines(System.IO.Path.Combine(ShotsDir, name + ".txt"), r);
    }
}
