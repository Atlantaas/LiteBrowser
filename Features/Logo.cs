// Logo de LiteBrowser : le phare (5.4.0, choisi au tour 2 des logos).
//  - icône de l'exe (app.ico : 16 et 20/24/32/40 dessinés pour leur taille, 48/64/256 du dessin complet) : fenêtre, barre des tâches,
//    Alt+Tab, raccourcis, zone de notification, fenêtres détachées et privées (toutes reprennent l'icône de l'exe) ;
//  - onglet d'accueil et recherche dans les onglets : Logo.Dessiner (16, 20, 24 ou 32 px selon l'échelle, jamais agrandi) ;
//  - allumage au démarrage : une fois par lancement, la lanterne s'allume et le faisceau apparaît (420 ms, après 150 ms).
//    Rien n'attend l'animation ; elle est coupée quand Windows réduit les animations (Anim.On) ;
//  - après une mise à jour : IconesWindows.ApresMaj fait relire l'icône aux raccourcis déjà créés, y compris épinglés.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class Logo
{
    static readonly int[] Tailles = { 16, 20, 24, 32 };
    static readonly Dictionary<(int, bool), Image> cache = new();

    /// Le phare dessiné pour cette taille : la taille dessinée la plus proche au-dessus (16, 20, 24 ou 32 px). null si absent.
    public static Image Phare(int px, bool eteint = false)
    {
        int n = Tailles[^1];
        foreach (var t in Tailles) if (t >= px) { n = t; break; }
        if (cache.TryGetValue((n, eteint), out var im)) return im;
        try
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream($"logo/phare{(eteint ? "_eteint" : "")}_{n}.png");
            if (s != null) { using var src = Image.FromStream(s); im = new Bitmap(src); }
        }
        catch { im = null; }
        return cache[(n, eteint)] = im;
    }

    /// 0 = lanterne éteinte, 1 = phare allumé (état normal, et état permanent sans animations).
    public static float Allumage { get; private set; } = 1f;
    static bool fait;
    /// Nombre d'images peintes pendant le dernier allumage (tests).
    public static int ImagesAllumage { get; private set; }

    /// L'allumage du démarrage, une seule fois par lancement. Ne bloque rien : la fenêtre et les pages s'ouvrent pendant ce temps.
    public static void Allumer(Control c)
    {
        if (fait) return;
        fait = true;
        ImagesAllumage = 0;
        if (!Anim.On) { Allumage = 1f; return; }
        Allumage = 0f;
        c.Invalidate();
        Anim.Run(420, v => { Allumage = v; ImagesAllumage++; if (!c.IsDisposed) c.Invalidate(); },
            () => { Allumage = 1f; if (!c.IsDisposed) c.Invalidate(); }, Anim.OutCubic, delay: 150, key: "logo-allumage");
    }

    /// Tests : permettre un nouvel allumage.
    internal static void Rejouer() { fait = false; Allumage = 1f; }

    static readonly ColorMatrix matrice = new();
    static ImageAttributes attributs;
    static float alphaPose = -1;

    /// Dessine le phare dans r, avec l'allumage en cours. opacite : 1 normalement, 0,5 pendant le recueil des onglets.
    public static bool Dessiner(Graphics g, Rectangle r, float opacite = 1f)
    {
        var allume = Phare(r.Width);
        if (allume == null) return false;
        var mode = g.InterpolationMode;
        g.InterpolationMode = r.Width == allume.Width ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
        if (Allumage < 1f) Poser(g, Phare(r.Width, true) ?? allume, r, opacite);
        Poser(g, allume, r, opacite * Allumage);
        g.InterpolationMode = mode;
        return true;
    }

    static void Poser(Graphics g, Image im, Rectangle r, float a)
    {
        if (a <= .002f) return;
        if (a >= .998f) { g.DrawImage(im, r); return; }
        attributs ??= new ImageAttributes();
        if (a != alphaPose) { matrice.Matrix33 = a; attributs.SetColorMatrix(matrice); alphaPose = a; }
        g.DrawImage(im, r, 0, 0, im.Width, im.Height, GraphicsUnit.Pixel, attributs);
    }
}

