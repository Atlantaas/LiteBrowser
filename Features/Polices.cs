using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

// ======================================================================
//  Polices de la refonte v5 « Chronographe » : Figtree (texte), Lora (titres),
//  JetBrains Mono (chiffres). Embarquées dans l'exe, rien à installer sur le PC.
//  - Interface WinForms : chargées en mémoire pour GDI (AddFontMemResourceEx) ET GDI+ (PrivateFontCollection),
//    donc TextRenderer et Graphics.DrawString les trouvent par leur nom.
//  - Pages intégrées (accueil, réglages…) : recopiées à côté des pages (dossier fonts/) et lues par @font-face.
//  Si une police manque (ressource absente, Windows qui refuse) : Segoe UI, comme avant.
// ======================================================================

static class Polices
{
    [DllImport("gdi32.dll")]
    static extern IntPtr AddFontMemResourceEx(IntPtr pbFont, uint cbFont, IntPtr pdv, out uint pcFonts);

    /// Fichiers embarqués (nom logique = nom du fichier).
    public static readonly string[] Files =
    {
        "Figtree-Regular.ttf", "Figtree-Medium.ttf", "Figtree-SemiBold.ttf", "Figtree-Bold.ttf",
        "Lora-Medium.ttf", "Lora-SemiBold.ttf", "JetBrainsMono-Regular.ttf",
    };

    static readonly PrivateFontCollection collection = new();
    static readonly List<IntPtr> pinned = new(); // mémoire gardée tant que l'appli tourne (exigé par GDI+)
    static bool loaded;
    static readonly Dictionary<string, FontFamily> families = new(StringComparer.OrdinalIgnoreCase); // lues une fois (chaque lecture de Families clone tout)

    /// Charge les polices une seule fois (à appeler avant de créer la fenêtre).
    public static void Load()
    {
        if (loaded) return;
        loaded = true;
        var asm = Assembly.GetExecutingAssembly();
        foreach (var f in Files)
        {
            try
            {
                using var s = asm.GetManifestResourceStream(f);
                if (s == null) continue;
                var data = new byte[s.Length];
                s.ReadExactly(data);
                var p = Marshal.AllocCoTaskMem(data.Length);
                Marshal.Copy(data, 0, p, data.Length);
                pinned.Add(p);
                AddFontMemResourceEx(p, (uint)data.Length, IntPtr.Zero, out _);
                collection.AddMemoryFont(p, data.Length);
            }
            catch { /* police manquante : Segoe UI prendra le relais */ }
        }
        foreach (var fam in collection.Families) families[fam.Name] = fam;
    }

    public static bool Has(string family) => families.ContainsKey(family);

    static FontFamily Family(string name) => families.TryGetValue(name, out var f) ? f : null;

    static Font Make(string family, float size, FontStyle style)
    {
        var fam = Family(family);
        if (fam != null)
            try { if (fam.IsStyleAvailable(style)) return new Font(fam, size, style); return new Font(fam, size, FontStyle.Regular); } catch { }
        return new Font("Segoe UI", size, style);
    }

    /// Texte de l'interface (Figtree). semi = demi-gras (titres d'onglets actifs, boutons).
    public static Font Ui(float size, FontStyle style = FontStyle.Regular, bool semi = false)
    {
        Load();
        if (semi && Has("Figtree SemiBold")) return Make("Figtree SemiBold", size, style & ~FontStyle.Bold);
        if (Has("Figtree")) return Make("Figtree", size, style);
        return new Font("Segoe UI", size, style);
    }

    /// Chiffres alignés (heures, compteurs) : JetBrains Mono.
    public static Font Mono(float size, FontStyle style = FontStyle.Regular)
    {
        Load();
        return Has("JetBrains Mono") ? Make("JetBrains Mono", size, style) : new Font("Consolas", size, style);
    }

    /// Titres (rares, dans les fenêtres de l'interface) : Lora.
    public static Font Titre(float size)
    {
        Load();
        if (Has("Lora SemiBold")) return Make("Lora SemiBold", size, FontStyle.Regular);
        if (Has("Lora Medium")) return Make("Lora Medium", size, FontStyle.Regular);
        return new Font("Segoe UI Semibold", size);
    }

    /// Recopie les polices à côté des pages intégrées (dossier fonts/) pour leurs @font-face.
    public static void CopyFor(string pagesDir)
    {
        var asm = Assembly.GetExecutingAssembly();
        var dir = Path.Combine(pagesDir, "fonts");
        try { Directory.CreateDirectory(dir); } catch { return; }
        foreach (var f in Files)
        {
            try
            {
                var dst = Path.Combine(dir, f);
                using var s = asm.GetManifestResourceStream(f);
                if (s == null) continue;
                if (File.Exists(dst) && new FileInfo(dst).Length == s.Length) continue; // déjà là
                using var o = File.Create(dst);
                s.CopyTo(o);
            }
            catch { /* ouverte par une autre fenêtre : la copie existante sert */ }
        }
    }
}
