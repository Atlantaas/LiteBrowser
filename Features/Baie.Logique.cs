// Logique pure du nouvel accueil « la baie de nuit » (lot B1, branchements), sans WinForms : testée par tests/Tests.csproj.
//  - quels onglets l'accueil a le droit de voir (jamais un onglet privé, une page interne, une page de mot de passe ou de paiement) ;
//  - quel onglet ouvert correspond à un favori (pour basculer dessus au lieu d'ouvrir un doublon) ;
//  - déplacer un favori à n'importe quelle place, normaliser une adresse tapée pour l'ajouter aux favoris ;
//  - le délai des envois groupés quand les onglets changent ;
//  - le code partagé avec l'accueil classique : extrait de home.html (styles et scripts) au démarrage, jamais recopié à la main.
using System;
using System.Collections.Generic;
using System.Linq;

namespace LiteCore
{
    public static class Baie
    {
        // ---------- Onglets montrés à l'accueil ----------

        static readonly string[] HotesSensibles =
        {
            "paypal", "stripe", "nordpass", "bitwarden", "lastpass", "1password", "dashlane", "keeper", "keepass", "proton-pass",
            "bank", "banque", "boursorama", "revolut", "n26", "qonto", "lydia", "sumup", "klarna", "payplug", "paylib", "alma",
            "creditagricole", "credit-agricole", "societegenerale", "bnpparibas", "labanquepostale", "caisse-epargne", "hellobank",
            "fortuneo", "monabanq", "lcl", "cic", "creditmutuel", "ing", "shine", "wise", "binance", "coinbase", "kraken",
        };
        // premier morceau de l'hôte qui annonce une page de connexion ou de paiement (login.microsoftonline.com, pay.google.com…)
        static readonly string[] SousDomainesSensibles = { "login", "auth", "accounts", "account", "signin", "secure", "sso", "id", "pay", "payment", "payments", "checkout", "billing", "wallet", "passwords" };
        static readonly string[] CheminsSensibles =
        {
            "login", "logon", "signin", "signup", "register", "connexion", "inscription", "password", "passwords", "passwd", "motdepasse", "mdp",
            "reset", "checkout", "paiement", "payment", "payments", "pay", "billing", "facturation", "wallet", "portefeuille", "2fa", "mfa",
            "otp", "auth", "oauth", "oauth2", "authorize", "sso", "identifiant", "identifiants", "security", "securite",
        };
        static readonly string[] CheminsSensiblesColles = { "mot-de-passe", "mot_de_passe", "sign-in", "sign_in", "log-in", "sign-up", "se-connecter" };

        static IEnumerable<string> Morceaux(string s, params char[] sep) => s.ToLowerInvariant().Split(sep, StringSplitOptions.RemoveEmptyEntries);

        /// Page de connexion, de mot de passe ou de paiement : jamais montrée ni reconnue par l'accueil.
        public static bool Sensible(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return true;
            var host = u.Host.ToLowerInvariant();
            var parts = Morceaux(host, '.', '-').ToArray();
            if (parts.Any(p => HotesSensibles.Contains(p)) || HotesSensibles.Any(h => h.Contains('-') && host.Contains(h))) return true;
            var first = host.StartsWith("www.") ? host[4..] : host;
            var sub = first.Split('.');
            if (sub.Length > 2 && SousDomainesSensibles.Contains(sub[0])) return true;
            var path = Uri.UnescapeDataString(u.AbsolutePath).ToLowerInvariant();
            if (CheminsSensiblesColles.Any(path.Contains)) return true;
            return Morceaux(path, '/', '-', '_', '.', '+').Any(p => CheminsSensibles.Contains(p));
        }

        /// Adresse montrée à l'accueil : protocole, hôte et chemin seulement (jamais les paramètres, où vivent jetons et codes).
        public static string UrlPublique(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) return null;
            return u.GetLeftPart(UriPartial.Path);
        }

