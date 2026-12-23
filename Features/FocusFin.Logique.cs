// Passe « Inégalable », lot 3 · M2 « tu l'as fait » : fin de la Bulle Focus (calcul pur, testé dans tests/Program.cs).
// 0 → 500 ms : la pastille Focus se remplit jusqu'au bout (de gauche à droite) ;
// 500 → 900 ms : « 25 min tenues » s'écrit (la durée réellement tenue) ;
// 1 200 ms : la proposition (« Cocher ta tâche du jour ? ») arrive. Réduire les animations : tout est posé d'un coup.
using System;

namespace LiteCore
{
    public static class FocusFin
    {
        public const int Remplir = 500, EcrireDe = 500, Ecrire = 400, Proposer = 1200, Garder = 3000;

        /// « 25 min tenues », « 1 min tenue », « 1 h tenue », « 1 h 30 tenues », « Bulle tenue » (moins d'une minute).
        public static string Texte(TimeSpan tenu)
        {
            int m = (int)Math.Round(Math.Max(0, tenu.TotalMinutes), MidpointRounding.AwayFromZero);
            if (m < 1) return "Bulle tenue";
            if (m < 60) return m == 1 ? "1 min tenue" : m + " min tenues";
            int h = m / 60, r = m % 60;
            if (r == 0) return h == 1 ? "1 h tenue" : h + " h tenues";
            return h + " h " + r.ToString("00") + " tenues";
        }

        /// L'image à t ms : remplissage (0 à 1) et part du texte écrite (0 à 1).
        public static (float Pour, float Ecrit) A(float ms)
        {
            float p = Courbes.Bezier(.23f, 1f, .32f, 1f, Math.Clamp(ms / Remplir, 0, 1));
            float e = Courbes.Bezier(.2f, 0f, 0f, 1f, Math.Clamp((ms - EcrireDe) / Ecrire, 0, 1));
            return (p, e);
        }
    }
}
