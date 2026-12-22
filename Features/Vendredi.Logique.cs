// Vendredi (Zaki A3) : logique pure, testée dans tests/Program.cs.
// La « nuit du vendredi » commence au Maghrib du jeudi et finit au Maghrib du vendredi (journée islamique).
using System;
using System.Globalization;

namespace LiteCore
{
    public static class Vendredi
    {
        /// Adresse de la sourate Al-Kahf (18) : un lien vers la source, jamais de texte recopié.
        public const string KahfUrl = "https://quran.com/18";
        /// Avance de la proposition de pause prière avant Jumu'a, et fenêtre de la notification (une heure avant).
        public static readonly TimeSpan PauseAvance = TimeSpan.FromMinutes(15), Rappel = TimeSpan.FromHours(1);
        /// Maghrib inconnu (pas d'horaires) : repli prudent.
        static readonly TimeSpan MaghribRepli = new(18, 0, 0);

        /// Vrai du Maghrib du jeudi au Maghrib du vendredi.
        public static bool KahfWindow(DateTime now, TimeSpan? maghrib)
        {
            var m = maghrib ?? MaghribRepli;
            return now.DayOfWeek == DayOfWeek.Thursday && now.TimeOfDay >= m
                || now.DayOfWeek == DayOfWeek.Friday && now.TimeOfDay < m;
        }

        /// Heure de Jumu'a : celle de la mosquée (« 13:00 »), sinon Dhuhr, sinon inconnue.
        public static TimeSpan? JumuaTime(string mosque, TimeSpan? dhuhr)
        {
            if (!string.IsNullOrWhiteSpace(mosque)
                && TimeSpan.TryParseExact(mosque.Trim(), new[] { @"h\:mm", @"hh\:mm" }, CultureInfo.InvariantCulture, out var t)
                && t >= TimeSpan.Zero && t < TimeSpan.FromDays(1))
                return t;
            return dhuhr;
        }

        /// Perf P1 : heure de Jumu'a pour la ligne de l'accueil. Le jeudi soir, seule l'heure de la mosquée compte :
        /// le Dhuhr du jeudi n'est pas celui du vendredi (sans heure de la mosquée, la ligne dit « Jumu'a demain » sans heure).
        public static TimeSpan? HomeJumua(DateTime now, string mosque, TimeSpan? dhuhr) =>
            JumuaTime(mosque, now.DayOfWeek == DayOfWeek.Friday ? dhuhr : null);

        /// Perf P1 : moment où le clic sur la notification coupe le son (Jumu'a − 15 min), ou null s'il est déjà passé
        /// (le son est alors coupé tout de suite). Jamais une heure passée.
        public static DateTime? PauseAt(DateTime now, TimeSpan jumua)
        {
            var at = now.Date + jumua - PauseAvance;
            return now < at ? at : null;
        }

        /// Clé du vendredi (« 2026-12-25 ») : la notification n'est faite qu'une fois par vendredi.
        public static string DayKey(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        /// La notification « Jumu'a à 13:00 · Clique pour couper le son à 12:45 » est due : vendredi, dans l'heure avant Jumu'a,
        /// et pas déjà faite ce vendredi.
        public static bool ShouldRemind(DateTime now, TimeSpan? jumua, string lastKey)
        {
            if (now.DayOfWeek != DayOfWeek.Friday || jumua is not TimeSpan j) return false;
            var at = now.Date + j;
            return now >= at - Rappel && now < at && lastKey != DayKey(now);
        }

        public static string Hm(TimeSpan t) => t.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
        public static string RemindTitle(TimeSpan jumua) => $"Jumu'a à {Hm(jumua)}";
        /// Perf P1 : « Clique pour couper le son à 12:45 », ou « … maintenant » si 12:45 est déjà passé.
        public static string RemindText(DateTime now, TimeSpan jumua) =>
            PauseAt(now, jumua) is DateTime at ? $"Clique pour couper le son à {Hm(at.TimeOfDay)}" : "Clique pour couper le son maintenant";
        /// Perf P1 : confirmation affichée après le clic, quand la coupure est programmée.
        public static string ScheduledText(DateTime at, TimeSpan jumua) =>
            $"Le son sera coupé à {Hm(at.TimeOfDay)}, 15 min avant Jumu'a ({Hm(jumua)}).";
    }
}
