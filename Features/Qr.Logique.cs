// Logique pure du QR code « Continuer sur le téléphone » (sans WinForms) : testée par tests/Tests.csproj.
// Encodeur écrit ici (pas de paquet) : mode octet UTF-8, correction d'erreurs niveau M (15 %), versions 1 à 40,
// masque choisi par la pénalité de la norme (ISO/IEC 18004, § 7.8.3). Rien ne sort du PC : le QR est dessiné en local.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace LiteCore
{
    public static class QrCode
    {
        public const int MinVersion = 1, MaxVersion = 40;

        // Niveau M : octets de correction par bloc et nombre de blocs, par version (index 0 inutilisé). Table 9 de la norme.
        static readonly int[] EccPerBlock = { -1, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26, 26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28 };
        static readonly int[] Blocks = { -1, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49 };

        /// Bits du niveau M dans la zone de format (L = 01, M = 00, Q = 11, H = 10).
        public const int FormatEcl = 0;

        public static int Size(int version) => version * 4 + 17;

        /// Nombre de modules qui portent des données (tout sauf les motifs fixes, le format et la version).
        public static int RawDataModules(int ver)
        {
            int r = (16 * ver + 128) * ver + 64;
            if (ver >= 2)
            {
                int na = ver / 7 + 2;
                r -= (25 * na - 10) * na - 55;
                if (ver >= 7) r -= 36;
            }
            return r;
        }

        public static int DataCodewords(int ver) => RawDataModules(ver) / 8 - EccPerBlock[ver] * Blocks[ver];
        public static int EccCodewordsPerBlock(int ver) => EccPerBlock[ver];
        public static int BlockCount(int ver) => Blocks[ver];

        /// Octets qu'une version peut porter en mode octet (en-tête compris).
        public static int ByteCapacity(int ver) => (DataCodewords(ver) * 8 - 4 - (ver <= 9 ? 8 : 16)) / 8;

        /// Plus petite version qui porte ce texte (UTF-8), ou 0 si même maxVersion ne suffit pas.
        public static int VersionFor(string text, int maxVersion = MaxVersion)
        {
            int n = Encoding.UTF8.GetByteCount(text ?? "");
            for (int v = MinVersion; v <= Math.Min(maxVersion, MaxVersion); v++)
                if (n <= ByteCapacity(v)) return v;
            return 0;
        }

        /// Matrice du QR code : [ligne, colonne], vrai = module noir. null si le texte est trop long pour maxVersion.
        public static bool[,] Encode(string text, int maxVersion = MaxVersion) => Encode(text, out _, out _, maxVersion);

        /// forceMask (0 à 7) : impose le masque (tests) ; -1 = le masque à la plus faible pénalité.
        public static bool[,] Encode(string text, out int version, out int mask, int maxVersion = MaxVersion, int forceMask = -1)
        {
            version = VersionFor(text, maxVersion); mask = -1;
            if (version == 0) return null;
            var bytes = Encoding.UTF8.GetBytes(text ?? "");
            int ver = version;

            // 1. Bits : mode octet (0100), longueur, octets, terminaison, bourrage
            var bits = new List<bool>();
            void Put(int val, int len) { for (int i = len - 1; i >= 0; i--) bits.Add(((val >> i) & 1) != 0); }
            Put(0b0100, 4);
            Put(bytes.Length, ver <= 9 ? 8 : 16);
            foreach (var b in bytes) Put(b, 8);
            int capBits = DataCodewords(ver) * 8;
            Put(0, Math.Min(4, capBits - bits.Count));
            Put(0, (8 - bits.Count % 8) % 8);
            for (int pad = 0xEC; bits.Count < capBits; pad ^= 0xEC ^ 0x11) Put(pad, 8);
            var data = new byte[bits.Count / 8];
            for (int i = 0; i < bits.Count; i++) if (bits[i]) data[i >> 3] |= (byte)(0x80 >> (i & 7));

            // 2. Correction d'erreurs (Reed-Solomon par bloc) puis entrelacement
            var all = AddEccAndInterleave(data, ver);

            // 3. Matrice : motifs fixes, données, masque
            int size = Size(ver);
            var m = new bool[size, size];
            var fn = new bool[size, size];
            DrawFunctionPatterns(m, fn, ver);
            DrawCodewords(m, fn, all);
            if (forceMask is >= 0 and <= 7) mask = forceMask;
            else
            {
                int best = int.MaxValue;
                for (int k = 0; k < 8; k++)
                {
                    ApplyMask(m, fn, k);
                    DrawFormatBits(m, fn, k);
                    int p = Penalty(m);
                    if (p < best) { best = p; mask = k; }
                    ApplyMask(m, fn, k); // le XOR s'annule
                }
            }
            ApplyMask(m, fn, mask);
            DrawFormatBits(m, fn, mask);
            return m;
        }

        // ---------- Reed-Solomon, GF(256), polynôme 0x11D ----------

        public static byte GfMul(int x, int y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--)
            {
                z = (z << 1) ^ ((z >> 7) * 0x11D);
                z ^= ((y >> i) & 1) * x;
            }
            return (byte)z;
        }

        public static byte[] RsDivisor(int degree)
        {
            var r = new byte[degree];
            r[degree - 1] = 1;
            int root = 1;
            for (int i = 0; i < degree; i++)
            {
                for (int j = 0; j < r.Length; j++)
                {
                    r[j] = GfMul(r[j], root);
                    if (j + 1 < r.Length) r[j] ^= r[j + 1];
                }
                root = GfMul(root, 0x02);
            }
            return r;
        }

        public static byte[] RsRemainder(byte[] data, byte[] divisor)
        {
            var r = new byte[divisor.Length];
            foreach (var b in data)
            {
                int factor = b ^ r[0];
                Array.Copy(r, 1, r, 0, r.Length - 1);
                r[^1] = 0;
                for (int i = 0; i < r.Length; i++) r[i] ^= GfMul(divisor[i], factor);
            }
            return r;
        }

        static byte[] AddEccAndInterleave(byte[] data, int ver)
        {
            int numBlocks = Blocks[ver], eccLen = EccPerBlock[ver];
            int raw = RawDataModules(ver) / 8;
            int numShort = numBlocks - raw % numBlocks;
            int shortLen = raw / numBlocks;
            var div = RsDivisor(eccLen);
            var blocks = new byte[numBlocks][];
            for (int i = 0, k = 0; i < numBlocks; i++)
            {
                int len = shortLen - eccLen + (i < numShort ? 0 : 1);
                var dat = new byte[len];
                Array.Copy(data, k, dat, 0, len);
                k += len;
                var ecc = RsRemainder(dat, div);
                var block = new byte[shortLen + 1];
                Array.Copy(dat, block, len);
                Array.Copy(ecc, 0, block, block.Length - eccLen, eccLen);
                blocks[i] = block;
            }
            var result = new List<byte>(raw);
            for (int i = 0; i < blocks[0].Length; i++)
                for (int j = 0; j < numBlocks; j++)
                    if (i != shortLen - eccLen || j >= numShort) result.Add(blocks[j][i]);
            return result.ToArray();
        }

        // ---------- Motifs fixes ----------

        /// Centres des motifs d'alignement d'une version (vide pour la version 1).
        public static int[] AlignmentPositions(int ver)
        {
            if (ver == 1) return Array.Empty<int>();
            int na = ver / 7 + 2;
            int step = ver == 32 ? 26 : (ver * 4 + na * 2 + 1) / (na * 2 - 2) * 2;
            var r = new int[na];
            r[0] = 6;
            for (int i = na - 1, pos = Size(ver) - 7; i >= 1; i--, pos -= step) r[i] = pos;
            return r;
        }

        static void Set(bool[,] m, bool[,] fn, int x, int y, bool dark) { m[y, x] = dark; fn[y, x] = true; }

        static void DrawFunctionPatterns(bool[,] m, bool[,] fn, int ver)
        {
            int size = Size(ver);
            for (int i = 0; i < size; i++) { Set(m, fn, 6, i, i % 2 == 0); Set(m, fn, i, 6, i % 2 == 0); }
            DrawFinder(m, fn, 3, 3); DrawFinder(m, fn, size - 4, 3); DrawFinder(m, fn, 3, size - 4);
            var al = AlignmentPositions(ver);
            int n = al.Length;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    if (i == 0 && j == 0 || i == 0 && j == n - 1 || i == n - 1 && j == 0) continue; // sur un repère
                    for (int dy = -2; dy <= 2; dy++)
                        for (int dx = -2; dx <= 2; dx++)
                            Set(m, fn, al[i] + dx, al[j] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
                }
            DrawFormatBits(m, fn, 0); // réserve la zone, réécrite avec le vrai masque
            DrawVersion(m, fn, ver);
        }

        static void DrawFinder(bool[,] m, bool[,] fn, int x, int y)
        {
            int size = m.GetLength(0);
            for (int dy = -4; dy <= 4; dy++)
                for (int dx = -4; dx <= 4; dx++)
                {
                    int d = Math.Max(Math.Abs(dx), Math.Abs(dy)), xx = x + dx, yy = y + dy;
                    if (xx >= 0 && xx < size && yy >= 0 && yy < size) Set(m, fn, xx, yy, d != 2 && d != 4);
                }
        }

        /// Les 15 bits de format (niveau, masque, BCH, XOR 0x5412).
        public static int FormatBits(int mask)
        {
            int data = FormatEcl << 3 | mask;
            int rem = data;
            for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            return (data << 10 | rem) ^ 0x5412;
        }

        static bool Bit(int x, int i) => ((x >> i) & 1) != 0;

        static void DrawFormatBits(bool[,] m, bool[,] fn, int mask)
        {
            int bits = FormatBits(mask), size = m.GetLength(0);
            for (int i = 0; i <= 5; i++) Set(m, fn, 8, i, Bit(bits, i));
            Set(m, fn, 8, 7, Bit(bits, 6));
            Set(m, fn, 8, 8, Bit(bits, 7));
            Set(m, fn, 7, 8, Bit(bits, 8));
            for (int i = 9; i < 15; i++) Set(m, fn, 14 - i, 8, Bit(bits, i));
            for (int i = 0; i < 8; i++) Set(m, fn, size - 1 - i, 8, Bit(bits, i));
            for (int i = 8; i < 15; i++) Set(m, fn, 8, size - 15 + i, Bit(bits, i));
            Set(m, fn, 8, size - 8, true); // module toujours noir
        }

        /// Les 18 bits de version (versions 7 et plus).
        public static int VersionBits(int ver)
        {
            int rem = ver;
            for (int i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
            return ver << 12 | rem;
        }

        static void DrawVersion(bool[,] m, bool[,] fn, int ver)
        {
            if (ver < 7) return;
            int bits = VersionBits(ver), size = Size(ver);
            for (int i = 0; i < 18; i++)
            {
                bool b = Bit(bits, i);
                int a = size - 11 + i % 3, c = i / 3;
                Set(m, fn, a, c, b);
                Set(m, fn, c, a, b);
            }
        }

        // ---------- Données et masque ----------

        static void DrawCodewords(bool[,] m, bool[,] fn, byte[] data)
        {
            int size = m.GetLength(0), i = 0;
            for (int right = size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (int vert = 0; vert < size; vert++)
                    for (int j = 0; j < 2; j++)
                    {
                        int x = right - j;
                        bool upward = ((right + 1) & 2) == 0;
                        int y = upward ? size - 1 - vert : vert;
                        if (!fn[y, x] && i < data.Length * 8)
                        {
                            m[y, x] = Bit(data[i >> 3], 7 - (i & 7));
                            i++;
                        }
                    }
            }
        }

        /// Condition du masque k au module (x = colonne, y = ligne).
        public static bool MaskAt(int k, int x, int y) => k switch
        {
            0 => (x + y) % 2 == 0,
            1 => y % 2 == 0,
            2 => x % 3 == 0,
            3 => (x + y) % 3 == 0,
            4 => (x / 3 + y / 2) % 2 == 0,
            5 => x * y % 2 + x * y % 3 == 0,
            6 => (x * y % 2 + x * y % 3) % 2 == 0,
            _ => ((x + y) % 2 + x * y % 3) % 2 == 0,
        };

        static void ApplyMask(bool[,] m, bool[,] fn, int k)
        {
            int size = m.GetLength(0);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    if (!fn[y, x] && MaskAt(k, x, y)) m[y, x] = !m[y, x];
        }

        /// Pénalité de la norme : suites de 5+ (N1 = 3), carrés 2×2 (N2 = 3), faux repères 1:1:3:1:1 (N3 = 40), équilibre noir/blanc (N4 = 10).
        public static int Penalty(bool[,] m)
        {
            int size = m.GetLength(0), p = 0, dark = 0;
            for (int pass = 0; pass < 2; pass++)
                for (int a = 0; a < size; a++)
                {
                    int run = 1;
                    for (int b = 1; b <= size; b++)
                    {
                        bool same = b < size && At(m, pass, a, b) == At(m, pass, a, b - 1);
                        if (same) { run++; continue; }
                        if (run >= 5) p += 3 + run - 5;
                        run = 1;
                    }
                    for (int b = 0; b + 10 < size; b++)
                    {
                        bool f1 = true, f2 = true;
                        for (int k = 0; k < 11; k++)
                        {
                            bool v = At(m, pass, a, b + k);
                            if (v != Finder1[k]) f1 = false;
                            if (v != Finder1[10 - k]) f2 = false;
                        }
                        if (f1) p += 40;
                        if (f2) p += 40;
                    }
                }
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    if (m[y, x]) dark++;
                    if (x + 1 < size && y + 1 < size && m[y, x] == m[y, x + 1] && m[y, x] == m[y + 1, x] && m[y, x] == m[y + 1, x + 1]) p += 3;
                }
            int total = size * size;
            int dev = Math.Abs(dark * 20 - total * 10); // écart à 50 %, en pas de 5 % (× total)
            p += (dev + total - 1) / total - 1 > 0 ? ((dev + total - 1) / total - 1) * 10 : 0;
            return p;
        }

        static readonly bool[] Finder1 = { true, false, true, true, true, false, true, false, false, false, false };
        static bool At(bool[,] m, int pass, int a, int b) => pass == 0 ? m[a, b] : m[b, a];
    }

    /// Ce que la carte « Continuer sur le téléphone » accepte, et pourquoi elle refuse.
    public static class QrPartage
    {
        /// Au-delà, les modules deviennent trop petits pour un téléphone qui vise un écran (version 25 = 117 × 117 modules).
        public const int MaxVersion = 25;

        public enum Refus { Aucun, Vide, Prive, PageInterne, PasWeb, TropLong, SurCePc }

        /// Texte affiché sur la carte quand l'adresse locale a été remplacée par celle du PC sur le réseau.
        public const string NoteWifi = "Adresse du PC sur ton Wi-Fi";

        public static Refus Verifier(string url, bool prive, bool pageInterne) => Verifier(url, prive, pageInterne, null, out _);

        /// Perf P2 : une adresse locale (127.0.0.1, localhost, *.local) ne marche pas sur le téléphone : son hôte est remplacé
        /// par l'adresse IPv4 du PC sur le réseau local (<paramref name="ipLan"/>) et <paramref name="partage"/> la donne.
        /// Sans adresse réseau : refus « Cette adresse n'existe que sur ce PC ».
        public static Refus Verifier(string url, bool prive, bool pageInterne, string ipLan, out string partage)
        {
            partage = url;
            if (prive) return Refus.Prive;
            if (string.IsNullOrWhiteSpace(url)) return Refus.Vide;
            if (pageInterne) return Refus.PageInterne;
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps) return Refus.PasWeb;
            if (u.Host.Equals("litebrowser.home", StringComparison.OrdinalIgnoreCase)) return Refus.PageInterne;
            if (EstLocale(url))
            {
                partage = PourTelephone(url, ipLan);
                if (partage == null) { partage = url; return Refus.SurCePc; }
            }
            if (QrCode.VersionFor(partage, MaxVersion) == 0) return Refus.TropLong;
            return Refus.Aucun;
        }

        /// Adresse qui n'existe que sur ce PC (ou son réseau mDNS) : 127.x.x.x, ::1, localhost, *.localhost, *.local.
        public static bool EstLocale(string url)
        {
            if (!Uri.TryCreate(url ?? "", UriKind.Absolute, out var u) || string.IsNullOrEmpty(u.Host)) return false;
            var h = u.Host.Trim('[', ']').ToLowerInvariant();
            if (h == "localhost" || h.EndsWith(".localhost") || h.EndsWith(".local") || h == "::1" || h == "0.0.0.0") return true;
            return System.Net.IPAddress.TryParse(h, out var ip) && System.Net.IPAddress.IsLoopback(ip);
        }

        /// L'adresse avec l'hôte remplacé par l'IPv4 du PC (port, chemin, paramètres et ancre gardés) ; null sans IP privée valable.
        public static string PourTelephone(string url, string ipLan)
        {
            if (!IpPrivee(ipLan) || !Uri.TryCreate(url ?? "", UriKind.Absolute, out var u)) return null;
            return u.Scheme + "://" + ipLan + (u.IsDefaultPort ? "" : ":" + u.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)) + u.PathAndQuery + u.Fragment;
        }

        /// IPv4 privée d'un réseau local : 192.168.x.x, 10.x.x.x, 172.16-31.x.x.
        public static bool IpPrivee(string ip)
        {
            if (string.IsNullOrEmpty(ip) || !System.Net.IPAddress.TryParse(ip, out var a) || a.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return false;
            if (a.ToString() != ip) return false;
            var b = a.GetAddressBytes();
            return b[0] == 192 && b[1] == 168 || b[0] == 10 || b[0] == 172 && b[1] >= 16 && b[1] <= 31;
        }

        /// Carte réseau virtuelle (machines virtuelles, WSL, Docker, VPN, Bluetooth…) : son adresse n'est pas joignable du téléphone.
        public static bool EstVirtuelle(string nom, string description)
        {
            var s = ((nom ?? "") + " " + (description ?? "")).ToLowerInvariant();
            return new[] { "virtual", "virtuel", "vethernet", "hyper-v", "vmware", "virtualbox", "vbox", "wsl", "docker", "tap-", "tap ", "tunnel",
                "vpn", "wireguard", "tailscale", "zerotier", "hamachi", "npcap", "loopback", "bluetooth", "pseudo" }.Any(s.Contains);
        }

        /// La première carte active, réelle, avec une IPv4 privée ; celles qui ont une passerelle (le vrai Wi-Fi / Ethernet) d'abord.
        public static string ChoisirIp(IEnumerable<(string ip, string nom, string description, bool active, bool passerelle)> cartes)
        {
            var ok = (cartes ?? Enumerable.Empty<(string, string, string, bool, bool)>())
                .Where(c => c.active && IpPrivee(c.ip) && !EstVirtuelle(c.nom, c.description)).ToList();
            return ok.FirstOrDefault(c => c.passerelle).ip ?? ok.FirstOrDefault().ip;
        }

        public static string Message(Refus r, string url) => r switch
        {
            Refus.Prive => "Onglet privé : rien n’en sort, même par QR code. Ouvre la page dans un onglet normal pour la continuer sur ton téléphone.",
            Refus.Vide => "Aucune page ouverte dans cet onglet.",
            Refus.PageInterne => "C’est une page de LiteBrowser : elle n’existe que sur ce PC. Ouvre un site pour le continuer sur ton téléphone.",
            Refus.PasWeb => "Seules les pages web (adresse en http ou https) peuvent continuer sur le téléphone.",
            Refus.SurCePc => "Cette adresse n’existe que sur ce PC : aucun réseau Wi-Fi trouvé pour la donner à ton téléphone. Connecte le PC à ton Wi-Fi, puis réessaie.",
            Refus.TropLong => $"Adresse trop longue pour un QR code lisible ({Nombre((url ?? "").Length)} caractères, {Nombre(QrCode.ByteCapacity(MaxVersion))} au plus). Copie le lien à la place.",
            _ => "",
        };

        /// 3000 → « 3 000 » (espace simple, quelle que soit la langue de Windows).
        public static string Nombre(int n)
        {
            var s = Math.Abs(n).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (i > 0 && (s.Length - i) % 3 == 0) sb.Append(' ');
                sb.Append(s[i]);
            }
            return (n < 0 ? "-" : "") + sb;
        }

        /// L'hôte affiché sous le QR (sans « www. »).
        public static string Hote(string url)
        {
            if (!Uri.TryCreate(url ?? "", UriKind.Absolute, out var u) || string.IsNullOrEmpty(u.Host)) return "";
            var h = u.IdnHost;
            try { h = new System.Globalization.IdnMapping().GetUnicode(h); } catch { }
            return h.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? h[4..] : h;
        }
    }
}
