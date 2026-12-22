// Petit décodeur de QR code, pour les tests seulement : il relit une matrice sans passer par l'encodeur
// (tables de la norme recopiées ici, BCH par division, Reed-Solomon vérifié par les syndromes).
using System;
using System.Collections.Generic;
using System.Text;

static class QrDecodeur
{
    /// Centres des motifs d'alignement, table E.1 de la norme ISO/IEC 18004 (index = version).
    public static readonly int[][] Alignement =
    {
        null, new int[0],
        new[] { 6, 18 }, new[] { 6, 22 }, new[] { 6, 26 }, new[] { 6, 30 }, new[] { 6, 34 },
        new[] { 6, 22, 38 }, new[] { 6, 24, 42 }, new[] { 6, 26, 46 }, new[] { 6, 28, 50 }, new[] { 6, 30, 54 }, new[] { 6, 32, 58 }, new[] { 6, 34, 62 },
        new[] { 6, 26, 46, 66 }, new[] { 6, 26, 48, 70 }, new[] { 6, 26, 50, 74 }, new[] { 6, 30, 54, 78 }, new[] { 6, 30, 56, 82 }, new[] { 6, 30, 58, 86 }, new[] { 6, 34, 62, 90 },
        new[] { 6, 28, 50, 72, 94 }, new[] { 6, 26, 50, 74, 98 }, new[] { 6, 30, 54, 78, 102 }, new[] { 6, 28, 54, 80, 106 }, new[] { 6, 32, 58, 84, 110 }, new[] { 6, 30, 58, 86, 114 }, new[] { 6, 34, 62, 90, 118 },
        new[] { 6, 26, 50, 74, 98, 122 }, new[] { 6, 30, 54, 78, 102, 126 }, new[] { 6, 26, 52, 78, 104, 130 }, new[] { 6, 30, 56, 82, 108, 134 }, new[] { 6, 34, 60, 86, 112, 138 }, new[] { 6, 30, 58, 86, 114, 142 }, new[] { 6, 34, 62, 90, 118, 146 },
        new[] { 6, 30, 54, 78, 102, 126, 150 }, new[] { 6, 24, 50, 76, 102, 128, 154 }, new[] { 6, 28, 54, 80, 106, 132, 158 }, new[] { 6, 32, 58, 84, 110, 136, 162 }, new[] { 6, 26, 54, 82, 110, 138, 166 }, new[] { 6, 30, 58, 86, 114, 142, 170 },
    };

    /// Niveau M (table 9) : (nombre de blocs, octets de correction par bloc), index = version.
    static readonly (int blocs, int ecc)[] NiveauM =
    {
        (0, 0), (1, 10), (1, 16), (1, 26), (2, 18), (2, 24), (4, 16), (4, 18), (4, 22), (5, 22), (5, 26),
        (5, 30), (8, 22), (9, 22), (9, 24), (10, 24), (10, 28), (11, 28), (13, 26), (14, 26), (16, 26),
        (17, 26), (17, 28), (18, 28), (20, 28), (21, 28), (23, 28), (25, 28), (26, 28), (28, 28), (29, 28),
        (31, 28), (33, 28), (35, 28), (37, 28), (38, 28), (40, 28), (43, 28), (45, 28), (47, 28), (49, 28),
    };

    public sealed class Resultat
    {
        public string Texte, Erreur;
        public int Version, Masque = -1, Niveau = -1;
        public bool Ok => Erreur == null;
    }

    // reste de la division binaire de valeur par poly (degré de poly = deg)
    static int Reste(int valeur, int poly, int deg)
    {
        for (int i = 30; i >= deg; i--)
            if (((valeur >> i) & 1) != 0) valeur ^= poly << (i - deg);
        return valeur;
    }

