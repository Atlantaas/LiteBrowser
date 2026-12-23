// Passe « Inégalable », lot 2 : le moteur de mouvement de la barre d'onglets.
// Un ressort amorti (position, vitesse, cible) intégré au temps réel : la vitesse du mouvement ne dépend plus de la cadence
// des images (avant : la barre avançait de 35 % ou 16 % par tic, donc un PC chargé ralentissait le mouvement).
// Chaque pas utilise la solution exacte de l'équation du ressort (x'' + 2ζωx' + ω²x = 0) : le résultat est le même
// en 8, 16 ou 32 ms par image. Un pas trop long (image perdue) est plafonné à 32 ms : le mouvement ralentit un instant
// au lieu de sauter.
// Deux réglages seulement : « vif » (critique, aucun dépassement) pour les largeurs et les voisins, « posé » (léger rebond,
// dépassement plafonné à 3 px) pour l'onglet qu'on lâche après l'avoir glissé.
using System;

namespace LiteCore
{
    /// Réglage d'un ressort : pulsation ω (rad/s), amortissement ζ, dépassement affiché au plus (px).
    public readonly struct ReglageRessort
    {
        public readonly float Omega, Zeta, DepassementMax;
        public ReglageRessort(float omega, float zeta, float depassementMax) { Omega = omega; Zeta = zeta; DepassementMax = depassementMax; }
    }

    public sealed class Ressort
    {
        /// Largeur des onglets, voisins qui se poussent : critique, aucun dépassement.
        public static readonly ReglageRessort Vif = new(30, 1, 0);
        /// Onglet lâché après un glisser : léger rebond, dépassement plafonné à 3 px.
        public static readonly ReglageRessort Pose = new(22, .82f, 3);
        /// Un pas d'intégration ne dépasse jamais 32 ms (image perdue : on ralentit, on ne saute pas).
        public const float PasMaxMs = 32;
        /// Arrêt : écart sous 0,5 px et vitesse sous 5 px/s.
        public const float SeuilEcart = .5f, SeuilVitesse = 5;

        public ReglageRessort Reglage;
        /// Position « physique » (peut dépasser la cible), vitesse en unités par seconde, cible.
        public float Position { get; private set; }
        public float Vitesse { get; private set; }
        public float Cible { get; private set; }
        /// Pixels par unité : un ressort qui mène une fraction (0 à 1) d'une largeur de 200 px a Unite = 200,
        /// pour que les seuils d'arrêt restent en pixels.
        public float Unite = 1;
        public bool AuRepos { get; private set; } = true;
        // côté d'où l'on arrive : +1 = la position monte vers la cible, −1 = elle descend
        int cote = 1;

        public Ressort(ReglageRessort reglage, float position = 0, float unite = 1)
        {
            Reglage = reglage; Unite = unite <= 0 ? 1 : unite;
            Position = Cible = position;
        }

        /// Valeur à dessiner : la position, dont le dépassement au-delà de la cible est adouci puis plafonné.
        public float Valeur
        {
            get
            {
                float over = (Position - Cible) * cote; // > 0 : la cible est dépassée
                if (over <= 0) return Position;
                float max = Reglage.DepassementMax / Unite;
                if (max <= 0) return Cible;
                return Cible + cote * max * MathF.Tanh(over / max);
            }
        }

        /// Pose la valeur sans mouvement (mouvement réduit, état de départ).
        public void Poser(float v) { Position = Cible = v; Vitesse = 0; AuRepos = true; }

        /// Change la cible ; le mouvement repart de la position et de la vitesse actuelles (jamais de saut).
        public void Viser(float cible)
        {
            if (cible == Cible && AuRepos) return;
            Cible = cible;
            Cote();
            AuRepos = Arrive();
            if (AuRepos) { Position = Cible; Vitesse = 0; }
        }

        /// Donne une vitesse (unités par seconde), ex. celle du geste au lâcher.
        public void Lancer(float vitesse)
        {
            Vitesse = vitesse;
            Cote();
            AuRepos = Arrive();
            if (AuRepos) { Position = Cible; Vitesse = 0; }
        }

        /// Place la position (le doigt tient l'onglet) en gardant la vitesse donnée ; le ressort reprend au lâcher.
        public void Tenir(float position, float vitesse)
        {
            Position = position; Vitesse = vitesse;
            Cote();
            AuRepos = Arrive();
        }

        void Cote()
        {
            float d = Cible - Position;
            // position déjà sur la cible : ce qui « dépasse », c'est le côté vers lequel la vitesse l'emmène
            cote = d > 0 ? 1 : d < 0 ? -1 : Vitesse < 0 ? -1 : 1;
        }

        bool Arrive() => MathF.Abs(Position - Cible) * Unite < SeuilEcart && MathF.Abs(Vitesse) * Unite < SeuilVitesse;

        /// Avance de dtMs millisecondes (plafonné à 32 ms). Rend vrai tant que le ressort bouge.
        public bool Avancer(float dtMs)
        {
            if (AuRepos) return false;
            float t = Math.Clamp(dtMs, 0, PasMaxMs) / 1000f;
            if (t <= 0) return true;
            float w = Reglage.Omega, z = Reglage.Zeta;
            float x0 = Position - Cible, v0 = Vitesse, x, v;
            if (z >= 1)
            {
                // amortissement critique : x(t) = (x0 + (v0 + ω x0) t) e^(−ωt)
                float b = v0 + w * x0, e = MathF.Exp(-w * t);
                x = (x0 + b * t) * e;
                v = (v0 - w * b * t) * e;
            }
            else
            {
                float wd = w * MathF.Sqrt(1 - z * z), e = MathF.Exp(-z * w * t);
                float a = x0, b = (v0 + z * w * x0) / wd;
                float c = MathF.Cos(wd * t), s = MathF.Sin(wd * t);
                x = e * (a * c + b * s);
                v = e * ((-z * w * a + wd * b) * c + (-z * w * b - wd * a) * s);
            }
            Position = Cible + x; Vitesse = v;
            if (Arrive()) { Position = Cible; Vitesse = 0; AuRepos = true; return false; }
            return true;
        }
    }
}
