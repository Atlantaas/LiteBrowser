// DA K1 : avis unique « les suggestions de recherche Google sont coupées », montré une fois après la mise à jour 5.1.
// Avant la 5.1, les suggestions étaient allumées par défaut et SaveSettings écrivait toujours « omni.suggest=1 » :
// un « 1 » venu d'une ancienne version ne dit donc pas si la personne l'a choisi. La 5.1 les coupe à la mise à jour
// et le dit sur l'accueil, avec « Les remettre » en un clic. Un « 0 » d'avant était forcément un choix : on n'y touche pas.
namespace LiteCore
{
    public static class SuggestionsAvis
    {
        /// Clé du réglage : « 0 » = avis à montrer, « 1 » = choix fait (ou rien à dire).
        public const string Key = "omni.suggestNotice";

        /// État au démarrage. hadSettings : un fichier de réglages existait (vide = installation neuve).
        /// suggest / notice : valeurs lues (null si absentes). Rend les suggestions et l'état de l'avis.
        public static (bool SuggestOn, string Notice) Decide(bool hadSettings, string suggest, string notice)
        {
            if (notice == "1" || notice == "0") return (suggest == "1", notice);
            if (!hadSettings) return (false, "1");          // installation neuve : coupées, rien à annoncer
            if (suggest == "0") return (false, "1");        // coupées avant la 5.1 : c'était un choix
            return (false, "0");                            // mise à jour : coupées, avis à montrer une fois
        }

        /// Réponse de l'avis (ou réglage changé dans Réglages) : la personne a choisi, l'avis ne revient plus.
        public static (bool SuggestOn, string Notice) Choose(bool on) => (on, "1");

        public static bool Ask(string notice) => notice == "0";
    }
}