/// Windows garde en mémoire l'image des icônes de raccourcis (bureau, menu Démarrer, barre des tâches épinglée). Après une mise à jour
/// qui change l'icône, on réenregistre chaque raccourci de LiteBrowser avec son icône explicite (exe,0) et on prévient l'explorateur :
/// il relit l'icône, sans que personne ait à désépingler ni à refaire le raccourci. Une fois par version (marque « icone.version »).
static class IconesWindows
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHChangeNotify")]
    static extern void NotifierChemin(int evenement, uint options, string chemin, IntPtr rien);
    [DllImport("shell32.dll", EntryPoint = "SHChangeNotify")]
    static extern void Notifier(int evenement, uint options, IntPtr a, IntPtr b);
    const int SHCNE_UPDATEITEM = 0x2000, SHCNE_ASSOCCHANGED = 0x08000000;
    const uint SHCNF_IDLIST = 0, SHCNF_PATHW = 5;

    /// Dossiers où vivent les raccourcis de l'utilisateur (aucun dossier commun à tous : ils demanderaient des droits d'administrateur).
    public static IEnumerable<string> Dossiers()
    {
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        yield return Path.Combine(roaming, "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar");
        yield return Path.Combine(roaming, "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "StartMenu");
        yield return Path.Combine(roaming, "Microsoft", "Internet Explorer", "Quick Launch");
    }

    /// Au lancement de la version installée seulement, en arrière-plan (n'attend rien, ne retarde pas l'ouverture).
    public static void ApresMaj()
    {
        var exe = Environment.ProcessPath;
        if (exe == null || !string.Equals(Path.GetFullPath(exe), Path.GetFullPath(Installer.Target), StringComparison.OrdinalIgnoreCase)) return;
        var th = new System.Threading.Thread(() =>
        {
            try { Rafraichir(exe, Path.Combine(Installer.AppDir, "icone.version"), Updater.Current.ToString(), Dossiers()); }
            catch (Exception ex) { CrashLog.Write("Icônes après mise à jour", ex); }
        }) { IsBackground = true, Name = "LiteBrowser-icones" };
        th.SetApartmentState(System.Threading.ApartmentState.STA);
        th.Start();
    }

    /// Reprend les raccourcis qui visent exe. Renvoie leur nombre, ou -1 si cette version l'a déjà fait.
    public static int Rafraichir(string exe, string marque, string version, IEnumerable<string> dossiers)
    {
        try { if (File.Exists(marque) && File.ReadAllText(marque).Trim() == version) return -1; } catch { }
        int n = 0;
        foreach (var d in dossiers)
        {
            string[] liens;
            try { if (!Directory.Exists(d)) continue; liens = Directory.GetFiles(d, "*.lnk"); } catch { continue; }
            foreach (var lnk in liens) if (Reprendre(lnk, exe)) n++;
        }
        NotifierChemin(SHCNE_UPDATEITEM, SHCNF_PATHW, exe, IntPtr.Zero);
        Notifier(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
        try { File.WriteAllText(marque, version); } catch { }
        return n;
    }

    /// Lit le raccourci ; s'il vise exe, le réenregistre avec l'icône explicite de l'exe (les autres propriétés sont gardées).
    static bool Reprendre(string lnkPath, string exe)
    {
        var t = Type.GetTypeFromProgID("WScript.Shell");
        if (t == null) return false;
        object shell = null, lnk = null;
        try
        {
            shell = Activator.CreateInstance(t);
            lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
            var lt = lnk.GetType();
            var cible = lt.InvokeMember("TargetPath", BindingFlags.GetProperty, null, lnk, null) as string;
            if (string.IsNullOrEmpty(cible) || !string.Equals(Path.GetFullPath(cible), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase)) return false;
            lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, lnk, new object[] { exe + ",0" });
            lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
            NotifierChemin(SHCNE_UPDATEITEM, SHCNF_PATHW, lnkPath, IntPtr.Zero);
            return true;
        }
        catch { return false; }
        finally
        {
            if (lnk != null) Marshal.FinalReleaseComObject(lnk);
            if (shell != null) Marshal.FinalReleaseComObject(shell);
        }
    }

    /// Tests : l'icône inscrite dans un raccourci.
    internal static string IconeDe(string lnkPath)
    {
        var t = Type.GetTypeFromProgID("WScript.Shell");
        object shell = Activator.CreateInstance(t);
        object lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
        try { return lnk.GetType().InvokeMember("IconLocation", BindingFlags.GetProperty, null, lnk, null) as string; }
        finally { Marshal.FinalReleaseComObject(lnk); Marshal.FinalReleaseComObject(shell); }
    }

    /// Tests : crée un raccourci vers cible.
    internal static void Creer(string lnkPath, string cible)
    {
        var t = Type.GetTypeFromProgID("WScript.Shell");
        object shell = Activator.CreateInstance(t);
        object lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
        try
        {
            lnk.GetType().InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { cible });
            lnk.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
        }
        finally { Marshal.FinalReleaseComObject(lnk); Marshal.FinalReleaseComObject(shell); }
    }
}