    public static Resultat Lire(bool[,] m)
    {
        var r = new Resultat();
        int n = m.GetLength(0);
        if (n != m.GetLength(1) || n < 21 || (n - 17) % 4 != 0) { r.Erreur = "taille " + n; return r; }
        int ver = (n - 17) / 4; r.Version = ver;
        bool D(int x, int y) => m[y, x];

        // repères : 7 × 7 aux trois coins, séparateur clair
        foreach (var (cx, cy) in new[] { (3, 3), (n - 4, 3), (3, n - 4) })
            for (int dy = -4; dy <= 4; dy++)
                for (int dx = -4; dx <= 4; dx++)
                {
                    int x = cx + dx, y = cy + dy;
                    if (x < 0 || y < 0 || x >= n || y >= n) continue;
                    int d = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    if (D(x, y) != (d != 2 && d != 4)) { r.Erreur = $"repère abîmé en ({x},{y})"; return r; }
                }
        for (int i = 8; i < n - 8; i++)
            if (D(6, i) != (i % 2 == 0) || D(i, 6) != (i % 2 == 0)) { r.Erreur = "ligne de synchronisation " + i; return r; }

        // format : deux copies, BCH (15,5) vérifié par division
        int f1 = 0, f2 = 0;
        var c1 = new List<(int, int)>();
        for (int i = 0; i <= 5; i++) c1.Add((8, i));
        c1.Add((8, 7)); c1.Add((8, 8)); c1.Add((7, 8));
        for (int i = 9; i < 15; i++) c1.Add((14 - i, 8));
        var c2 = new List<(int, int)>();
        for (int i = 0; i < 8; i++) c2.Add((n - 1 - i, 8));
        for (int i = 8; i < 15; i++) c2.Add((8, n - 15 + i));
        for (int i = 0; i < 15; i++) { if (D(c1[i].Item1, c1[i].Item2)) f1 |= 1 << i; if (D(c2[i].Item1, c2[i].Item2)) f2 |= 1 << i; }
        if (f1 != f2) { r.Erreur = "les deux copies du format diffèrent"; return r; }
        if (!D(8, n - 8)) { r.Erreur = "module noir absent"; return r; }
        int fmt = f1 ^ 0x5412;
        if (Reste(fmt, 0x537, 10) != 0) { r.Erreur = "format illisible (BCH)"; return r; }
        r.Niveau = fmt >> 13; r.Masque = (fmt >> 10) & 7;

        // version (7 et plus) : deux blocs de 18 bits, BCH (18,6)
        if (ver >= 7)
        {
            int v1 = 0, v2 = 0;
            for (int i = 0; i < 18; i++)
            {
                if (D(n - 11 + i % 3, i / 3)) v1 |= 1 << i;
                if (D(i / 3, n - 11 + i % 3)) v2 |= 1 << i;
            }
            if (v1 != v2 || v1 >> 12 != ver || Reste(v1, 0x1F25, 12) != 0) { r.Erreur = "bloc de version"; return r; }
        }

        // modules fixes
        var fixe = new bool[n, n];
        void Zone(int x0, int y0, int w, int h) { for (int y = y0; y < y0 + h; y++) for (int x = x0; x < x0 + w; x++) if (x >= 0 && y >= 0 && x < n && y < n) fixe[y, x] = true; }
        Zone(0, 0, 9, 9); Zone(n - 8, 0, 8, 9); Zone(0, n - 8, 9, 8);
        Zone(6, 0, 1, n); Zone(0, 6, n, 1);
        if (ver >= 7) { Zone(n - 11, 0, 3, 6); Zone(0, n - 11, 6, 3); }
        var al = Alignement[ver];
        foreach (var ax in al)
            foreach (var ay in al)
            {
                bool surRepere = (ax < 9 || ax > n - 10) && ay < 9 || ax < 9 && ay > n - 10;
                if (!surRepere) Zone(ax - 2, ay - 2, 5, 5);
            }

        // lecture en zigzag, démasquage
        int k = r.Masque;
        bool Masque(int x, int y) => k switch
        {
            0 => (y + x) % 2 == 0, 1 => y % 2 == 0, 2 => x % 3 == 0, 3 => (y + x) % 3 == 0,
            4 => (y / 2 + x / 3) % 2 == 0, 5 => (y * x) % 2 + (y * x) % 3 == 0,
            6 => ((y * x) % 2 + (y * x) % 3) % 2 == 0, _ => ((y + x) % 2 + (y * x) % 3) % 2 == 0,
        };
        var bits = new List<bool>();
        bool monte = true;
        for (int col = n - 1; col > 0; col -= 2)
        {
            if (col == 6) col--;
            for (int i = 0; i < n; i++)
            {
                int y = monte ? n - 1 - i : i;
                for (int c = 0; c < 2; c++)
                {
                    int x = col - c;
                    if (!fixe[y, x]) bits.Add(m[y, x] ^ Masque(x, y));
                }
            }
            monte = !monte;
        }
        int total = bits.Count / 8;
        var mots = new byte[total];
        for (int i = 0; i < total * 8; i++) if (bits[i]) mots[i / 8] |= (byte)(0x80 >> (i % 8));

        // désentrelacement, puis syndromes Reed-Solomon tous nuls
        var (nb, ecc) = NiveauM[ver];
        int court = total / nb, nbCourts = nb - total % nb;
        var blocs = new List<byte>[nb];
        for (int b = 0; b < nb; b++) blocs[b] = new List<byte>();
        int p = 0;
        int dataCourt = court - ecc;
        for (int i = 0; i < dataCourt + 1; i++)
            for (int b = 0; b < nb; b++)
                if (i < dataCourt || b >= nbCourts) blocs[b].Add(mots[p++]);
        int dataTotal = p;
        for (int i = 0; i < ecc; i++)
            for (int b = 0; b < nb; b++) blocs[b].Add(mots[p++]);
        var exp = new int[512]; var log = new int[256];
        for (int i = 0, x = 1; i < 255; i++) { exp[i] = x; log[x] = i; x <<= 1; if (x >= 256) x ^= 0x11D; }
        for (int i = 255; i < 512; i++) exp[i] = exp[i - 255];
        int Mul(int a, int b) => a == 0 || b == 0 ? 0 : exp[log[a] + log[b]];
        for (int b = 0; b < nb; b++)
            for (int s = 0; s < ecc; s++)
            {
                int acc = 0;
                foreach (var c in blocs[b]) acc = Mul(acc, exp[s]) ^ c; // Horner en α^s
                if (acc != 0) { r.Erreur = $"Reed-Solomon : bloc {b}, syndrome {s} non nul"; return r; }
            }

        // données : mode octet, longueur, octets
        var data = new List<byte>();
        for (int b = 0; b < nb; b++) data.AddRange(blocs[b].GetRange(0, blocs[b].Count - ecc));
        int pos = 0;
        int Lit(int len) { int v = 0; for (int i = 0; i < len; i++, pos++) v = v << 1 | ((data[pos / 8] >> (7 - pos % 8)) & 1); return v; }
        if (Lit(4) != 0b0100) { r.Erreur = "mode autre qu'octet"; return r; }
        int count = Lit(ver <= 9 ? 8 : 16);
        if (count * 8 + pos > data.Count * 8) { r.Erreur = "longueur " + count + " trop grande"; return r; }
        var octets = new byte[count];
        for (int i = 0; i < count; i++) octets[i] = (byte)Lit(8);
        r.Texte = Encoding.UTF8.GetString(octets);
        if (dataTotal != data.Count) r.Erreur = "compte des données";
        return r;
    }

    /// Image PBM (texte) avec 4 modules de marge, pour un décodeur externe.
    public static string Pbm(bool[,] m)
    {
        int n = m.GetLength(0), q = 4, w = n + 2 * q;
        var sb = new StringBuilder($"P1\n{w} {w}\n");
        for (int y = 0; y < w; y++)
        {
            for (int x = 0; x < w; x++)
            {
                bool d = x >= q && y >= q && x < n + q && y < n + q && m[y - q, x - q];
                sb.Append(d ? '1' : '0').Append(x + 1 < w ? " " : "");
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }
}