        /// Hôte affiché (« youtube.com » pour www.youtube.com), vide si l'adresse n'est pas web.
        public static string Hote(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) return "";
            var h = u.Host.ToLowerInvariant();
            return h.StartsWith("www.") ? h[4..] : h;
        }

        /// Un onglet peut-il apparaître dans la liste « Onglets ouverts » de l'accueil ?
        /// interne = page de LiteBrowser (accueil, réglages, Nur Live…).
        public static bool Montrable(string url, bool prive, bool interne) =>
            !prive && !interne && UrlPublique(url) != null && !Sensible(url);

        // ---------- Favori déjà ouvert ----------

        static string Cle(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return (url ?? "").Trim().ToLowerInvariant();
            var h = u.Host.ToLowerInvariant(); if (h.StartsWith("www.")) h = h[4..];
            var p = u.AbsolutePath.TrimEnd('/');
            return h + p.ToLowerInvariant() + u.Query;
        }

        /// Onglet (index dans la liste donnée) qui montre exactement la page de ce favori (sans le protocole, le « www. »,
        /// la barre finale ni l'ancre). -1 si aucun. Les adresses nulles (onglets exclus) sont sautées. Seul cas où un clic bascule.
        public static int OngletPourFavori(string favUrl, IList<string> ongletUrls)
        {
            if (string.IsNullOrEmpty(favUrl) || ongletUrls == null) return -1;
            var cle = Cle(favUrl);
            for (int i = 0; i < ongletUrls.Count; i++) if (ongletUrls[i] != null && Cle(ongletUrls[i]) == cle) return i;
            return -1;
        }

        /// Le favori est la page d'accueil d'un site (chemin vide ou « / », sans paramètres).
        public static bool EstRacine(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https") && u.AbsolutePath == "/" && u.Query.Length == 0;

        /// Onglet qui fait dire « ouvert » sur le lieu : la même page ; pour un favori racine, n'importe quelle page du même site.
        /// Le clic, lui, ne bascule que sur la même page (OngletPourFavori) : sinon il ouvre l'adresse du favori.
        public static int OngletRepere(string favUrl, IList<string> ongletUrls)
        {
            int k = OngletPourFavori(favUrl, ongletUrls);
            if (k >= 0 || !EstRacine(favUrl)) return k;
            var hote = Hote(favUrl);
            if (hote == "") return -1;
            for (int i = 0; i < ongletUrls.Count; i++) if (ongletUrls[i] != null && Hote(ongletUrls[i]) == hote) return i;
            return -1;
        }

        // ---------- Favoris ----------

        /// Déplace l'élément « de » à la place « vers » (les autres glissent). Faux si une place n'existe pas.
        public static bool Deplacer<T>(List<T> liste, int de, int vers)
        {
            if (liste == null || de < 0 || de >= liste.Count || vers < 0 || vers >= liste.Count) return false;
            if (de == vers) return true;
            var x = liste[de];
            liste.RemoveAt(de);
            liste.Insert(vers, x);
            return true;
        }

        /// Adresse tapée dans la recherche de l'accueil → adresse de favori (https ajouté si besoin), ou null si ce n'est pas une adresse.
        public static string AdresseFavori(string saisie)
        {
            var s = (saisie ?? "").Trim();
            if (s.Length == 0 || s.Length > 2048 || s.Any(char.IsWhiteSpace)) return null;
            if (!s.Contains("://")) s = "https://" + s;
            if (!Uri.TryCreate(s, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) return null;
            if (u.IsLoopback || u.HostNameType == UriHostNameType.IPv4 || u.HostNameType == UriHostNameType.IPv6) return u.AbsoluteUri;
            if (!u.Host.Contains('.') || u.Host.StartsWith(".") || u.Host.EndsWith(".")) return null;
            return u.AbsoluteUri;
        }

        /// Nom proposé pour un favori ajouté sans nom : le site, en majuscule (« youtube.com/feed » → « Youtube.com »).
        public static string NomParDefaut(string url)
        {
            var h = Hote(url);
            return h.Length == 0 ? "Favori" : char.ToUpperInvariant(h[0]) + h[1..];
        }

        // ---------- Envois groupés ----------

        /// Délai avant l'envoi des données à l'accueil quand les onglets changent : on attend « calme » ms sans nouveau changement,
        /// mais jamais plus de « max » ms après le premier changement de la rafale (20 onglets d'un coup = un ou deux envois).
        public static int Delai(long premierMs, long maintenantMs, int calme = 250, int max = 1000) =>
            (int)Math.Max(1, Math.Min(calme, premierMs + max - maintenantMs));

        // ---------- Code partagé avec l'accueil classique ----------

        public const string MarqueRecherche = "// ---------- Recherche ----------";
        public const string MarqueMatchs = "// ---------- Matchs ----------";
        public const string MarquePrieres = "// ---------- Prières ----------";
        public const string MarqueRaccourcis = "// ---------- Raccourcis ----------";
        public const string MarqueHorloge = "// ---------- Horloge ----------";

        static string Entre(string s, string debut, string fin, bool garderDebut = true)
        {
            int a = s.IndexOf(debut, StringComparison.Ordinal);
            if (a < 0) return null;
            int b = s.IndexOf(fin, a + debut.Length, StringComparison.Ordinal);
            if (b < 0) return null;
            return garderDebut ? s[a..b] : s[(a + debut.Length)..b];
        }

        /// Styles de l'accueil classique (le bloc &lt;style&gt; entier), null si introuvable.
        public static string CommunCss(string home) => home == null ? null : Entre(home, "<style>", "</style>", garderDebut: false);

        /// Scripts de l'accueil classique repris tels quels par la baie : outils (jusqu'à l'horloge), recherche (omnibox,
        /// bandeaux), matchs Gentle Mates, lives, puis prières, « Maintenant », Bulle Focus, tâche du jour et couvre-feu (jusqu'aux raccourcis).
        /// Null si une marque manque (home.html changé) : la baie le dit au lieu de casser en silence.
        public static string CommunJs(string home)
        {
            if (home == null) return null;
            var outils = Entre(home, "<script>", MarqueHorloge, garderDebut: false);
            var recherche = Entre(home, MarqueRecherche, MarquePrieres); // recherche, puis matchs Gentle Mates et lives : la baie les garde (tiroir et liste)
            var reste = Entre(home, MarquePrieres, MarqueRaccourcis);
            if (outils == null || recherche == null || reste == null) return null;
            // avatars des lives : chargés seulement quand la carte est regardée (tiroir ouvert ou liste), jamais au repos sur la baie
            recherche = recherche.Replace("<img src=\"${esc(c.avatar)}\"", "<img data-src=\"${esc(c.avatar)}\"");
            return "// Repris de home.html au démarrage de LiteBrowser (Features/Baie.Logique.cs) : ne pas modifier ici.\n"
                + outils + "\n" + recherche + "\n" + reste + "\nwindow.BAIE_COMMUN = true;\n";
        }
    }
}
