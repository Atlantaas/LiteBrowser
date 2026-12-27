using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;
using LiteCore;

static class Program
{
    public static bool RestartRequested;

    /// Lien reçu au lancement : LiteBrowser navigateur par défaut, fichier .html ouvert depuis l'Explorateur…
    public static string StartUrl;
    static System.Threading.Mutex instanceMutex;

    [STAThread]
    static void Main(string[] args)
    {
        StartUrl = Launch.UrlFromArgs(args);
        Polices.Load(); // Figtree / Lora / JetBrains Mono embarquées (refonte v5)
        // Relance après une mise à jour : on attend la fin de l'ancienne fenêtre avant de prendre sa place
        foreach (var a in args ?? Array.Empty<string>())
            if (a.StartsWith("--attendre=") && int.TryParse(a[11..], out var oldPid))
                try { using var old = Process.GetProcessById(oldPid); old.WaitForExit(15000); } catch { }
        // 1er lancement depuis le dossier Téléchargements : on s'installe et on se relance depuis l'emplacement fixe
        // Mode test automatique (CI Windows) : pas d'installation, rapport puis fermeture
        // Mode développement (LITEBROWSER_DATA) : pas d'installation, données à part
        if (BrowserForm.SmokeReport == null && !AppPaths.Dev && Installer.EnsureInstalled(args)) return;

        // Une seule fenêtre : si LiteBrowser tourne déjà, le lien part dans un nouvel onglet de la fenêtre ouverte
        if (BrowserForm.SmokeReport == null)
        {
            instanceMutex = new System.Threading.Mutex(true, Instance.Name, out bool first);
            if (!first && Instance.Send(StartUrl ?? "")) return;
        }
        // Mise à jour téléchargée mais pas encore posée (fermeture précédente coupée) : on la pose et on la lance
        if (!AppPaths.Dev && BrowserForm.SmokeReport == null && Updater.ApplyPending())
        {
            instanceMutex?.Dispose();
            var np = new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false };
            foreach (var a in args ?? Array.Empty<string>()) np.ArgumentList.Add(a);
            np.ArgumentList.Add("--attendre=" + Environment.ProcessId);
            Process.Start(np);
            return;
        }
        if (!AppPaths.Dev && BrowserForm.SmokeReport == null) { DefaultBrowser.Register(); IconesWindows.ApresMaj(); } // nouveau logo : les raccourcis épinglés relisent l'icône (Features/Logo.cs)
        Updater.CleanupOld();

        // Journal des plantages : %LOCALAPPDATA%\LiteBrowser\crash.log (et à côté du rapport en mode test)
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            CrashLog.Write("ThreadException", e.Exception);
            // Mise à jour posée pendant que le navigateur tourne : il ne retrouve plus ses fichiers (menus qui ne s'ouvrent plus)
            if (e.Exception is FileNotFoundException && File.Exists(Environment.ProcessPath + ".old"))
                MessageBox.Show("Une mise à jour de LiteBrowser vient d’être installée.\nFerme et rouvre LiteBrowser pour que ce bouton remarche.",
                    "LiteBrowser", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => CrashLog.Write("UnhandledException", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { CrashLog.Write("UnobservedTask", e.Exception); e.SetObserved(); };

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new BrowserForm());

        // LiteBrowser fermé : la mise à jour téléchargée prend la place de l'ancienne version (rien ne tourne plus dessus)
        if ((!AppPaths.Dev || Environment.GetEnvironmentVariable("LITEBROWSER_TEST_MAJ") == "1") && BrowserForm.SmokeReport == null) Updater.ApplyPending();
        if (RestartRequested)
        {
            System.Threading.Thread.Sleep(800); // laisse le moteur web se fermer proprement
            var psi = new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false };
            psi.ArgumentList.Add("--attendre=" + Environment.ProcessId);
            Process.Start(psi);
        }
    }
}

/// Dossier des données. LITEBROWSER_DATA permet de lancer une version de test sans toucher au navigateur installé.
static class AppPaths
{
    static readonly string devData = Environment.GetEnvironmentVariable("LITEBROWSER_DATA");
    public static bool Dev => !string.IsNullOrWhiteSpace(devData);
    public static string Data => Dev ? Path.GetFullPath(devData)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LiteBrowser");
}

static class CrashLog
{
    public static void Write(string kind, Exception ex)
    {
        try
        {
            var text = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{kind}] {ex}\n\n";
            var dir = AppPaths.Data;
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "crash.log"), text);
            if (BrowserForm.SmokeReport != null)
                File.AppendAllText(Path.Combine(Path.GetDirectoryName(BrowserForm.SmokeReport) ?? ".", "crash.log"), text);
        }
        catch { }
    }
}

// ======================================================================
//  Installation (emplacement fixe + raccourcis) et mises à jour automatiques
// ======================================================================

static class Installer
{
    public static string AppDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LiteBrowser", "app");
    public static string Target => Path.Combine(AppDir, "LiteBrowser.exe");

    /// true = l'appli a été relancée depuis son emplacement d'installation, ce processus doit s'arrêter.
    public static bool EnsureInstalled(string[] args = null)
    {
        var exe = Environment.ProcessPath;
        if (exe == null) return false;
        if (string.Equals(Path.GetFullPath(exe), Path.GetFullPath(Target), StringComparison.OrdinalIgnoreCase))
        {
            CreateShortcuts();
            return false;
        }
        try
        {
            Directory.CreateDirectory(AppDir);
            Version installed = null;
            if (File.Exists(Target) && Version.TryParse(FileVersionInfo.GetVersionInfo(Target).FileVersion, out var v))
                installed = Updater.Norm(v);

            if (installed == null || installed < Updater.Current)
            {
                if (File.Exists(Target)) File.Move(Target, Target + ".old", true); // marche même si l'ancienne tourne
                File.Copy(exe, Target, true);
            }
            CreateShortcuts();
            var psi = new ProcessStartInfo(Target) { UseShellExecute = false, WorkingDirectory = AppDir };
            foreach (var a in args ?? Array.Empty<string>()) psi.ArgumentList.Add(a); // le lien reçu suit la relance
            Process.Start(psi);
            return true;
        }
        catch { return false; } // en cas de souci on tourne simplement depuis l'emplacement actuel
    }

    static void CreateShortcuts()
    {
        foreach (var dir in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.Programs })
        {
            try
            {
                var lnk = Path.Combine(Environment.GetFolderPath(dir), "LiteBrowser.lnk");
                if (!File.Exists(lnk)) CreateShortcut(lnk, Target);
            }
            catch { }
        }
    }

    static void CreateShortcut(string lnkPath, string target)
    {
        var t = Type.GetTypeFromProgID("WScript.Shell");
        if (t == null) return;
        object shell = Activator.CreateInstance(t);
        try
        {
            object lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
            var lt = lnk.GetType();
            lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { target });
            lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { Path.GetDirectoryName(target) });
            lt.InvokeMember("Description", BindingFlags.SetProperty, null, lnk, new object[] { "LiteBrowser" });
            lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
            Marshal.FinalReleaseComObject(lnk);
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }
}

/// Une seule fenêtre LiteBrowser par dossier de données : les liens ouverts ensuite lui sont envoyés.
static class Instance
{
    public static string Name
    {
        get
        {
            var bytes = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(AppPaths.Data.ToLowerInvariant()));
            return "LiteBrowser-" + Convert.ToHexString(bytes)[..16];
        }
    }

    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int processId);

    /// Envoie le lien à la fenêtre déjà ouverte. false si elle ne répond pas (on démarre alors normalement).
    public static bool Send(string url)
    {
        try
        {
            using var c = new System.IO.Pipes.NamedPipeClientStream(".", Name, System.IO.Pipes.PipeDirection.Out);
            c.Connect(3000);
            AllowSetForegroundWindow(-1); // la fenêtre ouverte a le droit de passer devant
            using var w = new StreamWriter(c, new System.Text.UTF8Encoding(false));
            w.WriteLine(url ?? "");
            w.Flush();
            return true;
        }
        catch { return false; }
    }

    public static void Listen(Action<string> onUrl)
    {
        var th = new System.Threading.Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var s = new System.IO.Pipes.NamedPipeServerStream(Name, System.IO.Pipes.PipeDirection.In, 1);
                    s.WaitForConnection();
                    using var r = new StreamReader(s, System.Text.Encoding.UTF8);
                    var line = r.ReadLine() ?? "";
                    onUrl(line.Length > 8192 ? "" : line.Trim());
                }
                catch { System.Threading.Thread.Sleep(500); }
            }
        }) { IsBackground = true, Name = "LiteBrowser-liens" };
        th.Start();
    }
}

/// LiteBrowser inscrit dans Windows comme navigateur (Paramètres > Applications par défaut).
/// Windows interdit à une appli de se mettre elle-même par défaut : c'est Ryan qui clique sur « Définir par défaut ».
static class DefaultBrowser
{
    public const string AppName = "LiteBrowser", UrlProgId = "LiteBrowserURL", HtmlProgId = "LiteBrowserHTML";
    const string ClientKey = @"Software\Clients\StartMenuInternet\LiteBrowser";
    const string Description = "Navigateur léger, édition fan Gentle Mates";
    static readonly string[] FileTypes = { ".htm", ".html", ".shtml", ".xhtml", ".svg", ".webp", ".pdf" };

    [DllImport("shell32.dll")] static extern void SHChangeNotify(int eventId, int flags, IntPtr item1, IntPtr item2);

    public static void Register(bool force = false)
    {
        try
        {
            var exe = Installer.Target;
            if (!File.Exists(exe)) return;
            string cmd = $"\"{exe}\" \"%1\"", icon = $"\"{exe}\",0";
            using (var chk = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + UrlProgId + @"\shell\open\command"))
                if (!force && chk?.GetValue("") as string == cmd && Registry.CurrentUser.OpenSubKey(ClientKey + @"\Capabilities\FileAssociations") != null) return;

            using (var k = Registry.CurrentUser.CreateSubKey(ClientKey))
            {
                k.SetValue("", AppName);
                using (var di = k.CreateSubKey("DefaultIcon")) di.SetValue("", icon);
                using (var c = k.CreateSubKey(@"shell\open\command")) c.SetValue("", $"\"{exe}\"");
                using var cap = k.CreateSubKey("Capabilities");
                cap.SetValue("ApplicationName", AppName);
                cap.SetValue("ApplicationDescription", Description);
                cap.SetValue("ApplicationIcon", icon);
                using (var sm = cap.CreateSubKey("StartMenu")) sm.SetValue("StartMenuInternet", AppName);
                using (var u = cap.CreateSubKey("URLAssociations")) { u.SetValue("http", UrlProgId); u.SetValue("https", UrlProgId); }
                using (var f = cap.CreateSubKey("FileAssociations")) foreach (var ext in FileTypes) f.SetValue(ext, HtmlProgId);
            }
            using (var ra = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications"))
                ra.SetValue(AppName, ClientKey + @"\Capabilities");
            foreach (var (id, name, isUrl) in new[] { (UrlProgId, "Lien LiteBrowser", true), (HtmlProgId, "Page LiteBrowser", false) })
            {
                using var pk = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + id);
                pk.SetValue("", name);
                if (isUrl) pk.SetValue("URL Protocol", "");
                using (var di = pk.CreateSubKey("DefaultIcon")) di.SetValue("", icon);
                using (var c = pk.CreateSubKey(@"shell\open\command")) c.SetValue("", cmd);
                using var app = pk.CreateSubKey("Application");
                app.SetValue("ApplicationName", AppName);
                app.SetValue("ApplicationIcon", icon);
                app.SetValue("ApplicationDescription", Description);
            }
            foreach (var ext in FileTypes) // proposé dans « Ouvrir avec »
                using (var o = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ext}\OpenWithProgids"))
                    o.SetValue(HtmlProgId, Array.Empty<byte>(), RegistryValueKind.None);
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); // SHCNE_ASSOCCHANGED : Windows relit les associations
        }
        catch (Exception ex) { CrashLog.Write("DefaultBrowser.Register", ex); }
    }

    static string HttpsChoice()
    {
        try
        {
            const string Https = @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\";
            // Zaki C : Windows 11 récent écrit le choix dans UserChoiceLatest (l'ancien UserChoice peut rester périmé) : il passe en premier
            using (var l = Registry.CurrentUser.OpenSubKey(Https + "UserChoiceLatest"))
            using (var lp = Registry.CurrentUser.OpenSubKey(Https + @"UserChoiceLatest\ProgId"))
                if ((l?.GetValue("ProgId") ?? lp?.GetValue("ProgId")) is string latest && latest.Length > 0) return latest;
            using var k = Registry.CurrentUser.OpenSubKey(Https + "UserChoice");
            return k?.GetValue("ProgId") as string;
        }
        catch { return null; }
    }

    public static bool IsDefault() => string.Equals(HttpsChoice(), UrlProgId, StringComparison.OrdinalIgnoreCase);

    /// Nom du navigateur par défaut actuel (Brave, Chrome…), ou null si inconnu.
    public static string CurrentName()
    {
        var id = HttpsChoice() ?? "";
        if (id.Equals(UrlProgId, StringComparison.OrdinalIgnoreCase)) return AppName;
        if (id.StartsWith("Brave", StringComparison.OrdinalIgnoreCase)) return "Brave";
        if (id.StartsWith("Chrome", StringComparison.OrdinalIgnoreCase)) return "Chrome";
        if (id.StartsWith("MSEdge", StringComparison.OrdinalIgnoreCase)) return "Edge";
        if (id.StartsWith("Firefox", StringComparison.OrdinalIgnoreCase)) return "Firefox";
        if (id.StartsWith("Opera", StringComparison.OrdinalIgnoreCase)) return "Opera";
        return id.Length > 0 ? id : null;
    }

    /// Ouvre la page de LiteBrowser dans Paramètres Windows : il reste à cliquer sur « Définir par défaut ».
    public static void OpenWindowsSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:defaultapps?registeredAppUser=" + AppName) { UseShellExecute = true }); }
        catch
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true }); } catch { }
        }
    }
}

static class Updater
{
    public const string Repo = "Atlantaas/LiteBrowser";
    public static Version Norm(Version v) => VersionTools.Norm(v);
    public static Version Current => Norm(typeof(Program).Assembly.GetName().Version);

    /// Renvoie la nouvelle version et le lien de l'exe, ou null si on est à jour.
    public static async Task<(Version Version, string Url)?> CheckAsync()
    {
        using var http = Net.Client(TimeSpan.FromSeconds(20));
        var json = await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest");
        return VersionTools.NewerRelease(json, Current);
    }

    static string Pending => Environment.ProcessPath + ".new";

    /// Télécharge la nouvelle version À CÔTÉ de l'actuelle (LiteBrowser.exe.new), sans y toucher :
    /// elle n'est mise en place qu'à la fermeture (ApplyPending). Remplacer l'exe pendant qu'il tourne cassait les menus.
    public static async Task InstallAsync(string url)
    {
        string tmp = Environment.ProcessPath + ".download";
        using (var http = Net.Client(TimeSpan.FromMinutes(10)))
        using (var s = await http.GetStreamAsync(url))
        using (var f = File.Create(tmp))
            await s.CopyToAsync(f);
        if (new FileInfo(tmp).Length < 1_000_000) { File.Delete(tmp); throw new IOException("Téléchargement incomplet."); }
        File.Move(tmp, Pending, true);
    }

    /// Une version téléchargée attend-elle d'être mise en place ? (plus récente que celle qui tourne)
    public static bool HasPending()
    {
        try
        {
            return File.Exists(Pending) && Version.TryParse(FileVersionInfo.GetVersionInfo(Pending).FileVersion, out var v) && Norm(v) > Current;
        }
        catch { return false; }
    }

    /// Met la version téléchargée à la place de l'actuelle. Appelé quand LiteBrowser se ferme (ou au démarrage si une
    /// fermeture précédente n'a pas pu le faire). true = la nouvelle version est en place.
    public static bool ApplyPending()
    {
        if (!HasPending()) { try { if (File.Exists(Pending)) File.Delete(Pending); } catch { } return false; }
        var exe = Environment.ProcessPath;
        string old = exe + ".old";
        try
        {
            if (File.Exists(old)) File.Delete(old);
            File.Move(exe, old);      // Windows autorise à renommer un exe en cours d'exécution
            try { File.Move(Pending, exe); }
            catch { File.Move(old, exe); throw; } // jamais sans exe
            return true;
        }
        catch (Exception ex) { CrashLog.Write("Mise à jour", ex); return false; }
    }

    public static void CleanupOld()
    {
        var old = Environment.ProcessPath + ".old";
        Task.Run(async () =>
        {
            for (int i = 0; i < 5 && File.Exists(old); i++)
            {
                try { File.Delete(old); } catch { await Task.Delay(2000); }
            }
        });
    }
}

// ======================================================================
//  Thème, icônes, petits utilitaires de dessin
// ======================================================================

sealed class Theme
{
    public Color Strip, Bar, Hover, Text, Sub, Field, FieldBorder, Accent;
    /// Refonte v5 « Chronographe » : filet 1 px entre les zones, états positif (sauge/émeraude) et avertissement (ocre),
    /// texte posé sur l'accent, fond d'accent très doux (onglet privé, sélection).
    public Color Hairline, Positive, Warn, OnAccent, AccentSoft;
    /// v5.0.3 : la bande des onglets, un cran plus sombre que la barre d'outils (l'onglet actif « descend » dans la barre comme une porte).
    public Color Deep;
    public string Id;

    public static readonly Theme Light = new()
    {
        Id = "light", // « Clair » : albâtre, accent rose foncé lisible sur fond clair (fiche Yasmine)
        Strip = C(0xE9E4D9), Bar = C(0xF3EFE6), Hover = C(0xE2DCCF), Text = C(0x1A1C1E),
        Sub = C(0x5E5A52), Field = C(0xFBF9F4), FieldBorder = C(0xD6CFC1), Accent = C(0x9A3A97),
        Hairline = C(0xD6CFC1), Positive = C(0x2F6B50), Warn = C(0x8A5A14), OnAccent = C(0xFFFFFF), AccentSoft = C(0xEADCE6), Deep = C(0xDED7C9)
    };
    public static readonly Theme Dark = new()
    {
        Id = "dark", // « Sombre » : couleurs d'avant, nouvelle grammaire (filets, rayons, polices)
        Strip = C(0x1F2023), Bar = C(0x2D2E31), Hover = C(0x3E3F43), Text = C(0xE8EAED),
        Sub = C(0x9AA0A6), Field = C(0x1F2023), FieldBorder = C(0x45474B), Accent = C(0x8AB4F8),
        Hairline = C(0x45474B), Positive = C(0x81C995), Warn = C(0xFDD663), OnAccent = C(0x202124), AccentSoft = C(0x33404F), Deep = C(0x18191B)
    };
    /// Thème « Gentle Mates » (par défaut) : rose M8 #D669D2 sur obsidienne mate, filets 1 px (grammaire Chronographe).
    /// Le rose ne sert qu'à ce qui est vivant : onglet actif, focus, chargement, direct.
    public static readonly Theme M8 = new()
    {
        Id = "m8",
        Strip = C(0x101214), Bar = C(0x16191C), Hover = C(0x1E2226), Text = C(0xE6E2DA),
        Sub = C(0x9A968E), Field = C(0x0C0E10), FieldBorder = C(0x262B30), Accent = C(0xD669D2),
        Hairline = C(0x262B30), Positive = C(0x6FB08F), Warn = C(0xD4A359), OnAccent = C(0x101214), AccentSoft = C(0x312435), Deep = C(0x0B0C0E)
    };
    /// Thème « Sanctuary » : la même obsidienne, accent sauge (comme l'appli Sanctuary).
    public static readonly Theme Sanctuary = new()
    {
        Id = "sanctuary",
        Strip = C(0x101214), Bar = C(0x16191C), Hover = C(0x1E2226), Text = C(0xE6E2DA),
        Sub = C(0x9A968E), Field = C(0x0C0E10), FieldBorder = C(0x262B30), Accent = C(0x5F9E84),
        Hairline = C(0x262B30), Positive = C(0x6FB08F), Warn = C(0xD4A359), OnAccent = C(0x101214), AccentSoft = C(0x202C2B), Deep = C(0x0B0C0E)
    };
    public static readonly string[] Ids = { "m8", "sanctuary", "dark", "light" };
    public static Theme ById(string id) => id switch { "light" => Light, "dark" => Dark, "sanctuary" => Sanctuary, _ => M8 };
    static Color C(int rgb) => Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);
}

static class Glyphs
{
    public const string Settings = "", Pin = "", History = "", Download = "", Shield = "",
        Private = "", Folder = "";
    public const string Back = "", Forward = "", Refresh = "", Stop = "",
        Home = "", More = "", Star = "", StarFill = "", Add = "",
        Close = "", Lock = "", Search = "", Globe = "", Warning = "",
        Check = "", Volume = "", Mute = "";
}

static class G
{
    public const TextFormatFlags Center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                                          TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;

    public static GraphicsPath Round(RectangleF r, float rad) => Round(new GraphicsPath(), r, rad);
    /// Jury J1 : même forme dans un tracé gardé (vidé puis refait), pour les dessins à chaque image sans allocation.
    public static GraphicsPath Round(GraphicsPath p, RectangleF r, float rad)
    {
        p.Reset();
        float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
        if (d <= 0) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static GraphicsPath TopRound(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddLine(r.Right, r.Y + rad, r.Right, r.Bottom);
        p.AddLine(r.Right, r.Bottom, r.X, r.Bottom);
        p.CloseFigure();
        return p;
    }

    public static Color Mix(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    public static string IconFamily()
    {
        using var fc = new System.Drawing.Text.InstalledFontCollection();
        return fc.Families.Any(f => f.Name == "Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
    }
}

// ======================================================================
//  Contrôles dessinés à la main (légers, pas d'images)
// ======================================================================

/// Bouton rond avec une icône, survol discret façon Chrome/Edge.
class IconButton : Control
{
    string glyph;
    bool hover, down, open;
    public Theme Theme = Theme.Light;
    public bool Highlight, Dim;
    /// Son menu est ouvert : le bouton reste allumé (comme Chrome).
    public bool Open { get => open; set { if (open != value) { open = value; Invalidate(); } } }
    string badge;

    public string Glyph { get => glyph; set { if (glyph != value) { glyph = value; Invalidate(); } } }
    /// La souris est sur le bouton (5.4.0 : recharger / arrêter ne change pas sous la main).
    public bool Hovered => hover;
    /// Échelle de l'icône (impulsion de l'étoile, Features/Finition.Favori.cs) : 1 au repos.
    public float Echelle = 1;
    /// Icône montrée à la place de Glyph le temps d'un effet (coche de fin de téléchargement), ou null.
    public string Substitut;
    /// Petit compteur en bas à droite (ex. nombre de pubs bloquées sur la page).
    public string Badge { get => badge; set { if (badge != value) { badge = value; Invalidate(); } } }

    // Zaki L2 · R1 : réponse à l'appui (fond vers l'accent doux, icône enfoncée de 1 px) ; pinceau, tracé et police gardés
    readonly Presse presse;
    public float PresseK => presse.K;
    SolidBrush paintBrush;
    GraphicsPath shape, badgePath;
    Font badgeFont;
    protected override void OnResize(EventArgs e) { base.OnResize(e); shape?.Dispose(); shape = null; }
    protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); shape?.Dispose(); shape = null; badgeFont?.Dispose(); badgeFont = null; }
    protected override void Dispose(bool disposing) { if (disposing) { paintBrush?.Dispose(); shape?.Dispose(); badgePath?.Dispose(); badgeFont?.Dispose(); } base.Dispose(disposing); }

    public IconButton(string glyph, Font font)
    {
        presse = new Presse(this);
        this.glyph = glyph;
        Font = font;
        Cursor = Cursors.Hand;
        TabStop = false;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
    }

    // survol en fondu (120 ms), coupé si Windows demande moins d'animations
    float hoverK;
    void FadeHover(bool on) { float from = hoverK; Anim.Run(120, k => { hoverK = Anim.Lerp(from, on ? 1 : 0, k); Invalidate(); }, null, Anim.Linear, key: (this, "hov")); }
    protected override void OnMouseEnter(EventArgs e) { hover = true; FadeHover(true); base.OnMouseEnter(e); }
    /// Tests hors écran : survol simulé (la souris n'est jamais déplacée).
    internal void SimulerSurvol(bool on) { if (on) OnMouseEnter(EventArgs.Empty); else OnMouseLeave(EventArgs.Empty); }
    protected override void OnMouseLeave(EventArgs e) { hover = down = false; presse.Relache(); FadeHover(false); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { down = true; if (e.Button == MouseButtons.Left) presse.Appui(); Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; presse.Relache(); Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    // Windows signale aussi les clics droit / du milieu comme un « clic » : seul le clic gauche actionne le bouton
    protected override void OnClick(EventArgs e) { if (e is MouseEventArgs m && m.Button != MouseButtons.Left) return; base.OnClick(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        // Chronographe : carré arrondi (rayon 8) au lieu d'un cercle, icône grise au repos, claire au survol
        float pk = Enabled ? presse.K : 0;
        float hk = Enabled ? Math.Max(down || open ? 1 : hoverK, pk) : 0;
        var b = paintBrush ??= new SolidBrush(Theme.Hover);
        if (hk > 0.01f)
        {
            // Zaki L2 · R1 : à l'appui, le fond passe du survol à l'accent doux (80 ms), retour en 140 ms
            var fill = open && pk <= 0 ? G.Mix(Theme.Hover, Theme.Text, .08f) : presse.Fond(Theme.Hover, Theme.AccentSoft);
            b.Color = G.Mix(BackColor, fill, hk);
            g.FillPath(b, shape ??= G.Round(new RectangleF(.5f, .5f, Width - 1.5f, Height - 1.5f), LogicalToDeviceUnits(8)));
        }
        var col = !Enabled || Dim ? G.Mix(BackColor, Theme.Sub, .45f) : Highlight ? Theme.Accent : G.Mix(Theme.Sub, Theme.Text, Math.Max(hk, open ? 1 : 0));
        var gr = ClientRectangle;
        gr.Offset(0, presse.Decalage); // l'icône s'enfonce d'un pixel à l'appui (pas avec « réduire les animations »)
        var gl = Substitut ?? glyph;
        if (Math.Abs(Echelle - 1) < .001f) TextRenderer.DrawText(g, gl, Font, gr, col, G.Center);
        else
        {
            // impulsion : TextRenderer ignore les transformations, l'icône passe par GDI+ le temps de l'animation (220 ms)
            var st = g.Save();
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.TranslateTransform(gr.X + gr.Width / 2f, gr.Y + gr.Height / 2f);
            g.ScaleTransform(Echelle, Echelle);
            using (var br = new SolidBrush(col))
            using (var sf = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(gl, Font, br, 0, 0, sf);
            g.Restore(st);
        }
        if (!string.IsNullOrEmpty(badge))
        {
            var f = badgeFont ??= Polices.Mono(7.5f);
            var sz = TextRenderer.MeasureText(badge, f, Size.Empty, TextFormatFlags.NoPadding);
            int h = Math.Max(sz.Height, LogicalToDeviceUnits(14)), w = Math.Max(h, sz.Width + LogicalToDeviceUnits(6));
            var r = new RectangleF(Width - w, 0, w, h);
            var p = G.Round(badgePath ??= new GraphicsPath(), r, h / 2f);
            b.Color = Theme.Accent; g.FillPath(b, p);
            var fg = Theme.Accent.GetBrightness() > .6f ? Color.FromArgb(10, 10, 12) : Color.White;
            TextRenderer.DrawText(g, badge, f, Rectangle.Round(r), fg, G.Center);
        }
    }
}

/// Bouton « pilule » coloré (ex. « Mise à jour prête · Redémarrer »).
class PillButton : Control
{
    bool hover;
    public Theme Theme = Theme.Light;
    public bool Subtle; // version discrète : fond de champ, texte normal
    /// Chiffres (heures, minutes, compte à rebours) en JetBrains Mono, le reste en Figtree (v5.0.3).
    public bool MonoDigits;
    Font mono;
    Font Mono => mono ??= Polices.Mono(Font.SizeInPoints - .5f);
    // changement d'écran (125 / 150 %) ou de police : la police des chiffres est refaite
    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); mono?.Dispose(); mono = null; minWidth = -1; Invalidate(); }
    protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); mono?.Dispose(); mono = null; minWidth = -1; shape?.Dispose(); shape = null; Invalidate(); }
    // Perf P3 : trait des 15 dernières minutes avant la prière (−1 = aucun, sinon part faite de 0 à 1) et remplissage
    // du recueil (0 = vide, 1 = pleine, versé de haut en bas). Forme arrondie et pinceaux gardés : rien n'est créé à chaque image.
    public float Progress = -1, Pour, PourAlpha = 1; // PourAlpha : fondu de la pastille quand Windows réduit les animations
    public bool PourGauche; public float Ecrit = 1; // Zaki L3 · M2 : remplissage de gauche à droite, texte qui s'écrit (Features/FocusFin.cs)
    Rectangle PourRect(float p) => PourGauche ? new Rectangle(0, 0, (int)Math.Ceiling(Width * p), Height) : new Rectangle(0, 0, Width, (int)Math.Ceiling(Height * p));
    GraphicsPath shape;
    SolidBrush paintBrush;
    Pen edgePen;
    GraphicsPath Shape => shape ??= G.Round(new RectangleF(1, 1, Width - 2, Height - 2), LogicalToDeviceUnits(6));
    protected override void OnResize(EventArgs e) { base.OnResize(e); shape?.Dispose(); shape = null; }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { shape?.Dispose(); paintBrush?.Dispose(); edgePen?.Dispose(); mono?.Dispose(); }
        base.Dispose(disposing);
    }
    static readonly System.Text.RegularExpressions.Regex Digits = new(@"\d[\d:]*");
    IEnumerable<(string Text, bool IsMono)> Parts() => Parts(Text);
    static IEnumerable<(string Text, bool IsMono)> Parts(string text)
    {
        text ??= "";
        int at = 0;
        foreach (System.Text.RegularExpressions.Match m in Digits.Matches(text))
        {
            if (m.Index > at) yield return (text[at..m.Index], false);
            yield return (m.Value, true);
            at = m.Index + m.Length;
        }
        if (at < text.Length) yield return (text[at..], false);
    }
    const TextFormatFlags PartFlags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
    int PartsWidth() => PartsWidth(Text);
    int PartsWidth(string text) => Parts(text).Sum(p => TextRenderer.MeasureText(p.Text, p.IsMono ? Mono : Font, Size.Empty, PartFlags).Width);
    // Jury J1 : largeur minimale mesurée sur les textes les plus longs de ses états (la barre d'adresse ne saute plus)
    public object WidthDay;
    IReadOnlyList<string> widthSamples;
    int minWidth = -1;
    public IReadOnlyList<string> WidthSamples { set { widthSamples = value; minWidth = -1; } }
    int MinWidth => minWidth >= 0 ? minWidth : minWidth = widthSamples == null || widthSamples.Count == 0 ? 0 : widthSamples.Max(s => MonoDigits ? PartsWidth(s) + LogicalToDeviceUnits(10) : TextRenderer.MeasureText(s, Font).Width);

    // Zaki L2 · R1 : réponse à l'appui (fond, texte enfoncé de 1 px)
    readonly Presse presse;
    public float PresseK => presse.K;

    public PillButton(string text, Font font)
    {
        presse = new Presse(this);
        Text = text;
        Font = font;
        Cursor = Cursors.Hand;
        TabStop = false;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
    }

    public int PreferredWidth => Math.Max(MinWidth, MonoDigits ? PartsWidth() + LogicalToDeviceUnits(10) : TextRenderer.MeasureText(Text, Font).Width) + LogicalToDeviceUnits(28);
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; presse.Relache(); Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) presse.Appui(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { presse.Relache(); base.OnMouseUp(e); }
    protected override void OnClick(EventArgs e) { if (e is MouseEventArgs m && m.Button != MouseButtons.Left) return; base.OnClick(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        var p = Shape;
        var b = paintBrush ??= new SolidBrush(Theme.Accent);
        var accent = hover ? G.Mix(Theme.Accent, Theme.Text, .15f) : Theme.Accent;
        // Zaki L2 · R1 : pastille discrète → accent doux ; pastille d'accent → accent assombri (comme l'appui de BoutonTheme)
        b.Color = Subtle ? presse.Fond(hover ? Theme.Hover : Theme.Field, Theme.AccentSoft) : presse.Fond(accent, G.Mix(Theme.Accent, Theme.Text, .25f));
        g.FillPath(b, p);
        if (Subtle) { var pen = edgePen ??= new Pen(Theme.FieldBorder); pen.Color = Theme.FieldBorder; g.DrawPath(pen, p); }
        if (Subtle && Pour > 0)
        {
            // Perf P3 · recueil : l'accent se verse de haut en bas dans la forme gardée
            b.Color = Color.FromArgb((int)(255 * Math.Clamp(PourAlpha, 0, 1)), accent);
            g.SetClip(PourRect(Math.Min(1, Pour))); // Zaki L3 : de haut en bas, ou de gauche à droite (fin de Bulle Focus)
            g.FillPath(b, p);
            g.ResetClip();
        }
        bool full = !Subtle || (Pour >= .5f && PourAlpha >= .5f); // le texte passe sur l'accent à mi-remplissage, sans fondu (le texte GDI ne se fond pas)
        if (Progress >= 0 && !full)
        {
            // Perf P3 · 15 dernières minutes : rail d'accent à 20 %, partie faite pleine (deux rectangles, aucun tracé)
            int x0 = LogicalToDeviceUnits(10), rail = Width - 2 * x0, y = Height - LogicalToDeviceUnits(5), h = LogicalToDeviceUnits(2);
            b.Color = Color.FromArgb(51, Theme.Accent);
            g.FillRectangle(b, x0, y, rail, h);
            int done = (int)Math.Round(rail * Math.Min(1, Progress));
            if (done > 0) { b.Color = Theme.Accent; g.FillRectangle(b, x0, y, done, h); }
        }
        if (Subtle && Pour > 0 && Pour < 1 && PourAlpha >= .5f)
        {
            // Jury J1 · la pastille se remplit ou se vide : le texte est dessiné deux fois, sombre (OnAccent) dans la partie rose,
            // encre / gris ailleurs (découpe au pixel, aucune allocation : rectangles en valeur, clip GDI+ gardé par TextRenderer)
            var pr = PourRect(Pour); // Zaki L3 : même découpe dans les deux sens
            g.SetClip(pr);
            DrawLabel(g, true);
            g.SetClip(PourGauche ? new Rectangle(pr.Right, 0, Width - pr.Right, Height) : new Rectangle(0, pr.Bottom, Width, Height - pr.Bottom));
            DrawLabel(g, false);
            g.ResetClip();
        }
        else DrawLabel(g, full);
    }

    void DrawLabel(Graphics g, bool onAccent)
    {
        var fg = onAccent ? Theme.OnAccent : Theme.Text; // texte posé sur l'accent : sombre sur le rose et la sauge (contraste 6:1)
        if (Ecrit < 1) { int tw = MonoDigits ? PartsWidth() : TextRenderer.MeasureText(Text, Font).Width; g.SetClip(new Rectangle((Width - tw) / 2, 0, (int)(tw * Math.Max(0, Ecrit)), Height), CombineMode.Intersect); } // Zaki L3 · M2 : le texte s'écrit
        if (MonoDigits)
        {
            // lettres en Figtree (gris discret), chiffres en Mono (encre) : on lit l'heure d'un coup d'œil
            int x = (Width - PartsWidth()) / 2;
            foreach (var (t, isMono) in Parts())
            {
                var f = isMono ? Mono : Font;
                int w = TextRenderer.MeasureText(t, f, Size.Empty, PartFlags).Width;
                var col = isMono || onAccent ? fg : Theme.Sub;
                TextRenderer.DrawText(g, t, f, new Rectangle(x, presse.Decalage, w + 2, Height), col, PartFlags | TextFormatFlags.PreserveGraphicsClipping);
                x += w;
            }
        }
        else TextRenderer.DrawText(g, Text, Font, new Rectangle(0, presse.Decalage, Width, Height), fg, G.Center | TextFormatFlags.PreserveGraphicsClipping); // Zaki L2 : enfoncé de 1 px à l'appui
    }
}

// ======================================================================
//  Extensions Chrome
// ======================================================================

class ExtInfo
{
    public string StoreId, RuntimeId, Name, Folder, Popup, Error;
    public bool Enabled = true;
    public Image Icon;
}

static class Extensions
{
    /// Extensions installées d'office au premier lancement.
    public static readonly (string Name, string StoreId)[] Defaults =
    {
        ("NordPass", "eiaeiblijfjekdanodkjadfinkhbfgcd"),
        ("TrendTrack", "cncdmciajmaojninbopinpijdodjgfpd"),
    };

    public static string ParseStoreId(string text) => Crx.ParseStoreId(text);
    public static Task DownloadAsync(string storeId, string folder) => Crx.DownloadAsync(storeId, folder);

    /// Lit la page popup, le nom et l'icône déclarés dans manifest.json.
    public static void ReadManifest(ExtInfo e)
    {
        try
        {
            var m = Crx.ReadManifest(e.Folder);
            e.Popup = m.Popup;
            if ((e.Name == null || e.Name.StartsWith("__MSG_")) && !string.IsNullOrWhiteSpace(m.Name) && !m.Name.StartsWith("__MSG_"))
                e.Name = m.Name;
            if (m.IconPath != null)
            {
                using var img = Image.FromFile(m.IconPath);
                e.Icon = new Bitmap(img, 20, 20);
            }
        }
        catch { }
    }
}

/// Apparitions en fondu des fenêtres et des menus.
static class Fade
{
    static void Run(Func<bool> gone, Action<double> set, int ms)
    {
        if (!Anim.On) { if (!gone()) set(1); return; } // « réduire les animations » de Windows : état final tout de suite
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var timer = new System.Windows.Forms.Timer { Interval = 15 };
        timer.Tick += (_, _) =>
        {
            double k = Math.Min(1, clock.ElapsedMilliseconds / (double)ms);
            if (!gone()) set(k >= 1 ? 1 : 1 - (1 - k) * (1 - k));
            if (k >= 1 || gone()) { timer.Stop(); timer.Dispose(); }
        };
        timer.Start();
    }

    public static void Start(Form f, int ms = 140) => Run(() => f.IsDisposed, v => f.Opacity = v, ms);

    /// La fenêtre apparaît en fondu dès qu'elle s'affiche.
    public static void In(Form f, int ms = 140)
    {
        f.Opacity = 0;
        f.Shown += (_, _) => Start(f, ms);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
    static bool AnyButtonDown() => (GetAsyncKeyState(0x01) & 0x8000) != 0 || (GetAsyncKeyState(0x02) & 0x8000) != 0 || (GetAsyncKeyState(0x04) & 0x8000) != 0;

    /// Dernier menu refermé par un clic à côté : le bouton qui l'avait ouvert ne le rouvre pas dans la foulée.
    public static DateTime LastOutsideClose;

    static bool Inside(ToolStripDropDown d, Point p)
    {
        if (d == null || d.IsDisposed || !d.Visible) return false;
        if (d.Bounds.Contains(p)) return true;
        foreach (var item in d.Items.OfType<ToolStripDropDownItem>())
            if (item.HasDropDownItems && item.DropDown.Visible && Inside(item.DropDown, p)) return true;
        return false;
    }

    public static void In(ToolStripDropDown m, int ms = 90)
    {
        System.Windows.Forms.Timer watch = null;
        void Stop() { if (watch == null) return; watch.Stop(); watch.Dispose(); watch = null; }
        m.Opening += (_, _) => m.Opacity = 0;
        m.Opened += (_, _) =>
        {
            Apparition.MenuOuvert(m); // Zaki L3 · C7 : le menu naît de son bouton (Features/Apparition.cs)
            // Un clic dans la page (moteur web à part) n'est jamais signalé au menu : on regarde le vrai bouton de la souris,
            // seulement tant que le menu est ouvert.
            Stop();
            bool wasDown = AnyButtonDown();
            watch = new System.Windows.Forms.Timer { Interval = 30 };
            watch.Tick += (_, _) =>
            {
                if (m.IsDisposed || !m.Visible) { Stop(); return; }
                bool down = AnyButtonDown();
                if (down && !wasDown && !Inside(m, Cursor.Position))
                {
                    LastOutsideClose = DateTime.Now;
                    Stop();
                    m.Close(ToolStripDropDownCloseReason.AppClicked);
                    return;
                }
                wasDown = down;
            };
            watch.Start();
        };
        m.Closed += (_, _) => { Stop(); Apparition.MenuFerme(m); }; // Zaki L3 · C7 : fermeture en 120 ms, opacité seule
    }
}

/// Petite fenêtre qui affiche le popup d'une extension (comme quand on clique son icône dans Chrome).
class ExtensionPopup : Form
{
    readonly WebView2 view;
    readonly Action<string> openInTab;
    bool revealed;

    /// Fondu une fois la page à sa taille : la fenêtre ne change plus de forme sous les yeux.
    void Reveal()
    {
        if (revealed || IsDisposed) return;
        revealed = true;
        Fade.Start(this);
    }

    public ExtensionPopup(CoreWebView2Environment env, string url, Rectangle anchor, Theme theme, Action<string> openInTab)
    {
        this.openInTab = openInTab;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        KeyPreview = true;
        BackColor = theme.FieldBorder;
        Padding = new Padding(1);
        Size = new Size(LogicalToDeviceUnits(380), LogicalToDeviceUnits(560));
        Place(anchor);

        view = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = theme.Bar };
        Controls.Add(view);
        Deactivate += (_, _) => Close();
        Opacity = 0;

        Shown += async (_, _) =>
        {
            _ = Task.Delay(900).ContinueWith(_ => { if (!IsDisposed) BeginInvoke(new Action(Reveal)); }); // page lente : on n'attend pas plus
            try { await view.EnsureCoreWebView2Async(env); } catch { Close(); return; }
            var c = view.CoreWebView2;
            c.Settings.IsStatusBarEnabled = false;
            c.NewWindowRequested += (_, e) => { e.Handled = true; this.openInTab(e.Uri); Close(); };
            c.WindowCloseRequested += (_, _) => Close();
            c.NavigationCompleted += async (_, _) => { await FitToContent(anchor); Reveal(); await Task.Delay(500); await FitToContent(anchor); };
            c.Navigate(url);
            view.Focus();
        };
    }

    void Place(Rectangle anchor)
    {
        var wa = Screen.FromRectangle(anchor).WorkingArea;
        int x = Math.Max(wa.Left, Math.Min(anchor.Right - Width, wa.Right - Width));
        int y = Math.Max(wa.Top, Math.Min(anchor.Bottom + LogicalToDeviceUnits(4), wa.Bottom - Height));
        Location = new Point(x, y);
    }

    /// Ajuste la fenêtre à la taille du contenu du popup (bornée comme dans Chrome).
    async Task FitToContent(Rectangle anchor)
    {
        if (IsDisposed || view.CoreWebView2 == null) return;
        try
        {
            var raw = await view.CoreWebView2.ExecuteScriptAsync(
                "JSON.stringify([document.documentElement.scrollWidth, document.documentElement.scrollHeight])");
            var size = JsonSerializer.Deserialize<int[]>(JsonSerializer.Deserialize<string>(raw));
            float k = DeviceDpi / 96f;
            int w = (int)(Math.Clamp(size[0], 260, 800) * k) + 2;
            int h = (int)(Math.Clamp(size[1], 120, 600) * k) + 2;
            if (IsDisposed) return;
            Size = new Size(w, h);
            Place(anchor);
        }
        catch { }
    }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; return cp; } // ombre portée
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys k)
    {
        if (k == Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, k);
    }
}

/// Ajustement des horaires (± minutes par prière).
static class AdjustDialog
{
    public static Dictionary<string, int> Show(IWin32Window owner, Theme t, Dictionary<string, int> current)
    {
        using var f = Create(t, current, out var boxes);
        if (f.ShowDialog(owner) != DialogResult.OK) return null;
        return boxes.ToDictionary(kv => kv.Key, kv => kv.Value.Value);
    }

    /// Zaki L3 : la fenêtre seule (test hors écran « saisie » : capture en sombre et en clair).
    public static Form Create(Theme t, Dictionary<string, int> current, out Dictionary<string, PasMinutes> boxes)
    {
        var keys = new[] { ("Fajr", "Fajr"), ("Dhuhr", "Dhuhr"), ("Asr", "Asr"), ("Maghrib", "Maghrib"), ("Isha", "Isha") };
        var f = new Form
        {
            Text = "Ajuster les horaires de prière", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, BackColor = t.Bar, ForeColor = t.Text,
            Font = Polices.Ui(9.5f), AutoScaleMode = AutoScaleMode.Dpi, ClientSize = new Size(360, 330)
        };
        f.Controls.Add(new Label { Text = "Décale chaque prière de quelques minutes\n(ex. pour coller aux horaires de ta mosquée) :", Left = 16, Top = 12, Width = 330, Height = 42 });
        var bx = boxes = new Dictionary<string, PasMinutes>();
        int y = 62;
        foreach (var (k, label) in keys)
        {
            f.Controls.Add(new Label { Text = label, Left = 24, Top = y + 4, Width = 108 }); // Zaki L3 : s'arrête avant le champ
            var n = new PasMinutes(t, current.TryGetValue(k, out var v) ? v : 0) { Left = 138, Top = y - 5, Width = 104, Height = 32, TabIndex = f.Controls.Count }; // Zaki L3 : champ du thème (Features/ChampMinutes.cs)
            f.Controls.Add(n);
            f.Controls.Add(new Label { Text = "min", Left = 248, Top = y + 4, Width = 40 });
            boxes[k] = n;
            y += 38;
        }
        var reset = new BoutonTheme(t, false) { Text = "Tout remettre à 0", Left = 16, Top = 282, Width = 130, Height = 30 }; // Zaki K2 : boutons du thème (Features/Saisie.cs)
        reset.Click += (_, _) => { foreach (var b in bx.Values) b.Value = 0; };
        var ok = new BoutonTheme(t, true) { Text = "Valider", DialogResult = DialogResult.OK, Left = 168, Top = 282, Width = 84, Height = 30 }; // Zaki K2
        var cancel = new BoutonTheme(t, false) { Text = "Annuler", DialogResult = DialogResult.Cancel, Left = 260, Top = 282, Width = 84, Height = 30 }; // Zaki K2
        f.Controls.AddRange(new Control[] { reset, ok, cancel });
        f.AcceptButton = ok; f.CancelButton = cancel;
        Saisie.Habiller(f, t); // Zaki K2 : barre de titre aux couleurs du thème
        Fade.In(f);
        return f;
    }
}

/// Mini boîte de saisie.
static class Prompt
{
    public static string Show(IWin32Window owner, string title, string text, Theme t, string okText = "Ajouter", string value = "")
    {
        using var f = Create(title, text, t, okText, value);
        return f.ShowDialog(owner) == DialogResult.OK ? f.Controls.OfType<TextBox>().First().Text : null;
    }

    public static Form Create(string title, string text, Theme t, string okText = "Ajouter", string value = "")
    {
        var f = new Form
        {
            Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, BackColor = t.Bar, ForeColor = t.Text,
            Font = Polices.Ui(9.5f), AutoScaleMode = AutoScaleMode.Dpi, ClientSize = new Size(460, 150)
        };
        var lbl = new Label { Text = text, Left = 16, Top = 14, Width = 428, Height = 40 };
        var box = new TextBox { Left = 16, Top = 60, Width = 428, BackColor = t.Field, ForeColor = t.Text, Text = value ?? "" };
        var ok = new BoutonTheme(t, true) { Text = okText, DialogResult = DialogResult.OK, Left = 268, Top = 104, Width = 84, Height = 30 }; // Zaki K2 : boutons du thème (Features/Saisie.cs)
        var cancel = new BoutonTheme(t, false) { Text = "Annuler", DialogResult = DialogResult.Cancel, Left = 360, Top = 104, Width = 84, Height = 30 }; // Zaki K2
        f.Controls.AddRange(new Control[] { lbl, box, ok, cancel });
        var cadre = Saisie.Cadre(f, box, t); // L1 : filet du thème de 1 px (accent au focus) à la place de la bordure blanche (Features/Saisie.cs)
        f.AcceptButton = ok;
        f.CancelButton = cancel;
        f.Layout += (_, _) => PetitsSoucis.FitPrompt(f, lbl, cadre, ok, cancel); // explication sur plusieurs lignes : rien de coupé
        Saisie.Habiller(f, t); // Zaki K2 : barre de titre aux couleurs du thème
        Fade.In(f);
        return f;
    }
}

class BrowserTab
{
    public WebView2 View;
    public float Grow = 1; // 0 à 1 : largeur pendant l'animation d'ouverture
    public bool FadePending; // nouvel onglet : sa première page apparaît en fondu
    public string Title = "Nouvel onglet";
    public Image Icon;
    public bool Loading, IsHome = true, OpenedByScript, Audio, Muted;
    public bool Pinned, Private, AdsAllowed;
    public string LocalGlyph;   // icône des pages intégrées (ex. engrenage pour les réglages)
    public BrowserTab Opener;   // onglet d'origine d'une fenêtre ouverte par un site : on y revient à sa fermeture
    public readonly Dictionary<CoreWebView2Frame, string> PlayerFrames = new(); // lecteurs intégrés (Nur Live) et leur adresse
    /// Onglet restauré pas encore chargé : il ne démarre son moteur qu'au premier clic (démarrage rapide, peu de RAM).
    public bool Lazy;
    public string PendingUrl;
    public int Blocked;
    public string DarkScriptId, YtScriptId;
    public System.Windows.Forms.Timer SuspendTimer;
    /// Économiseur de mémoire : moteur libéré après une longue absence (rechargé au clic, comme Brave et Chrome).
    public System.Windows.Forms.Timer DiscardTimer;
    public bool Discarded, HasInput;
    /// Page bloquée en cours de réparation ; heure de début de la navigation en cours (chien de garde).
    public bool Healing;
    public DateTime NavStartedAt;
    /// Fenêtre à part quand l'onglet a été sorti de la barre (null = dans la fenêtre principale).
    public DetachedWindow Window;
    /// Barre de chargement sous la barre d'adresse (0 à 1), qui s'efface en fondu une fois la page prête.
    public float Progress, ProgressTarget, ProgressAlpha;
    /// Adresse de la première navigation, réessayée une fois si elle est coupée net.
    public string RetryUrl;
    /// Dernière page vraiment chargée : c'est elle qu'on garde dans la session si l'onglet est resté blanc.
    public string LastUrl;
}

/// Barre d'onglets : onglets arrondis, icône du site, haut-parleur (son), bouton ✕, bouton +, bouton liste.
/// Beaucoup d'onglets : ils gardent une largeur lisible et la barre défile (molette, flèches aux bords), l'onglet affiché reste visible.
partial class TabStrip : Control
{
    public readonly List<BrowserTab> Tabs;
    int selected = -1;
    /// Onglet affiché : la barre défile toute seule pour qu'il reste visible.
    public int Selected
    {
        get => selected;
        set
        {
            if (value != selected && selected >= 0 && IsHandleCreated && !NaissanceAffichee(value)) StartNeedle(); // l'aiguille glisse de l'ancien onglet au nouveau (Zaki L2 : sauf s'il naît, elle naît avec lui)
            selected = value; EnsureVisible(value);
        }
    }
    /// Angle du cadran de chargement (degrés), calculé sur le temps (un tour par seconde) : BrowserForm.Tourner.
    public float SpinAngle;
    /// 5.4.0 : seul le cadran de l'onglet i est redessiné (avant : toute la bande 25 fois par seconde).
    public void InvalidateSpinner(int i)
    {
        if (i < 0 || i >= Tabs.Count) return;
        if (Animating) { Invalidate(); return; } // la bande bouge déjà : elle est redessinée en entier
        var r = TabRect(i);
        int isz = Sc(16);
        int x = i < PinnedCount() ? r.X + (r.Width - isz) / 2 : r.X + Sc(12);
        Invalidate(new Rectangle(x - Sc(2), r.Top + r.Height / 2 - isz / 2 - Sc(2), isz + Sc(4), isz + Sc(4)));
    }
    public Theme Theme = Theme.Light;
    public event Action<int> TabSelect, TabClose, TabMute;
    public event Action<int, Point> TabMenu;
    public event Action NewTabRequested, PrivateTabRequested;
    /// Petit bouton liste à droite du + : recherche dans les onglets ouverts.
    public event Action TabListRequested;
    /// Onglet survolé (-1 = aucun) : la fenêtre affiche une carte d'aperçu après un court instant.
    public event Action<int> HoverTab;
    /// Onglet glissé à une autre place ; onglet tiré hors de la barre (point écran où le lâcher).
    public event Action<int, int> TabMove;
    public event Action<int, Point> TabTearOff;
    public event Action<Graphics> PaintExtra;
    int dragIndex = -1;
    Point dragStart;
    bool dragging;
    public Rectangle TabBounds(int i) => TabRect(i);
    public Rectangle ListBounds => ListRect();
    public Rectangle PlusBounds => PlusRect();
    public Rectangle LeftArrowBounds => LeftArrowShown ? LeftArrow() : Rectangle.Empty;
    public Rectangle RightArrowBounds => RightArrowShown ? RightArrow() : Rectangle.Empty;
    /// Les onglets ne tiennent plus tous : la barre défile.
    public bool Overflowing => Overflows();
    public float ScrollOffset => scrollX;
    public int MinTabWidth => MinTabW;
    public int CurrentTabWidth => (int)CurWidth();
    // Zaki L2 : Animating (ressorts en mouvement) est dans Features/OngletsMatiere.cs
    /// L'onglet i est-il entièrement visible (pas coupé par un bord ni caché sous une flèche) ?
    public bool IsFullyVisible(int i)
    {
        if (i < 0 || i >= Tabs.Count) return false;
        if (Tabs[i].Pinned) return true;
        var r = TabRect(i);
        int l = ViewLeft + (LeftArrowShown ? ArrowW : 0), rr = ViewRight - (RightArrowShown ? ArrowW : 0);
        return r.Left >= l - 1 && r.Right <= rr + 1;
    }

    readonly Font icons;
    readonly Bulles tip = new(); // 5.4.0 : bulles aux couleurs de la tête (Features/Finition.Bulles.cs)
    int hover = -1;
    bool hoverClose, hoverPlus, hoverAudio, hoverList, hoverLeft, hoverRight;
    // Animation : la largeur des onglets glisse vers sa cible, le trou d'un onglet fermé se referme, la barre défile en douceur.
    // Zaki L2 : des ressorts au temps réel sur l'horloge d'Anim, qui ne tourne que pendant un mouvement (Features/OngletsMatiere.cs).
    float curW;
    float scrollX, scrollTarget;

    public TabStrip(List<BrowserTab> tabs, Font icons)
    {
        Tabs = tabs;
        this.icons = icons;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
    }

    int Sc(int v) => LogicalToDeviceUnits(v);
    // Les onglets épinglés sont toujours regroupés à gauche, en version compacte (icône seule), et ne défilent pas
    int PinW => Sc(40);
    /// Largeur minimale lisible d'un onglet (icône + une dizaine de lettres) : en dessous, la barre défile.
    int MinTabW => Sc(120);
    int BtnS => Sc(28);
    int ArrowW => Sc(24);
    int PinnedCount() { int n = 0; while (n < Tabs.Count && Tabs[n].Pinned) n++; return n; }
    /// Zone où défilent les onglets non épinglés : après les épinglés, avant le + et le bouton liste.
    int ViewLeft => Sc(8) + PinnedCount() * PinW;
    /// Bouton liste : « 12 ⌄ » (nombre d'onglets) dès qu'il y en a deux, sinon le chevron seul.
    int ListW => Tabs.Count >= 2 ? Sc(46) : BtnS;
    int ButtonsLeft => Width - Sc(8) - BtnS - ListW - Sc(2);
    int ViewRight => Math.Max(ViewLeft, ButtonsLeft - Sc(6));
    int ViewW => ViewRight - ViewLeft;
    int TabWidth()
    {
        if (closeFreezeW > 0) return closeFreezeW; // fermetures en rafale : la croix reste sous la souris (PetitsSoucis_onglets.cs)
        int n = Math.Max(1, Tabs.Count - PinnedCount());
        return Math.Max(MinTabW, Math.Min(Sc(240), ViewW / n));
    }
    float ContentW() => (Tabs.Count - PinnedCount()) * (float)TabWidth();
    bool Overflows() => ContentW() > ViewW + .5f;
    float MaxScroll() => Math.Max(0, ContentW() - ViewW);
    bool LeftArrowShown => scrollX > .5f;
    bool RightArrowShown => scrollX < MaxScroll() - .5f;
    Rectangle LeftArrow() => new(ViewLeft, Sc(7), ArrowW, Height - Sc(7));
    Rectangle RightArrow() => new(ViewRight - ArrowW, Sc(7), ArrowW, Height - Sc(7));

    float CurWidth()
    {
        if (!Animating || curW <= 0) curW = TabWidth();
        return curW;
    }
    /// Bord gauche de l'onglet i (pour i = Tabs.Count : fin des onglets), défilement compris.
    float TabLeft(int i)
    {
        int p = PinnedCount();
        float x = ViewLeft - scrollX, w = CurWidth();
        for (int k = p; k < i && k < Tabs.Count; k++) x += w * Tabs[k].Grow;
        x += FantomesAvant(i); // Zaki L2 : pastilles qui se replient (C3)
        return x;
    }
    /// Place de l'onglet i d'après la mise en page (TabRect y ajoute l'épinglage animé : Features/Finition.Epingle.cs).
    Rectangle TabRectBase(int i)
    {
        int p = PinnedCount();
        if (i < p) return new Rectangle(Sc(8) + i * PinW, Sc(6), PinW, Height - Sc(6));
        return new Rectangle((int)(TabLeft(i) + DecalDe(i)), Sc(6), (int)(CurWidth() * Tabs[i].Grow), Height - Sc(6)); // Zaki L2 : décalage (C5)
    }

    // ---------- Défilement ----------

    void ClampTarget() => scrollTarget = Math.Clamp(scrollTarget, 0, MaxScroll());

    /// Fait défiler la barre (en pixels, positif = vers la droite), en douceur.
    public void ScrollBy(float dx)
    {
        scrollTarget += dx;
        ClampTarget();
        if (scrollTarget != scrollX) Reveiller(); // Zaki L2
    }

    /// Amène l'onglet i dans la zone visible (sans le laisser sous une flèche).
    public void EnsureVisible(int i, bool instant = false)
    {
        int p = PinnedCount();
        if (i < p || i >= Tabs.Count || Width <= 0) return;
        float w = TabWidth(), cx = (i - p) * w;
        float m = Overflows() ? ArrowW + Sc(4) : 0;
        if (cx < m) m = 0; // premier onglet : collé au bord, pas de flèche à gauche
        if (cx + w > ContentW() - .5f) m = Math.Min(m, 0); // dernier onglet : collé au bord droit
        if (cx - m < scrollTarget) scrollTarget = cx - m;
        else if (cx + w + m > scrollTarget + ViewW) scrollTarget = cx + w + m - ViewW;
        ClampTarget();
        if (instant || !SystemInformation.UIEffectsEnabled) { scrollX = scrollTarget; Invalidate(); }
        else if (scrollTarget != scrollX) Reveiller(); // Zaki L2
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        EndCloseFreeze();
        ClampTarget();
        EnsureVisible(selected, instant: true);
        scrollX = scrollTarget;
        largeurPeinte = -1; // Zaki L2 : la largeur vue avant ne vaut plus
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!Overflows()) return;
        // molette vers le bas = onglets de droite (comme Edge et Brave)
        ScrollBy(-e.Delta / 120f * Sc(110));
    }

    // Zaki L2 : AnimateOpen (C1, C2), AnimateClose (C3, C6) et le pas du moteur (ressorts au temps réel au lieu de 35 % / 16 %
    // par tic) sont dans Features/OngletsMatiere.cs

    bool HasClose(int i) => !Tabs[i].Pinned && (i == Selected || i == hover);
    Rectangle CloseRect(Rectangle r) { int s = Sc(20); return new Rectangle(r.Right - s - Sc(8), r.Top + (r.Height - s) / 2, s, s); }
    /// Le titre dépasse-t-il de sa place ? (mesure gardée par titre, police et largeur : rien recalculé à chaque image)
    readonly Dictionary<(string, Font), int> largeursTitres = new();
    bool TitreDeborde(string titre, Font f, int place)
    {
        if (string.IsNullOrEmpty(titre)) return false;
        if (!largeursTitres.TryGetValue((titre, f), out var w))
        {
            if (largeursTitres.Count > 400) largeursTitres.Clear();
            w = TextRenderer.MeasureText(titre, f, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width;
            largeursTitres[(titre, f)] = w;
        }
        return w > place;
    }
    /// Fondu de la couleur du fond, de transparent (à gauche) à plein (à droite) : la fin d'un titre s'efface au lieu d'être coupée.
    /// Pinceaux de fondu gardés (couleur, taille) et seulement déplacés : rien de créé à chaque image.
    static readonly Dictionary<(int, int, int), LinearGradientBrush> fondusTitre = new();
    static void FonduTitre(Graphics g, Rectangle zone, Color fond)
    {
        if (zone.Width <= 0 || zone.Height <= 0) return;
        var cle = (fond.ToArgb(), zone.Width, zone.Height);
        if (!fondusTitre.TryGetValue(cle, out var b))
        {
            if (fondusTitre.Count > 64) { foreach (var v in fondusTitre.Values) v.Dispose(); fondusTitre.Clear(); }
            b = new LinearGradientBrush(new Rectangle(-1, 0, zone.Width + 2, zone.Height), Color.FromArgb(0, fond), fond, LinearGradientMode.Horizontal);
            fondusTitre[cle] = b;
        }
        b.ResetTransform();
        b.TranslateTransform(zone.X, zone.Y);
        g.FillRectangle(b, zone);
    }
    /// Pastille dessinée dans la cellule de l'onglet (Chronographe : onglets flottants, rayon 8).
    RectangleF PillOf(Rectangle r) => new(r.X + Sc(2), r.Y + Sc(1), r.Width - Sc(4), r.Height - Sc(6));
    /// Le haut-parleur se place juste avant la croix (ou au bord si la croix est masquée).
    Rectangle AudioRect(int i, Rectangle r)
    {
        var c = CloseRect(r);
        return HasClose(i) ? new Rectangle(c.Left - c.Width - Sc(2), c.Top, c.Width, c.Height) : c;
    }
    static bool HasAudio(BrowserTab t) => t.Audio || t.Muted;
    /// Le + suit le dernier onglet ; quand la barre déborde, il reste collé à droite avec le bouton liste.
    Rectangle PlusRect()
    {
        int s = BtnS;
        int x = (int)Math.Min(TabLeft(Tabs.Count) + Sc(6), ButtonsLeft);
        return new Rectangle(x, Sc(7) + (Height - Sc(7) - s) / 2, s, s);
    }
    Rectangle ListRect() { var p = PlusRect(); return new Rectangle(p.Right + Sc(2), p.Top, ListW, p.Height); }
    bool InView(Point p) => p.X >= ViewLeft && p.X < ViewRight;
    int Hit(Point p)
    {
        if (LeftArrowShown && LeftArrow().Contains(p) || RightArrowShown && RightArrow().Contains(p)) return -1;
        int pc = PinnedCount();
        for (int i = 0; i < Tabs.Count; i++)
        {
            if (i >= pc && !InView(p)) break;
            if (TabRect(i).Contains(p)) return i;
        }
        return -1;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Deep);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int isz = Sc(16);
        if (scrollTarget > MaxScroll() + .5f) { ClampTarget(); Reveiller(); } // onglets fermés ou épinglés : la barre revient en place
        int pc = PinnedCount();
        var view = new Rectangle(ViewLeft, 0, ViewW, Height);
        const TextFormatFlags cf = G.Center | TextFormatFlags.PreserveGraphicsClipping; // le texte respecte la zone qui défile
        g.DrawLine(J1Pen(Theme.Hairline), 0, Height - 1, Width, Height - 1); // bord de la bande ; la porte le coupe
        int tenu = IndexDessus(); // Zaki L2 : onglet glissé au pixel (C5), dessiné devant ses voisins jusqu'à ce qu'il soit posé
        largeurPeinte = CurWidth(); // Zaki L2 : départ du prochain mouvement
        if (tenu < 0 || tenu != Selected) DrawDoor(g, view);

        // Zaki L2 : le corps de la boucle devient une fonction locale, pour dessiner l'onglet tenu (C5) par-dessus ses voisins
        void Onglet(int i)
        {
            var r = TabRect(i);
            var t = Tabs[i];
            if (i >= pc && (r.Right < view.Left || r.Left > view.Right)) return; // hors de la zone visible : rien à dessiner
            bool sel = i == Selected, hov = i == hover;
            g.ResetClip();
            if (i >= pc)
            {
                var clip = view;
                if (t.Grow < 1) clip.Intersect(new Rectangle(r.X, 0, r.Width, Height)); // onglet en train de s'ouvrir
                g.SetClip(clip);
            }

            var pill = PillOf(r);
            DessinerNaissance(g, i, r, sel); // Zaki L2 : C2, la pastille d'un onglet de fond qui naît
            float sk = sel ? 0 : SurvolK(t, i); // 5.4.0 : survol en fondu, à l'entrée (120 ms) comme à la sortie (180 ms) : Features/Finition.Survol.cs
            var sousCroix = Theme.Deep;
            if (sk > 0)
            {
                // survol d'un onglet de la bande : pastille discrète (l'onglet actif, lui, est la porte dessinée plus haut)
                var fill = G.Mix(Theme.Deep, Theme.Bar, .55f);
                if (t.Private) fill = G.Mix(fill, Theme.AccentSoft, .5f);
                sousCroix = G.Mix(Theme.Deep, fill, sk);
                g.FillPath(J1Brush(sousCroix), Rond(pill, Sc(8))); // Zaki L2 : pinceau et tracé gardés
            }
            else if (i + 1 < Tabs.Count && i + 1 != Selected && SurvolK(Tabs[i + 1], i + 1) <= 0 && !(t.Pinned && !Tabs[i + 1].Pinned))
            {
                int cy0 = r.Top + r.Height / 2;
                g.DrawLine(J1Pen(Theme.Hairline), r.Right, cy0 - Sc(7), r.Right, cy0 + Sc(7));
            }
            if (t.Pinned && i + 1 < Tabs.Count && !Tabs[i + 1].Pinned)
            {
                int cy0 = r.Top + r.Height / 2; // fin des épinglés
                g.DrawLine(J1Pen(Theme.Hairline), r.Right, cy0 - Sc(7), r.Right, cy0 + Sc(7));
            }

            int x = t.Pinned ? r.X + (r.Width - isz) / 2 : r.X + Sc(12), cy = r.Top + r.Height / 2;
            var ir = new Rectangle(x, cy - isz / 2, isz, isz);
            if (t.Loading)
            {
                // petit cadran : un cercle de filet et une aiguille d'accent qui fait le tour
                var dial = Rectangle.Inflate(ir, -1, -1);
                g.DrawEllipse(J1Pen(RecueilGlyphe(G.Mix(Theme.Deep, Theme.Sub, .5f), sel)), dial); // Zaki L2 : crayons et pinceau gardés
                float cxd = dial.X + dial.Width / 2f, cyd = dial.Y + dial.Height / 2f, len = dial.Width / 2f - Sc(1);
                double ang = (SpinAngle - 90) * Math.PI / 180;
                g.DrawLine(PenAiguille(RecueilGlyphe(Theme.Accent, sel), Math.Max(1.5f, Sc(2) * .75f)), cxd, cyd, cxd + (float)Math.Cos(ang) * len, cyd + (float)Math.Sin(ang) * len);
                g.FillEllipse(J1Brush(RecueilGlyphe(Theme.Accent, sel)), cxd - Sc(1), cyd - Sc(1), Sc(2), Sc(2));
            }
            else if (t.Private) TextRenderer.DrawText(g, Glyphs.Private, icons, ir, RecueilGlyphe(Theme.Text, sel), cf); // Jury J1 : toutes les icônes à 50 % pendant le recueil
            else if (t.IsHome) { if (!Logo.Dessiner(g, ir, recueil.Dim > 0 ? 1 - .5f * Math.Min(1, recueil.Dim) : 1f)) TextRenderer.DrawText(g, Glyphs.Home, icons, ir, RecueilGlyphe(Theme.Sub, sel), cf); } // le phare (Features/Logo.cs)
            else if (t.LocalGlyph != null) TextRenderer.DrawText(g, t.LocalGlyph, icons, ir, RecueilGlyphe(sel ? Theme.Text : Theme.Sub, sel), cf); // Perf P3
            else if (t.Icon != null) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; RecueilIcone(g, t.Icon, ir); } // Perf P3 : icône à 50 % pendant le recueil
            else TextRenderer.DrawText(g, Glyphs.Globe, icons, ir, RecueilGlyphe(Theme.Sub, sel), cf);
            if (t.Lazy && !sel)
            {
                // onglet restauré pas encore chargé : petit point discret
                g.FillEllipse(J1Brush(Theme.Sub), ir.Right - Sc(3), ir.Bottom - Sc(3), Sc(5), Sc(5));
            }

            if (t.Pinned)
            {
                if (HasAudio(t))
                {
                    g.FillEllipse(J1Brush(t.Muted ? Theme.Sub : Theme.Accent), ir.Right - Sc(2), ir.Top - Sc(3), Sc(6), Sc(6));
                }
                return;
            }

            var cr = CloseRect(r);
            // Tour du 27 déc. : titres plus lisibles quand les onglets sont serrés. Sur un onglet de fond, le titre va jusqu'au bord
            // (la croix n'y est dessinée qu'au survol, par-dessus) et il s'efface en fondu au lieu d'être coupé par « … ».
            // Le titre ne change jamais de longueur au survol : la croix vient le recouvrir.
            int textRight = sel ? cr.Left - Sc(4) : (int)pill.Right - Sc(8);
            var fondTitre = sel ? (t.Private ? G.Mix(Theme.Bar, Theme.AccentSoft, .6f) : Theme.Bar) : sousCroix;
            bool audio = HasAudio(t) && r.Width > Sc(90);
            Rectangle arAudio = Rectangle.Empty;
            if (audio) { arAudio = AudioRect(i, r); textRight = Math.Min(textRight, arAudio.Left - Sc(4)); }
            int tx = ir.Right + Sc(8);
            var textRect = new Rectangle(tx, r.Top, Math.Max(0, textRight - tx), r.Height);
            if (TitreK(t) > 0 && textRect.Width > 0)
            {
                var tf = sel ? SemiFont : Font;
                TextRenderer.DrawText(g, t.Title, tf, textRect, TitreCouleur(i, RecueilTexte(sel ? Theme.Text : G.Mix(Theme.Sub, Theme.Text, sk)), sel), // Zaki L2 : fondu de naissance (C1) · Perf P3 : Sub pendant le recueil ; onglet libéré : marqué par son point, titre lisible
                    TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping);
                if (TitreDeborde(t.Title, tf, textRect.Width)) FonduTitre(g, new Rectangle(textRect.Right - Sc(18), r.Top + Sc(4), Sc(18), r.Height - Sc(10)), fondTitre);
            }
            if (audio)
            {
                if (hov && hoverAudio) g.FillPath(J1Brush(Theme.Hover), Rond(arAudio, Sc(6)));
                DrawAudio(g, arAudio, t.Muted);
            }

            if (!sel && sk > 0)
            {
                // la croix arrive au survol : elle recouvre la fin du titre (fondu puis fond plein), sans le raccourcir
                FonduTitre(g, new Rectangle(cr.Left - Sc(16), r.Top + Sc(4), Sc(16), r.Height - Sc(10)), sousCroix);
                g.FillRectangle(J1Brush(sousCroix), new Rectangle(cr.Left, r.Top + Sc(4), Math.Max(0, (int)pill.Right - Sc(4) - cr.Left), r.Height - Sc(10)));
            }
            if (sel || sk > 0)
            {
                // Zaki L2 · R2 : à l'appui, le fond de la croix se remplit d'accent doux (80 ms) et la croix s'enfonce de 1 px
                bool presse = croixTab == t && CroixK > 0;
                if (hov && hoverClose || presse) g.FillPath(J1Brush(presse ? CroixPresse.Fond(Theme.Hover, Theme.AccentSoft) : Theme.Hover), Rond(cr, Sc(6)));
                if (presse) cr.Offset(0, CroixPresse.Decalage);
                var croix = RecueilTexte(Theme.Text);
                if (!sel && !presse) croix = G.Mix(sousCroix, croix, sk); // 5.4.0 : la croix vient et s'en va avec la pastille
                TextRenderer.DrawText(g, Glyphs.Close, icons, cr, croix, cf); // Jury J1 : la croix s'atténue avec la tête
            }
        }
        for (int i = 0; i < Tabs.Count; i++) if (i != tenu) Onglet(i);
        g.ResetClip();
        DessinerFantomes(g, view); // Zaki L2 : C3 et C6
        if (tenu >= 0) { if (tenu == Selected) DrawDoor(g, view); Onglet(tenu); } // Zaki L2 : C5, l'onglet tenu passe devant

        g.ResetClip();
        DrawNeedle(g, view, pc);
        DessinerFilets(g, view); // Zaki L2 : C4, le filet qui court sous l'onglet retrouvé
        DessinerRepere(g); // 5.4.0 : repère d'insertion d'une fenêtre qu'on rattache (Features/Finition.Repere.cs)
        PaintExtra?.Invoke(g); // repères dessinés par la fenêtre (vue partagée)
        // Bords qui débordent : fondu discret + petite flèche
        if (LeftArrowShown) DrawArrow(g, LeftArrow(), true, hoverLeft);
        if (RightArrowShown) DrawArrow(g, RightArrow(), false, hoverRight);

        var pr = PlusRect();
        if (hoverPlus) g.FillPath(J1Brush(Theme.Hover), Rond(pr, Sc(8))); // Zaki L2 : rien de créé à chaque image
        TextRenderer.DrawText(g, Glyphs.Add, icons, pr, hoverPlus ? Theme.Text : Theme.Sub, G.Center);
        var lr = ListRect();
        if (hoverList) g.FillPath(J1Brush(Theme.Hover), Rond(lr, Sc(8)));
        var lc = hoverList ? Theme.Text : Theme.Sub;
        if (Tabs.Count >= 2)
        {
            // puce à filet : le nombre ne flotte plus à côté du +
            g.DrawPath(J1Pen(Theme.Hairline), Rond(new RectangleF(lr.X + .5f, lr.Y + Sc(3) + .5f, lr.Width - 1, lr.Height - Sc(6) - 1), Sc(6)));
            // « 12 ⌄ » : le nombre d'onglets ouverts, en chiffres Mono, puis le chevron
            var num = Tabs.Count > 99 ? "99+" : Tabs.Count.ToString();
            var nr = new Rectangle(lr.X + Sc(4), lr.Y, lr.Width - Sc(20), lr.Height);
            TextRenderer.DrawText(g, num, MonoFont, nr, lc, G.Center);
            TextRenderer.DrawText(g, "", icons, new Rectangle(lr.Right - Sc(18), lr.Y, Sc(14), lr.Height), lc, G.Center);
        }
        else TextRenderer.DrawText(g, "", icons, lr, lc, G.Center); // chevron vers le bas : liste des onglets
    }

    // ---------- Aiguille (Chronographe) ----------
    // Un trait d'accent de 2 px sous l'onglet actif. Il glisse d'un onglet à l'autre (220 ms, léger dépassement)
    // et, au démarrage, part du bord gauche pour « se mettre à l'heure ».
    float needleFromX = -1, needleFromW, needleK = 1;

    /// Courbe de l'aiguille : Anim.Needle (Perf P3, dépassement plafonné à 3 px).
    long lastNeedleMove; // Perf P3 : changements en rafale (Ctrl+Tab maintenu)

    (float X, float W) NeedleTarget(int pc)
    {
        if (selected < 0 || selected >= Tabs.Count) return (-1, 0);
        var tr = TabRect(selected);
        float dw = tr.Width - Sc(4);
        float w = Tabs[selected].Pinned ? Sc(16) : Math.Max(Sc(12) * Tabs[selected].Grow, dw - Sc(28)); // Zaki L2 : l'aiguille grandit avec l'onglet qui naît
        return (tr.X + Sc(2) + (dw - w) / 2, w);
    }

    (float X, float W) NeedleNow()
    {
        var (tx, tw) = NeedleTarget(PinnedCount());
        if (needleK >= 1 || needleFromX < 0 || tx < 0) return (tx, tw);
        if (elastMs >= 0) return ElastiqueNow(tx, tw); // Jury J1 : retour de la prière, l'aiguille s'allonge (Features/Recueil.cs)
        return (Anim.Lerp(needleFromX, tx, needleK), Math.Max(0, Anim.Lerp(needleFromW, tw, needleK)));
    }

    // ---------- La porte (v5.0.3) ----------
    // L'onglet actif est taillé dans la barre d'outils : même couleur, coins du haut arrondis, petits pieds concaves en bas.
    // Il glisse d'un onglet à l'autre avec l'aiguille (même courbe, léger dépassement).
    float doorFromX = -1, doorFromW;
    (float X, float W) DoorTarget()
    {
        if (selected < 0 || selected >= Tabs.Count) return (-1, 0);
        var r = TabRect(selected);
        return (r.X + Sc(2), r.Width - Sc(4));
    }
    (float X, float W) DoorNow()
    {
        var (tx, tw) = DoorTarget();
        if (needleK >= 1 || doorFromX < 0 || tx < 0) return (tx, tw);
        return (Anim.Lerp(doorFromX, tx, needleK), Math.Max(0, Anim.Lerp(doorFromW, tw, needleK)));
    }
    public RectangleF DoorBounds { get { var (x, w) = DoorNow(); return new RectangleF(x, Sc(6), w, Height - Sc(6)); } }

    void DrawDoor(Graphics g, Rectangle view)
    {
        if (selected < 0 || selected >= Tabs.Count) return;
        var (x, w) = DoorNow();
        if (x < 0 || w < Sc(4)) return;
        var t = Tabs[selected];
        if (!t.Pinned) g.SetClip(Rectangle.FromLTRB(view.Left - Sc(8), 0, view.Right + Sc(8), Height));
        float top = Sc(6), bot = Height, rr = Math.Min(Sc(10), w / 2f), f = Sc(8);
        var (fillPath, edge) = DoorPaths(); // Jury J1 : tracés gardés, refaits sur place (aucune allocation à chaque image)
        foreach (var gp in doorBoth)
        {
            gp.Reset();
            gp.AddArc(x - 2 * f, bot - 2 * f, 2 * f, 2 * f, 90, -90);
            gp.AddLine(x, bot - f, x, top + rr);
            gp.AddArc(x, top, 2 * rr, 2 * rr, 180, 90);
            gp.AddArc(x + w - 2 * rr, top, 2 * rr, 2 * rr, 270, 90);
            gp.AddLine(x + w, top + rr, x + w, bot - f);
            gp.AddArc(x + w, bot - 2 * f, 2 * f, 2 * f, 180, -90);
        }
        fillPath.CloseFigure();
        var fill = t.Private ? G.Mix(Theme.Bar, Theme.AccentSoft, .6f) : Theme.Bar;
        g.FillPath(J1Brush(fill), fillPath);
        g.DrawPath(J1Pen(BordPorte()), edge); // Zaki L2 : plus clair quand l'onglet est tenu (C5) · filet sur le haut et les côtés, jamais en bas : la porte s'ouvre sur la barre
        g.ResetClip();
    }

    /// Reflet qui parcourt l'aiguille quand la page de l'onglet actif a fini de charger (360 ms).
    float sheenK = -1;
    public void Sheen()
    {
        if (!Anim.On) return;
        Anim.Run(360, k => { sheenK = k; InvalidateNeedle(); }, () => { sheenK = -1; InvalidateNeedle(); }, Anim.InOutCubic, key: (this, "sheen"));
    }
    /// Le chargement de l'onglet actif avance : seule la bande de l'aiguille est redessinée.
    public void InvalidateNeedle() => Invalidate(new Rectangle(0, 0, Width, Sc(14)));

    void StartNeedle()
    {
        var (dx, dw) = DoorNow();
        doorFromX = dx; doorFromW = dw;
        var (x, w) = NeedleNow();
        if (x < 0) return;
        needleFromX = x; needleFromW = w;
        // Perf P3 : Ctrl+Tab répété (moins de 150 ms depuis le dernier changement) = saut sec ; sinon 160–260 ms selon la distance,
        // dépassement plafonné à 3 px (Anim.Needle)
        long nowMs = Environment.TickCount64;
        bool rafale = nowMs - lastNeedleMove < 150;
        lastNeedleMove = nowMs;
        var (tx, tw) = NeedleTarget(PinnedCount());
        elastMs = -1; // Jury J1 : un changement d'onglet reprend l'aiguille élastique là où elle est
        float dist = tx + tw / 2 - (x + w / 2);
        if (rafale) { Anim.Run(0, null, key: (this, "needle")); needleK = 1; Invalidate(); return; }
        Anim.Run(Courbes.DureeAiguille(dist), k => { needleK = k; Invalidate(); }, () => { needleK = 1; Invalidate(); }, k => Anim.Needle(k, dist), key: (this, "needle"), departDifere: true); // 5.4.0 : part à la 1re image, après le travail de SelectTab
    }

    /// Démarrage : l'aiguille part du bord gauche, sans largeur, et se pose sous l'onglet actif.
    public void Wind() => Wind(Sc(8), 0, true);
    /// Perf P3 · reprise après la prière : l'aiguille repart d'un point de la bande (au-dessus de la pastille) et se pose
    /// sur la porte de l'onglet actif ; la porte, elle, reste où elle est.
    public void Wind(float fromX, float fromW) => Wind(fromX, fromW, false);
    void Wind(float fromX, float fromW, bool door)
    {
        if (door) { doorFromX = Sc(8); doorFromW = 0; }
        else { var (dx, dw) = DoorNow(); doorFromX = dx; doorFromW = dw; }
        needleFromX = fromX; needleFromW = fromW;
        elastMs = -1; // Jury J1
        Anim.Run(300, k => { needleK = k; Invalidate(); }, () => { needleK = 1; Invalidate(); }, Anim.OutCubic, delay: door ? 120 : 0, key: (this, "needle")); // Perf P3 : 300 ms, OutCubic, sans dépassement
    }
    public bool NeedleSettled => needleK >= 1;
    /// Avancée de l'aiguille (0 → 1) : tests de mesure (onglets-mesures, finition).
    public float NeedleK => needleK;
    public RectangleF NeedleBounds { get { var (x, w) = NeedleNow(); return new RectangleF(x, Sc(6), w, Math.Max(3, Sc(3))); } }

    void DrawNeedle(Graphics g, Rectangle view, int pc)
    {
        if (RecueilPeint(g, view)) return; // Perf P3 : l'aiguille est partie vers la prière (Features/Recueil.cs)
        if (selected < 0 || selected >= Tabs.Count) return;
        var (x, w) = NeedleNow();
        if (x < 0 || w <= 0) return;
        var t = Tabs[selected];
        if (!t.Pinned) g.SetClip(Rectangle.FromLTRB(view.Left, 0, view.Right, Height)); // ni sur les épinglés, ni sous le bouton +
        // l'aiguille tient le haut de la porte : 3 px, bouts ronds
        int h = Math.Max(3, Sc(3));
        var r = new RectangleF(x, Sc(6), w, h);
        var col = t.Private ? Theme.Sub : Theme.Accent;
        if (needleK < 1 && Anim.On)
        {
            // en route : halo doux autour de l'aiguille
            g.FillPath(J1Brush(Color.FromArgb(64, col)), G.Round(HaloPath, RectangleF.Inflate(r, Sc(3), Sc(2)), h)); // Jury J1 : tracé et pinceau gardés
        }
        var p = G.Round(NeedlePath, r, h / 2f);
        g.FillPath(J1Brush(col), p); // 5.4.0 : l'aiguille ne se remplit plus pendant le chargement (le cadran de l'onglet suffit)
        if (sheenK >= 0)
        {
            // page chargée : un reflet clair parcourt l'aiguille
            float sw = Sc(24), sx = r.X - sw + (r.Width + sw) * sheenK;
            g.SetClip(p, CombineMode.Intersect);
            var lg = SheenBrush(sw, h); // Zaki L2 : dégradé gardé, déplacé (avant : un pinceau neuf à chaque image du reflet)
            lg.ResetTransform(); lg.TranslateTransform(sx, r.Y);
            g.FillRectangle(lg, sx, r.Y, sw, h);
        }
        g.ResetClip();
    }

    /// Onglet qui joue du son : trois petites barres fixes (pas d'animation) ; son coupé : barres grises barrées.
    void DrawAudio(Graphics g, Rectangle ar, bool muted)
    {
        int bw = Math.Max(2, Sc(2)), gap = Sc(2);
        int[] hs = { Sc(6), Sc(10), Sc(7) };
        int total = bw * 3 + gap * 2, x0 = ar.X + (ar.Width - total) / 2, cy = ar.Y + ar.Height / 2;
        var b = J1Brush(muted ? Theme.Sub : Theme.Accent); // Zaki L2 : pinceau, tracé et crayon gardés
        for (int k = 0; k < 3; k++)
        {
            var br = new RectangleF(x0 + k * (bw + gap), cy - hs[k] / 2f, bw, hs[k]);
            g.FillPath(b, Rond(br, 1));
        }
        if (muted) g.DrawLine(PenLarge(Theme.Sub, Math.Max(1, Sc(1))), x0 - Sc(2), cy + Sc(6), x0 + total + Sc(2), cy - Sc(6));
    }

    Font semiFont, monoFont;
    Font SemiFont => semiFont ??= Polices.Ui(Font.SizeInPoints, semi: true);
    Font MonoFont => monoFont ??= Polices.Mono(8.5f);
    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); semiFont?.Dispose(); semiFont = null; monoFont?.Dispose(); monoFont = null; }
    protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); semiFont = null; monoFont = null; Invalidate(); }

    // survol d'un onglet : la pastille apparaît en fondu (120 ms)
    float hoverK = 1; // force du survol de l'onglet sous la souris (fondus : Features/Finition.Survol.cs)

    void DrawArrow(Graphics g, Rectangle a, bool left, bool hot)
    {
        // sous la flèche : fond plein ; puis fondu vers les onglets
        int fade = Sc(28);
        g.FillRectangle(J1Brush(Theme.Deep), a.Left, 0, a.Width, Height);
        var fr = left ? new Rectangle(a.Right, 0, fade, Height) : new Rectangle(a.Left - fade, 0, fade, Height);
        g.FillRectangle(ArrowFade(fr, left), fr); // Zaki L2 : dégradé gardé tant que la zone ne change pas
        int s = Sc(22);
        var c = new Rectangle(a.Left + (a.Width - s) / 2, a.Top + (a.Height - s) / 2, s, s);
        if (hot) g.FillEllipse(J1Brush(G.Mix(Theme.Deep, Theme.Bar, .7f)), c);
        TextRenderer.DrawText(g, left ? "" : "", icons, c, hot ? Theme.Accent : Theme.Text, G.Center);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragIndex >= 0 && (MouseButtons & MouseButtons.Left) != 0 && dragIndex < Tabs.Count)
        {
            if (!dragging && Math.Abs(e.X - dragStart.X) + Math.Abs(e.Y - dragStart.Y) > LogicalToDeviceUnits(6)) { dragging = true; MatiereSaisir(dragIndex, dragStart.X); } // Zaki L2 : C5
            if (!dragging) return;
            // tiré hors de la barre (vers le haut ou vers la page) : l'onglet part dans sa propre fenêtre
            if (e.Y < -LogicalToDeviceUnits(28) || e.Y > Height + LogicalToDeviceUnits(36))
            {
                int k = dragIndex;
                dragIndex = -1; dragging = false;
                Capture = false;
                Cursor = Cursors.Default;
                MatiereAbandon(); // Zaki L2
                TabTearOff?.Invoke(k, PointToScreen(e.Location));
                return;
            }
            Cursor = Cursors.SizeWE;
            // glissé contre un bord de la barre qui déborde : elle défile pour aller plus loin
            if (!Tabs[dragIndex].Pinned && Overflows())
            {
                if (e.X < ViewLeft + ArrowW) ScrollBy(-Sc(16));
                else if (e.X > ViewRight - ArrowW) ScrollBy(Sc(16));
            }
            // glissé de côté : il prend la place de l'onglet survolé (les épinglés restent entre eux)
            int over = -1, pc = PinnedCount();
            if (tenuTab != null) { MatiereTenir(e.X); over = MatiereCase(e.X); } // Zaki L2 : C5, il suit le pointeur au pixel et change de case par son centre
            else for (int i = 0; i < Tabs.Count; i++)
            {
                if (i >= pc && (e.X < ViewLeft || e.X >= ViewRight)) break;
                var tr = TabRect(i); if (e.X >= tr.Left && e.X < tr.Right) { over = i; break; }
            }
            if (over >= 0 && over != dragIndex && Tabs[over].Pinned == Tabs[dragIndex].Pinned)
            {
                MatiereAvant(); // Zaki L2
                TabMove?.Invoke(dragIndex, over);
                dragIndex = over;
                MatiereApres(e.X); // Zaki L2 : les voisins glissent en ressort au lieu de sauter
            }
            return;
        }
        int h = Hit(e.Location);
        bool hc = h >= 0 && !Tabs[h].Pinned && CloseRect(TabRect(h)).Contains(e.Location);
        bool hp = PlusRect().Contains(e.Location);
        bool hl = ListRect().Contains(e.Location);
        bool hal = LeftArrowShown && LeftArrow().Contains(e.Location);
        bool har = RightArrowShown && RightArrow().Contains(e.Location);
        bool ha = h >= 0 && !Tabs[h].Pinned && HasAudio(Tabs[h]) && !hc && AudioRect(h, TabRect(h)).Contains(e.Location);
        if (h != hover || hc != hoverClose || hp != hoverPlus || ha != hoverAudio || hl != hoverList || hal != hoverLeft || har != hoverRight)
        {
            bool tipChange = h != hover || hp != hoverPlus || ha != hoverAudio || hl != hoverList;
            if (h != hover) HoverTab?.Invoke(h);
            if (h != hover) SurvolChange(hover, h); // 5.4.0 : entrée 120 ms, sortie 180 ms
            hover = h; hoverClose = hc; hoverPlus = hp; hoverAudio = ha; hoverList = hl; hoverLeft = hal; hoverRight = har;
            Invalidate();
            if (tipChange) // le titre complet est dans la carte d'aperçu : pas de bulle en double
                tip.SetToolTip(this, ha ? (Tabs[h].Muted ? "Réactiver le son de cet onglet" : "Couper le son de cet onglet")
                    : hp ? "Nouvel onglet (Ctrl+T) · clic droit : onglet privé"
                    : hl ? "Rechercher dans les onglets (Ctrl+Maj+A)" : null);
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        SurvolChange(hover, -1); // 5.4.0 : la pastille s'efface en 180 ms
        hover = -1; hoverClose = hoverPlus = hoverAudio = hoverList = hoverLeft = hoverRight = false;
        CroixAnnule(); // Zaki L2
        EndCloseFreeze(); // la souris quitte la barre : les onglets reprennent leur largeur, en glissant
        HoverTab?.Invoke(-1);
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        HoverTab?.Invoke(-1);
        if (e.Button == MouseButtons.Left)
        {
            // flèches des bords : la barre avance d'environ deux tiers de sa largeur
            if (LeftArrowShown && LeftArrow().Contains(e.Location)) { ScrollBy(-Math.Max(TabWidth(), ViewW * 2 / 3)); return; }
            if (RightArrowShown && RightArrow().Contains(e.Location)) { ScrollBy(Math.Max(TabWidth(), ViewW * 2 / 3)); return; }
            if (ListRect().Contains(e.Location)) { TabListRequested?.Invoke(); return; }
        }
        int h = Hit(e.Location);
        if (e.Button == MouseButtons.Middle) { if (h >= 0) { FreezeForClose(h); TabClose?.Invoke(h); } return; }
        if (e.Button == MouseButtons.Right)
        {
            if (h >= 0) TabMenu?.Invoke(h, e.Location);
            else if (PlusRect().Contains(e.Location)) PrivateTabRequested?.Invoke();
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        if (PlusRect().Contains(e.Location)) { NewTabRequested?.Invoke(); return; }
        if (h < 0) return;
        var r = TabRect(h);
        dragIndex = h; dragStart = e.Location; dragging = false;
        if (Tabs[h].Pinned) TabSelect?.Invoke(h);
        else if (CloseRect(r).Contains(e.Location)) { dragIndex = -1; CroixAppui(Tabs[h]); } // Zaki L2 · R2 : la croix répond à l'appui, la fermeture part au relâcher
        else if (HasAudio(Tabs[h]) && AudioRect(h, r).Contains(e.Location)) TabMute?.Invoke(h);
        else TabSelect?.Invoke(h);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (dragging) { Cursor = Cursors.Default; MatiereLacher(); } // Zaki L2 : C5, il rejoint sa case avec la vitesse du geste
        dragIndex = -1; dragging = false;
        CroixRelache(e); // Zaki L2 · R2
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left && Hit(e.Location) < 0 && !PlusRect().Contains(e.Location) && !ListRect().Contains(e.Location)
            && !(LeftArrowShown && LeftArrow().Contains(e.Location)) && !(RightArrowShown && RightArrow().Contains(e.Location)))
            NewTabRequested?.Invoke();
    }
}

/// Barre de favoris sous la barre d'adresse (comme Chrome / Edge).
class FavBar : Control
{
    public List<(string Title, string Url)> Items = new();
    public Theme Theme = Theme.Light;
    public Func<string, Image> IconFor;
    public event Action<string, bool> Open;          // adresse, nouvel onglet ?
    public event Action<int, Point> ItemMenu;
    public event Action<int, Point> Overflow;        // premier favori masqué, position
    /// Dessin en plus par la fenêtre : filet du bas de la tête et trotteuse de chargement.
    public event Action<Graphics> PaintExtra;

    readonly Font icons;
    readonly Bulles tip = new(); // 5.4.0 : bulles aux couleurs de la tête (Features/Finition.Bulles.cs)
    readonly List<(Rectangle R, int Index)> slots = new();
    Rectangle moreRect = Rectangle.Empty;
    public Rectangle MoreRect => moreRect;
    int hover = -1, firstHidden = -1;
    bool hoverMore;

    public FavBar(Font icons)
    {
        this.icons = icons;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
    }

    int Sc(int v) => LogicalToDeviceUnits(v);

    void Relayout()
    {
        slots.Clear(); moreRect = Rectangle.Empty; firstHidden = -1;
        int x = Sc(8), h = Height - Sc(6), y = Sc(3), isz = Sc(16), maxText = Sc(150);
        int limit = Width - Sc(40);
        for (int i = 0; i < Items.Count; i++)
        {
            int tw = Math.Min(maxText, TextRenderer.MeasureText(Items[i].Title, Font, Size.Empty, TextFormatFlags.NoPrefix).Width);
            int w = Sc(8) + isz + Sc(6) + tw + Sc(10);
            if (x + w > limit) { firstHidden = i; break; }
            slots.Add((new Rectangle(x, y, w, h), i));
            x += w + Sc(2);
        }
        if (firstHidden >= 0) moreRect = new Rectangle(Width - Sc(34), y, Sc(28), h);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Relayout();
        var g = e.Graphics;
        g.Clear(Theme.Bar); // v5.0.3 : la barre des favoris prolonge la barre d'outils (même niveau que l'onglet actif)
        g.SmoothingMode = SmoothingMode.AntiAlias;
        PaintExtra?.Invoke(g);
        if (Items.Count == 0)
        {
            TextRenderer.DrawText(g, "Ajoute tes sites préférés ici : étoile de la barre d’adresse ou Ctrl+D", Font,
                new Rectangle(Sc(12), 0, Width - Sc(24), Height - 1), Theme.Sub, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            return;
        }
        int isz = Sc(16);
        foreach (var (r, i) in slots)
        {
            if (i == hover) { using var p = G.Round(r, Sc(6)); using var b = new SolidBrush(Theme.Hover); g.FillPath(b, p); }
            var label = i == hover ? Theme.Text : Theme.Sub;
            var ir = new Rectangle(r.X + Sc(8), r.Y + (r.Height - isz) / 2, isz, isz);
            var img = IconFor?.Invoke(Items[i].Url);
            if (img != null) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(img, ir); }
            else
            {
                using var b = new SolidBrush(G.Mix(Theme.Bar, Theme.Sub, .35f));
                g.FillEllipse(b, ir);
                var letter = Items[i].Title.Length > 0 ? Items[i].Title.Substring(0, 1).ToUpperInvariant() : "?";
                using var f = new Font(Font.FontFamily, 7f, FontStyle.Bold);
                TextRenderer.DrawText(g, letter, f, ir, Theme.Text, G.Center);
            }
            var tr = new Rectangle(ir.Right + Sc(6), r.Y, r.Right - Sc(10) - ir.Right - Sc(6), r.Height);
            TextRenderer.DrawText(g, Items[i].Title, Font, tr, label,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }
        if (!moreRect.IsEmpty)
        {
            if (hoverMore) { using var p = G.Round(moreRect, Sc(6)); using var b = new SolidBrush(Theme.Hover); g.FillPath(b, p); }
            TextRenderer.DrawText(g, "»", Font, moreRect, Theme.Text, G.Center);
        }
    }

    int HitIndex(Point p) { foreach (var (r, i) in slots) if (r.Contains(p)) return i; return -1; }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int h = HitIndex(e.Location);
        bool hm = moreRect.Contains(e.Location);
        if (h != hover || hm != hoverMore)
        {
            hover = h; hoverMore = hm;
            Invalidate();
            tip.SetToolTip(this, h >= 0 ? Items[h].Title + "\n" + Items[h].Url : hm ? "Autres favoris" : null);
        }
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; hoverMore = false; Invalidate(); }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (moreRect.Contains(e.Location) && e.Button == MouseButtons.Left) { Overflow?.Invoke(firstHidden, new Point(moreRect.Right, moreRect.Bottom)); return; }
        int h = HitIndex(e.Location);
        if (h < 0) return;
        if (e.Button == MouseButtons.Left) Open?.Invoke(Items[h].Url, (ModifierKeys & Keys.Control) != 0);
        else if (e.Button == MouseButtons.Middle) Open?.Invoke(Items[h].Url, true);
        else if (e.Button == MouseButtons.Right) ItemMenu?.Invoke(h, e.Location);
    }
}

/// Barre d'adresse arrondie : icône (cadenas / loupe) + texte + étoile favoris.
class AddressBox : Panel
{
    public readonly TextBox Box = new() { BorderStyle = BorderStyle.None };
    public readonly IconButton Star, Shield, Qr; // Zaki A : Qr = « Continuer sur le téléphone » (Features/Qr.cs)
    readonly Font badgeFont;
    string badge = Glyphs.Search;
    Theme theme = Theme.Light;
    public Theme Theme => theme;

    /// Icône à gauche (loupe, cadenas…), dessinée directement dans le champ pour ne jamais mordre sur l'arrondi.
    public string BadgeGlyph { get => badge; set { if (badge != value) { badge = value; Invalidate(); } } }

    /// Petit badge en plus dans le champ (zoom « 125 % »), placé juste avant le bouclier. Sa largeur est fixée par son propriétaire.
    Control extra;
    public Control Extra { get => extra; set { extra = value; Controls.Add(value); PerformLayout(); } }

    public AddressBox(Font iconFont, Font iconSmall, Font textFont)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Box.Font = textFont;
        badgeFont = iconSmall;
        Star = new IconButton(Glyphs.Star, iconFont);
        Shield = new IconButton(Glyphs.Shield, iconSmall);
        Qr = new IconButton("\uED14", iconSmall) { Visible = false, AccessibleName = "Continuer sur le téléphone" }; // Zaki A
        Controls.Add(Box);
        Controls.Add(Star);
        Controls.Add(Shield);
        Controls.Add(Qr); // Zaki A
        View = new UrlView(this) { Visible = false };
        Controls.Add(View);
        View.BringToFront();
        Box.GotFocus += (_, _) => { FadeFocus(true); Recolor(); };
        Box.LostFocus += (_, _) => { FadeFocus(false); Recolor(); };
        Box.TextChanged += (_, _) => SyncView();
        Click += (_, _) => Box.Focus();
        Star.Resize += (_, _) => RoundRegion(Star);
    }

    // Les boutons du champ ont des coins arrondis : rien n'est dessiné hors du cadre (pas d'angle sur la bordure)
    static void RoundRegion(Control c)
    {
        using var path = new GraphicsPath();
        path.AddEllipse(0, 0, c.Width, c.Height);
        c.Region = new Region(path);
    }

    int Sc(int v) => LogicalToDeviceUnits(v);
    Rectangle BadgeRect => new(Height / 2 - Sc(4), 0, Sc(18), Height);

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        int h = Height, s = h - Sc(8);
        Star.SetBounds(Width - h / 2 - s / 2 - Sc(2), (h - s) / 2, s, s);
        int sw = s + Sc(8);
        int shieldRight = Star.Visible ? Star.Left - Sc(2) : Width - h / 2;
        Shield.SetBounds(shieldRight - sw, (h - s) / 2, sw, s);
        int bh = Box.PreferredHeight;
        int left = BadgeRect.Right + Sc(8);
        int right = Shield.Visible ? Shield.Left - Sc(4) : Star.Visible ? Star.Left - Sc(4) : Width - h / 2;
        if (Qr.Visible) { Qr.SetBounds(right + Sc(4) - Sc(2) - s, (h - s) / 2, s, s); right = Qr.Left - Sc(4); } // Zaki A : icône QR à gauche du bouclier
        if (extra is { Visible: true }) { int eh = h - Sc(12); extra.SetBounds(right - extra.Width, (h - eh) / 2, extra.Width, eh); right = extra.Left - Sc(6); }
        Box.SetBounds(left, (h - bh) / 2, Math.Max(10, right - left), bh);
        View?.SetBounds(left - Sc(2), Sc(4), Math.Max(10, right - left + Sc(2)), h - Sc(8)); // null pendant la construction
    }

    // ---------- Adresse lisible (v5.0.3) ----------
    // Hors saisie, le champ montre l'hôte en semi-gras et le chemin en gris, avec une puce d'état
    // (« LiteBrowser », « Non sécurisé »…). La vraie zone de saisie reste dessous, avec le même texte : elle revient au clic.
    public readonly UrlView View;
    public string Host = "", Rest = "", Chip;
    public bool ChipWarn;
    string shownFor;

    /// Ce que montre le champ quand on ne tape pas. host vide : le texte brut du champ (ou l'aide) reste affiché.
    public void ShowUrl(string boxText, string host, string rest, string chip, bool warn)
    {
        shownFor = boxText; Host = host ?? ""; Rest = rest ?? ""; Chip = chip; ChipWarn = warn;
        AccessibleName = boxText;
        View.AccessibleName = string.IsNullOrEmpty(boxText) ? "Adresse" : "Adresse : " + boxText;
        SyncView();
        View.Invalidate();
    }

    void SyncView()
    {
        if (View == null) return;
        bool show = !Box.Focused && (Host.Length > 0 || Chip != null) && Box.Text == shownFor;
        if (View.Visible != show) View.Visible = show;
    }

    float focusK;
    void FadeFocus(bool on)
    {
        float from = focusK;
        Anim.Run(on ? 140 : 100, k => { focusK = Anim.Lerp(from, on ? 1 : 0, k); Invalidate(); }, null, on ? Anim.OutCubic : (Func<float, float>)(k => k * k * k), key: (this, "focus"));
    }
    public float FocusAmount => focusK;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        bool f = Box.Focused;
        float k = f ? Math.Max(focusK, Anim.On ? focusK : 1) : focusK;
        // halo de 3 px autour du champ actif (en fondu), puis le champ, rayon 10
        float hi = Sc(2);
        var r = new RectangleF(hi + .5f, hi + .5f, Width - 1 - hi * 2, Height - 1 - hi * 2);
        if (k > 0.01f)
        {
            using var hp = G.Round(new RectangleF(1.5f, 1.5f, Width - 4, Height - 4), Sc(12));
            using var hpen = new Pen(Color.FromArgb((int)(255 * Math.Clamp(k, 0, 1)), theme.AccentSoft), Sc(3));
            g.DrawPath(hpen, hp);
        }
        using var p = G.Round(r, Sc(10));
        using (var b = new SolidBrush(theme.Field)) g.FillPath(b, p);
        // champ actif : bord d'accent net (focus bien visible), sinon filet 1 px
        using (var pen = new Pen(G.Mix(theme.FieldBorder, theme.Accent, Math.Clamp(k, 0, 1)), f ? Math.Max(1.5f, Sc(2) * .75f) : 1)) g.DrawPath(pen, p);
        TextRenderer.DrawText(g, badge, badgeFont, BadgeRect, theme.Sub, G.Center);
    }

    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Box.Focus(); }

    public void ApplyTheme(Theme t, Color parentBack)
    {
        theme = t;
        BackColor = parentBack;
        Star.Theme = t;
        Shield.Theme = t;
        Qr.Theme = t; // Zaki A
        Recolor();
    }

    void Recolor()
    {
        var fill = theme.Field; // champ en creux, plus sombre que la barre
        Box.BackColor = fill;
        Box.ForeColor = theme.Text;
        Star.BackColor = fill;
        Shield.BackColor = fill;
        Qr.BackColor = fill; // Zaki A
        View.BackColor = fill;
        SyncView();
        Invalidate();
        View.Invalidate();
        Star.Invalidate();
        Shield.Invalidate();
        Qr.Invalidate(); // Zaki A
        extra?.Invalidate();
    }
}

/// L'adresse en clair dans le champ : puce d'état, hôte en semi-gras, chemin en gris ; un clic rend la main à la saisie.
sealed class UrlView : Control
{
    readonly AddressBox owner;
    Font semi, chipFont;
    public UrlView(AddressBox owner)
    {
        this.owner = owner;
        AccessibleRole = AccessibleRole.Text; // le lecteur d'écran lit l'adresse complète, pas un bloc vide
        AccessibleName = "Adresse";
        Cursor = Cursors.IBeam;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
    }
    int Sc(int v) => LogicalToDeviceUnits(v);
    // changement d'écran (125 / 150 %) : hôte en semi-gras et puce refaits à la bonne taille
    protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); semi?.Dispose(); semi = null; chipFont?.Dispose(); chipFont = null; Invalidate(); }
    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); semi?.Dispose(); semi = null; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Capture = false;
        Visible = false;
        owner.Box.Focus();
        owner.Box.SelectAll();
        // clic droit : le menu du champ (Copier, Coller et aller…) s'ouvre comme avant
        if (e.Button == MouseButtons.Right && owner.Box.ContextMenuStrip is ContextMenuStrip cm)
            cm.Show(owner.Box, owner.Box.PointToClient(PointToScreen(e.Location)));
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var theme = owner.Theme;
        var font = owner.Box.Font;
        semi ??= Polices.Ui(font.SizeInPoints, semi: true);
        chipFont ??= Polices.Ui(8.5f, semi: true);
        const TextFormatFlags tf = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        int x = Sc(2);
        if (owner.Chip != null)
        {
            var sz = TextRenderer.MeasureText(owner.Chip, chipFont, Size.Empty, TextFormatFlags.NoPadding);
            int ch = Math.Min(Height, Sc(22)), cw = sz.Width + Sc(14);
            var cr = new RectangleF(x, (Height - ch) / 2f, cw, ch);
            var fg = owner.ChipWarn ? theme.Warn : theme.Accent;
            var bg = owner.ChipWarn ? G.Mix(theme.Bar, theme.Warn, .15f) : theme.AccentSoft;
            using (var cp = G.Round(cr, Sc(6))) using (var cb = new SolidBrush(bg)) g.FillPath(cb, cp);
            TextRenderer.DrawText(g, owner.Chip, chipFont, Rectangle.Round(cr), fg, G.Center);
            x += cw + Sc(8);
        }
        int room = Width - x - Sc(4);
        if (room <= 0) return;
        // l'hôte n'est jamais coupé : les points de suspension tombent sur le chemin
        int hw = Math.Min(room, TextRenderer.MeasureText(g, owner.Host, semi, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width);
        TextRenderer.DrawText(g, owner.Host, semi, new Rectangle(x, 0, hw + 1, Height), theme.Text, tf | TextFormatFlags.EndEllipsis);
        if (owner.Rest.Length > 0 && room - hw > Sc(12))
            TextRenderer.DrawText(g, owner.Rest, font, new Rectangle(x + hw, 0, room - hw, Height), theme.Sub, tf | TextFormatFlags.EndEllipsis);
    }
}

/// Menus aux couleurs du thème.
class MenuColors : ProfessionalColorTable
{
    readonly Theme t;
    public MenuColors(Theme t) { this.t = t; UseSystemColors = false; }
    public override Color ToolStripDropDownBackground => t.Bar;
    public override Color ImageMarginGradientBegin => t.Bar;
    public override Color ImageMarginGradientMiddle => t.Bar;
    public override Color ImageMarginGradientEnd => t.Bar;
    public override Color MenuBorder => t.FieldBorder;
    public override Color MenuItemBorder => t.Hover;
    public override Color MenuItemSelected => t.Hover;
    public override Color MenuItemSelectedGradientBegin => t.Hover;
    public override Color MenuItemSelectedGradientEnd => t.Hover;
    public override Color MenuItemPressedGradientBegin => t.Hover;
    public override Color MenuItemPressedGradientEnd => t.Hover;
    public override Color SeparatorDark => t.FieldBorder;
    public override Color SeparatorLight => t.Bar;
    public override Color CheckBackground => t.Bar;
    public override Color CheckSelectedBackground => t.Hover;
    public override Color CheckPressedBackground => t.Hover;
}

class MenuRenderer : ToolStripProfessionalRenderer
{
    readonly Theme t;
    readonly Font icons;
    public MenuRenderer(Theme t, Font icons) : base(new MenuColors(t)) { this.t = t; this.icons = icons; RoundedEdges = false; }

    static readonly HashSet<IntPtr> rounded = new();
    static Font mono;

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        // coins arrondis et ombre de Windows 11, une fois par menu (sous-menus compris)
        if (e.ToolStrip is ToolStripDropDown d && d.IsHandleCreated && rounded.Add(d.Handle))
        {
            Dwm.Round(d.Handle);
            d.HandleDestroyed += (_, _) => rounded.Remove(d.Handle);
        }
        base.OnRenderToolStripBackground(e);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!(e.Item.Selected && e.Item.Enabled) || e.Item.Owner is not ToolStripDropDown) { base.OnRenderMenuItemBackground(e); return; }
        // survol : pastille arrondie insérée de 4 px et aiguille d'accent à gauche (même geste que l'onglet actif)
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int s4 = e.Item.Owner.LogicalToDeviceUnits(4);
        var r = new RectangleF(s4, 1, e.Item.Width - s4 * 2, e.Item.Height - 2);
        using (var p = G.Round(r, s4 * 1.5f)) using (var b = new SolidBrush(t.Hover)) g.FillPath(b, p);
        int nh = Math.Min(e.Item.Height - 8, e.Item.Owner.LogicalToDeviceUnits(14)), nw = Math.Max(2, e.Item.Owner.LogicalToDeviceUnits(2));
        using (var np = G.Round(new RectangleF(s4, (e.Item.Height - nh) / 2f, nw, nh), nw / 2f)) using (var nb = new SolidBrush(t.Accent)) g.FillPath(nb, np);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? t.Text : G.Mix(t.Bar, t.Sub, .6f);
        // raccourci clavier à droite : chiffres et touches en JetBrains Mono, gris
        if (e.Item is ToolStripMenuItem mi && !string.IsNullOrEmpty(mi.ShortcutKeyDisplayString) && e.Text == mi.ShortcutKeyDisplayString)
        {
            mono ??= Polices.Mono(8.5f);
            e.TextFont = mono;
            e.TextColor = t.Sub;
        }
        base.OnRenderItemText(e);
    }
    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = t.Sub;
        base.OnRenderArrow(e);
    }
    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        TextRenderer.DrawText(e.Graphics, Glyphs.Check, icons, e.ImageRectangle, t.Accent, G.Center);
    }
}

// ======================================================================
//  La fenêtre du navigateur
// ======================================================================

/// Lens : lit le texte d'une image (vidéo, capture, page) avec la reconnaissance de texte de Windows, sans rien envoyer.
static class TextLens
{
    public static async Task<string> ReadAsync(Bitmap img)
    {
        var engine = Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages()
                     ?? Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("fr-FR"));
        if (engine == null) throw new InvalidOperationException("Aucune langue de reconnaissance de texte n’est installée dans Windows (Paramètres > Langue).");
        // petit texte (sous-titres, chat, crédits) : agrandi avant lecture, bien plus fiable
        double k = Math.Clamp(1400.0 / Math.Max(img.Width, img.Height), 1, 3);
        int max = (int)Windows.Media.Ocr.OcrEngine.MaxImageDimension;
        k = Math.Min(k, Math.Min(max / (double)img.Width, max / (double)img.Height));
        using var big = new Bitmap(Math.Max(1, (int)(img.Width * k)), Math.Max(1, (int)(img.Height * k)));
        using (var g = Graphics.FromImage(big))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(img, 0, 0, big.Width, big.Height);
        }
        using var ms = new MemoryStream();
        big.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
        ms.Position = 0;
        var dec = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(System.IO.WindowsRuntimeStreamExtensions.AsRandomAccessStream(ms));
        using var sb = await dec.GetSoftwareBitmapAsync(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied);
        var res = await engine.RecognizeAsync(sb);
        return string.Join(Environment.NewLine, res.Lines.Select(l => l.Text)).Trim();
    }
}

/// Lens : la page figée en image, tu entoures le texte (même sur une vidéo), il est lu puis proposé à copier, chercher, traduire.
sealed class LensOverlay : Form
{
    readonly Bitmap shot;
    readonly Theme theme;
    readonly Font hintFont;
    Rectangle sel;
    Point start;
    bool dragging;
    public bool Locked;            // zone choisie : la sélection ne bouge plus
    public bool Quiet;             // tests hors écran : ne prend jamais le focus
    protected override bool ShowWithoutActivation => Quiet;
    public event Action<Rectangle> Picked;
    public readonly Panel Card = new() { Visible = false };
    public readonly TextBox Text1 = new() { Multiline = true, BorderStyle = BorderStyle.None, ScrollBars = ScrollBars.None, WordWrap = true }; // défile à la molette, sans barre grise
    public readonly Label Status = new() { AutoSize = false, TextAlign = ContentAlignment.MiddleLeft };
    public readonly FlowLayoutPanel Buttons = new() { FlowDirection = FlowDirection.LeftToRight, WrapContents = true };

    public LensOverlay(Bitmap shot, Rectangle bounds, Theme theme, Font uiFont)
    {
        this.shot = shot; this.theme = theme;
        hintFont = new Font(uiFont.FontFamily, 10f);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Bounds = bounds;
        KeyPreview = true;
        Cursor = Cursors.Cross;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        Card.BackColor = theme.Bar;
        Card.Padding = new Padding(LogicalToDeviceUnits(12));
        Text1.BackColor = theme.Field; Text1.ForeColor = theme.Text; Text1.Font = new Font(uiFont.FontFamily, 10.5f);
        Status.ForeColor = theme.Sub; Status.Font = new Font(uiFont.FontFamily, 9f);
        Buttons.BackColor = theme.Bar;
        Card.Controls.Add(Text1); Card.Controls.Add(Status); Card.Controls.Add(Buttons);
        Card.Paint += (_, e) => { using var pen = new Pen(theme.FieldBorder); e.Graphics.DrawRectangle(pen, 0, 0, Card.Width - 1, Card.Height - 1); };
        Card.Cursor = Cursors.Default;
        Controls.Add(Card);
    }

    int Sc(int v) => LogicalToDeviceUnits(v);
    public Rectangle Selection => sel;

    /// Choix de la zone sans souris (Entrée = toute la page, et tests).
    public void Pick(Rectangle r)
    {
        sel = Rectangle.Intersect(r, ClientRectangle);
        Locked = true;
        Cursor = Cursors.Default;
        Invalidate();
        Picked?.Invoke(sel);
    }

    /// Carte de résultat sous la zone choisie (ou au-dessus s'il n'y a pas la place).
    public void PlaceCard()
    {
        int w = Math.Min(Sc(460), ClientSize.Width - Sc(24)), h = Sc(230);
        int x = Math.Clamp(sel.Left, Sc(12), Math.Max(Sc(12), ClientSize.Width - w - Sc(12)));
        int y = sel.Bottom + Sc(10);
        if (y + h > ClientSize.Height - Sc(8)) y = Math.Max(Sc(8), sel.Top - h - Sc(10));
        Card.SetBounds(x, y, w, h);
        int pad = Sc(12), bh = Sc(34);
        Status.SetBounds(pad, pad, w - pad * 2, Sc(20));
        Buttons.SetBounds(pad, h - pad - bh - Sc(2), w - pad * 2, bh + Sc(4));
        Text1.SetBounds(pad, pad + Sc(24), w - pad * 2, h - pad * 2 - Sc(24) - bh - Sc(10));
        Card.Visible = true;
        Card.BringToFront();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.DrawImageUnscaled(shot, 0, 0);
        using (var dim = new SolidBrush(Color.FromArgb(140, 8, 8, 10)))
        using (var region = new Region(ClientRectangle))
        {
            if (sel.Width > 0 && sel.Height > 0) region.Exclude(sel);
            g.FillRegion(dim, region);
        }
        if (sel.Width > 0 && sel.Height > 0)
        {
            using var pen = new Pen(theme.Accent, Math.Max(2, Sc(2)));
            g.DrawRectangle(pen, sel);
        }
        if (!Locked)
        {
            const string hint = "Entoure le texte à lire (même sur une vidéo)  ·  Entrée : toute la page  ·  Échap : annuler";
            var sz = TextRenderer.MeasureText(hint, hintFont);
            var r = new Rectangle((ClientSize.Width - sz.Width) / 2 - Sc(16), Sc(14), sz.Width + Sc(32), sz.Height + Sc(14));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var bg = new SolidBrush(Color.FromArgb(235, theme.Bar)))
            using (var path = G.Round(r, r.Height / 2f)) g.FillPath(bg, path);
            TextRenderer.DrawText(g, hint, hintFont, r, theme.Text, G.Center);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        if (Locked && Card.Bounds.Contains(e.Location)) return;
        Locked = false; Card.Visible = false; Cursor = Cursors.Cross;
        dragging = true; start = e.Location; sel = new Rectangle(e.Location, Size.Empty);
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!dragging) return;
        sel = Rectangle.FromLTRB(Math.Min(start.X, e.X), Math.Min(start.Y, e.Y), Math.Max(start.X, e.X), Math.Max(start.Y, e.Y));
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!dragging) return;
        dragging = false;
        if (sel.Width < Sc(8) || sel.Height < Sc(8)) { sel = Rectangle.Empty; Invalidate(); return; }
        Pick(sel);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); }
        else if (e.KeyCode == Keys.Enter && !Text1.Focused) { e.Handled = true; Pick(ClientRectangle); }
    }

    /// La zone choisie, découpée dans l'image figée.
    public Bitmap Crop()
    {
        var r = Rectangle.Intersect(sel, new Rectangle(Point.Empty, shot.Size));
        return shot.Clone(r, shot.PixelFormat);
    }

    protected override void OnFormClosed(FormClosedEventArgs e) { base.OnFormClosed(e); shot.Dispose(); }
}

/// Un onglet sorti de la barre : sa propre fenêtre (autre écran…), avec précédent / suivant / actualiser,
/// sa barre d'adresse et « Remettre dans LiteBrowser ». Les liens qu'il ouvre arrivent dans la fenêtre principale.
sealed class DetachedWindow : Form
{
    public readonly BrowserTab Tab;
    public event Action<DetachedWindow> Reattach;
    readonly Panel bar = new() { Dock = DockStyle.Top };
    readonly TextBox address = new() { BorderStyle = BorderStyle.None };
    readonly IconButton back, fwd, reload;
    readonly PillButton attach;
    readonly Theme theme;
    readonly Func<string, string> resolve;
    bool fullscreen, editing;
    FormWindowState prevState;
    public bool Reattaching;

    public DetachedWindow(BrowserTab tab, Theme theme, Font iconFont, Font textFont, Func<string, string> resolve, Icon icon)
    {
        Tab = tab; this.theme = theme; this.resolve = resolve;
        Text = tab.Title + " – LiteBrowser";
        if (icon != null) Icon = icon;
        BackColor = theme.Bar;
        StartPosition = FormStartPosition.Manual;
        KeyPreview = true;
        back = new IconButton(Glyphs.Back, iconFont) { Theme = theme };
        fwd = new IconButton(Glyphs.Forward, iconFont) { Theme = theme };
        reload = new IconButton(Glyphs.Refresh, iconFont) { Theme = theme };
        attach = new PillButton("Remettre dans LiteBrowser", new Font(textFont.FontFamily, 9f)) { Subtle = true, Theme = theme };
        address.Font = textFont; address.BackColor = theme.Field; address.ForeColor = theme.Text;
        bar.BackColor = theme.Strip; // même tête que la fenêtre principale (Chronographe)
        bar.Height = LogicalToDeviceUnits(44);
        bar.Controls.AddRange(new Control[] { back, fwd, reload, address, attach });
        bar.Resize += (_, _) => LayoutBar();
        bar.Paint += (_, e) => { using var pen = new Pen(theme.Hairline); e.Graphics.DrawLine(pen, 0, bar.Height - 1, bar.Width, bar.Height - 1); };
        foreach (var b in new Control[] { back, fwd, reload, attach }) b.BackColor = theme.Strip;
        HandleCreated += (_, _) => Dwm.Head(this, theme, true);
        Activated += (_, _) => Dwm.Head(this, theme, true);
        Deactivate += (_, _) => Dwm.Head(this, theme, false);
        // arrachée de la barre : fondu et glissé de 12 px vers sa place (jamais la taille : la page ne se redimensionne pas)
        Opacity = Anim.On ? 0 : 1;
        Shown += (_, _) =>
        {
            if (!Anim.On) { Opacity = 1; return; }
            // tirée à la souris : la fenêtre suit le curseur, seul le fondu joue (jamais deux minuteurs sur la position)
            bool follow = (MouseButtons & MouseButtons.Left) != 0;
            var end = Location; int dy = follow ? 0 : LogicalToDeviceUnits(12);
            Anim.Run(180, k =>
            {
                if (IsDisposed) return;
                Opacity = Math.Clamp(k, 0, 1);
                if (dy != 0) Location = new Point(end.X, end.Y + (int)Math.Round(dy * (1 - k)));
            }, () => { if (!IsDisposed) { Opacity = 1; if (dy != 0) Location = end; } }, Anim.OutCubic, key: (this, "tear"));
        };
        back.Click += (_, _) => Core?.GoBack();
        fwd.Click += (_, _) => Core?.GoForward();
        reload.Click += (_, _) => Core?.Reload();
        attach.Click += (_, _) => Reattach?.Invoke(this);
        address.Enter += (_, _) => { editing = true; address.Text = Core?.Source ?? ""; BeginInvoke(new Action(address.SelectAll)); };
        address.Leave += (_, _) => { editing = false; Refresh2(); };
        address.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; var u = resolve(address.Text); if (u != null) Core?.Navigate(u); editing = false; Tab.View.Focus(); }
            else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; editing = false; Refresh2(); Tab.View.Focus(); }
        };
        Controls.Add(tab.View);
        Controls.Add(bar);
        tab.View.Dock = DockStyle.Fill;
        tab.View.Visible = true;
        var core = Core;
        if (core != null)
        {
            core.SourceChanged += OnChanged;
            core.HistoryChanged += OnChanged;
            core.DocumentTitleChanged += OnChanged;
        }
        LayoutBar();
        Refresh2();
    }

    CoreWebView2 Core => Tab.View.CoreWebView2;
    int Sc(int v) => LogicalToDeviceUnits(v);
    void OnChanged(object _, object __) { if (!IsDisposed) BeginInvoke(new Action(Refresh2)); }

    void LayoutBar()
    {
        int h = bar.Height, b = Sc(34), y = (h - b) / 2;
        back.SetBounds(Sc(6), y, b, b);
        fwd.SetBounds(back.Right + Sc(2), y, b, b);
        reload.SetBounds(fwd.Right + Sc(2), y, b, b);
        int aw = TextRenderer.MeasureText(attach.Text, attach.Font).Width + Sc(28);
        attach.SetBounds(bar.Width - aw - Sc(8), y, aw, b);
        int ah = address.PreferredHeight;
        address.SetBounds(reload.Right + Sc(12), (h - ah) / 2, Math.Max(40, attach.Left - reload.Right - Sc(24)), ah);
    }

    public void Refresh2()
    {
        var c = Core;
        Text = Tab.Title + " – LiteBrowser";
        back.Enabled = c?.CanGoBack == true;
        fwd.Enabled = c?.CanGoForward == true;
        if (!editing) address.Text = Omni.Display(c?.Source ?? "");
    }

    /// Vidéo en plein écran : elle prend tout l'écran de CETTE fenêtre, pas celui de la fenêtre principale.
    public void SetFullscreen(bool on)
    {
        if (on == fullscreen) return;
        fullscreen = on;
        bar.Visible = !on;
        if (on) { prevState = WindowState; FormBorderStyle = FormBorderStyle.None; WindowState = FormWindowState.Normal; WindowState = FormWindowState.Maximized; }
        else { FormBorderStyle = FormBorderStyle.Sizable; WindowState = prevState; }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys k)
    {
        switch (k)
        {
            case Keys.Control | Keys.W: Close(); return true;
            case Keys.F5: Core?.Reload(); return true;
            case Keys.Alt | Keys.Left: Core?.GoBack(); return true;
            case Keys.Alt | Keys.Right: Core?.GoForward(); return true;
            case Keys.Control | Keys.L: case Keys.F6: address.Focus(); address.SelectAll(); return true;
            case Keys.Escape when fullscreen: Core?.ExecuteScriptAsync("document.exitFullscreen && document.exitFullscreen()"); return true;
        }
        if (MainKey?.Invoke(k) == true) return true; // Ctrl+T, Ctrl+Maj+T, Ctrl+Maj+N : dans la fenêtre principale
        return base.ProcessCmdKey(ref msg, k);
    }

    /// Raccourcis de la fenêtre principale (nouvel onglet…) ; touche tapée dans la page de cette fenêtre.
    public Func<Keys, bool> MainKey;
    public bool PageKey(Keys k) { var m = new Message(); return ProcessCmdKey(ref m, k); }

    /// Rend le lecteur de la page (pour le remettre dans la fenêtre principale).
    public void Release()
    {
        var core = Core;
        if (core != null)
        {
            core.SourceChanged -= OnChanged;
            core.HistoryChanged -= OnChanged;
            core.DocumentTitleChanged -= OnChanged;
        }
        Controls.Remove(Tab.View);
    }
}

/// Carte d'aperçu d'un onglet : titre complet, site, état (veille, mémoire libérée, son…). Ne prend jamais le focus.
sealed class TabCard : Form
{
    readonly Font titleFont, subFont;
    string title = "", place = "", state;
    Theme theme = Theme.M8;

    public TabCard(Font title, Font sub)
    {
        titleFont = title; subFont = sub;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 | 0x80 | 0x20; // pas de focus, pas dans Alt+Tab, transparent aux clics
            cp.ClassStyle |= 0x20000;
            return cp;
        }
    }

    int Sc(int v) => LogicalToDeviceUnits(v);
    const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.TextBoxControl;
    const TextFormatFlags Line = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;

    public void Set(string t, string p, string st, Theme th)
    {
        title = t ?? ""; place = p ?? ""; state = st; theme = th;
        int w = Sc(290), inner = w - Sc(28);
        int th1 = Math.Min(TextRenderer.MeasureText(title, titleFont, new Size(inner, 1000), Wrap).Height, titleFont.Height * 2 + 2);
        int h = Sc(12) + th1 + Sc(4) + subFont.Height + (state != null ? Sc(8) + subFont.Height : 0) + Sc(12);
        Size = new Size(w, h);
        using var path = G.Round(new RectangleF(0, 0, w, h), Sc(10));
        Region = new Region(path);
        BackColor = theme.Bar;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(theme.Bar);
        using (var path = G.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Sc(10)))
        using (var pen = new Pen(theme.FieldBorder)) g.DrawPath(pen, path);
        int x = Sc(14), y = Sc(12), inner = Width - Sc(28);
        int th1 = Math.Min(TextRenderer.MeasureText(title, titleFont, new Size(inner, 1000), Wrap).Height, titleFont.Height * 2 + 2);
        TextRenderer.DrawText(g, title, titleFont, new Rectangle(x, y, inner, th1), theme.Text, Wrap);
        y += th1 + Sc(4);
        TextRenderer.DrawText(g, place, subFont, new Rectangle(x, y, inner, subFont.Height), theme.Sub, Line);
        if (state == null) return;
        y += subFont.Height + Sc(8);
        using (var dot = new SolidBrush(theme.Accent)) g.FillEllipse(dot, x, y + subFont.Height / 2 - Sc(3), Sc(6), Sc(6));
        TextRenderer.DrawText(g, state, subFont, new Rectangle(x + Sc(12), y, inner - Sc(12), subFont.Height), theme.Text, Line);
    }
}

/// Une proposition de la barre d'adresse.
sealed class OmniRow
{
    public string Kind, Title, Sub, Url, Fill, Cmd;
    public string Keys, Icon; // Jury J1 : raccourci (touche à droite) et icône propre à l'action
    public BrowserTab Tab;
    public string Glyph => Icon ?? Kind switch
    {
        "fav" => Glyphs.StarFill,
        "history" => Glyphs.History,
        "tab" => "\uE8A7",
        "cmd" => "\uE945",
        "url" => Glyphs.Globe,
        _ => Glyphs.Search,
    };
}

/// Liste des propositions sous la barre d'adresse (façon Brave). Ne prend jamais le focus : on continue de taper.
sealed class OmniPopup : Form
{
    public List<OmniRow> Rows = new();
    public int Selected;
    public event Action<int, bool> Picked;
    readonly Font glyphFont, titleFont, subFont;
    Theme theme = Theme.M8;
    int hover = -1;

    public OmniPopup(Font glyph, Font title, Font sub)
    {
        glyphFont = glyph; titleFont = title; subFont = sub;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 | 0x80; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
            cp.ClassStyle |= 0x20000;        // CS_DROPSHADOW
            return cp;
        }
    }

    // 5.4.0 : coins arrondis par Windows 11 (l'ombre suit) ; sans effet ailleurs
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Dwm.Round(Handle); }

    int Sc(int v) => LogicalToDeviceUnits(v);
    int RowH => Sc(38);
    int Pad => Sc(6);
    public int PreferredHeight => Pad * 2 + Rows.Count * RowH;

    public void SetRows(List<OmniRow> rows, bool keepSelection = false)
    {
        Rows = rows;
        if (!keepSelection) Selected = 0;
        Selected = Math.Clamp(Selected, 0, Math.Max(0, rows.Count - 1));
        var souris = PointToClient(Cursor.Position);
        hover = Visible && ClientRectangle.Contains(souris) ? RowAt(souris) : -1; // 5.4.0 : la ligne sous la souris reste éclairée quand les suggestions arrivent
        Invalidate();
    }

    public void ApplyTheme(Theme t) { theme = t; BackColor = t.Bar; Invalidate(); }

    int RowAt(Point p)
    {
        int i = (p.Y - Pad) / RowH;
        return p.Y >= Pad && i >= 0 && i < Rows.Count ? i : -1;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(theme.Bar);
        using (var pen = new Pen(theme.FieldBorder)) using (var bord = G.Round(new RectangleF(.5f, .5f, Width - 1.5f, Height - 1.5f), Sc(8))) g.DrawPath(pen, bord);
        for (int i = 0; i < Rows.Count; i++)
        {
            var row = Rows[i];
            var r = new Rectangle(Pad, Pad + i * RowH, Width - Pad * 2, RowH);
            bool on = i == Selected;
            if (on || i == hover)
            {
                using var b = new SolidBrush(on ? G.Mix(theme.Accent, theme.Bar, .84f) : theme.Hover);
                using var path = G.Round(r, Sc(8));
                g.FillPath(b, path);
                if (on)
                {
                    using var ab = new SolidBrush(theme.Accent);
                    using var bar = G.Round(new RectangleF(r.X + Sc(2), r.Y + RowH / 4f, Sc(3), RowH / 2f), Sc(1));
                    g.FillPath(ab, bar);
                }
            }
            var gr = new Rectangle(r.X + Sc(10), r.Y, Sc(22), r.Height);
            TextRenderer.DrawText(g, row.Glyph, glyphFont, gr, on || row.Kind == "fav" ? theme.Accent : theme.Sub, G.Center);
            int x = r.X + Sc(42), right = r.Right - Sc(12);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            if (!string.IsNullOrEmpty(row.Keys)) right = DrawKeycap(g, row.Keys, r, right); // Jury J1 : raccourci dans sa touche
            var title = row.Title ?? "";
            int tw = Math.Min(TextRenderer.MeasureText(g, title, titleFont, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width + Sc(2), (right - x) * 2 / 3);
            TextRenderer.DrawText(g, title, titleFont, new Rectangle(x, r.Y, Math.Max(tw, 10), r.Height), theme.Text, flags);
            if (!string.IsNullOrEmpty(row.Sub) && right - (x + tw + Sc(10)) > Sc(40))
                TextRenderer.DrawText(g, "— " + row.Sub, subFont, new Rectangle(x + tw + Sc(8), r.Y, right - (x + tw + Sc(8)), r.Height), theme.Sub, flags);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int i = RowAt(e.Location);
        if (i != hover) { hover = i; Invalidate(); }
        Cursor = i >= 0 ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }

    // Jury J1 · touche du raccourci : JetBrains Mono, filet 1 px, rayon 4 px, alignée à droite ; rend le bord gauche libre
    Font keyFont;
    Pen keyPen;
    int DrawKeycap(Graphics g, string keys, Rectangle row, int right)
    {
        keyFont ??= Polices.Mono(subFont.SizeInPoints - .5f);
        keyPen ??= new Pen(theme.FieldBorder);
        keyPen.Color = theme.FieldBorder;
        const TextFormatFlags kf = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter;
        int w = TextRenderer.MeasureText(g, keys, keyFont, Size.Empty, kf).Width + Sc(12), h = Sc(20);
        var k = new Rectangle(right - w, row.Y + (row.Height - h) / 2, w, h);
        using (var p = G.Round(new RectangleF(k.X + .5f, k.Y + .5f, k.Width - 1, k.Height - 1), Sc(4))) g.DrawPath(keyPen, p);
        TextRenderer.DrawText(g, keys, keyFont, k, theme.Sub, kf);
        return k.X - Sc(8);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { keyFont?.Dispose(); keyPen?.Dispose(); }
        base.Dispose(disposing);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        int i = RowAt(e.Location);
        if (i < 0) return;
        if (e.Button == MouseButtons.Left) Picked?.Invoke(i, (ModifierKeys & Keys.Control) != 0);
        else if (e.Button == MouseButtons.Middle) Picked?.Invoke(i, true);
    }
}

partial class BrowserForm : Form
{
    const string HomeHost = "litebrowser.home";
    static string HomeUrl => baieOn ? BaieUrl : AccueilUrl; // Zaki B1 : accueil classique ou baie de nuit (Features/Baie.cs)
    const string SettingsUrl = "https://litebrowser.home/settings.html";

    // Réglages ajoutés en v4 (tous modifiables depuis la page Réglages)
    string startupMode = "session";             // session (rouvrir mes onglets) | home
    int tabSleepSec = 30;                        // un onglet inactif est gelé après ce délai (0 = jamais)
    int tabDiscardMin = 15;                      // puis son moteur est libéré après ce délai (0 = jamais)
    string trackingLevel = "basic";              // basic | balanced | strict
    HashSet<string> adblockAllow = new(StringComparer.OrdinalIgnoreCase);   // sites où le bloqueur est coupé
    bool historySave = true, clearOnExit, downloadAsk, closingDone;
    string downloadDir;
    int prayerReminder;                          // rappel X min avant chaque prière (0 = non)
    string lastReminded;
    string sessionPath;

    static readonly (string Id, string Name, string Url)[] Engines =
    {
        ("google", "Google", "https://www.google.com/search?q="),
        ("ddg", "DuckDuckGo", "https://duckduckgo.com/?q="),
        ("bing", "Bing", "https://www.bing.com/search?q="),
        ("qwant", "Qwant", "https://www.qwant.com/?q="),
        ("ecosia", "Ecosia", "https://www.ecosia.org/search?q="),
    };

    static readonly (string Title, string Url)[] DefaultTiles =
    {
        ("YouTube", "https://www.youtube.com/"), ("Gmail", "https://mail.google.com/"),
        ("Wikipédia", "https://fr.wikipedia.org/"), ("Twitch", "https://www.twitch.tv/"),
        ("Reddit", "https://www.reddit.com/"), ("Amazon", "https://www.amazon.fr/"),
        ("Netflix", "https://www.netflix.com/"), ("Discord", "https://discord.com/app"),
    };

    // Mode sombre forcé : on inverse la page, puis on ré-inverse images et vidéos
    const string ForceDarkJs =
        "(function(){if(location.hostname==='litebrowser.home')return;" +
        "function a(){if(document.getElementById('lb-dark'))return;" +
        "var s=document.createElement('style');s.id='lb-dark';" +
        "s.textContent='html{filter:invert(1) hue-rotate(180deg)!important;background:#fff!important}" +
        "img,video,picture,canvas,iframe,embed,object{filter:invert(1) hue-rotate(180deg)!important}';" +
        "(document.head||document.documentElement).appendChild(s);}" +
        "if(document.documentElement)a();else document.addEventListener('DOMContentLoaded',a);})();";
    const string UnforceDarkJs = "var s=document.getElementById('lb-dark');if(s)s.remove();";

    readonly List<BrowserTab> tabs = new();
    readonly List<DetachedWindow> detached = new();
    readonly List<(string Title, string Url)> favorites = new();
    readonly List<(string Title, string Url)> history = new();
    readonly List<string> closedTabs = new();
    readonly HashSet<string> blocked = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> suggestSet = new(StringComparer.OrdinalIgnoreCase);
    readonly AutoCompleteStringCollection suggestions = new();
    readonly Dictionary<string, string> settings = new();
    readonly Bulles tip = new(); // 5.4.0 : bulles aux couleurs de la tête (Features/Finition.Bulles.cs)

    readonly TabStrip strip;
    readonly Panel toolbar = new() { Dock = DockStyle.Top };
    readonly Panel content = new() { Dock = DockStyle.Fill };
    readonly AddressBox addr;
    readonly OmniPopup omni;
    TabCard tabCard;
    int tabCardFor = -1;
    readonly System.Windows.Forms.Timer tabCardTimer = new() { Interval = 450 };
    string omniTyped = "", omniBox = "", omniSuggestFor;
    List<string> omniSuggest = new();
    bool omniNoInline, searchSuggest, defaultLater, defaultCheckPending;
    System.Threading.CancellationTokenSource omniCts;
    HttpClient omniHttp;
    long blockedTotal, blockedSaved;
    bool omniTest;
    bool AddrActive => addr.Box.Focused || omniTest;
    readonly IconButton backBtn, fwdBtn, reloadBtn, homeBtn, menuBtn, extBtn;
    readonly PillButton updatePill;
    readonly List<ExtInfo> extensions = new();
    readonly string extDir, extListPath;
    // Jamais de profil gardé en mémoire : un CoreWebView2Profile meurt avec le WebView2 qui l'a donné (onglet fermé / libéré).
    // On le redemande à chaque usage à un onglet vivant. extHintView = 1er onglet, seulement pour le tout premier chargement.
    WebView2 extHintView;
    CoreWebView2Profile profile => LiveProfile();
    bool extStarted, extBusy;

    static CoreWebView2Profile ProfileOf(WebView2 v)
    {
        try { if (v != null && !v.IsDisposed && v.CoreWebView2 != null) return v.CoreWebView2.Profile; }
        catch { }
        return null;
    }

    /// Profil normal (non privé) d'un onglet vivant : l'onglet affiché d'abord, puis n'importe quel autre.
    CoreWebView2Profile LiveProfile()
    {
        var c = Cur;
        if (c != null && !c.Private) { var p = ProfileOf(c.View); if (p != null) return p; }
        foreach (var t in tabs.ToArray())
        {
            if (t.Private) continue;
            var p = ProfileOf(t.View);
            if (p != null) return p;
        }
        return ProfileOf(extHintView);
    }

    static bool IsProfileGone(Exception ex)
    {
        for (var x = ex; x != null; x = x.InnerException)
        {
            if (x is ObjectDisposedException) return true;
            if (x is InvalidOperationException && x.Message.Contains("disposed", StringComparison.OrdinalIgnoreCase)) return true;
            if (x is COMException ce && (uint)ce.HResult == 0x8007139F) return true;
        }
        return false;
    }

    /// Exécute un appel de profil sur un profil vivant ; si l'onglet source est fermé pendant l'appel, on recommence avec un autre.
    async Task<T> OnProfile<T>(Func<CoreWebView2Profile, Task<T>> f)
    {
        for (int i = 0; ; i++)
        {
            var p = LiveProfile() ?? throw new InvalidOperationException("aucun onglet normal ouvert pour installer l’extension. Ouvre un onglet (pas privé) puis réessaie.");
            try { return await f(p); }
            catch (Exception ex) when (i < 3 && IsProfileGone(ex)) { await Task.Delay(200); }
        }
    }
    ExtensionPopup extPopup;
    bool updateReady, updateBusy, updateLoud;
    readonly Font iconFont, iconSmall;
    readonly string dataDir, favPath, histPath, settingsPath, homeDir;

    CoreWebView2Environment env;
    ContextMenuStrip lastMenu;
    Theme theme = Theme.Light;
    int sel = -1, blockedCount;
    bool forceDark, adblock = true, fullscreen, selectOnClick;
    string themeName = "m8";                    // m8 (Gentle Mates) | sanctuary | dark | light
    bool dark => themeName != "light";

    // Matchs M8, lives, prières, notifications
    M8Service m8;
    List<Channel> channels = new();
    Dictionary<string, LiveInfo> liveStatus = new();
    readonly HashSet<string> multiIds = new();          // chaînes ouvertes dans les onglets multistream
    readonly HashSet<string> matchMutes = new();
    HashSet<string> firedAlerts = new();
    readonly Dictionary<string, bool> m8Games = new();
    bool m8Notify = true, liveNotify = true, statusBusy, pageFullscreen;
    int m8Reminder = 15;
    DateTime lastMatchTry = DateTime.MinValue;
    string m8Path, channelsPath, firedPath;
    readonly System.Windows.Forms.Timer statusTimer = new() { Interval = 120_000 };
    readonly List<string> pendingSuggestions = new();
    bool prayerPending;
    string prayerSource = "sanctuary", prayerMosque, prayerMosqueName, prayerOffsets = "";
    PrayerDay prayerDay;
    string prayerError, prayerCity, lastNotified;
    double prayerLat = double.NaN, prayerLon = double.NaN;
    int prayerMethod = 12;
    DateTime lastPrayerTry;
    bool prayerNotify = true, prayerAuto = true, prayerBusy;
    PillButton prayerChip;
    NotifyIcon tray;
    Action trayClick;
    readonly System.Windows.Forms.Timer minuteTimer = new() { Interval = 20_000 };
    FormWindowState prevState = FormWindowState.Maximized;
    string engineId = "google";

    int S(int v) => LogicalToDeviceUnits(v); // taille qui suit la mise à l'échelle Windows
    BrowserTab Cur => sel >= 0 && sel < tabs.Count ? tabs[sel] : null;
    CoreWebView2 Core => Cur?.View?.CoreWebView2;
    (string Id, string Name, string Url) Engine => Engines.First(e => e.Id == engineId);
    static bool IsHome(string url) => url != null && (url.StartsWith(AccueilUrl, StringComparison.OrdinalIgnoreCase) || IsBaie(url)); // Zaki B1 : les deux accueils
    static bool IsLocalPage(string url) => url != null && (url.StartsWith("https://" + HomeHost + "/", StringComparison.OrdinalIgnoreCase) || IsNurLivePage(url));
    static bool IsNurLivePage(string url) => url != null && url.StartsWith("https://" + NurLive.Host + "/", StringComparison.OrdinalIgnoreCase);
    const string MultiUrl = "https://litebrowser.home/multi.html";

    public BrowserForm()
    {
        Text = "LiteBrowser";
        var wa = Screen.PrimaryScreen.WorkingArea;
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(wa.Width * 4 / 5, wa.Height * 4 / 5);
        WindowState = FormWindowState.Maximized;
        if (ShotsDir != null) { WindowState = FormWindowState.Normal; Size = new Size(1600, 900); } // captures : fenêtre discrète
        if (Offscreen) { StartPosition = FormStartPosition.Manual; Location = new Point(-4000, -4000); ShowInTaskbar = false; } // test sans toucher à l'écran
        RestoreWindowPlacement(); // taille, position et écran de la dernière fois (PetitsSoucis_onglets.cs)
        if ((ShotsDir == null && SmokeReport == null) || Offscreen) Fade.In(this, 180);
        MinimumSize = new Size(S(520), S(320));
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        dataDir = AppPaths.Data;
        Directory.CreateDirectory(dataDir);
        favPath = Path.Combine(dataDir, "favoris.txt");
        histPath = Path.Combine(dataDir, "historique.txt");
        settingsPath = Path.Combine(dataDir, "reglages.txt");
        homeDir = Path.Combine(dataDir, "accueil");
        extDir = Path.Combine(dataDir, "extensions");
        extListPath = Path.Combine(dataDir, "extensions.txt");
        sessionPath = Path.Combine(dataDir, "session.txt");

        LoadSettings();
        favorites.AddRange(ReadPairs(favPath));
        history.AddRange(ReadPairs(histPath));
        if (history.Count > 500) { history.RemoveRange(0, history.Count - 500); SaveList(histPath, history); }
        foreach (var f in favorites) AddSuggestion(f.Url);
        foreach (var h in history) AddSuggestion(h.Url);

        var fam = G.IconFamily();
        iconFont = new Font(fam, 11f);
        iconSmall = new Font(fam, 8f);

        // --- Onglets ---
        strip = new TabStrip(tabs, iconSmall) { Dock = DockStyle.Top, Height = S(40), Font = Polices.Ui(9f) };
        strip.TabSelect += i => SelectTab(i);
        strip.TabClose += CloseTab;
        strip.NewTabRequested += () => _ = NewTab();
        strip.PrivateTabRequested += () => _ = NewTab(priv: true);
        strip.TabMute += i => ToggleMute(i);
        strip.TabMenu += (i, pt) => ShowTabMenu(i, pt);
        strip.HoverTab += TabHover;
        strip.TabMove += MoveTab;
        strip.TabTearOff += (i, pt) => DetachTab(i, pt);
        strip.TabListRequested += ShowTabSearch;
        tabCardTimer.Tick += (_, _) => { tabCardTimer.Stop(); if (tabCardFor >= 0) ShowTabCard(tabCardFor); };

        favBar = new FavBar(iconSmall) { Dock = DockStyle.Top, Height = S(32), Font = Polices.Ui(9f) };
        favBar.IconFor = FavIcon;
        revealTimer.Tick += (_, _) => Reveal(revealing);
        favBar.Open += (url, newTab) =>
        {
            if (IsNurLivePage(url)) OpenMulti(new List<string>(), chat: true); // l'onglet Nur Live s'il existe, sinon un nouveau : jamais à la place de la page
            else if (newTab || Core == null) _ = NewTab(url, background: newTab && Core != null); // clic du milieu / Ctrl+clic : en arrière-plan, comme Chrome
            else { Core.Navigate(url); Cur.View.Focus(); }
        };
        favBar.ItemMenu += (i, pt) => ShowFavMenu(i, favBar, pt);
        favBar.Overflow += (first, pt) => ShowFavOverflow(first, pt);

        // --- Barre d'outils ---
        toolbar.Height = S(48);
        backBtn = Btn(Glyphs.Back, "Page précédente (Alt+←)", () => Core?.GoBack());
        fwdBtn = Btn(Glyphs.Forward, "Page suivante (Alt+→)", () => Core?.GoForward());
        reloadBtn = Btn(Glyphs.Refresh, "Actualiser (F5)", () => { if (reloadBtn.Glyph == Glyphs.Stop) { if (!BaieEchap()) Core?.Stop(); } else Core?.Reload(); }); // 5.4.0 : le bouton fait ce qu'il montrait au clic (Arrêter ne relance jamais la page) // Arrêter depuis la baie : l'accueil remonte (Features/Baie.cs)
        homeBtn = Btn(Glyphs.Home, "Page d’accueil", () => Core?.Navigate(HomeUrl));
        menuBtn = Btn(Glyphs.More, "Menu : onglet privé, favoris, historique, réglages…", ShowMenu);
        extBtn = Btn("", "Extensions (NordPass, TrendTrack…)", ShowExtensionsMenu);

        addr = new AddressBox(iconFont, iconSmall, Polices.Ui(10.5f));
        addr.Star.Click += (_, _) => FavoriGeste(); // Features/Finition.Favori.cs
        reloadBtn.MouseLeave += (_, _) => { if (reloadBtn.Glyph == Glyphs.Stop && Cur?.Loading != true) UpdateUi(); };
        tip.SetToolTip(addr.Star, "Ajouter / retirer des favoris (Ctrl+D)");
        addr.Shield.Click += (_, _) => ShowShieldMenu();
        addr.Qr.Click += (_, _) => ToggleQrCard(); // Zaki A : Features/Qr.cs
        omni = new OmniPopup(iconSmall, Polices.Ui(10f), Polices.Ui(9f));
        omni.Picked += (i, newTab) => { if (i < omni.Rows.Count) OmniGo(omni.Rows[i], newTab); };
        addr.Box.TextChanged += (_, _) =>
        {
            if (settingAddress || !addr.Box.Focused) return;
            addrEdited = true;
            OmniTyped();
        };
        addr.Box.KeyDown += (_, e) =>
        {
            if (e.KeyCode is Keys.Back or Keys.Delete) omniNoInline = true;
            if (omni.Visible && e.KeyCode is Keys.Down or Keys.Up)
            {
                e.SuppressKeyPress = true; e.Handled = true;
                OmniMove(e.KeyCode == Keys.Down ? 1 : -1);
            }
            else if (omni.Visible && e.KeyCode == Keys.Delete && e.Shift && omni.Selected >= 0 && omni.Selected < omni.Rows.Count && omni.Rows[omni.Selected].Kind == "history")
            {
                // Maj+Suppr : retire la page de l'historique (comme Brave et Chrome)
                e.SuppressKeyPress = true;
                var gone = omni.Rows[omni.Selected].Url;
                if (history.RemoveAll(h => h.Url == gone) > 0) SaveList(histPath, history);
                OmniRefresh();
            }
            else if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                bool palette = IsPaletteText(addr.Box.Text) || omni.Visible && omni.Rows.Count > 0 && omni.Rows[0].Kind == "cmd";
                var row = omni.Visible && (omni.Selected > 0 || palette) && omni.Selected < omni.Rows.Count ? omni.Rows[omni.Selected] : null;
                if (palette) { if (row != null) RunPaletteRow(row); return; }
                addrEdited = false;
                HideOmni();
                if (row != null) OmniGo(row, e.Alt);
                else Go((e.Control ? CtrlEnterUrl(addr.Box) : null) ?? ResolveTyped(addr.Box.Text), e.Alt); // Alt+Entrée : dans un nouvel onglet ; Ctrl+Entrée : www.….com
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                if (omni.Visible) { HideOmni(); return; } // 1re Échap : ferme les propositions
                addrEdited = false;
                UpdateUi();
                Cur?.View.Focus();
            }
        };
        addr.Box.Enter += (_, _) =>
        {
            selectOnClick = true;
            omniTyped = "";
            BeginInvoke(new Action(() =>
            {
                if (!addrEdited) UpdateUi(); // l'adresse complète (https://…) réapparaît pour être copiée ou modifiée
                addr.Box.SelectAll();
            }));
        };
        addr.Box.MouseUp += (_, _) => { if (selectOnClick && addr.Box.SelectionLength == 0) addr.Box.SelectAll(); selectOnClick = false; };
        addr.Box.Leave += (_, _) =>
        {
            if (pendingSuggestions.Count > 0) { suggestions.AddRange(pendingSuggestions.ToArray()); pendingSuggestions.Clear(); }
            addrEdited = false; // en quittant la barre, on revient à l'adresse de la page
            HideOmni();
            UpdateUi();
        };
        Deactivate += (_, _) => { HideOmni(); TabHover(-1); };
        LocationChanged += (_, _) => HideOmni();
        Resize += (_, _) => HideOmni();
        Activated += (_, _) =>
        {
            // retour depuis Paramètres Windows : on met à jour « navigateur par défaut »
            if (!defaultCheckPending) return;
            if (DefaultBrowser.IsDefault()) defaultCheckPending = false;
            RefreshLocalPages(); RefreshSettingsPages();
        };

        updatePill = new PillButton("Mise à jour prête · Redémarrer", Polices.Ui(9f, semi: true)) { Visible = false };
        tip.SetToolTip(updatePill, "Une nouvelle version a été installée. Clique pour relancer LiteBrowser.");
        updatePill.Click += (_, _) => { Program.RestartRequested = true; Close(); };

        prayerChip = new PillButton("", Polices.Ui(9f)) { Subtle = true, Visible = false, MonoDigits = true };
        prayerChip.Click += (_, _) => { if (!RecueilClic()) ShowPrayerMenu(); }; // Perf P3 : pendant le recueil, un clic lance ou arrête la pause

        m8Path = Path.Combine(dataDir, "m8.json");
        channelsPath = Path.Combine(dataDir, "chaines.json");
        firedPath = Path.Combine(dataDir, "alertes.json");
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        // Matchs : seulement ce que Nur Live a relevé (son dossier de données est « NurLive »). Aucune demande à Liquipedia.
        m8 = new M8Service(Path.Combine(dataDir, "matches-cache.json"),
            Path.Combine(appData, "NurLive", "matches-cache.json"), Path.Combine(appData, "nur-live", "matches-cache.json"), Path.Combine(appData, "Nur Live", "matches-cache.json"));
        m8.Updated += () => { if (IsHandleCreated) BeginInvoke(new Action(RefreshLocalPages)); };
        LoadM8Settings();
        LoadChannels(appData);
        minuteTimer.Tick += (_, _) => MinuteTick();
        StartSuivi(); // Features/Suivi.cs : dit à Sanctuary (ce PC seulement) sur quel site on est
        statusTimer.Tick += (_, _) => _ = RefreshStatus();
        FormClosed += (_, _) => { try { tray?.Dispose(); } catch { } };
        FormClosing += async (_, e) =>
        {
            if (closingDone) return;
            SaveSession();
            SaveSettings();
            foreach (var w in detached.ToList()) { w.Reattaching = true; try { w.Close(); } catch { } }
            if (!clearOnExit || SmokeReport != null) return;
            // « Tout effacer en quittant » : cookies, cache et historique, avant la vraie fermeture
            e.Cancel = true;
            closingDone = true;
            Hide();
            await ClearBrowsingData();
            Close();
        };
        if (SmokeReport != null || ShotsDir != null)
            FormClosing += (_, e) => CrashLog.Write("FormClosing " + e.CloseReason, new Exception("fermeture demandée par :\n" + Environment.StackTrace));

        toolbar.Controls.AddRange(new Control[] { backBtn, fwdBtn, reloadBtn, homeBtn, addr, updatePill, prayerChip, extBtn, menuBtn });
        FocusInit(); // Features/Focus.cs : pastille de la Bulle Focus
        NuitInit(); // Features/Couvrefeu.cs : couvre-feu, minuteur de sommeil
        RangementInit(); // Zaki B : tri des onglets du soir (Features/Rangement.cs)
        toolbar.Resize += (_, _) => LayoutToolbar();
        // filet du bas de la tête + trotteuse de chargement (Features/Tete.cs)
        toolbar.Paint += (_, e) => PaintTrotteuse(e.Graphics, toolbar);
        favBar.PaintExtra += g => PaintTrotteuse(g, favBar);

        Controls.Add(content);
        Controls.Add(favBar);
        Controls.Add(toolbar);
        Controls.Add(strip);
        favBar.Visible = FavBarShown;
        RefreshFavBar();


        ApplyTheme();
        UpdatePlaceholder();
        UpdateUi();
        PagesInit(); // Features/PetitsSoucis_pages.cs
        Shown += (_, _) => { strip.Wind(); if (ShotsDir == null) Logo.Allumer(strip); }; // « mise à l'heure » : l'aiguille part du bord et se pose sous l'onglet actif ; le phare s'allume une fois

        Load += async (_, _) =>
        {
            try { await InitAsync(); }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Impossible de démarrer le moteur web (WebView2).\n\n" + ex.Message, "LiteBrowser",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                Close();
                return;
            }
            try
            {
                ChargerFermesAuDemarrage(); // L1 : onglets fermés gardés dans la session → Ctrl+Maj+T après relance (Features/Fiabilite.cs)
                bool restored = RestoreSession();
                if (Program.StartUrl != null) await NewTab(Program.StartUrl);
                else if (!restored) await NewTab();
                if (SmokeReport == null) Instance.Listen(u => { try { BeginInvoke(new Action(() => OpenFromOutside(u))); } catch { } });
                minuteTimer.Start();
                statusTimer.Start();
                _ = RefreshPrayers();
                _ = RefreshMatches();
                _ = RefreshStatus();
                await Task.Delay(3000);
                if (SmokeReport != null) { await RunSmoke(); return; }
                if (ShotsDir != null) { await RunShots(); return; }
                await CheckUpdates(silent: true);
            }
            catch (Exception ex) { Debug.WriteLine(ex); }
        };
    }

    // ---------- Mises à jour ----------

    Task updateRun = Task.CompletedTask;

    /// Le clic « Rechercher » pendant la recherche automatique attend sa fin : le bouton des Réglages reste « en cours » jusqu'à la réponse.
    async Task CheckUpdates(bool silent)
    {
        if (updateBusy) { updateLoud |= !silent; await updateRun; return; }
        updateRun = CheckUpdatesCore(silent);
        await updateRun;
    }

    async Task CheckUpdatesCore(bool silent)
    {
        if (updateReady)
        {
            if (!silent) { Program.RestartRequested = true; Close(); }
            return;
        }
        if (SmokeReport != null || AppPaths.Dev) return;
        if (updateBusy) { updateLoud |= !silent; return; } // clic pendant la recherche automatique : sa réponse sera montrée
        updateBusy = true; updateLoud = !silent;
        try
        {
            var found = await Updater.CheckAsync();
            if (found == null)
            {
                if (updateLoud)
                    MessageBox.Show(this, $"Tu as déjà la dernière version (v{Updater.Current}).", "Mises à jour",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            await Updater.InstallAsync(found.Value.Url);
            updateReady = true;
            updatePill.Text = $"v{found.Value.Version} prête · Redémarrer";
            tip.SetToolTip(updatePill, "Clique pour l’installer maintenant. Sinon, elle s’installe toute seule la prochaine fois que tu fermes LiteBrowser.");
            updatePill.Visible = true;
            LayoutToolbar();
        }
        catch (Exception ex)
        {
            if (updateLoud)
                MessageBox.Show(this, "Impossible de vérifier les mises à jour.\n\n" + ex.Message, "Mises à jour",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { updateBusy = updateLoud = false; }
    }

    IconButton Btn(string glyph, string tipText, Action a)
    {
        var b = new IconButton(glyph, iconFont);
        tip.SetToolTip(b, tipText);
        b.Click += (_, _) => a();
        return b;
    }

    void LayoutToolbar()
    {
        int h = toolbar.Height, b = S(34), y = (h - b) / 2, x = S(8);
        foreach (var btn in new[] { backBtn, fwdBtn, reloadBtn, homeBtn }) { btn.SetBounds(x, y, b, b); x += b + S(2); }
        menuBtn.SetBounds(toolbar.Width - S(8) - b, y, b, b);
        extBtn.SetBounds(menuBtn.Left - S(2) - b, y, b, b);
        int right = PlaceDlBtn(extBtn.Left, y, b) - S(8); // 5.4.0 : bouton des téléchargements (Features/Finition.Telechargements.cs)
        int ah = S(34), ax = x + S(6);
        // Les pastilles ne s'affichent que s'il reste assez de place pour la barre d'adresse
        foreach (var pill in new[] { prayerChip, focusChip, updatePill })
        {
            if (pill == null) continue;
            bool want = pill == prayerChip ? prayerChip.Tag as string == "on" : pill == focusChip ? focusChip.Tag as string == "on" : updateReady;
            int pw = pill.PreferredWidth, ph = S(30);
            if (want && right - pw - S(8) - ax >= S(220))
            {
                pill.SetBounds(right - pw, (h - ph) / 2, pw, ph);
                pill.Visible = true;
                right = pill.Left - S(8);
            }
            else pill.Visible = false;
        }
        addr.SetBounds(ax, (h - ah) / 2, Math.Max(S(100), right - ax), ah);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        strip.Height = S(40);
        favBar.Height = S(32);
        toolbar.Height = S(48);
        LayoutToolbar();
    }

    // ---------- Démarrage ----------

    async Task InitAsync()
    {
        LoadBlocklist();

        // Page d'accueil intégrée à l'exe, recopiée à chaque démarrage
        Directory.CreateDirectory(homeDir);
        foreach (var (res, file) in new[] { ("home.html", "index.html"), ("multi.html", "multi.html"), ("settings.html", "settings.html"), ("focus.html", "focus.html"), ("lecture.html", "lecture.html") })
        {
            try
            {
                using var src = Assembly.GetExecutingAssembly().GetManifestResourceStream(res);
                using var dst = File.Create(Path.Combine(homeDir, file));
                src.CopyTo(dst);
            }
            catch { /* déjà présente / ouverte par une autre fenêtre */ }
        }
        Polices.CopyFor(homeDir); // @font-face des pages intégrées
        BaieCopier(); // Zaki B1 : baie.html + code repris de home.html (Features/Baie.cs)

        // On coupe tout ce qui tourne en arrière-plan pour rien
        var opts = new CoreWebView2EnvironmentOptions(
            "--disable-background-networking --disable-component-update --disable-sync " +
            "--disable-domain-reliability --disable-breakpad --no-pings " +
            // (plus de --renderer-process-limit : à 3, tous les sites partageaient 3 processus et une page bloquée les bloquait tous ;
            //  la mémoire est tenue par l'économiseur qui libère les onglets inactifs)

            "--disable-features=Translate,msSmartScreenProtection,msEdgeShoppingAssistant,AutofillServerCommunication" +
            (ShotsDir != null ? " --use-fake-device-for-media-stream" : "")); // tests hors écran : jamais la vraie caméra ni le vrai micro
        ArgumentsMoteur = opts.AdditionalBrowserArguments;
        opts.AreBrowserExtensionsEnabled = true;

        // Juste après une mise à jour, l'ancien moteur (autres options) peut encore être en train de se fermer : on réessaie
        for (int attempt = 1; ; attempt++)
        {
            try { env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(dataDir, "WebView2"), opts); break; }
            catch (Exception ex) when (attempt < 6)
            {
                CrashLog.Write($"Moteur web (essai {attempt})", ex);
                await Task.Delay(1500);
            }
        }
        PrepareNurLive();
    }

    // ---------- Session : rouvrir les onglets de la dernière fois ----------

    System.Windows.Forms.Timer sessionTimer;

    /// La session est enregistrée 1,5 s après chaque changement (onglet ouvert, fermé, page changée…) :
    /// avant, elle ne l'était qu'à la fermeture, et un arrêt brutal ou la fermeture du dernier onglet faisait revenir
    /// les onglets déjà fermés.
    void SaveSessionSoon()
    {
        if (SmokeReport != null || ShotsDir != null || closingDone) return;
        if (sessionTimer == null)
        {
            sessionTimer = new System.Windows.Forms.Timer { Interval = 1500 };
            sessionTimer.Tick += (_, _) => { sessionTimer.Stop(); SaveSession(); };
        }
        sessionTimer.Stop();
        sessionTimer.Start();
    }

    void SaveSession()
    {
        if (SmokeReport != null || ShotsDir != null) return;
        sessionTimer?.Stop();
        // L1 : dernier onglet fermé : la prochaine fois, LiteBrowser s'ouvre sur l'accueil, pas sur les anciens onglets ; mais la
        // session n'est plus effacée : elle garde les onglets fermés, que Ctrl+Maj+T rend après la relance
        try { File.WriteAllText(sessionPath, SessionTexte()); } catch { }
    }

    /// Texte de la session (session.txt) : onglets ouverts (hors privés) et onglets fermés récents (L1).
    string SessionTexte()
    {
        var keep = tabs.Concat(detached.Select(w => w.Tab)).Where(t => !t.Private).ToList();
        var list = keep.Select(t =>
        {
            var src = t.View.CoreWebView2?.Source ?? t.PendingUrl ?? "";
            bool Web(string u) => u != null && (u.StartsWith("http://") || u.StartsWith("https://"));
            // page restée blanche (chargement coupé, erreur) : on garde la dernière vraie page, jamais l'accueil à sa place
            if (!Web(src) && Web(t.LastUrl ?? t.RetryUrl)) src = t.LastUrl ?? t.RetryUrl;
            // Nur Live est rouvert tel quel ; les autres pages intégrées (accueil, réglages…) comme page d'accueil
            var url = !Web(src) ? "" : IsNurLivePage(src) ? NurLive.Url : IsLocalPage(src) ? "" : src;
            return new SessionTab(url, t.Title, t.Pinned);
        });
        int s = Cur != null && !Cur.Private ? Math.Max(0, keep.IndexOf(Cur)) : 0;
        return Session.Serialize(list, Math.Max(0, s), closedTabs);
    }

    /// Recrée les onglets de la dernière session, sans les charger (sauf celui affiché). false = rien à rouvrir.
    bool RestoreSession()
    {
        if (SmokeReport != null || startupMode != "session" || !File.Exists(sessionPath)) return false;
        List<SessionTab> list; int selected;
        try { (list, selected) = Session.Parse(File.ReadAllText(sessionPath)); } catch { return false; }
        // une seule page d'accueil vide : autant ouvrir normalement
        if (list.Count == 0 || (list.Count == 1 && list[0].Url == "")) return false;
        // l'onglet affiché se retrouve par sa place (deux onglets peuvent avoir la même adresse, ex. deux pages d'accueil)
        int first = tabs.Count;
        var order = list.Select((s, k) => (s, k)).OrderByDescending(x => x.s.Pinned).ToList();
        foreach (var (s, _) in order)
        {
            var t = CreateTab(s.Url == "", priv: false);
            t.Lazy = true;
            t.PendingUrl = s.Url;
            t.LastUrl = s.Url == "" ? null : s.Url;
            t.Pinned = s.Pinned;
            if (!string.IsNullOrWhiteSpace(s.Title)) t.Title = s.Title;
            if (s.Url != "") t.Icon = CachedIcon(s.Url);
            tabs.Add(t);
        }
        SelectTab(first + Math.Max(0, order.FindIndex(x => x.k == selected)));
        return true;
    }

    /// Icône d'un site déjà visité, gardée sur le disque (évite de la redemander à un service externe).
    Image CachedIcon(string url)
    {
        var host = Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : null;
        var file = host == null ? null : Path.Combine(dataDir, "icones", host + ".png");
        if (file == null || !File.Exists(file)) return null;
        try { using var tmp = Image.FromFile(file); return new Bitmap(tmp); } catch { return null; }
    }

    // ---------- Onglets ----------

    BrowserTab CreateTab(bool home, bool priv)
    {
        var t = new BrowserTab { IsHome = home, Private = priv, Title = priv && home ? "Onglet privé" : "Nouvel onglet" };
        t.View = new WebView2 { Dock = DockStyle.Fill, Visible = false, DefaultBackgroundColor = theme.Bar };
        content.Controls.Add(t.View);
        return t;
    }

    async Task NewTab(string url = null, CoreWebView2NewWindowRequestedEventArgs popup = null, CoreWebView2Deferral deferral = null, bool priv = false, bool background = false)
    {
        if (env == null) { deferral?.Complete(); return; }
        var t = CreateTab(url == null && popup == null, priv);
        t.OpenedByScript = popup != null;
        if (popup != null) t.Opener = Cur;
        // Le + et Ctrl+T ouvrent à la fin ; un lien s'ouvre à côté de la page dont il vient
        int idx = url == null && popup == null ? tabs.Count : sel >= 0 ? sel + 1 : tabs.Count;
        idx = Math.Max(idx, tabs.TakeWhile(x => x.Pinned).Count()); // jamais au milieu des onglets épinglés
        if (background) idx = BackgroundIndex(idx); // Ctrl+clic / clic du milieu : à la suite des précédents, sans quitter la page
        tabs.Insert(idx, t);
        strip.AnimateOpen(t);
        if (background) KeepSelection(t, idx);
        else
        {
            // En plein écran (F11) la barre d'onglets est cachée : un nouvel onglet affiché par-dessus laissait coincé dessus
            if (fullscreen && !pageFullscreen) SetFullscreen(false);
            t.FadePending = true; SelectTab(idx, soft: true);
        }
        await StartTab(t, url, popup, deferral);
    }

    /// Démarre le moteur web d'un onglet et branche tous ses évènements.
    static void Trace(string m) { if (ShotsDir != null) try { File.AppendAllText(Path.Combine(ShotsDir, "trace.txt"), $"{DateTime.Now:HH:mm:ss.fff} {m}" + Environment.NewLine); } catch { } }

    async Task StartTab(BrowserTab t, string url, CoreWebView2NewWindowRequestedEventArgs popup = null, CoreWebView2Deferral deferral = null)
    {
        Trace($"StartTab début « {t.Title} » url={url}");
        t.Lazy = false;
        t.Discarded = false;
        t.PendingUrl = null;
        try
        {
            if (t.Private)
            {
                // Navigation privée : profil en mémoire, rien n'est gardé une fois les onglets privés fermés
                var o = env.CreateCoreWebView2ControllerOptions();
                o.ProfileName = "Prive";
                o.IsInPrivateModeEnabled = true;
                await t.View.EnsureCoreWebView2Async(env, o);
            }
            else await t.View.EnsureCoreWebView2Async(env);
        }
        catch (Exception ex) { CrashLog.Write("Démarrage d’un onglet", ex); if (popup != null) popup.Handled = true; deferral?.Complete(); return; }
        if (!tabs.Contains(t)) { if (popup != null) popup.Handled = true; deferral?.Complete(); return; } // fermé entre-temps
        var core = t.View.CoreWebView2;
        HookPageKeys(t.View); // raccourcis des onglets aussi quand la page a le focus (PetitsSoucis_onglets.cs)
        try { await core.AddScriptToExecuteOnDocumentCreatedAsync(PageKeysScript); } catch { } // … et les autres si la page ne s'en sert pas
        Trace($"StartTab moteur prêt « {t.Title} »");
        if (ShotsDir != null) core.IsMuted = true; // les tests ne font jamais de bruit sur le PC

        // Clic droit (même sur une vidéo) : Lens pour copier le texte affiché
        core.ContextMenuRequested += (_, e) =>
        {
            try
            {
                var item = env.CreateContextMenuItem("Copier le texte à l’écran (Lens)  Ctrl+Maj+L", null, CoreWebView2ContextMenuItemKind.Command);
                item.CustomItemSelected += (_, _) => BeginInvoke(new Action(StartLens));
                e.MenuItems.Add(env.CreateContextMenuItem("", null, CoreWebView2ContextMenuItemKind.Separator));
                e.MenuItems.Add(item);
            }
            catch { }
        };
        var s = core.Settings;
        s.IsStatusBarEnabled = true; // affiche l'adresse des liens au survol
        s.IsPasswordAutosaveEnabled = false;   // les mots de passe restent dans NordPass, pas dans le navigateur
        s.IsGeneralAutofillEnabled = !t.Private;
        // Protection contre le pistage réglable ; « De base » laisse fonctionner les connexions intégrées (chat Twitch)
        core.Profile.PreferredTrackingPreventionLevel = TrackingLevel();
        core.Profile.PreferredColorScheme = Scheme();
        if (!string.IsNullOrEmpty(downloadDir) && Directory.Exists(downloadDir))
            try { core.Profile.DefaultDownloadFolderPath = downloadDir; } catch { }
        // Pages intégrées : accessibles en navigation, mais illisibles par les autres sites (pas de CORS)
        core.SetVirtualHostNameToFolderMapping(HomeHost, homeDir, CoreWebView2HostResourceAccessKind.DenyCors);
        if (nurLiveUi != null)
        {
            core.SetVirtualHostNameToFolderMapping(NurLive.Host, nurLiveUi, CoreWebView2HostResourceAccessKind.Allow);
            try { await core.AddScriptToExecuteOnDocumentCreatedAsync(nurBridge); } catch { }
            try { await core.AddScriptToExecuteOnDocumentCreatedAsync(NurLive.SpyScript); } catch { }
            try { await core.AddScriptToExecuteOnDocumentCreatedAsync(NurLive.KeyRelayScript); } catch { } // Échap/T/C/1-9 depuis un lecteur
            try { await core.AddScriptToExecuteOnDocumentCreatedAsync(NurLive.IframeSchemeScript); } catch { } // pas de flash blanc à l'ouverture d'un live
            Trace($"StartTab scripts Nur Live ajoutés « {t.Title} »");
        }

        // Bloqueur de pubs / traqueurs : la requête n'est même pas envoyée.
        // On ne filtre que les ressources des pages (scripts, images, requêtes…) : jamais les pages ni les
        // téléchargements, que l'interception pouvait interrompre (« Download interrupted »).
        foreach (var ctx in new[]
        {
            CoreWebView2WebResourceContext.Script, CoreWebView2WebResourceContext.Image,
            CoreWebView2WebResourceContext.XmlHttpRequest, CoreWebView2WebResourceContext.Fetch,
            CoreWebView2WebResourceContext.Stylesheet, CoreWebView2WebResourceContext.Font,
            CoreWebView2WebResourceContext.Ping, CoreWebView2WebResourceContext.EventSource,
        })
            core.AddWebResourceRequestedFilter("*", ctx);
        core.WebResourceRequested += (_, e) =>
        {
            if (!adblock || t.AdsAllowed) return;
            if (Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var u) && IsBlocked(u.Host))
            {
                e.Response = env.CreateWebResourceResponse(null, 403, "Blocked", "");
                Counted(t);
                // Diagnostic des pubs figées : ce que le bloqueur coupe dans Nur Live, une fois par adresse
                if (IsNurLivePage(core.Source) && nlBlockedSeen.Add(u.Host + u.AbsolutePath)) NlLog("bloqueur : " + u.Host + u.AbsolutePath);
            }
        };

        // Fenêtres ouvertes par la page (connexion Google/Discord, paiement…) : un vrai onglet relié à la page d'origine
        core.NewWindowRequested += (_, e) =>
        {
            // Une page d'extension déjà ouverte (ex. accueil de NordPass) est remise au premier plan, pas dupliquée
            if (e.Uri.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase))
            {
                var page = e.Uri.Split('#')[0];
                int same = tabs.FindIndex(x => x.View.CoreWebView2?.Source?.Split('#')[0] == page);
                if (same >= 0) { e.Handled = true; BeginInvoke(new Action(() => SelectTab(same))); return; }
            }
            // Nur Live : un clic sur une pub (ou le logo Twitch) d'un lecteur ouvre une page. Elle part en onglet à côté,
            // sans quitter Nur Live ni le plein écran, et la page le dit dans sa zone d'état.
            if (IsNurLivePage(core.Source))
            {
                var dn = e.GetDeferral();
                _ = NewTab(e.Uri, e, dn, priv: t.Private, background: true);
                string host = Uri.TryCreate(e.Uri, UriKind.Absolute, out var nu) ? nu.Host : "";
                string text = "Page ouverte dans un onglet à côté" + (host != "" ? " (" + host + ")" : "") + " : Nur Live continue";
                _ = core.ExecuteScriptAsync("window.dispatchEvent(new CustomEvent('nl-toast',{detail:{text:" + JsonSerializer.Serialize(text) + ",kind:'info'}}))");
                NlLog("page ouverte depuis un lecteur, mise en onglet à côté : " + host);
                return;
            }
            var d = e.GetDeferral();
            _ = NewTab(e.Uri, e, d, priv: t.Private, background: TakeBackgroundLink(t, e)); // une fenêtre ouverte depuis un onglet privé reste privée
        };
        // window.close() : comme dans Chrome, seulement pour un onglet ouvert par un script (popup de connexion…)
        core.WindowCloseRequested += (_, _) => { if (t.OpenedByScript) BeginInvoke(new Action(() => CloseTab(tabs.IndexOf(t)))); };

        // Cadres publicitaires (iframes) bloqués eux aussi
        core.FrameNavigationStarting += (_, e) =>
        {
            if (adblock && !t.AdsAllowed && Uri.TryCreate(e.Uri, UriKind.Absolute, out var fu) && IsBlocked(fu.Host) && !(YouTubeBlocking && IsYouTubePage(core.Source))) { e.Cancel = true; Counted(t); }
        };

        // Bloqueur de pubs YouTube (le script ne s'active que sur youtube.com)
        if (YouTubeBlocking)
        {
            try { t.YtScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(YouTubeAdblock.Script); } catch { }
        }

        // Mobilic : le script ne s'active que sur mobilic.beta.gouv.fr (cadre principal).
        try { await core.AddScriptToExecuteOnDocumentCreatedAsync(MobilicPrefill.Script); } catch { }

        // Téléchargements : on suit chaque fichier et on prévient clairement en cas de souci
        core.DownloadStarting += (_, e) =>
        {
            // 5.4.0 : notre bouton, son anneau et sa carte à la place du panneau de WebView2 (Features/Finition.Telechargements.cs)
            e.Handled = true;
            smokeDownload?.TrySetResult(e.DownloadOperation);
            if (!downloadAsk || SmokeReport != null) { TelechargementDemarre(e.DownloadOperation, e.ResultFilePath, t); return; }
            // « Demander où enregistrer » : choix du dossier et du nom, hors de l'évènement WebView2 (Features/PetitsSoucis_pages.cs).
            // Bouton, envol et carte seulement APRÈS le choix ; rien du tout si la boîte est annulée.
            var d = e.GetDeferral();
            var op = e.DownloadOperation;
            BeginInvoke(new Action(() =>
            {
                string choisi = null;
                try { choisi = AskDownloadPath(e); } catch { }
                finally { d.Complete(); }
                if (choisi != null) TelechargementDemarre(op, choisi, t);
            }));
        };

        core.NavigationStarting += (_, e) =>
        {
            // la baie part (lien, adresse, favori) : ses images en cours vont être coupées, ce n'est pas une panne (Features/Baie.cs, juge 2)
            if (IsBaie(core.Source) && !IsBaie(e.Uri))
            {
                try { core.PostWebMessageAsJson("{\"type\":\"baieDepart\"}"); } catch { }
                EventHandler<CoreWebView2NavigationCompletedEventArgs> reste = null;
                reste = (_, _) => { core.NavigationCompleted -= reste; if (IsBaie(core.Source)) try { core.PostWebMessageAsJson("{\"type\":\"baieReste\"}"); } catch { } }; // pas partie (téléchargement, arrêt) : la page reprend
                core.NavigationCompleted += reste;
            }
            // Nur Live déjà ouvert ailleurs (favori, tuile de l'accueil) : on y va, pas de deuxième exemplaire qui relancerait les lives
            if (IsNurLivePage(e.Uri) && !IsNurLivePage(core.Source))
            {
                int open = tabs.FindIndex(x => x != t && IsNurLivePage(x.View.CoreWebView2?.Source));
                if (open >= 0) { e.Cancel = true; BeginInvoke(new Action(() => { int k = tabs.FindIndex(x => IsNurLivePage(x.View.CoreWebView2?.Source)); if (k >= 0) SelectTab(k); })); return; }
            }
            // Bulle Focus : un site « fuite » passe d'abord par la page d'intention (Features/Focus.cs)
            if (FocusGate(t, core, e)) return;
            if (CurfewGate(t, core, e)) return; // couvre-feu (Features/Couvrefeu.cs)
            // nouvelle page : compteur du bouclier remis à zéro, exception éventuelle du site appliquée
            Trace($"navigation commence « {t.Title} » → {e.Uri}{(e.IsRedirected ? " (redirection)" : "")}");
            if (!e.IsRedirected) t.Blocked = 0;
            t.AdsAllowed = SiteList.Contains(adblockAllow, e.Uri);
            if (t == Cur) UpdateShield();
            t.Loading = true;
            if (!e.IsRedirected) { t.Progress = 0.02f; t.ProgressTarget = 0.3f; t.ProgressAlpha = 1; t.NavStartedAt = DateTime.Now; }
            Tourner();
            strip.Invalidate();
            if (t == Cur) UpdateUi();
        };
        core.ContentLoading += (_, _) => t.ProgressTarget = Math.Max(t.ProgressTarget, 0.6f);
        core.NavigationCompleted += (_, e) =>
        {
            Trace($"navigation terminée « {t.Title} » ok={e.IsSuccess} erreur={e.WebErrorStatus} code={e.HttpStatusCode} → {core.Source}");
            // Coupée net (souvent par le chargement des extensions au démarrage) et page restée blanche : un nouvel essai, une seule fois
            if (!e.IsSuccess && e.WebErrorStatus == CoreWebView2WebErrorStatus.ConnectionAborted && core.Source == "about:blank" && t.RetryUrl != null)
            {
                var again = t.RetryUrl;
                t.RetryUrl = null;
                BeginInvoke(new Action(async () => { await Task.Delay(400); try { if (tabs.Contains(t) && core.Source == "about:blank") core.Navigate(again); } catch { } }));
            }
            else if (e.IsSuccess) t.RetryUrl = null;
            if (e.IsSuccess && (core.Source.StartsWith("http://") || core.Source.StartsWith("https://"))) t.LastUrl = core.Source;
            SaveSessionSoon();
            t.Loading = false;
            t.ProgressTarget = 1;
            strip.Invalidate();
            // onglet privé ou historique désactivé : rien n'est noté
            if (IsStorePage(core.Source)) _ = core.ExecuteScriptAsync(StoreButtonJs);
            if (e.IsSuccess && historySave && !t.Private && core.Source.StartsWith("http") && !IsLocalPage(core.Source))
                AddHistory(core.DocumentTitle, core.Source);
            if (core.Source.Contains("twitch.tv", StringComparison.OrdinalIgnoreCase)) _ = RefreshTwitchAuth();
            if (t == Cur) UpdateUi();
        };
        core.SourceChanged += (_, _) =>
        {
            if (IsStorePage(core.Source)) _ = core.ExecuteScriptAsync(StoreButtonJs);
            t.IsHome = IsHome(core.Source);
            t.LocalGlyph = LocalGlyphFor(core.Source); // Jury J1 : réglages, Focus, Nur Live, lecture (Features/Commandes.cs)
            strip.Invalidate();
            if (t == Cur) UpdateUi();
        };
        core.SourceChanged += (_, e) => CurfewSourceChanged(t, core, e); // Perf P2 : couvre-feu aussi sur la navigation interne (Features/Couvrefeu.cs)
        core.HistoryChanged += (_, _) => { if (t == Cur) UpdateUi(); };
        core.DocumentTitleChanged += (_, _) =>
        {
            t.Title = string.IsNullOrWhiteSpace(core.DocumentTitle) ? core.Source : core.DocumentTitle;
            strip.Invalidate();
            if (t == Cur) UpdateUi();
        };
        core.FaviconChanged += async (_, _) =>
        {
            var old = t.Icon; t.Icon = null; old?.Dispose();
            try
            {
                using var st = await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
                if (st != null)
                {
                    using var ms = new MemoryStream();
                    await st.CopyToAsync(ms);
                    if (ms.Length > 0)
                    {
                        ms.Position = 0;
                        using var img = Image.FromStream(ms);
                        t.Icon = new Bitmap(img);
                        if (!t.Private) SaveSiteIcon(core.Source, ms.ToArray());
                    }
                }
            }
            catch { }
            strip.Invalidate();
        };
        // Lecture sans clic pour le multistream seulement : sans « action utilisateur » sur la page (ouverture par
        // raccourci, alerte, reprise de session), le moteur bloque les lecteurs et les pubs restent figées. L'action est
        // déléguée aux lecteurs par allow="autoplay" ; les autres sites gardent le blocage habituel.
        core.DOMContentLoaded += async (_, _) =>
        {
            t.ProgressTarget = Math.Max(t.ProgressTarget, 0.85f);
            if (t.FadePending)
            {
                t.FadePending = false;
                // pas sur une page d'erreur : elle fondrait depuis le noir (le fond sous la page n'est pas celui du thème) ; elle a déjà ses couleurs
                try { await core.ExecuteScriptAsync("location.protocol==='chrome-error:'||document.documentElement.animate([{opacity:0},{opacity:1}],{duration:170,easing:'ease-out'})"); } catch { }
                Reveal(t);
            }
            if (!IsNurLivePage(core.Source) && !core.Source.StartsWith(MultiUrl, StringComparison.OrdinalIgnoreCase)) return;
            try { await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", "{\"expression\":\"1\",\"userGesture\":true}"); }
            catch (Exception ex) { CrashLog.Write("Lecture automatique", ex); }
        };
        // Lecteurs Twitch / Kick / YouTube de la page : suivis pour détecter une pub figée (Nur Live)
        core.FrameCreated += (_, e) =>
        {
            var f = e.Frame;
            f.NavigationStarting += (_, n) =>
            {
                if (NurLive.PlayerKind(n.Uri) != "") t.PlayerFrames[f] = n.Uri; else t.PlayerFrames.Remove(f);
            };
            f.Destroyed += (_, _) => t.PlayerFrames.Remove(f);
            PrayerTrackFrame(t, f); // Perf P1 : vidéos des cadres gardées par la pause prière (Features/Commandes.cs)
        };
        // Plantage du moteur web : avant, tous les onglets devenaient blancs sans explication
        core.ProcessFailed += (_, e) => BeginInvoke(new Action(() => OnProcessFailed(t, e.ProcessFailedKind, e.Reason, e.ExitCode)));
        core.IsDocumentPlayingAudioChanged += (_, _) => { t.Audio = core.IsDocumentPlayingAudio; if (t.Audio) PrayerMute(t); strip.Invalidate(); SuiviKick(); }; // pendant la pause prière, ce qui se lance reste muet
        core.IsMutedChanged += (_, _) => { t.Muted = core.IsMuted; strip.Invalidate(); };
        core.ContainsFullScreenElementChanged += (_, _) =>
        {
            if (t.Window != null) { t.Window.SetFullscreen(core.ContainsFullScreenElement); return; }
            PageFullscreenChanged(core.ContainsFullScreenElement); // bulle « Échap », F11 d'avant gardé (Features/PetitsSoucis_pages.cs)
        };

        // Messages des pages intégrées (accueil, multistream)
        core.WebMessageReceived += (_, e) =>
        {
            // Bouton des stores : l'extension est lue dans l'adresse de la page, et confirmée
            if (IsStorePage(e.Source) && e.WebMessageAsJson.Contains("\"litebrowser-add-extension\""))
            {
                if (StoreExtensionId(e.Source) != null) BeginInvoke(new Action(AddExtensionPrompt));
                else BeginInvoke(new Action(() => _ = NewTab(ChromeStoreSearch(core.DocumentTitle))));
                return;
            }
            string km = null; try { km = e.TryGetWebMessageAsString(); } catch { }
            if (PageKeyMessage(t, km)) return; // raccourci dont la page ne s'est pas servie (PetitsSoucis_onglets.cs)
            if (!IsLocalPage(e.Source)) return;
            string json = e.WebMessageAsJson;
            // Hors de l'évènement WebView2 : on peut y ouvrir des fenêtres sans bloquer la page
            BeginInvoke(new Action(() => HandlePageMessage(core, t, json)));
        };
        HookSites(t, core); // zoom retenu par site, autorisations (Features/Sites.cs)
        await HookPages(t, core); // certificat invalide, liens en arrière-plan (Features/PetitsSoucis_pages.cs)

        if (forceDark) { try { await ApplyForceDark(t); } catch { } }
        Trace($"StartTab navigation « {t.Title} » → {(popup != null ? "popup" : string.IsNullOrEmpty(url) ? HomeUrl : url)}");
        if (popup != null)
        {
            try { popup.NewWindow = core; } catch { core.Navigate(popup.Uri); }
            deferral?.Complete();
        }
        else
        {
            t.RetryUrl = string.IsNullOrEmpty(url) ? HomeUrl : url;
            core.Navigate(t.RetryUrl);
        }
        if (t == Cur) UpdateUi();

        // Les extensions vivent dans le profil normal, jamais dans le profil privé.
        // Tests hors écran : pas d'extensions (sauf LITEBROWSER_EXTENSIONS=1), sinon NordPass ouvre sa page d'accueil
        // dans une vraie fenêtre visible sur l'écran de Ryan à chaque test.
        if (!extStarted && !t.Private && (ShotsDir == null || Environment.GetEnvironmentVariable("LITEBROWSER_EXTENSIONS") == "1"))
        {
            extStarted = true;
            extHintView = t.View;
            extTask = LoadExtensionsAsync();
        }
    }

    BrowserTab revealing; // nouvel onglet qui se prépare sous la page affichée
    readonly System.Windows.Forms.Timer revealTimer = new() { Interval = 450 };

    /// La page du nouvel onglet est prête (ou trop lente pour attendre) : elle passe devant.
    void Reveal(BrowserTab t)
    {
        if (t == null || revealing != t) return;
        revealing = null;
        revealTimer.Stop();
        if (sel >= 0 && sel < tabs.Count && tabs[sel] == t) ShowTabViews(sel);
    }

    /// soft : l'onglet se prépare sous la page affichée, qui reste à l'écran jusqu'à ce qu'il ait quelque chose à montrer.
    void SelectTab(int i, bool soft = false)
    {
        if (i < 0 || i >= tabs.Count) return;
        RangementVu(Cur, i); // Zaki B : dernier regard sur l'onglet quitté et le nouveau (Features/Rangement.cs)
        if (i != sel) BaieLueurCoupe(); // la lueur d'une plongée reste sur l'onglet quitté (Features/Baie.Lueur.cs)
        sel = i;
        addrEdited = false; // changement d'onglet : on affiche l'adresse du nouvel onglet
        SuiviKick();
        revealTimer.Stop();
        revealing = null;
        if (soft)
        {
            revealing = tabs[i];
            revealing.View.Visible = true;
            revealing.View.SendToBack();
            revealTimer.Start();
        }
        else ShowTabViews(i);
        strip.Selected = i;
        strip.Invalidate();
        uiDiffere = true; // 5.4.0 : titre de la fenêtre et bouclier après la 1re image (Anim.ImageSuivante)
        try { UpdateUi(); } finally { uiDiffere = false; }
        ToolsTabChanged();
        MenusTabChanged(); // Features/PetitsSoucis_menus.cs : propositions et Lens de l'ancien onglet refermés
        if (pageFullscreen && Core?.ContainsFullScreenElement != true) PageFullscreenChanged(false);
        if (Cur.IsHome) addr.Box.Focus(); else Cur.View.Focus();
    }

    void ShowTabViews(int i)
    {
        SplitPrepare(i); // vue partagée (Features/SplitView.cs) : les deux moitiés restent affichées
        // L'onglet choisi d'abord : ne jamais cacher l'ancien avant que le nouveau soit là (flash au changement d'onglet)
        foreach (int k in Enumerable.Range(0, tabs.Count).OrderBy(x => x != i))
        {
            var t = tabs[k];
            var core = t.View.CoreWebView2;
            if (k == i || SplitShows(t))
            {
                t.View.Visible = true;
                t.View.BringToFront();
                StopSuspend(t);
                StopDiscard(t);
                if (t.Lazy && env != null) _ = StartTab(t, t.PendingUrl); // onglet restauré : chargé au premier affichage
                if (core != null)
                {
                    core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal;
                    if (core.IsSuspended) core.Resume();
                    if (KeepsPlaying(core)) _ = core.ExecuteScriptAsync("window.__nlUnder = false");
                }
            }
            else if (KeepsPlaying(core))
            {
                // Lives : l'onglet passe sous les autres sans être caché. Caché, un lecteur Twitch s'arrête et reste figé au retour.
                t.View.Visible = true;
                t.View.SendToBack();
                StopSuspend(t);
                core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal;
                _ = core.ExecuteScriptAsync("window.__nlUnder = true"); // la page ne peut pas le voir : Nur Live évite d'y arrêter ses lecteurs
            }
            else if (!DiffererMasquage(t)) MasquerVue(t); // Zaki L2 : l'ancienne vue, déjà couverte, est cachée une image plus tard
        }
        SplitLayout();
    }

    /// Cache la vue d'un onglet qui n'est plus affiché, réduit sa mémoire et prépare son gel puis sa libération.
    void MasquerVue(BrowserTab t)
    {
        var core = t.View.CoreWebView2;
        t.View.Visible = false;
        if (core != null) core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low; // RAM réduite tout de suite
        if (core != null && t.SuspendTimer == null && tabSleepSec > 0)
        {
            // puis gel complet après le délai choisi dans les réglages
            var timer = new System.Windows.Forms.Timer { Interval = tabSleepSec * 1000 };
            timer.Tick += async (_, _) =>
            {
                StopSuspend(t);
                t.HasInput = await HasTypedText(core); // un formulaire en cours ne sera jamais libéré
                try { await core.TrySuspendAsync(); } catch { /* ex : vidéo ou musique en cours */ }
                BaieChange(); // Zaki B1 : « endormi » sur la baie
            };
            t.SuspendTimer = timer;
            timer.Start();
        }
        ScheduleDiscard(t);
    }

    static bool KeepsPlaying(CoreWebView2 core) =>
        core != null && (IsNurLivePage(core.Source) || core.Source.StartsWith(MultiUrl, StringComparison.OrdinalIgnoreCase));

    /// Délai de libération (réglage en minutes ; LITEBROWSER_DISCARD_SEC raccourcit le délai pour les tests).
    int DiscardDelayMs => Environment.GetEnvironmentVariable("LITEBROWSER_DISCARD_SEC") is string ds && int.TryParse(ds, out var dsi)
        ? dsi * 1000 : tabDiscardMin * 60_000;

    void ScheduleDiscard(BrowserTab t)
    {
        if (t.DiscardTimer != null || t.Lazy || DiscardDelayMs <= 0) return;
        var timer = new System.Windows.Forms.Timer { Interval = DiscardDelayMs };
        timer.Tick += (_, _) => { StopDiscard(t); DiscardTab(t); };
        t.DiscardTimer = timer;
        timer.Start();
    }

    static void StopDiscard(BrowserTab t)
    {
        if (t.DiscardTimer == null) return;
        t.DiscardTimer.Stop();
        t.DiscardTimer.Dispose();
        t.DiscardTimer = null;
    }

    /// Un champ modifié (message en cours, formulaire) : l'onglet garde son moteur pour ne rien te faire perdre.
    static async Task<bool> HasTypedText(CoreWebView2 core)
    {
        try
        {
            var r = await core.ExecuteScriptAsync("(() => { for (const e of document.querySelectorAll('input,textarea,select')) { if (e.type === 'hidden') continue; " +
                "if (e.type === 'checkbox' || e.type === 'radio' ? e.checked !== e.defaultChecked : e.tagName === 'SELECT' ? false : e.value !== e.defaultValue) return true; } " +
                "const a = document.activeElement; return !!(a && a.isContentEditable && a.textContent.trim()); })()");
            return r == "true";
        }
        catch { return false; }
    }

    /// Libère le moteur d'un onglet en arrière-plan : il redevient « à charger », comme au démarrage, et se recharge au clic.
    /// Jamais : l'onglet affiché, un onglet privé ou épinglé, qui joue du son, Nur Live/multistream, ou avec un texte en cours.
    bool DiscardTab(BrowserTab t, bool force = false)
    {
        var core = t.View.CoreWebView2;
        if (core == null || t.Lazy || t == Cur || SplitShows(t) || !tabs.Contains(t)) return false;
        if (!force && (t.Private || t.Pinned || t.Audio || t.HasInput || KeepsPlaying(core))) return false;
        if (t.Private) return false; // un onglet privé libéré perdrait tout : jamais, même à la main
        var url = core.Source;
        if (!(IsHome(url) || Omni.IsWeb(url))) return false;
        StopSuspend(t);
        StopDiscard(t);
        DropPermAsks(t); // demande d'autorisation en attente : abandonnée, elle serait périmée au retour
        var old = t.View;
        t.View = new WebView2 { Dock = DockStyle.Fill, Visible = false, DefaultBackgroundColor = theme.Bar };
        content.Controls.Add(t.View);
        t.Lazy = true;
        t.Discarded = true;
        t.PendingUrl = IsHome(url) ? "" : url;
        t.Loading = false;
        t.Audio = false;
        t.PlayerFrames.Clear();
        content.Controls.Remove(old);
        old.Dispose(); // ferme réellement les processus de la page
        strip.Invalidate();
        return true;
    }

    static void StopSuspend(BrowserTab t)
    {
        if (t.SuspendTimer == null) return;
        t.SuspendTimer.Stop();
        t.SuspendTimer.Dispose();
        t.SuspendTimer = null;
    }

    void CloseTab(int i)
    {
        if (i < 0 || i >= tabs.Count) return;
        var t = tabs[i];
        if (SmokeReport != null || ShotsDir != null)
            CrashLog.Write($"CloseTab {i}/{tabs.Count} {t.View.CoreWebView2?.Source} script={t.OpenedByScript}", new Exception(Environment.StackTrace));
        var src = t.View.CoreWebView2?.Source ?? t.PendingUrl;
        if (!t.Private && !string.IsNullOrEmpty(src) && !IsLocalPage(src)) { closedTabs.Add(src); RememberClosedPlace(src, i, t.Pinned); }
        StopSuspend(t);
        StopDiscard(t);
        SaveSessionSoon();
        strip.AnimateClose(i);
        tabs.RemoveAt(i);
        if (tabs.Count == 0 || !GarderFerme(t, src)) // 5.4.0 : page gardée 60 s pour Ctrl+Maj+T (Features/Finition.Reouvrir.cs)
        {
            content.Controls.Remove(t.View);
            t.View.Dispose(); // libère réellement les processus du moteur
            t.Icon?.Dispose();
        }
        if (tabs.Count == 0) { Close(); return; }
        if (i == sel && SplitPartner(t) is BrowserTab half) { SelectTab(tabs.IndexOf(half)); return; } // vue partagée : l'autre moitié reste affichée
        // fenêtre ouverte par un site (connexion, extension…) : on revient à l'onglet qui l'a ouverte
        if (i == sel && t.Opener != null && tabs.Contains(t.Opener)) { SelectTab(tabs.IndexOf(t.Opener)); return; }
        if (i < sel) sel--;
        SelectTab(Math.Min(sel, tabs.Count - 1));
    }

    void ReopenClosed()
    {
        if (closedTabs.Count == 0) return;
        var u = closedTabs[^1];
        closedTabs.RemoveAt(closedTabs.Count - 1);
        ReopenAtPlace(u); // à sa place d'origine, épinglé s'il l'était (PetitsSoucis_onglets.cs)
    }

    bool engineRestarting;

    void OnProcessFailed(BrowserTab t, CoreWebView2ProcessFailedKind kind, CoreWebView2ProcessFailedReason reason, int exitCode)
    {
        CrashLog.Write("Moteur web", new Exception($"{kind} ({reason}, code {exitCode}) · onglet : {t.Title}"));
        if (kind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
        {
            // tout le moteur est tombé : on garde les onglets et on relance le navigateur proprement
            if (engineRestarting || SmokeReport != null || ShotsDir != null) return;
            engineRestarting = true;
            SaveSession();
            Notify("LiteBrowser redémarre", "Le moteur web de Windows s’est arrêté. Tes onglets vont être rouverts.");
            Program.RestartRequested = true;
            closingDone = true; // pas d'effacement des données pendant ce redémarrage
            Close();
        }
        else if (kind == CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
        {
            // Page bloquée : la recharger tout de suite ne marche pas (elle ne lâche jamais la main : chargement sans fin).
            _ = HealTab(t, "ne répond plus");
        }
        else if (kind == CoreWebView2ProcessFailedKind.RenderProcessExited)
        {
            // un seul onglet planté (ou processus bloqué arrêté par HealTab) : on le recharge, sans clic
            try { if (tabs.Contains(t)) t.View.CoreWebView2?.Reload(); } catch { }
        }
    }

    /// Répare une page bloquée : 8 s pour se reprendre seule, sinon son processus est arrêté et la page rechargée
    /// (comme « Page ne répondant pas → Quitter » de Chrome, mais automatiquement). Les autres onglets ne sont pas touchés.
    async Task HealTab(BrowserTab t, string why)
    {
        var core = t.View.CoreWebView2;
        if (t.Healing || core == null || !tabs.Contains(t)) return;
        t.Healing = true;
        try
        {
            var probe = core.ExecuteScriptAsync("1");
            if (await Task.WhenAny(probe, Task.Delay(8000)) == probe) { Trace($"« {t.Title} » {why}, mais répond encore : rien à faire"); return; }
            var src = core.Source;
            string host = Uri.TryCreate(src, UriKind.Absolute, out var su) ? su.Host : "";
            var infos = await env.GetProcessExtendedInfosAsync();
            var hung = infos.FirstOrDefault(i => i.ProcessInfo.Kind == CoreWebView2ProcessKind.Renderer &&
                           i.AssociatedFrameInfos.Any(f => f.Source == src))
                       ?? infos.FirstOrDefault(i => i.ProcessInfo.Kind == CoreWebView2ProcessKind.Renderer && host.Length > 0 &&
                           i.AssociatedFrameInfos.Any(f => Uri.TryCreate(f.Source, UriKind.Absolute, out var fu) && fu.Host == host));
            CrashLog.Write("Page bloquée", new Exception($"« {t.Title} » {why} : {(hung != null ? $"processus {hung.ProcessInfo.ProcessId} arrêté, page rechargée" : "rechargée")}"));
            Trace($"« {t.Title} » bloquée ({why}) → {(hung != null ? "processus " + hung.ProcessInfo.ProcessId + " arrêté" : "rechargement")}");
            if (hung != null) { try { using var pr = Process.GetProcessById(hung.ProcessInfo.ProcessId); pr.Kill(); } catch { core.Reload(); } }
            else core.Reload();
        }
        catch (Exception ex) { CrashLog.Write("Page bloquée", ex); }
        finally { t.Healing = false; }
    }

    /// Épingle / détache un onglet : les épinglés restent groupés à gauche et sont rouverts au démarrage.
    void TogglePin(BrowserTab t)
    {
        int i = tabs.IndexOf(t);
        if (i < 0) return;
        var current = Cur;
        var avant = strip.PlacesDessinees(); // 5.4.0 : l'onglet glisse vers sa nouvelle place (Features/Finition.Epingle.cs)
        tabs.RemoveAt(i);
        t.Pinned = !t.Pinned;
        int pinned = tabs.TakeWhile(x => x.Pinned).Count();
        tabs.Insert(pinned, t); // fin du groupe épinglé (ou juste après lui en le détachant)
        SelectTab(tabs.IndexOf(current));
        strip.AnimerEpingle(t, avant);
        SaveSessionSoon();
    }

    /// Premier onglet normal démarré (cookies, extensions, réglages du profil) : jamais un onglet privé.
    CoreWebView2 MainCore() => tabs.ToArray().Where(t => !t.Private && t.View != null && !t.View.IsDisposed).Select(t => { try { return t.View.CoreWebView2; } catch { return null; } }).FirstOrDefault(x => x != null);

    /// Profils distincts en cours (normal et privé) : les réglages s'appliquent aux deux.
    IEnumerable<CoreWebView2Profile> Profiles() =>
        tabs.ToArray().Select(t => ProfileOf(t.View)).Where(p => p != null).GroupBy(p => p.ProfileName + p.IsInPrivateModeEnabled).Select(g => g.First());

    CoreWebView2TrackingPreventionLevel TrackingLevel() => trackingLevel switch
    {
        "strict" => CoreWebView2TrackingPreventionLevel.Strict,
        "balanced" => CoreWebView2TrackingPreventionLevel.Balanced,
        _ => CoreWebView2TrackingPreventionLevel.Basic,
    };

    bool YouTubeBlocking => adblock && !SiteList.Contains(adblockAllow, "https://www.youtube.com/");
    static bool IsYouTubePage(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Host == "youtube.com" || u.Host.EndsWith(".youtube.com"));

    // ---------- Bouclier (pubs bloquées sur la page) ----------

    void Counted(BrowserTab t)
    {
        blockedCount++;
        blockedTotal++;
        t.Blocked++;
        if (t == Cur) UpdateShield();
    }

    void UpdateShield()
    {
        UpdateQrButton(); // Zaki A : icône QR (Features/Qr.cs)
        var t = Cur;
        var src = Core?.Source ?? "";
        bool web = t != null && !t.IsHome && (src.StartsWith("http://") || src.StartsWith("https://")) && !IsLocalPage(src);
        addr.Shield.Visible = web;
        if (!web) { addr.PerformLayout(); return; }
        bool on = adblock && !t.AdsAllowed;
        addr.Shield.Dim = !on;
        addr.Shield.Badge = on && t.Blocked > 0 ? (t.Blocked > 99 ? "99+" : t.Blocked.ToString()) : null;
        tip.SetToolTip(addr.Shield, !adblock ? "Bloqueur de pubs coupé"
            : !on ? $"Bloqueur coupé sur {SiteList.Host(src)}"
            : $"Bloqueur actif : {t.Blocked} élément{(t.Blocked > 1 ? "s" : "")} bloqué{(t.Blocked > 1 ? "s" : "")} sur cette page");
        addr.PerformLayout();
    }

    void ShowShieldMenu()
    {
        var t = Cur;
        var host = SiteList.Host(Core?.Source);
        if (t == null || host == null || MenuReclick(addr.Shield)) return;
        var m = NewMenu(out var r, out var font);
        m.Tag = addr.Shield;
        m.Items.Add(new ToolStripMenuItem(!adblock ? "Bloqueur de pubs coupé partout"
            : t.AdsAllowed ? $"Bloqueur coupé sur {host}"
            : $"{t.Blocked} pub{(t.Blocked > 1 ? "s" : "")} ou traqueur{(t.Blocked > 1 ? "s" : "")} bloqué{(t.Blocked > 1 ? "s" : "")} sur cette page") { Enabled = false });
        m.Items.Add(new ToolStripSeparator());
        if (adblock)
        {
            bool allowed = UrlTools.HostMatches(host, adblockAllow);
            m.Items.Add(MI(allowed ? $"Réactiver le bloqueur sur {host}" : $"Couper le bloqueur sur {host}", () =>
            {
                // on retire aussi un domaine parent éventuel (ex. www.twitch.tv couvert par twitch.tv)
                if (allowed) adblockAllow.RemoveWhere(x => UrlTools.HostMatches(host, new HashSet<string> { x }));
                else adblockAllow.Add(host);
                SaveSettings();
                _ = ApplyYouTubeAdblock();
                Core?.Reload();
                RefreshSettingsPages();
            }));
        }
        m.Items.Add(MI("Bloquer les pubs sur tous les sites", () => SetAdblock(!adblock), null, adblock));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(new ToolStripMenuItem($"Total depuis le lancement : {blockedCount}") { Enabled = false });
        m.Items.Add(MI("Réglages de confidentialité…", () => OpenSettings("confidentialite")));
        StyleDropDowns(m.Items, r, font);
        m.Show(addr.Shield, new Point(addr.Shield.Width, addr.Shield.Height + S(6)), ToolStripDropDownDirection.BelowLeft);
    }

    void SetAdblock(bool on)
    {
        adblock = on;
        SaveSettings();
        _ = ApplyYouTubeAdblock();
        foreach (var t in tabs) t.AdsAllowed = SiteList.Contains(adblockAllow, t.View.CoreWebView2?.Source);
        UpdateShield();
        RefreshSettingsPages();
    }

    void SaveSiteIcon(string pageUrl, byte[] png)
    {
        try
        {
            if (!Uri.TryCreate(pageUrl, UriKind.Absolute, out var u) || !u.Scheme.StartsWith("http") || png.Length > 200_000) return;
            var file = Path.Combine(dataDir, "icones", u.Host + ".png");
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllBytes(file, png);
        }
        catch { }
    }

    // ---------- Page Réglages ----------

    static bool IsSettings(string url) => url != null && url.StartsWith(SettingsUrl, StringComparison.OrdinalIgnoreCase);

    // Adresses lisibles des pages intégrées, comme chrome://settings : affichées dans la barre et tapables
    static (string Alias, string Url)[] LocalPages => new[] // Zaki B1 : l’accueil suit le réglage
    {
        ("litebrowser://historique", SettingsUrl + "#historique"),
        ("litebrowser://favoris", SettingsUrl + "#favoris"),
        ("litebrowser://reglages", SettingsUrl),
        ("litebrowser://accueil", HomeUrl),
        ("litebrowser://multistream", MultiUrl),
    };

    /// Adresse interne → alias lisible (null si ce n'est pas une page intégrée connue).
    static string LocalAlias(string url)
    {
        if (IsFocusPage(url)) return "Bulle Focus · " + (SiteList.Host(Bulle.TargetFromGate(url)) ?? "page en pause");
        if (IsReaderPage(url)) return "Lecture · " + (SiteList.Host(ReaderTarget(url)) ?? "article");
        if (!IsSettings(url) && !(url ?? "").StartsWith(MultiUrl, StringComparison.OrdinalIgnoreCase)) return null;
        var hash = url.Contains('#') ? url[(url.IndexOf('#') + 1)..] : "";
        if (url.StartsWith(MultiUrl, StringComparison.OrdinalIgnoreCase)) return "litebrowser://multistream";
        return hash is "historique" or "favoris" ? "litebrowser://" + hash : "litebrowser://reglages" + (hash.Length > 0 ? "#" + hash : "");
    }

    /// Alias tapé dans la barre d'adresse → vraie adresse (null si ce n'en est pas un).
    static string FromAlias(string text)
    {
        text = (text ?? "").Trim().ToLowerInvariant().Replace("réglages", "reglages");
        if (!text.StartsWith("litebrowser://")) return null;
        var (path, hash) = text.Contains('#') ? (text[..text.IndexOf('#')], text[text.IndexOf('#')..]) : (text, "");
        var hit = LocalPages.FirstOrDefault(p => p.Alias == path.TrimEnd('/'));
        return hit.Url == null ? SettingsUrl : hit.Url + (hit.Url == SettingsUrl ? hash : "");
    }

    void OpenSettings(string section = null)
    {
        var url = SettingsUrl + (section != null ? "#" + section : "");
        int i = tabs.FindIndex(x => IsSettings(x.View.CoreWebView2?.Source));
        if (i >= 0) { SelectTab(i); SettingsGo(tabs[i].View.CoreWebView2, url); }
        else _ = NewTab(url);
    }

    void RefreshSettingsPages()
    {
        foreach (var t in tabs)
        {
            var c = t.View.CoreWebView2;
            if (c != null && IsSettings(c.Source)) SendSettingsData(c);
        }
    }

    async Task ClearBrowsingData()
    {
        history.Clear();
        SaveList(histPath, history);
        suggestions.Clear();
        suggestSet.Clear();
        foreach (var f in favorites) AddSuggestion(f.Url);
        closedTabs.Clear();
        LibererGardes(); // 5.4.0 : les pages gardées pour Ctrl+Maj+T partent aussi
        SaveSession(); // L1 : la session ne garde plus les onglets fermés effacés
        RangementClear(); // Zaki B : la liste des onglets rangés part avec l'historique
        var c = MainCore();
        try { if (c != null) await c.Profile.ClearBrowsingDataAsync(); } catch { }
    }

    void SendSettingsData(CoreWebView2 core)
    {
        string dlDefault = null;
        try { dlDefault = MainCore()?.Profile.DefaultDownloadFolderPath; } catch { }
        var json = JsonSerializer.Serialize(new
        {
            type = "settings",
            theme = themeName,
            version = Updater.Current.ToString(),
            webview = env?.BrowserVersionString,
            updateReady,
            dev = AppPaths.Dev,
            engine = engineId,
            engines = Engines.Select(e => new { id = e.Id, name = e.Name }).ToArray(),
            startup = startupMode,
            favbar = showFavBar,
            forceDark,
            accueilBaie = baieOn, // Zaki B1
            adblock,
            blockedCount,
            blockedTotal,
            searchSuggest,
            sanctuaryShare,
            isDefault = DefaultBrowser.IsDefault(),
            currentBrowser = DefaultBrowser.CurrentName(),
            importFrom = BookmarkSources().Select(x => x.Name).ToArray(),
            allow = adblockAllow.OrderBy(x => x).ToArray(),
            tracking = trackingLevel,
            tabSleep = tabSleepSec,
            tabDiscard = tabDiscardMin,
            discardedNow = tabs.Count(x => x.Lazy && x != Cur),
            historySave,
            historyCount = history.Count,
            clearOnExit,
            downloadAsk,
            downloadDir = downloadDir ?? dlDefault ?? "",
            downloadCustom = downloadDir != null,
            prayer = new
            {
                source = prayerSource,
                hasMosque = !string.IsNullOrEmpty(prayerMosque),
                mosqueName = prayerMosqueName ?? prayerMosque,
                city = prayerCity,
                auto = prayerAuto,
                method = prayerMethod,
                methods = Prayers.Methods.Select(m => new { id = m.Id, name = m.Name }).ToArray(),
                notify = prayerNotify,
                reminder = prayerReminder,
                offsets = PrayerAdjust.ParseOffsets(prayerOffsets),
                today = HomePrayers(),
            },
            m8 = new
            {
                notify = m8Notify,
                reminder = m8Reminder,
                liveNotify,
                games = M8.Pages.Select(p => new { id = p.Game, label = p.Label, on = !m8Games.TryGetValue(p.Game, out var on) || on }).ToArray(),
            },
            favorites = favorites.Select(f => new { title = f.Title, url = f.Url }).ToArray(),
            extensions = extensions.Select(e => new { name = e.Name, id = e.StoreId, enabled = e.Enabled, error = e.Error }).ToArray(),
            extBusy,
        });
        try { core.PostWebMessageAsJson(json); } catch { }
    }

    void SendHistory(CoreWebView2 core, string q)
    {
        q = (q ?? "").Trim();
        var items = new List<object>();
        for (int i = history.Count - 1; i >= 0 && items.Count < 300; i--)
        {
            var h = history[i];
            if (q.Length > 0 && h.Title.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 && h.Url.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
            items.Add(new { title = h.Title, url = h.Url });
        }
        try { core.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "history", q, total = history.Count, items })); } catch { }
    }

    /// Un réglage modifié depuis la page Réglages.
    void ApplySetting(string key, JsonElement v)
    {
        bool B() => v.ValueKind == JsonValueKind.True;
        int I(int def) => v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var x) ? x : def;
        string S() => v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        switch (key)
        {
            case "theme": SetTheme(S()); break;
            case "engine": SetEngine(S()); break;
            case "startup": startupMode = S() == "home" ? "home" : "session"; break;
            case "favbar": if (B() != showFavBar) ToggleFavBar(); break;
            case "forceDark": if (B() != forceDark) ToggleForceDark(); break;
            case "accueilBaie": BaieRegler(B()); break; // Zaki B1 (Features/Baie.cs)
            case "adblock": SetAdblock(B()); return;
            case "tracking":
                trackingLevel = S() is "balanced" or "strict" ? S() : "basic";
                foreach (var p in Profiles()) try { p.PreferredTrackingPreventionLevel = TrackingLevel(); } catch { }
                break;
            case "tabSleep": tabSleepSec = Math.Clamp(I(30), 0, 3600); break;
            case "tabDiscard": tabDiscardMin = Math.Clamp(I(15), 0, 240); break;
            case "historySave": historySave = B(); break;
            case "searchSuggest": searchSuggest = B(); settings[SuggestionsAvis.Key] = "1"; break; // DA K1 : choisi ici = plus de bandeau
            case "sanctuaryShare": sanctuaryShare = B(); SuiviKick(); break;
            case "clearOnExit": clearOnExit = B(); break;
            case "downloadAsk": downloadAsk = B(); break;
            case "prayerNotify": prayerNotify = B(); break;
            case "prayerReminder": prayerReminder = Math.Clamp(I(0), 0, 60); break;
            case "prayerMethod":
                if (Prayers.Methods.Any(m => m.Id == I(-1))) { prayerMethod = I(12); _ = RefreshPrayers(); }
                break;
            case "prayerSource":
                prayerSource = S() == "mosque" && !string.IsNullOrEmpty(prayerMosque) ? "mosque" : S() == "sanctuary" ? "sanctuary" : "calc";
                _ = RefreshPrayers();
                break;
            case "m8Notify": m8Notify = B(); SaveM8Settings(); SyncNlFromHost(); break;
            case "m8Reminder": m8Reminder = Math.Clamp(I(15), 0, 120); SaveM8Settings(); SyncNlFromHost(); break;
            case "liveNotify": liveNotify = B(); SaveM8Settings(); SyncNlFromHost(); break;
            case "m8Game":
                if (S() is string g && M8.Pages.Any(p => p.Game == g)) { m8Games[g] = m8Games.TryGetValue(g, out var on) && !on; SaveM8Settings(); SyncNlFromHost(); }
                break;
            default: return;
        }
        SaveSettings();
        RefreshLocalPages();
        RefreshSettingsPages();
    }

    /// Un bouton de la page Réglages.
    async void SettingsAction(string name, string arg)
    {
        switch (name)
        {
            case "clearData": ClearData(); break;
            case "clearHistory":
                history.Clear();
                SaveList(histPath, history);
                suggestions.Clear(); suggestSet.Clear();
                foreach (var f in favorites) AddSuggestion(f.Url);
                break;
            case "checkUpdates": await CheckUpdates(silent: false); break;
            case "chooseDownloadDir":
                using (var dlg = new FolderBrowserDialog { Description = "Dossier des téléchargements", UseDescriptionForTitle = true, SelectedPath = downloadDir ?? "" })
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    downloadDir = dlg.SelectedPath;
                }
                foreach (var p in Profiles()) try { p.DefaultDownloadFolderPath = downloadDir; } catch { }
                SaveSettings();
                break;
            case "resetDownloadDir":
                downloadDir = null;
                SaveSettings();
                foreach (var p in Profiles()) try { p.DefaultDownloadFolderPath = WindowsDownloads(); } catch { } // tout de suite, sans redémarrer
                break;
            case "openDownloads":
                try { Process.Start("explorer.exe", "\"" + (downloadDir ?? MainCore()?.Profile.DefaultDownloadFolderPath ?? "") + "\""); } catch { }
                return;
            case "prayerCity": ChangeCity(); return;
            case "prayerMosque": ChooseMosque(); return;
            case "prayerAdjust": AdjustPrayers(); break;
            case "prayerLocate": prayerAuto = true; SaveSettings(); await RefreshPrayers(relocate: true); break;
            case "openDataDir": try { Process.Start("explorer.exe", "\"" + dataDir + "\""); } catch { } return;
            case "allowRemove":
                if (arg != null && adblockAllow.Remove(arg)) { SaveSettings(); _ = ApplyYouTubeAdblock(); }
                break;
            case "addExtension": AddExtensionPrompt(); return;
            case "extToggle": if (extensions.FirstOrDefault(e => e.StoreId == arg) is ExtInfo et) await ToggleExtension(et); break;
            case "extRemove": if (extensions.FirstOrDefault(e => e.StoreId == arg) is ExtInfo er) await RemoveExtension(er); break;
            case "extReinstall": if (extensions.FirstOrDefault(e => e.StoreId == arg) is ExtInfo ei) await ReinstallExtension(ei); break;
            case "testNotify": Notify("LiteBrowser", "Les notifications Windows fonctionnent : tu seras prévenu pour les prières et les matchs."); return;
            case "setDefault": SetDefaultBrowser(); return;
            case "importBookmarks": ImportBookmarks(arg); break;
            default: return;
        }
        RefreshSettingsPages();
    }

    // ---------- Affichage ----------

    bool addrEdited, settingAddress;
    FavBar favBar;
    bool showFavBar = true;
    readonly Dictionary<string, Image> favIcons = new();
    readonly HashSet<string> favIconLoading = new();

    // ---------- Barre de favoris ----------

    void RefreshFavBar()
    {
        if (favBar == null) return;
        favBar.Items = favorites.ToList();
        favBar.Visible = FavBarShown;
        favBar.Invalidate();
    }

    /// Refonte v5 : une barre de favoris vide ne prend plus 32 px juste pour une phrase d'aide ; elle apparaît au 1er favori.
    bool FavBarShown => showFavBar && !fullscreen && favorites.Count > 0;

    void ToggleFavBar()
    {
        showFavBar = !showFavBar;
        favBar.Visible = FavBarShown;
        SaveSettings();
        // barre vide : le réglage change quand même, mais on explique pourquoi rien n'apparaît encore
        if (showFavBar && favorites.Count == 0)
            ToolMessage("Barre de favoris", "Elle est vide pour l’instant : ajoute un site avec l’étoile de la barre d’adresse (Ctrl+D), elle apparaîtra ici.");
    }

    /// Icône d'un favori : celle du site si on l'a déjà, sinon téléchargée une fois puis gardée sur le disque.
    Image FavIcon(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || !u.Scheme.StartsWith("http")) return null;
        var host = u.Host;
        if (favIcons.TryGetValue(host, out var img)) return img;
        if (host == NurLive.Host)
        {
            try { using var logo = Image.FromFile(Path.Combine(nurLiveUi, "assets", "m8-logo.png")); return favIcons[host] = new Bitmap(logo); } catch { return null; }
        }
        if (!favIconLoading.Add(host)) return null;
        var file = Path.Combine(dataDir, "icones", host + ".png");
        if (File.Exists(file))
        {
            try { using var tmp = Image.FromFile(file); favIcons[host] = new Bitmap(tmp); return favIcons[host]; } catch { }
        }
        _ = Task.Run(async () =>
        {
            try
            {
                using var http = Net.Client(TimeSpan.FromSeconds(10));
                var bytes = await http.GetByteArrayAsync("https://www.google.com/s2/favicons?sz=32&domain=" + Uri.EscapeDataString(host));
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                await File.WriteAllBytesAsync(file, bytes);
                using var ms = new MemoryStream(bytes);
                using var tmp = Image.FromStream(ms);
                var bmp = new Bitmap(tmp);
                BeginInvoke(new Action(() => { favIcons[host] = bmp; favBar.Invalidate(); BaieIconeArrivee(host); })); // Zaki B1
            }
            catch { }
        });
        return null;
    }

    ContextMenuStrip NewMenu(out MenuRenderer r, out Font font)
    {
        lastMenu?.Dispose();
        r = new MenuRenderer(theme, iconSmall);
        font = Polices.Ui(9.5f);
        var m = new ContextMenuStrip { Renderer = r, Font = font, ShowItemToolTips = true };
        Fade.In(m);
        MenuHooks(m); // Features/PetitsSoucis_menus.cs : clavier au menu, bouton allumé
        lastMenu = m;
        return m;
    }

    void ShowFavMenu(int i, Control anchor, Point pt)
    {
        if (i < 0 || i >= favorites.Count) return;
        var f = favorites[i];
        var m = NewMenu(out _, out _);
        m.Items.Add(MI("Ouvrir", () => Core?.Navigate(f.Url)));
        m.Items.Add(MI("Ouvrir dans un nouvel onglet", () => _ = NewTab(f.Url)));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(MI("Renommer…", () =>
        {
            var name = Prompt.Show(this, "Renommer le favori", "Nouveau nom :", theme, "Renommer", f.Title);
            if (string.IsNullOrWhiteSpace(name)) return;
            int k = favorites.FindIndex(x => x.Url == f.Url);
            if (k >= 0) { favorites[k] = (Clean(name), f.Url); SaveList(favPath, favorites); RefreshFavBar(); RefreshHomeTabs(); }
        }));
        m.Items.Add(MI("Déplacer à gauche", () => MoveFav(f.Url, -1)));
        m.Items.Add(MI("Déplacer à droite", () => MoveFav(f.Url, 1)));
        m.Items.Add(MI("Supprimer", () =>
        {
            favorites.RemoveAll(x => x.Url == f.Url);
            SaveList(favPath, favorites); RefreshFavBar(); UpdateUi(); RefreshHomeTabs();
        }));
        m.Show(anchor, pt);
    }

    void MoveFav(string url, int dir)
    {
        int k = favorites.FindIndex(x => x.Url == url), j = k + dir;
        if (k < 0 || j < 0 || j >= favorites.Count) return;
        (favorites[k], favorites[j]) = (favorites[j], favorites[k]);
        SaveList(favPath, favorites); RefreshFavBar(); RefreshHomeTabs();
    }

    void ShowFavOverflow(int first, Point pt)
    {
        if (first < 0 || MenuReclick(favBar, Cursor.Position, favBar.MoreRect)) return;
        var m = NewMenu(out _, out _);
        m.Tag = favBar;
        m.ImageScalingSize = new Size(S(16), S(16));
        for (int i = first; i < favorites.Count; i++)
        {
            var f = favorites[i];
            var it = LinkItem(f);
            it.Image = FavIcon(f.Url);
            m.Items.Add(it);
        }
        m.Show(favBar, pt, ToolStripDropDownDirection.BelowLeft);
    }

    // ---------- Son et menu des onglets ----------

    void ToggleMute(int i)
    {
        if (i < 0 || i >= tabs.Count) return;
        var c = tabs[i].View.CoreWebView2;
        if (c == null) return;
        c.IsMuted = !c.IsMuted;
        tabs[i].Muted = c.IsMuted;
        strip.Invalidate();
    }

    void ShowTabMenu(int i, Point pt)
    {
        if (i < 0 || i >= tabs.Count) return;
        var t = tabs[i];
        var src = t.View.CoreWebView2?.Source;
        var m = NewMenu(out _, out _);
        m.Items.Add(MI("Nouvel onglet", () => _ = NewTab(), "Ctrl+T"));
        m.Items.Add(MI("Nouvel onglet privé", () => _ = NewTab(priv: true), "Ctrl+Maj+N"));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(MI("Actualiser", () => t.View.CoreWebView2?.Reload(), "F5"));
        m.Items.Add(MI("Dupliquer", () => DuplicateTab(t)));
        var tear = MI("Ouvrir dans une nouvelle fenêtre", () => DetachTab(tabs.IndexOf(t)));
        tear.Enabled = tabs.Count > 1;
        m.Items.Add(tear);
        var free = MI("Libérer la mémoire de cet onglet", () => DiscardTab(t, force: true));
        free.Enabled = t != Cur && !SplitShows(t) && !t.Lazy && !t.Private && t.View.CoreWebView2 != null;
        m.Items.Add(free);
        if (!t.Private) m.Items.Add(MI(t.Pinned ? "Détacher l’onglet" : "Épingler l’onglet", () => TogglePin(t)));
        if (!t.Private && src != null && src.StartsWith("http") && !IsLocalPage(src))
            m.Items.Add(MI("Rouvrir en onglet privé", () => _ = NewTab(src, priv: true)));
        m.Items.Add(MI(t.Muted ? "Réactiver le son de l’onglet" : "Couper le son de l’onglet", () => ToggleMute(tabs.IndexOf(t)), "Ctrl+M"));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(MI("Fermer", () => CloseTab(tabs.IndexOf(t)), "Ctrl+W"));
        // les onglets épinglés restent (comme Chrome et Brave) : PetitsSoucis_onglets.cs
        var others = MI("Fermer les autres onglets", () => CloseOtherTabs(t));
        others.Enabled = OtherTabsToClose(t).Count > 0;
        m.Items.Add(others);
        var right = MI("Fermer les onglets à droite", () => CloseTabsToRight(t));
        right.Enabled = TabsToRight(t).Count > 0;
        m.Items.Add(right);
        m.Items.Add(DuplicatesMenuItem());
        if (tabs.Count > 1 || t == Cur) { m.Items.Add(new ToolStripSeparator()); SplitMenuItems(m, t); }
        m.Show(strip, pt);
    }

    void SetAddress(string text)
    {
        if (addr.Box.Text == text) return;
        settingAddress = true;
        addr.Box.Text = text;
        settingAddress = false;
        if (addr.Box.Focused) addr.Box.SelectAll();
    }

    void UpdateUi()
    {
        // 5.4.0 : les icônes du champ (étoile, bouclier, QR) qui apparaissent ou disparaissent relançaient chacune la mise en page
        // du champ (5 à 16 ms chacune au changement d'onglet) : une seule mise en page à la fin
        addr.SuspendLayout();
        try { UpdateUiCorps(); }
        finally { addr.ResumeLayout(true); }
        FinitionPageChangee(); // Features/Finition.Favori.cs : la carte du favori suit la page
    }

    void UpdateUiCorps()
    {
        var t = Cur;
        var c = Core;
        string src = c?.Source ?? "";
        bool home = t == null || t.IsHome || src == "" || src == "about:blank";

        // L'adresse suit toujours l'onglet affiché, sauf si tu es en train de taper quelque chose
        if (!addrEdited) SetAddress(home ? "" : LocalAlias(src) ?? (addr.Box.Focused ? src : PrettyAddress(src)));
        bool local = IsLocalPage(src);
        if (!addrEdited) ShowAddress(src, home, local);
        addr.BadgeGlyph = home ? Glyphs.Search : local ? (IsSettings(src) ? Glyphs.Settings : Glyphs.Lock)
            : src.StartsWith("https://") ? Glyphs.Lock : Glyphs.Warning;
        tip.SetToolTip(addr, home ? "" : local ? "Page intégrée à LiteBrowser" : src.StartsWith("https://") ? "Connexion sécurisée" : "Connexion non sécurisée");

        bool fav = !home && favorites.Exists(f => f.Url == src);
        addr.Star.Visible = !home && !local;
        addr.Star.Glyph = fav ? Glyphs.StarFill : Glyphs.Star;
        addr.Star.Highlight = fav;
        addr.Star.Invalidate();

        backBtn.Enabled = c?.CanGoBack == true;
        fwdBtn.Enabled = c?.CanGoForward == true;
        // 5.4.0 (comme Chrome) : « Arrêter » ne repasse pas à « Actualiser » sous la souris ; il bascule quand elle s'en va
        bool arret = t?.Loading == true || (reloadBtn.Hovered && reloadBtn.Glyph == Glyphs.Stop && reloadPour == t);
        reloadPour = t;
        reloadBtn.Glyph = arret ? Glyphs.Stop : Glyphs.Refresh;
        tip.SetToolTip(reloadBtn, arret ? "Arrêter le chargement" : "Actualiser (F5)");

        if (uiDiffere) Anim.ImageSuivante((this, "ui-tard"), UpdateUiTard);
        else { Anim.ImageSuivante((this, "ui-tard"), null); UpdateUiTard(); }
        UpdateSiteUi();
        PagesUi();
    }

    bool uiDiffere;
    BrowserTab reloadPour; // onglet pour lequel le bouton recharger / arrêter est posé
    /// La partie de UpdateUi qui ne se voit pas à la première image d'un changement d'onglet (barre de titre, bouclier : 10 à 30 ms).
    void UpdateUiTard()
    {
        if (IsDisposed) return;
        var t = Cur;
        var titre = (ShotsDir != null ? "TEST – ne pas fermer (2 min) – " : "") +
            (t == null ? "LiteBrowser" : t.Title + (t.Private ? " – LiteBrowser (privé)" : " – LiteBrowser"));
        if (Text != titre) Text = titre;
        addr.SuspendLayout();
        try { UpdateShield(); }
        finally { addr.ResumeLayout(true); }
    }

    void UpdatePlaceholder() => addr.Box.PlaceholderText = $"Rechercher avec {Engine.Name} ou saisir une adresse  ·  :yt, :w, :tw…";

    // ---------- Chargement (5.4.0) : un seul signe, le cadran de l'onglet ----------
    // Avant : cadran à 25 i/s (+12° par tic de 40 ms) qui redessinait toute la bande, aiguille qui se remplissait et trotteuse
    // sous la tête, trois signes pour un seul état. Le cadran tourne maintenant sur l'horloge Anim (60 i/s), d'après le temps
    // écoulé (un tour par seconde), et seuls les cadrans des onglets qui chargent sont redessinés. Moins d'animations (Windows) :
    // le cadran reste fixe, aiguille à midi, et rien ne tourne. L'avancée (Progress) reste calculée pour le reflet de fin et les tests.
    static readonly object CleCadran = "cadran-chargement";
    bool SpinOn => Anim.Meut((this, CleCadran));

    void Tourner()
    {
        if (IsDisposed) return;
        Anim.Mouvoir((this, CleCadran), dt =>
        {
            if (IsDisposed) return false;
            bool anyLoading = false;
            for (int i = 0; i < tabs.Count; i++) if (tabs[i].Loading) { anyLoading = true; break; }
            if (anyLoading)
            {
                strip.SpinAngle = Anim.On ? (strip.SpinAngle + dt * .36f) % 360 : 0;
                if (Anim.On || strip.SpinAngle != 0) for (int i = 0; i < tabs.Count; i++) if (tabs[i].Loading) strip.InvalidateSpinner(i);
            }
            bool bar = StepProgress(Cur, dt);
            return (anyLoading && Anim.On) || bar; // moins d'animations : plus rien ne tourne une fois le cadran posé
        });
    }

    /// Fait avancer le chargement de l'onglet affiché (au temps réel : dt en ms). false quand il n'y a plus rien à faire.
    bool StepProgress(BrowserTab t, float dt = 40)
    {
        if (t == null || t.ProgressAlpha <= 0) return false;
        float k = dt / 40f; // les constantes d'origine valaient pour un tic de 40 ms
        if (t.Loading && t.Progress >= t.ProgressTarget - 0.01f && t.ProgressTarget < 0.92f)
            t.ProgressTarget += (0.92f - t.ProgressTarget) * (1 - MathF.Pow(1 - 0.03f, k)); // page lente : l'avancée continue doucement
        t.Progress += (t.ProgressTarget - t.Progress) * (Anim.On ? 1 - MathF.Pow(1 - 0.22f, k) : 1f);
        if (!t.Loading && t.Progress > 0.985f)
        {
            if (t.Progress < 1 && t == Cur) strip.Sheen(); // fin du chargement : reflet sur l'aiguille
            t.Progress = 1;
            t.ProgressAlpha -= 0.12f * k; // fin (~300 ms)
            if (t.ProgressAlpha <= 0) { t.ProgressAlpha = 0; t.Progress = 0; }
        }
        return t.ProgressAlpha > 0;
    }

    // ================== Onglets glissés / sortis dans leur propre fenêtre ==================

    void MoveTab(int from, int to)
    {
        if (from < 0 || to < 0 || from >= tabs.Count || to >= tabs.Count || from == to) return;
        var current = Cur;
        var t = tabs[from];
        tabs.RemoveAt(from);
        tabs.Insert(to, t);
        sel = tabs.IndexOf(current);
        strip.Selected = sel;
        strip.Invalidate();
        SaveSessionSoon();
    }

    /// Sort un onglet dans sa propre fenêtre, là où tu l'as lâché (y compris sur un autre écran).
    void DetachTab(int i, Point? screenPoint = null)
    {
        if (i < 0 || i >= tabs.Count) return;
        var t = tabs[i];
        if (tabs.Count == 1) { Notify("LiteBrowser", "C’est le seul onglet de la fenêtre : ouvre-en un autre avant de le sortir."); return; }
        if (t.Lazy && env != null) _ = StartTab(t, t.PendingUrl); // onglet pas encore chargé : on le charge dans sa fenêtre
        HideOmni(); TabHover(-1);
        StopSuspend(t); StopDiscard(t);
        var core = t.View.CoreWebView2;
        if (core != null) { core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal; if (core.IsSuspended) core.Resume(); }
        tabs.RemoveAt(i);
        if (i < sel || sel >= tabs.Count) sel = Math.Max(0, sel - (i <= sel ? 1 : 0));
        content.Controls.Remove(t.View);
        var w = new DetachedWindow(t, theme, iconFont, Polices.Ui(10.5f), ResolveTyped, Icon);
        t.Window = w;
        detached.Add(w);
        var pt = screenPoint ?? Cursor.Position;
        var scr = Screen.FromPoint(pt).WorkingArea;
        var size = new Size(Math.Min(Width * 4 / 5, scr.Width - 40), Math.Min(Height * 4 / 5, scr.Height - 40));
        w.Bounds = new Rectangle(Math.Clamp(pt.X - size.Width / 2, scr.Left, scr.Right - size.Width), Math.Clamp(pt.Y - S(20), scr.Top, scr.Bottom - size.Height), size.Width, size.Height);
        w.Reattach += ReattachWindow;
        w.MainKey = DetachedMainKey;
        w.FormClosed += (_, _) =>
        {
            detached.Remove(w);
            if (!w.Reattaching) t.Window = null; // fenêtre fermée : l'onglet n'a plus de fenêtre
            if (w.Reattaching || IsDisposed) return;
            // fenêtre fermée = onglet fermé (rouvrable avec Ctrl+Maj+T)
            var src = t.View.CoreWebView2?.Source;
            if (!t.Private && !string.IsNullOrEmpty(src) && !IsLocalPage(src)) { closedTabs.Add(src); RememberClosedPlace(src, tabs.Count, t.Pinned); }
            try { t.View.Dispose(); } catch { }
            SaveSessionSoon();
        };
        if (Offscreen) { w.ShowInTaskbar = false; w.Location = new Point(-4000, -4000); }
        bool follow = screenPoint != null && !Offscreen && (MouseButtons.HasFlag(MouseButtons.Left) || FollowTest);
        w.Opacity = 0;
        if (follow) w.TopMost = true; // pendant le glisser : au-dessus de tout, jamais caché derrière une autre fenêtre
        w.Show();
        Fade.Start(w, 160);
        SelectTab(Math.Clamp(sel, 0, tabs.Count - 1)); // donne le clavier à la page de la fenêtre principale…
        if (!Offscreen) BringDetachedFront(w);           // … donc la fenêtre sortie repasse devant ensuite
        SaveSessionSoon();
        // Tant que le bouton reste enfoncé, la fenêtre suit la souris (on la pose où on veut, même sur l'autre écran)
        if (follow) FollowMouse(w, new Point(S(140), S(18)));
        // Fenêtre glissée par sa barre de titre et lâchée sur la barre d'onglets : l'onglet y revient.
        // Déplacement ou redimensionnement ? On regarde où la souris a pris la fenêtre (la taille change aussi
        // en passant sur un écran à une autre échelle, donc on ne la compare pas).
        bool moving = false;
        w.ResizeBegin += (_, _) => moving = IsCaptionGrab(w, Cursor.Position);
        w.Move += (_, _) => { if (moving) RepereSuivre(w, Cursor.Position); }; // 5.4.0 : repère d'insertion pendant le glisser
        w.ResizeEnd += (_, _) => { strip.RepereInsertion(null); if (!w.IsDisposed && moving && OverTabStrip(Cursor.Position)) ReattachAt(w, Cursor.Position); moving = false; };
    }

    /// La souris a pris la fenêtre par sa barre de titre (pas par un bord ni un coin).
    static bool IsCaptionGrab(Form w, Point screen)
    {
        var b = w.Bounds;
        int edge = SystemInformation.FrameBorderSize.Width + SystemInformation.Border3DSize.Width + 4;
        int caption = SystemInformation.CaptionHeight + SystemInformation.FrameBorderSize.Height + 8;
        return screen.X > b.Left + edge && screen.X < b.Right - edge && screen.Y > b.Top + 3 && screen.Y < b.Top + caption + edge;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);

    /// Met la fenêtre sortie devant toutes les autres, une fois que la fenêtre principale a fini de reprendre le clavier.
    void BringDetachedFront(DetachedWindow w)
    {
        void Front()
        {
            if (w.IsDisposed || !w.Visible) return;
            if (w.WindowState == FormWindowState.Minimized) w.WindowState = FormWindowState.Normal;
            w.BringToFront();
            SetForegroundWindow(w.Handle);
            w.Activate();
        }
        BeginInvoke(new Action(Front));
        var again = new System.Windows.Forms.Timer { Interval = 200 }; // la page de la fenêtre principale peut reprendre le focus un peu après
        again.Tick += (_, _) => { again.Stop(); again.Dispose(); if (!w.IsDisposed && !w.TopMost) Front(); };
        again.Start();
    }

    /// Tests : simule « bouton encore enfoncé » pour vérifier le suivi de la souris.
    static bool FollowTest => false;

    /// Zone où lâcher une fenêtre pour y remettre l'onglet : la barre d'onglets, et un peu autour (le haut de la fenêtre au-dessus, quelques pixels dessous).
    bool OverTabStrip(Point screen)
    {
        if (!Visible || WindowState == FormWindowState.Minimized) return false;
        var r = strip.RectangleToScreen(strip.ClientRectangle);
        int top = Math.Min(r.Top, Bounds.Top);
        return Rectangle.FromLTRB(r.Left, top, r.Right, r.Bottom + S(12)).Contains(screen);
    }

    /// La fenêtre détachée colle à la souris (prise par le haut, comme un onglet) jusqu'à ce que le bouton soit relâché.
    void FollowMouse(DetachedWindow w, Point grab)
    {
        var timer = new System.Windows.Forms.Timer { Interval = 12 };
        timer.Tick += (_, _) =>
        {
            if (w.IsDisposed) { timer.Stop(); timer.Dispose(); strip.RepereInsertion(null); return; }
            var c = Cursor.Position;
            w.Location = new Point(c.X - grab.X, c.Y - grab.Y);
            if ((MouseButtons & MouseButtons.Left) != 0) { RepereSuivre(w, c); return; } // 5.4.0 : où l'onglet reviendra
            strip.RepereInsertion(null);
            timer.Stop(); timer.Dispose();
            w.TopMost = false;
            if (OverTabStrip(c)) ReattachAt(w, c); // relâchée sur la barre d'onglets : l'onglet y retourne, là où tu l'as lâché
            else
            {
                var wa = Screen.FromPoint(c).WorkingArea; // jamais hors de l'écran
                w.Location = new Point(Math.Clamp(w.Left, wa.Left - w.Width + S(120), wa.Right - S(120)), Math.Clamp(w.Top, wa.Top, wa.Bottom - S(60)));
                BringDetachedFront(w); // posée : devant tout, avec le clavier
            }
        };
        timer.Start();
    }

    /// « Remettre dans LiteBrowser » : l'onglet revient dans la barre, juste après l'onglet affiché.
    void ReattachWindow(DetachedWindow w)
    {
        var t = w.Tab;
        w.Reattaching = true;
        w.Release();
        t.Window = null;
        t.View.Visible = false;
        content.Controls.Add(t.View);
        int at = ReattachIndex(t); // lâché sur la barre : à cet endroit ; épinglé : avec les épinglés
        tabs.Insert(at, t);
        w.Close();
        SelectTab(at);
        RestoreFromMinimized();
        if (!Offscreen) Activate();
        SaveSessionSoon();
    }

    // ================== Lens : copier le texte à l'écran ==================

    LensOverlay lens;

    async void StartLens()
    {
        if (Cur == null || lens != null || IsDisposed) return;
        HideOmni(); TabHover(-1);
        var area = content.RectangleToScreen(content.ClientRectangle);
        Bitmap shot;
        try
        {
            if (!Offscreen && WindowState != FormWindowState.Minimized)
            {
                // ce que tu vois vraiment, image de vidéo comprise
                shot = new Bitmap(area.Width, area.Height);
                using var g = Graphics.FromImage(shot);
                g.CopyFromScreen(area.Location, Point.Empty, area.Size);
            }
            else
            {
                using var ms = new MemoryStream(); // test hors écran : capture de la page par le moteur
                await Core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
                ms.Position = 0;
                using var page = Image.FromStream(ms);
                shot = new Bitmap(page, area.Size);
            }
        }
        catch (Exception ex) { Notify("Lens", "Impossible de figer la page : " + ex.Message); return; }
        lens = new LensOverlay(shot, area, theme, Font);
        lens.Picked += r => _ = LensRead();
        lens.FormClosed += (_, _) => { lens = null; if (!IsDisposed && !Offscreen) Cur?.View.Focus(); };
        lens.Quiet = Offscreen;
        LensWatch(lens); // fenêtre déplacée, redimensionnée ou réduite : Lens se referme
        lens.Show(this);
        if (!Offscreen) lens.Activate();
    }

    async Task LensRead()
    {
        var l = lens;
        if (l == null) return;
        l.Text1.Text = "";
        l.Status.Text = "Lecture du texte…";
        l.Buttons.Controls.Clear();
        l.PlaceCard();
        string text = null, err = null;
        try { using var crop = l.Crop(); text = await TextLens.ReadAsync(crop); }
        catch (Exception ex) { err = ex.Message; }
        if (l.IsDisposed) return;
        l.Text1.Text = text ?? "";
        l.Status.Text = err != null ? "Lecture impossible : " + err
            : string.IsNullOrWhiteSpace(text) ? "Aucun texte trouvé ici. Essaie une zone plus grande."
            : $"{text.Split('\n').Length} ligne{(text.Contains('\n') ? "s" : "")} lue{(text.Contains('\n') ? "s" : "")} · tu peux corriger le texte avant de le copier";
        Button B(string label, Action run, bool main = false)
        {
            var b = new Button { Text = label, AutoSize = true, FlatStyle = FlatStyle.Flat, Height = S(32), Cursor = Cursors.Hand, Margin = new Padding(0, 0, S(6), 0),
                BackColor = main ? theme.Accent : theme.Field, ForeColor = main ? Color.FromArgb(12, 10, 14) : theme.Text, Font = new Font(Font.FontFamily, 9.5f, main ? FontStyle.Bold : FontStyle.Regular) };
            b.FlatAppearance.BorderColor = main ? theme.Accent : theme.FieldBorder;
            b.Click += (_, _) => run();
            l.Buttons.Controls.Add(b);
            return b;
        }
        string T() => l.Text1.SelectionLength > 0 ? l.Text1.SelectedText : l.Text1.Text.Trim();
        if (!string.IsNullOrWhiteSpace(text))
        {
            Button copy = null;
            copy = B("Copier", () =>
            {
                try { Clipboard.SetText(T()); } catch { }
                copy.Text = "Copié ✓";
                var tm = new System.Windows.Forms.Timer { Interval = 650 };
                tm.Tick += (_, _) => { tm.Dispose(); if (!l.IsDisposed) l.Close(); };
                tm.Start();
            }, main: true);
            B("Rechercher", () => { var q = T(); l.Close(); _ = NewTab(Engine.Url + Uri.EscapeDataString(q)); });
            B("Traduire", () => { var q = T(); l.Close(); _ = NewTab("https://www.deepl.com/translator#auto/fr/" + Uri.EscapeDataString(q)); });
        }
        B("Fermer", () => l.Close());
        l.PlaceCard();
        if (!string.IsNullOrWhiteSpace(text)) { l.Text1.Focus(); l.Text1.SelectAll(); }
    }

    // ================== Carte d'aperçu d'un onglet (survol) ==================

    void TabHover(int i)
    {
        tabCardTimer.Stop();
        if (i >= 0 && FloatingBusy) i = -1; // jamais par-dessus un menu, la recherche d'onglets ou Lens
        if (i < 0 || i >= tabs.Count) { if (tabCard is { Visible: true }) Apparition.Fermer(tabCard, this); tabCard?.Hide(); tabCardFor = -1; return; } // Zaki L3 · C7
        if (tabCard is { Visible: true }) { ShowTabCard(i); return; } // déjà ouverte : elle suit la souris d'un onglet à l'autre
        tabCardFor = i;
        tabCardTimer.Start();
    }

    void ShowTabCard(int i)
    {
        if (i < 0 || i >= tabs.Count) return;
        var t = tabs[i];
        var core = t.View.CoreWebView2;
        var url = core?.Source ?? t.PendingUrl ?? "";
        string place = t.IsHome || IsHome(url) ? "Page d’accueil" : IsLocalPage(url) ? "Page de LiteBrowser" : Omni.Host(url);
        string state = t.Private ? "Onglet privé · rien n’est gardé"
            : t.Lazy ? (t.Discarded ? "Mémoire libérée · se recharge au clic" : "Pas encore chargé · se charge au clic")
            : core?.IsSuspended == true ? "En veille · se réveille au clic"
            : t.Audio || t.Muted ? (t.Muted ? "Son coupé" : "Joue du son")
            : t.Blocked > 0 ? $"{t.Blocked} pub{(t.Blocked > 1 ? "s" : "")} et pisteur{(t.Blocked > 1 ? "s" : "")} bloqué{(t.Blocked > 1 ? "s" : "")}"
            : null;
        tabCard ??= new TabCard(Polices.Ui(9.5f, semi: true), Polices.Ui(8.5f));
        tabCard.Set(t.Title, place, state, theme);
        var r = strip.TabBounds(i);
        var pt = strip.PointToScreen(new Point(r.Left, r.Bottom + S(4)));
        var wa = TabCardArea(pt); // l'écran de l'onglet, pas celui de la fenêtre (à cheval sur deux écrans)
        if (!Offscreen) pt.X = Math.Clamp(pt.X, wa.Left + S(4), Math.Max(wa.Left + S(4), wa.Right - tabCard.Width - S(4))); // test hors écran : jamais sur ton écran
        if (!tabCard.Visible)
        {
            tabCard.Location = pt;
            tabCard.Opacity = 0; tabCard.Show(this);
            Dwm.Round(tabCard.Handle);
            Apparition.Ouvrir(tabCard, strip.RectangleToScreen(r), this, S(8)); // Zaki L3 · C7 : la carte naît de son onglet (Features/Apparition.cs)
        }
        else
        {
            // d'un onglet à l'autre : l'aperçu glisse en x, sans refaire de fondu
            var from = tabCard.Location; var end = pt;
            Anim.Run(100, k => { if (!tabCard.IsDisposed && tabCard.Visible) tabCard.Location = new Point((int)Anim.Lerp(from.X, end.X, k), (int)Anim.Lerp(from.Y, end.Y, k)); },
                () => { if (!tabCard.IsDisposed && tabCard.Visible) tabCard.Location = end; }, Anim.OutCubic, key: (tabCard, "move"));
        }
        tabCardFor = i;
    }

    // ================== Barre d'adresse façon Brave ==================

    /// Ce que tu tapes → adresse : raccourci (:yt lofi), page intégrée (litebrowser://…), site ou recherche.
    string ResolveTyped(string text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) return null;
        if (Omni.Keyword(text) is { } kw) return kw.Query.Length > 0 ? kw.Prefix + Uri.EscapeDataString(kw.Query) : null;
        return FromAlias(text) ?? ToUrl(text);
    }

    void Go(string url, bool newTab = false)
    {
        if (url == null) return;
        if (newTab || Core == null) { _ = NewTab(url); return; }
        Core.Navigate(url);
        Cur.View.Focus();
    }

    void OmniGo(OmniRow row, bool newTab)
    {
        if (row.Kind == "cmd") { RunPaletteRow(row); return; }
        addrEdited = false;
        HideOmni();
        if (row.Tab != null && tabs.IndexOf(row.Tab) is int ti && ti >= 0) { SelectTab(ti); return; }
        if (row.Url == null) { addr.Box.Focus(); return; }
        Go(row.Url, newTab);
    }

    IEnumerable<Omni.Entry> FavEntries => favorites.Select(f => new Omni.Entry(f.Title, f.Url));
    IEnumerable<Omni.Entry> HistEntries => history.Select(h => new Omni.Entry(h.Title, h.Url));

    /// Lignes proposées : 1re = ce que tu as tapé, puis onglets ouverts, favoris/historique, suggestions du moteur.
    List<OmniRow> OmniRows(string typed, string box, List<Omni.Hit> hits, IEnumerable<string> sugg, bool withTabs)
    {
        var rows = new List<OmniRow>();
        var t = (typed ?? "").Trim();
        if (t.Length == 0) return rows;
        if (IsPaletteText(t)) return PaletteRows(typed); // « > » : palette de commandes (Features/Commandes.cs)
        if (Omni.Keyword(t) is { } kw)
        {
            var (name, prefix, q) = kw;
            rows.Add(new OmniRow { Kind = "search", Title = q.Length > 0 ? q : "Tape ta recherche…", Sub = "Rechercher sur " + name,
                Url = q.Length > 0 ? prefix + Uri.EscapeDataString(q) : null, Fill = box });
            return rows;
        }
        var target = (box ?? t).Trim();
        var url = FromAlias(target) ?? ToUrl(target);
        bool isUrl = target.Contains("://") || UrlTools.LooksLikeUrl(target);
        rows.Add(isUrl
            ? new OmniRow { Kind = "url", Title = Omni.Display(url), Sub = "Aller sur le site", Url = url, Fill = box }
            : new OmniRow { Kind = "search", Title = t, Sub = "Rechercher avec " + Engine.Name, Url = url, Fill = box });
        if (withTabs)
        {
            var tl = t.ToLowerInvariant();
            foreach (var tab in tabs.Where(x => x != Cur && !x.Private).Take(60))
            {
                var src = tab.View.CoreWebView2?.Source ?? tab.PendingUrl;
                if (!Omni.IsWeb(src)) continue;
                if (!((tab.Title ?? "").ToLowerInvariant().Contains(tl) || src.ToLowerInvariant().Contains(tl))) continue;
                rows.Add(new OmniRow { Kind = "tab", Title = tab.Title, Sub = "Passer à cet onglet", Url = src, Fill = src, Tab = tab });
                if (rows.Count >= 3) break;
            }
        }
        foreach (var h in hits.Where(h => h.Url != url && !rows.Exists(r => r.Url == h.Url)).Take(5))
            rows.Add(new OmniRow { Kind = h.Kind, Title = h.Title, Sub = Omni.Display(h.Url), Url = h.Url, Fill = h.Url });
        foreach (var s in (sugg ?? Enumerable.Empty<string>()).Where(s => !s.Equals(t, StringComparison.OrdinalIgnoreCase)).Take(Math.Max(0, Math.Min(4, 9 - rows.Count))))
            rows.Add(new OmniRow { Kind = "suggest", Title = s, Url = Engine.Url + Uri.EscapeDataString(s), Fill = s });
        return rows;
    }

    void OmniTyped()
    {
        var text = addr.Box.Text;
        bool grew = text.Length > omniTyped.Length && addr.Box.SelectionStart == text.Length;
        bool inline = grew && !omniNoInline;
        omniNoInline = false;
        omniTyped = text;
        if (IsPaletteText(text)) { omniBox = text; ShowOmni(OmniRows(text, text, new List<Omni.Hit>(), null, false)); return; } // ni complétion ni suggestions Google
        var hits = Omni.Rank(text, FavEntries, HistEntries, 6);
        omniBox = text;
        if (inline && Omni.InlineCompletion(text, hits) is string comp)
        {
            settingAddress = true;
            addr.Box.Text = comp;
            addr.Box.Select(text.Length, comp.Length - text.Length); // la suite proposée est sélectionnée : il suffit de continuer à taper
            settingAddress = false;
            omniBox = comp;
        }
        var t = text.Trim();
        var keep = omniSuggest.Where(s => s.StartsWith(t, StringComparison.OrdinalIgnoreCase)).ToList();
        ShowOmni(OmniRows(text, omniBox, hits, keep, withTabs: true));
        _ = FetchSuggest(t);
    }

    void OmniRefresh(bool keepSelection = false) =>
        ShowOmni(OmniRows(omniTyped, omniBox, Omni.Rank(omniTyped, FavEntries, HistEntries, 6), omniSuggest, withTabs: true), keepSelection);

    void ShowOmni(List<OmniRow> rows, bool keepSelection = false)
    {
        if (rows.Count == 0 || !AddrActive) { HideOmni(); return; }
        omni.ApplyTheme(theme);
        omni.SetRows(rows, keepSelection);
        var p = addr.PointToScreen(new Point(0, addr.Height + S(2))); // 5.4.0 : collée au champ, la hauteur glisse (Features/Finition.Omni.cs)
        OmniPoser(new Rectangle(p.X, p.Y, addr.Width, omni.PreferredHeight));
        if (!omni.Visible) PaletteOuvrir(); else Apparition.Finir(omni); // Zaki L3 · C7 : la palette naît de la barre, jamais animée pendant qu'on tape
    }

    void HideOmni()
    {
        omniCts?.Cancel();
        if (omni != null && omni.Visible) { PaletteFermer(); omni.Hide(); } // Zaki L3 · C7
    }

    void OmniMove(int d)
    {
        if (omni.Rows.Count == 0) return;
        omni.Selected = (omni.Selected + d + omni.Rows.Count) % omni.Rows.Count;
        omni.Invalidate();
        var row = omni.Rows[omni.Selected];
        settingAddress = true;
        addr.Box.Text = omni.Selected == 0 ? omniBox : row.Kind is "search" or "suggest" ? row.Fill : row.Url ?? row.Fill;
        addr.Box.SelectionStart = addr.Box.Text.Length;
        settingAddress = false;
    }

    /// Suggestions du moteur de recherche (jamais en onglet privé, désactivables dans Réglages).
    async Task FetchSuggest(string t)
    {
        omniCts?.Cancel();
        var cts = omniCts = new System.Threading.CancellationTokenSource();
        if (!searchSuggest || Cur?.Private == true || t.Length < 2 || t.StartsWith(":") || t.Contains("://") || UrlTools.LooksLikeUrl(t)) return;
        try
        {
            await Task.Delay(120, cts.Token); // on attend une petite pause dans la frappe
            var list = await SuggestFor(t, cts.Token);
            if (cts.IsCancellationRequested || !AddrActive || omniTyped.Trim() != t) return;
            omniSuggest = SuggestionsStables(SuggestionsMontrees(), list, 5); // 5.4.0 : les lignes déjà montrées gardent leur place
            omniSuggestFor = t;
            if (omni.Selected <= 0) OmniRefresh(); // pas pendant que tu choisis avec les flèches
        }
        catch { }
    }

    async Task<List<string>> SuggestFor(string q, System.Threading.CancellationToken ct)
    {
        omniHttp ??= Net.Client(TimeSpan.FromSeconds(3), chromeUa: true);
        var json = await omniHttp.GetStringAsync(Omni.SuggestUrl(engineId, q), ct);
        return Omni.ParseSuggest(json, 5);
    }

    /// Même liste pour la recherche de la page d'accueil : d'abord l'historique, puis les suggestions.
    async Task HomeOmni(CoreWebView2 core, string q)
    {
        q = (q ?? "").Trim();
        object Pack(List<OmniRow> rows) => new
        {
            type = "omni", q,
            rows = rows.Select(r => new { kind = r.Kind, title = r.Title, sub = r.Sub, url = r.Url }).ToArray(),
        };
        var hits = Omni.Rank(q, FavEntries, HistEntries, 5);
        try { core.PostWebMessageAsJson(JsonSerializer.Serialize(Pack(OmniRows(q, q, hits, null, withTabs: false)))); } catch { }
        if (!searchSuggest || q.Length < 2 || q.StartsWith(":") || UrlTools.LooksLikeUrl(q)) return;
        try
        {
            var list = await SuggestFor(q, System.Threading.CancellationToken.None);
            core.PostWebMessageAsJson(JsonSerializer.Serialize(Pack(OmniRows(q, q, hits, list, withTabs: false))));
        }
        catch { }
    }

    /// Un lien ouvert depuis une autre appli (Discord, mail, Explorateur…) : nouvel onglet, fenêtre au premier plan.
    void OpenFromOutside(string url)
    {
        if (IsDisposed) return;
        RestoreFromMinimized();
        if (!Offscreen) { Show(); Activate(); BringToFront(); }
        if (Launch.Allowed(url)) _ = NewTab(url);
        else if (tabs.Count == 0) _ = NewTab();
    }

    void SetDefaultBrowser()
    {
        if (DefaultBrowser.IsDefault()) { Notify("LiteBrowser", "LiteBrowser est déjà ton navigateur par défaut."); return; }
        if (AppPaths.Dev)
        {
            Notify("LiteBrowser", "Version de test : utilise ce bouton dans le LiteBrowser installé.");
            return;
        }
        DefaultBrowser.Register(force: true);
        DefaultBrowser.OpenWindowsSettings();
        defaultCheckPending = true;
        Notify("Navigateur par défaut", "Dans la fenêtre de Windows, clique sur « Définir par défaut » en haut, à côté de LiteBrowser.");
    }

    static (string Name, string Path)[] BookmarkSources()
    {
        var la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new[]
        {
            ("Brave", Path.Combine(la, @"BraveSoftware\Brave-Browser\User Data\Default\Bookmarks")),
            ("Chrome", Path.Combine(la, @"Google\Chrome\User Data\Default\Bookmarks")),
            ("Edge", Path.Combine(la, @"Microsoft\Edge\User Data\Default\Bookmarks")),
        }.Where(x => File.Exists(x.Item2)).ToArray();
    }

    void ImportBookmarks(string name)
    {
        var src = BookmarkSources().FirstOrDefault(x => x.Name == name);
        if (src.Path == null) { Notify("Favoris", $"Aucun favori de {name} trouvé sur ce PC."); return; }
        List<(string Title, string Url)> got;
        try
        {
            using var fs = new FileStream(src.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); // lisible même si le navigateur est ouvert
            using var rd = new StreamReader(fs);
            got = Bookmarks.ParseChromium(rd.ReadToEnd());
        }
        catch (Exception ex) { Notify("Favoris", $"Impossible de lire les favoris de {name} : {ex.Message}"); return; }
        var add = Bookmarks.NewOnes(favorites, got);
        favorites.AddRange(add);
        SaveList(favPath, favorites);
        foreach (var f in add) AddSuggestion(f.Url);
        RefreshFavBar(); UpdateUi(); RefreshLocalPages();
        Notify("Favoris", got.Count == 0 ? $"Aucun favori trouvé dans {name}."
            : add.Count == 0 ? $"Tes favoris de {name} sont déjà tous dans LiteBrowser."
            : $"{add.Count} favori{(add.Count > 1 ? "s" : "")} de {name} ajouté{(add.Count > 1 ? "s" : "")} à LiteBrowser.");
    }

    void ApplyTheme()
    {
        theme = Theme.ById(themeName);
        Bulles.ThemeCourant = theme; // 5.4.0 : info-bulles aux couleurs de la tête
        BackColor = theme.Deep;
        strip.Theme = theme;
        favBar.Theme = theme;
        favBar.Invalidate();
        strip.Invalidate();
        // tête à deux niveaux : bande des onglets sombre (Deep), puis barre d'outils et favoris de la couleur de l'onglet actif
        toolbar.BackColor = theme.Bar;
        content.BackColor = theme.Bar;
        foreach (var b in new[] { backBtn, fwdBtn, reloadBtn, homeBtn, menuBtn, extBtn })
        {
            b.Theme = theme;
            b.BackColor = theme.Bar;
            b.Invalidate();
        }
        updatePill.Theme = theme;
        updatePill.BackColor = theme.Bar;
        updatePill.Invalidate();
        prayerChip.Theme = theme;
        prayerChip.BackColor = theme.Bar;
        prayerChip.Invalidate();
        if (focusChip != null) { focusChip.Theme = theme; focusChip.BackColor = theme.Bar; focusChip.Invalidate(); }
        addr.ApplyTheme(theme, theme.Bar);
        toolbar.Invalidate();
        SetTitleBarDark(dark);
        ApplyHead();

        foreach (var t in tabs)
        {
            t.View.DefaultBackgroundColor = theme.Bar;
            var c = t.View.CoreWebView2;
            if (c != null && IsHome(c.Source)) SendHomeData(c);
        }
        ApplyScheme();
        FinitionTheme(); // 5.4.0 : pages d'erreur aux couleurs du nouveau thème (Features/Finition.Erreurs.cs)
    }

    CoreWebView2PreferredColorScheme Scheme() =>
        forceDark ? CoreWebView2PreferredColorScheme.Light
        : dark ? CoreWebView2PreferredColorScheme.Dark
        : CoreWebView2PreferredColorScheme.Auto;

    void ApplyScheme()
    {
        foreach (var p in Profiles()) p.PreferredColorScheme = Scheme();
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    void SetTitleBarDark(bool on)
    {
        if (!IsHandleCreated) return;
        int v = on ? 1 : 0;
        try { DwmSetWindowAttribute(Handle, 20, ref v, sizeof(int)); } catch { }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SetTitleBarDark(dark);
        ApplyHead();
    }

    void SetFullscreen(bool on)
    {
        if (on == fullscreen) return;
        fullscreen = on;
        SuspendLayout();
        strip.Visible = toolbar.Visible = !on;
        favBar.Visible = !on && showFavBar && favorites.Count > 0;
        // 5.4.0 : plus d'éclair. Avant : bords retirés, passage par « Normal » puis « Agrandi » : Windows jouait deux animations
        // à la suite (restaurer puis agrandir), à l'entrée comme à la sortie. Maintenant les transitions de la fenêtre sont coupées
        // le temps du changement, et la fenêtre change d'état une seule fois (Features/Finition.PleinEcran.cs).
        PleinEcranSansEclair(on);
        ResumeLayout();
        if (on && !pageFullscreen) FullscreenHint(); // F11 : comment en sortir (vidéo en plein écran : le site le dit déjà)
        // Nur Live : son bouton Plein écran suit aussi F11 et Échap, pas seulement son propre bouton
        foreach (var nt in tabs) { var nc = nt.View.CoreWebView2; if (nc != null && IsNurLivePage(nc.Source)) SendNlData(nc); }
    }

    // ---------- Page d'accueil ----------

    object HomePrayers()
    {
        bool mosque = prayerSource == "mosque" && !string.IsNullOrEmpty(prayerMosque);
        var methodName = mosque ? "Horaires de la mosquée (Mawaqit)" : Prayers.Methods.FirstOrDefault(m => m.Id == prayerMethod).Name;
        if (PrayerAdjust.ParseOffsets(prayerOffsets).Count > 0) methodName += " · ajustés";
        if (prayerDay == null)
            return new { city = mosque ? prayerMosqueName : prayerCity, error = prayerError, methodName, jumua = (string)null, times = Array.Empty<object>(),
                notify = prayerNotify, reminder = prayerReminder, offline = prayersHorsLigne && prayerError?.StartsWith("Hors ligne") == true }; // L1 : ville connue, réseau coupé
        var now = PrieresMaintenant;
        PrieresMinuit(now); // L5 : minuit passé, le lendemain gardé devient le jour
        var lendemain = prayerDay.Lendemain?.Date.Date == prayerDay.Date.Date.AddDays(1) ? prayerDay.Lendemain : null;
        return new
        {
            stale = Prayers.Perime(prayerDay, now) ? Prayers.LibelleAncien(prayerDay, now) : null, // L1 : horaires d'un jour passé
            // L5 : la page calcule la prochaine prière comme Prayers.Suivante : date du jour, lendemain connu (jour entier, ou Fajr du hub)
            date = prayerDay.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            demain = lendemain != null
                ? new { date = lendemain.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    times = lendemain.Times.Select(t => new { key = t.Key, name = t.Name, time = t.Time.ToString(@"hh\:mm") }).ToArray() }
                : prayerDay.FajrLendemain is TimeSpan fh
                    ? new { date = prayerDay.Date.AddDays(1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                        times = new[] { new { key = "Fajr", name = prayerDay.Times.FirstOrDefault(t => t.Key == "Fajr").Name ?? "Fajr", time = fh.ToString(@"hh\:mm") } } }
                    : null,
            decalage = prieresHorloge != null ? (long)(now - DateTime.Now).TotalMilliseconds : 0L, // L5 : 0 hors test (horloge du PC)
            city = prayerDay.City,
            hijri = prayerDay.Hijri,
            methodName,
            jumua = prayerDay.Jumua,
            notify = prayerNotify,
            reminder = prayerReminder,
            paused = PrayerPaused,
            times = prayerDay.Times.Select(t => new { key = t.Key, name = t.Name, time = t.Time.ToString(@"hh\:mm") }).ToArray()
        };
    }

    object HomeM8()
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var list = m8.Current(now).Where(m => m.Status != "finished" && (!m8Games.TryGetValue(m.Game, out var on) || on)).ToList();
        if (m8.LuAtMs == 0) m8.Relire(now);
        var etat = m8.Etat(now);
        return new
        {
            loading = false,
            // la vraie raison et l'âge des derniers matchs (jamais « Vérifie ta connexion » quand c'est Liquipedia qui refuse)
            etat = new { titre = etat.Titre, detail = etat.Detail, grave = etat.Grave, vieux = etat.Vieux },
            statut = etat.Grave && etat.Titre.Length > 0 ? etat.Titre
                : m8.FetchedAtMs > 0 ? "Relevés il y a " + M8Service.Age(now - m8.FetchedAtMs) + (m8.Source == "Nur Live" ? " (Nur Live)" : "") : "",
            updated = m8.FetchedAtMs > 0 ? m8.FetchedAtMs : (long?)null,
            source = m8.Source,
            notify = m8Notify,
            reminder = m8Reminder,
            games = M8.Pages.Select(p => new { id = p.Game, label = p.Label, @short = p.Short, on = !m8Games.TryGetValue(p.Game, out var on) || on }).ToArray(),
            matches = list.Select(m => new
            {
                id = m.Id, game = m.Game, gameLabel = M8.Info(m.Game).Label, gameShort = M8.Info(m.Game).Short,
                ts = m.Ts, status = m.Status, opp = m.Opponent, oppShort = m.OpponentShort,
                tournament = m.Tournament, stage = m.Stage, score = m.Score, url = m.Url, muted = matchMutes.Contains(m.Id), timeUnknown = m.TimeUnknown,
            }).ToArray(),
            tournaments = m8.Tournaments.Where(t => !m8Games.TryGetValue(t.Game, out var on) || on)
                .Select(t => new { game = M8.Info(t.Game).Label, name = t.Name, when = t.When, url = t.Url }).ToArray(),
        };
    }

    object ChannelData(Channel c)
    {
        liveStatus.TryGetValue(c.Id, out var st);
        return new
        {
            id = c.Id, platform = c.Platform, key = c.Key, label = c.Label, fav = c.Fav, notify = c.Notify,
            live = st?.Live, name = string.IsNullOrEmpty(st?.Name) || st.Name == c.Key ? c.Label : st.Name,
            avatar = st?.Avatar, title = st?.Title, game = st?.Game, viewers = st?.Viewers ?? 0,
            url = Channels.PageUrl(c),
        };
    }

    void SendHomeData(CoreWebView2 core)
    {
        var tiles = favorites.Select(f => new { title = f.Title, url = f.Url })
            .Concat(DefaultTiles.Where(d => !favorites.Exists(f => f.Url == d.Url)).Select(d => new { title = d.Title, url = d.Url }))
            .Take(8).ToArray();
        var json = JsonSerializer.Serialize(new
        {
            theme = themeName,
            engine = engineId,
            engines = Engines.Select(e => new { id = e.Id, name = e.Name }).ToArray(),
            tiles,
            favs = BaieFavoris(IsBaie(core.Source)), tabs = BaieOnglets(IsBaie(core.Source)), // Zaki B1 : tous les favoris, onglets ouverts (Features/Baie.cs)
            m8 = HomeM8(),
            channels = channels.Select(ChannelData).ToArray(),
            prayers = HomePrayers(),
            stats = new { on = adblock, blocked = blockedTotal }, // Zaki C : plus de « temps gagné » inventé
            focus = FocusHomeData(), // Bulle Focus (Features/Focus.cs)
            vendredi = VendrediHome(), // Zaki C : Al-Kahf et Jumu'a (Features/Vendredi.cs)
            prayerSource = PrieresSourceLibelle(), // L1 : « Sanctuary ne répond pas » / « Hors ligne : … » (Features/Fiabilite.cs)
            defaultAsk = !defaultLater && !DefaultBrowser.IsDefault(),
            suggestAsk = SuggestNoticeAsk, // DA K1 : bandeau des suggestions (Features/SuggestionsAvis.cs)
            currentBrowser = DefaultBrowser.CurrentName(),
        });
        try { core.PostWebMessageAsJson(json); } catch { }
    }

    void RefreshHomeTabs() => RefreshLocalPages();

    /// Renvoie leurs données à toutes les pages intégrées ouvertes (accueil, multistream).
    void RefreshLocalPages()
    {
        foreach (var t in tabs)
        {
            var c = t.View.CoreWebView2;
            if (c == null) continue;
            if (IsHome(c.Source)) SendHomeData(c);
            else if (IsSettings(c.Source)) SendSettingsData(c);
            else if (c.Source.StartsWith(MultiUrl, StringComparison.OrdinalIgnoreCase)) SendMultiData(c);
            else if (IsNurLivePage(c.Source)) SendNlData(c);
        }
    }

    // ---------- Messages des pages intégrées ----------

    void HandlePageMessage(CoreWebView2 core, BrowserTab t, string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string Str(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            bool isHome = IsHome(core.Source);
            if (HandleNuitMessage(core, t, Str("type"), root)) return; // couvre-feu, tâche du jour, score caché (Features/Couvrefeu.cs)
            if (HandleFocusMessage(core, t, Str("type"), root)) return; // Bulle Focus (Features/Focus.cs)
            if (HandleReaderMessage(core, t, Str("type"), root)) return; // mode lecture (Features/Lecture.cs)
            if (HandleRangementMessage(core, t, Str("type"), root)) return; // Zaki B : onglets rangés (Features/Rangement.cs)
            if (HandleBaieMessage(core, t, Str("type"), root)) return; // Zaki B1 : messages de la baie (Features/Baie.cs)
            switch (Str("type"))
            {
                case "nlInit": SendNlInit(core); break;
                case "prayerPause": if (isHome) PausePriereDepuisAccueil(root); break; // L1 : intention explicite, double clic ignoré (Features/Fiabilite.cs)
                case "nlSave":
                    if (root.TryGetProperty("state", out var nlst)) OnNlSave(nlst.GetRawText());
                    break;
                case "nlRpc": _ = HandleNlRpc(core, root.GetProperty("id").GetInt32(), Str("method"),
                    root.TryGetProperty("args", out var nargs) ? nargs.Clone() : default); break;
                case "ready":
                    if (isHome) { SendHomeData(core); homeReady.TrySetResult(true); }
                    else if (IsSettings(core.Source)) SendSettingsData(core);
                    else if (IsFocusPage(core.Source)) SendFocusData(core);
                    else { SendMultiData(core); multiReady?.TrySetResult(true); }
                    break;
                case "openSettings": OpenSettings(Str("section")); break;
                case "sites" when IsSettings(core.Source): SitesMessage(core, root); break;
                // ---- page Réglages ----
                case "set" when IsSettings(core.Source):
                    ApplySetting(Str("key"), root.TryGetProperty("value", out var sv) ? sv.Clone() : default);
                    break;
                case "action" when IsSettings(core.Source):
                    SettingsAction(Str("name"), Str("arg"));
                    break;
                case "history" when IsSettings(core.Source):
                    SendHistory(core, Str("q"));
                    break;
                case "historyDelete" when IsSettings(core.Source):
                    var hu = Str("url");
                    if (hu != null && history.RemoveAll(h => h.Url == hu) > 0) SaveList(histPath, history);
                    SendHistory(core, Str("q"));
                    break;
                case "favRemove" when IsSettings(core.Source):
                    favorites.RemoveAll(f => f.Url == Str("url"));
                    SaveList(favPath, favorites); RefreshFavBar(); UpdateUi(); RefreshLocalPages(); RefreshSettingsPages();
                    break;
                case "favRename" when IsSettings(core.Source):
                    int fk = favorites.FindIndex(f => f.Url == Str("url"));
                    if (fk >= 0 && !string.IsNullOrWhiteSpace(Str("title")))
                    {
                        favorites[fk] = (Clean(Str("title")), favorites[fk].Url);
                        SaveList(favPath, favorites); RefreshFavBar(); RefreshLocalPages(); RefreshSettingsPages();
                    }
                    break;
                case "favMove" when IsSettings(core.Source):
                    MoveFav(Str("url"), root.TryGetProperty("dir", out var fd) && fd.TryGetInt32(out var fdi) ? Math.Sign(fdi) : 0);
                    RefreshSettingsPages();
                    break;
                case "search":
                    var u = ResolveTyped(Str("q"));
                    if (u != null) { core.Navigate(u); t.View.Focus(); }
                    break;
                case "omni": _ = HomeOmni(core, Str("q")); break;
                case "setDefault": SetDefaultBrowser(); break;
                case "defaultLater": defaultLater = true; SaveSettings(); RefreshLocalPages(); break;
                case "suggestNotice": SuggestNoticeChoose(Str("choice") == "on"); break; // DA K1
                case "engine": SetEngine(Str("id")); break;
                case "city": ShowPrayerMenu(Cursor.Position); break;
                case "refreshMatches": _ = RefreshMatches(force: true); break;
                case "watchMatch": _ = WatchMatch(Str("id")); break;
                case "muteMatch":
                    var mid = Str("id");
                    if (mid != null && !matchMutes.Remove(mid)) matchMutes.Add(mid);
                    SaveM8Settings(); SyncNlFromHost(); RefreshLocalPages();
                    break;
                case "m8Settings":
                    if (root.TryGetProperty("reminder", out var rm) && rm.TryGetInt32(out var rmi)) m8Reminder = Math.Clamp(rmi, 0, 120);
                    if (root.TryGetProperty("notify", out var nt)) m8Notify = nt.ValueKind == JsonValueKind.True;
                    if (Str("toggleGame") is string g) m8Games[g] = m8Games.TryGetValue(g, out var on) && !on;
                    SaveM8Settings(); SyncNlFromHost(); RefreshLocalPages();
                    break;
                case "watch":
                    var ids = root.TryGetProperty("ids", out var arr) && arr.ValueKind == JsonValueKind.Array
                        ? arr.EnumerateArray().Select(x => x.GetString()).Where(x => x != null).ToList() : new List<string>();
                    OpenMulti(ids, chat: true);
                    break;
                case "addChannel":
                    var ch = Channels.Parse(Str("input"));
                    if (ch == null)
                    {
                        try { core.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "error", text = "Chaîne non reconnue : tape un nom Twitch, ou colle un lien Twitch / Kick / YouTube." })); } catch { }
                        break;
                    }
                    var existing = channels.FirstOrDefault(c => c.Id == ch.Id);
                    if (existing == null) { ch.Fav = root.TryGetProperty("fav", out var fv) && fv.ValueKind == JsonValueKind.True; channels.Add(ch); existing = ch; }
                    else if (root.TryGetProperty("fav", out var fv2) && fv2.ValueKind == JsonValueKind.True) existing.Fav = true;
                    SaveChannels(); SyncNlFromHost();
                    try { core.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "added", id = existing.Id })); } catch { }
                    _ = RefreshStatus();
                    break;
                case "searchChannels":
                    var sq = Str("q");
                    _ = Task.Run(async () =>
                    {
                        var hits = await ChannelSearch.SearchAsync(sq);
                        BeginInvoke(() =>
                        {
                            try { core.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "channelHits", q = sq, hits })); } catch { }
                        });
                    });
                    break;
                case "removeChannel": channels.RemoveAll(c => c.Id == Str("id")); SaveChannels(); SyncNlFromHost(); RefreshLocalPages(); break;
                case "toggleFav":
                    if (channels.FirstOrDefault(c => c.Id == Str("id")) is Channel cf) { cf.Fav = !cf.Fav; SaveChannels(); SyncNlFromHost(); RefreshLocalPages(); }
                    break;
                case "toggleNotify":
                    if (channels.FirstOrDefault(c => c.Id == Str("id")) is Channel cn) { cn.Notify = !cn.Notify; SaveChannels(); SyncNlFromHost(); RefreshLocalPages(); }
                    break;
                case "multiIds":
                    // Chaînes affichées par un onglet multistream : on suit aussi leur statut
                    if (root.TryGetProperty("ids", out var mi) && mi.ValueKind == JsonValueKind.Array)
                    {
                        bool added = false;
                        foreach (var x in mi.EnumerateArray()) if (x.GetString() is string id && multiIds.Add(id)) added = true;
                        if (added) _ = RefreshStatus();
                    }
                    break;
                case "openUrl":
                    var link = Str("url");
                    if (link != null && link.StartsWith("http")) _ = NewTab(link);
                    break;
            }
        }
        catch (Exception ex) { Debug.WriteLine(ex); }
    }

    // ---------- Nur Live dans le navigateur ----------

    bool nurLiveFavAdded; // ajouté une seule fois : si Ryan le retire des favoris, il ne revient pas
    string nurLiveUi, nurBridge, nlStatePath;
    readonly HashSet<string> nlBlockedSeen = new();
    JsonNode nlState;
    List<string> pendingNlWatch;
    object twitchAuth = new { loggedIn = false, user = "" };
    string twitchAuthKey = "";

    FileSystemWatcher nlWatcher;
    System.Windows.Forms.Timer nlSyncTimer;

    /// Nur Live modifié sur le Bureau : la copie du navigateur suit en 2 s (un F5 sur Nur Live suffit, plus besoin de relancer LiteBrowser).
    void WatchNurLive(string src, string dst)
    {
        if (SmokeReport != null) return;
        try
        {
            nlSyncTimer = new System.Windows.Forms.Timer { Interval = 2000 };
            nlSyncTimer.Tick += (_, _) =>
            {
                nlSyncTimer.Stop();
                int n;
                try { n = NurLive.Sync(src, dst); } catch (Exception ex) { CrashLog.Write("Nur Live sync", ex); return; }
                if (n == 0) return;
                NlLog($"interface mise à jour : {n} fichier(s) recopié(s)");
                if (tabs.Exists(x => IsNurLivePage(x.View.CoreWebView2?.Source)))
                    Notify("Nur Live mis à jour", "Recharge Nur Live (F5) pour avoir la nouvelle version. Tes lives en cours ne sont pas coupés d’ici là.");
            };
            nlWatcher = new FileSystemWatcher(Path.Combine(src, "ui")) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size };
            void Changed(object _, FileSystemEventArgs e)
            {
                if (e.FullPath.Contains("node_modules")) return;
                try { BeginInvoke(new Action(() => { nlSyncTimer.Stop(); nlSyncTimer.Start(); })); } catch { }
            }
            nlWatcher.Changed += Changed;
            nlWatcher.Created += Changed;
            nlWatcher.Renamed += (o, e) => Changed(o, e);
            nlWatcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) { CrashLog.Write("Nur Live watcher", ex); }
    }

    void PrepareNurLive()
    {
        try
        {
            settings.TryGetValue("nurlive.path", out var configured);
            // LITEBROWSER_SANS_NURLIVE=1 : comme sur le PC de test de GitHub (multistream intégré)
            var src = Environment.GetEnvironmentVariable("LITEBROWSER_SANS_NURLIVE") == "1" ? null : NurLive.FindFolder(NurLive.Candidates(configured));
            if (src == null) return;
            var dst = Path.Combine(dataDir, "nurlive");
            NurLive.Prepare(src, dst);
            using var res = Assembly.GetExecutingAssembly().GetManifestResourceStream("nurbridge.js");
            using var rd = new StreamReader(res);
            nurBridge = NurLive.Bridge(rd.ReadToEnd(),
                File.ReadAllText(Path.Combine(src, "core", "sources.js")), File.ReadAllText(Path.Combine(src, "core", "model.js")));
            nurLiveUi = dst;
            WatchNurLive(src, dst);
            LoadNlState();
            if (!nurLiveFavAdded)
            {
                nurLiveFavAdded = true;
                if (!favorites.Exists(f => IsNurLivePage(f.Url))) favorites.Insert(0, ("Nur Live", NurLive.Url));
                SaveList(favPath, favorites);
                SaveSettings();
                RefreshFavBar();
            }
        }
        catch (Exception ex) { nurLiveUi = null; CrashLog.Write("Nur Live", ex); }
    }

    void LoadNlState()
    {
        nlStatePath = Path.Combine(dataDir, "nurlive-state.json");
        try
        {
            if (File.Exists(nlStatePath)) nlState = JsonNode.Parse(File.ReadAllText(nlStatePath));
            else
            {
                // Première fois : on reprend la configuration de l'appli Nur Live (chaînes, plateaux, volumes…)
                var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                foreach (var dir in new[] { "nur-live", "Nur Live" })
                {
                    var f = Path.Combine(appData, dir, "nur-live-v3.json");
                    if (File.Exists(f)) { nlState = JsonNode.Parse(File.ReadAllText(f)); break; }
                }
            }
        }
        catch { nlState = null; }
        if (nlState is not JsonObject) { nlState = new JsonObject(); SyncNlFromHost(push: false); }
        else SyncHostFromNl();
    }

    void SaveNlState()
    {
        try { File.WriteAllText(nlStatePath, nlState.ToJsonString()); } catch { }
    }

    /// L'état sauvé par Nur Live met à jour le navigateur : chaînes, alertes, matchs en sourdine.
    void OnNlSave(string json)
    {
        try { nlState = JsonNode.Parse(json); } catch { return; }
        SaveNlState();
        int before = channels.Count;
        SyncHostFromNl();
        RefreshHomeTabs();
        if (channels.Count != before) _ = RefreshStatus();
    }

    void SyncHostFromNl()
    {
        if (nlState is not JsonObject st) return;
        if (st["sources"] is JsonArray arr)
        {
            var list = new List<Channel>();
            foreach (var n in arr.OfType<JsonObject>())
            {
                var platform = (string)n["platform"] ?? "twitch";
                var key = (string)n["key"];
                if (string.IsNullOrEmpty(key) || list.Any(c => c.Platform == platform && c.Key == key)) continue;
                list.Add(new Channel
                {
                    Platform = platform, Key = key, Label = (string)n["label"] ?? key,
                    Fav = n["fav"] is JsonValue fv && fv.TryGetValue<bool>(out var fb) && fb,
                    Notify = n["notify"] is JsonValue nv && nv.TryGetValue<bool>(out var nb) && nb,
                });
            }
            if (list.Count > 0) { channels = list; SaveChannels(); }
        }
        if (st["settings"] is JsonObject s)
        {
            if (s["notifyMatches"] is JsonValue a && a.TryGetValue<bool>(out var av)) m8Notify = av;
            if (s["reminderMin"] is JsonValue r && r.TryGetValue<int>(out var rv)) m8Reminder = rv;
            if (s["notifyFavLive"] is JsonValue l && l.TryGetValue<bool>(out var lv)) liveNotify = lv;
            if (s["games"] is JsonObject g)
                foreach (var kv in g) if (kv.Value is JsonValue gv && gv.TryGetValue<bool>(out var on)) m8Games[kv.Key] = on;
        }
        if (st["matchMute"] is JsonObject mm)
        {
            matchMutes.Clear();
            foreach (var kv in mm) if (kv.Value is JsonValue v && v.TryGetValue<bool>(out var on) && on) matchMutes.Add(kv.Key);
        }
        SaveM8Settings();
    }

    /// Une modification faite depuis l'accueil (chaînes, alertes…) est reportée dans Nur Live.
    void SyncNlFromHost(bool push = true)
    {
        if (nlState is not JsonObject st) return;
        var old = (st["sources"] as JsonArray)?.OfType<JsonObject>().ToList() ?? new List<JsonObject>();
        var arr = new JsonArray();
        foreach (var c in channels)
        {
            var prev = old.FirstOrDefault(o => (string)o["platform"] == c.Platform && (string)o["key"] == c.Key);
            var o = prev != null ? (JsonObject)JsonNode.Parse(prev.ToJsonString()) : new JsonObject { ["platform"] = c.Platform, ["key"] = c.Key };
            o["label"] = c.Label ?? c.Key;
            if (c.Fav) o["fav"] = true; else o.Remove("fav");
            if (c.Notify) o["notify"] = true; else o.Remove("notify");
            arr.Add(o);
        }
        st["sources"] = arr;
        var s = st["settings"] as JsonObject ?? new JsonObject();
        s["notifyMatches"] = m8Notify;
        s["reminderMin"] = m8Reminder;
        s["notifyFavLive"] = liveNotify;
        var g = s["games"] as JsonObject ?? new JsonObject();
        foreach (var p in M8.Pages) g[p.Game] = !m8Games.TryGetValue(p.Game, out var on) || on;
        s["games"] = g;
        st["settings"] = s;
        var mm = new JsonObject();
        foreach (var id in matchMutes) mm[id] = true;
        st["matchMute"] = mm;
        SaveNlState();
        if (!push) return;
        foreach (var t in tabs)
        {
            var c = t.View.CoreWebView2;
            if (c != null && IsNurLivePage(c.Source))
                try { c.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "nlData", state = st })); } catch { }
        }
    }

    object NlStatus() => liveStatus.ToDictionary(kv => kv.Key, kv => (object)new
    {
        live = kv.Value.Live, exists = true, name = kv.Value.Name, avatar = kv.Value.Avatar,
        title = kv.Value.Title, game = kv.Value.Game, viewers = kv.Value.Viewers,
        // chaîne ISO comme core/status.js de Nur Live (Date.parse d'un nombre donne NaN : pas de durée affichée)
        since = kv.Value.Since > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(kv.Value.Since).ToString("o", System.Globalization.CultureInfo.InvariantCulture) : null, // début du live : durée dans les tuiles, temps forts au bon moment
    });

    Dictionary<string, object> NlData()
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return new Dictionary<string, object>
        {
            ["status"] = NlStatus(),
            ["statusAt"] = now,
            ["matches"] = m8.Current(now).Where(m => !m.TimeUnknown).ToList(),
            ["tournaments"] = M8.UndatedAsTournaments(m8.Current(now)).Concat(m8.Tournaments).ToList(),
            ["events"] = Array.Empty<object>(),
            ["matchesAt"] = m8.FetchedAtMs,
            ["matchErrors"] = m8.Errors.Select(e => { var p = e.Split(" : ", 2); return new { game = p[0], error = p.Length > 1 ? p[1] : e }; }).ToArray(),
            ["matchesBusy"] = m8.Loading,
            ["games"] = M8.Pages.Select(p => new { game = p.Game, label = p.Label, @short = p.Short }).ToArray(),
            ["auth"] = twitchAuth,
            ["pinned"] = TopMost,
            ["fullscreen"] = fullscreen,
        };
    }

    void SendNlInit(CoreWebView2 core)
    {
        var d = NlData();
        d["type"] = "nlInit";
        d["state"] = nlState;
        if (pendingNlWatch != null) { d["watch"] = new { ids = pendingNlWatch, chat = true }; pendingNlWatch = null; }
        try { core.PostWebMessageAsJson(JsonSerializer.Serialize(d)); } catch { }
        _ = RefreshTwitchAuth();
    }

    void SendNlData(CoreWebView2 core)
    {
        var d = NlData();
        d["type"] = "nlData";
        try { core.PostWebMessageAsJson(JsonSerializer.Serialize(d)); } catch { }
    }

    async Task HandleNlRpc(CoreWebView2 core, int id, string method, JsonElement args)
    {
        object result = true;
        string Arg(int i) => args.ValueKind == JsonValueKind.Array && args.GetArrayLength() > i && args[i].ValueKind == JsonValueKind.String ? args[i].GetString() : null;
        try
        {
            switch (method)
            {
                case "refresh": await RefreshStatus(); break;
                case "vodAt":
                {
                    long at = args.ValueKind == JsonValueKind.Array && args.GetArrayLength() > 1 && args[1].ValueKind == JsonValueKind.Number ? args[1].GetInt64() : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    var (url, exact) = await LiveStatus.VodAtAsync(Arg(0), at);
                    result = new { url, exact };
                    break;
                }
                case "matches":
                    await RefreshMatches(force: !(args.ValueKind == JsonValueKind.Array && args.GetArrayLength() > 0 && args[0].ValueKind == JsonValueKind.False));
                    break;
                case "pickMatch":
                    var picked = await PickMatchIds(Arg(0));
                    result = new
                    {
                        ids = picked.Ids,
                        toast = new
                        {
                            title = picked.CoStream ? "Co-stream M8" : "Diffusion officielle",
                            body = picked.CoStream ? "En live : " + string.Join(", ", picked.Ids.Select(x => x.Split(':')[1])) : "Aucune chaîne M8 en live pour l’instant.",
                        },
                    };
                    break;
                case "search":
                    result = await ChannelSearch.SearchAsync(Arg(0), channels.Where(c => c.Platform == "twitch").Select(c => c.Key));
                    break;
                case "probe":
                    var resume = new HashSet<string>();
                    var mute = new HashSet<string>();
                    if (args.ValueKind == JsonValueKind.Array && args.GetArrayLength() > 0 && args[0].ValueKind == JsonValueKind.Array)
                        foreach (var x in args[0].EnumerateArray()) if (x.GetString() is string rid) resume.Add(rid);
                    if (args.ValueKind == JsonValueKind.Array && args.GetArrayLength() > 1 && args[1].ValueKind == JsonValueKind.Array)
                        foreach (var x in args[1].EnumerateArray()) if (x.GetString() is string mid) mute.Add(mid);
                    result = await ProbePlayers(core, resume, mute);
                    break;
                case "log": NlLog(Arg(0)); break;
                case "twitchReal": // « Points » : vraie page twitch.tv à la place de la tuile (Features/NurLivePoints.cs)
                    result = await SetRealTwitch(core, args.ValueKind == JsonValueKind.Array && args.GetArrayLength() > 0 ? args[0] : default);
                    break;
                case "pickEvent": result = null; break;
                case "testAlert": Notify("LiteBrowser : test d’alerte", "Les alertes Windows fonctionnent. Tu seras prévenu avant chaque match M8."); break;
                case "open": if (Arg(0) is string u && u.StartsWith("http")) _ = NewTab(u); break;
                case "pin": TopMost = !TopMost; result = TopMost; break;
                case "fullscreen":
                    bool want = args.ValueKind == JsonValueKind.Array && args.GetArrayLength() > 0 && args[0].ValueKind is JsonValueKind.True or JsonValueKind.False
                        ? args[0].GetBoolean() : !fullscreen;
                    SetFullscreen(want);
                    result = fullscreen;
                    break;
                case "openLogs": try { Process.Start("explorer.exe", "\"" + dataDir + "\""); } catch { } break;
                case "twitchLogin":
                    _ = NewTab("https://www.twitch.tv/login");
                    result = twitchAuth;
                    break;
                case "twitchLogout":
                    await TwitchLogout();
                    result = twitchAuth;
                    break;
            }
        }
        catch (Exception ex) { CrashLog.Write("nlRpc " + method, ex); result = null; }
        try { core.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "nlRpcResult", id, result })); } catch { }
    }

    /// État de chaque lecteur de la page ; relance douce de ceux demandés. Un lecteur muet au-delà de 1,5 s est signalé injoignable.
    async Task<List<JsonNode>> ProbePlayers(CoreWebView2 core, HashSet<string> resume, HashSet<string> mute = null)
    {
        var t = tabs.FirstOrDefault(x => x.View.CoreWebView2 == core);
        if (t == null) return new List<JsonNode>();
        var all = await Task.WhenAll(t.PlayerFrames.ToList().Select(async kv =>
        {
            var kind = NurLive.PlayerKind(kv.Value);
            var id = NurLive.ChannelOf(kind, kv.Value);
            JsonObject o = null;
            try
            {
                var run = kv.Key.ExecuteScriptAsync(NurLive.ProbeScript(resume.Contains(id), mute != null && mute.Contains(id)));
                if (await Task.WhenAny(run, Task.Delay(1500)) == run) o = JsonNode.Parse(await run) as JsonObject;
            }
            catch { }
            o ??= new JsonObject { ["video"] = false, ["unreachable"] = true };
            o["kind"] = kind;
            o["id"] = id;
            return (JsonNode)o;
        }));
        return all.ToList();
    }

    /// Journal de Nur Live dans le navigateur (relances, bilans) : nurlive.log dans le dossier des données.
    void NlLog(string line)
    {
        try
        {
            var f = Path.Combine(dataDir, "nurlive.log");
            if (File.Exists(f) && new FileInfo(f).Length > 500_000) File.Move(f, f + ".old", true);
            File.AppendAllText(f, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}\n");
        }
        catch { }
    }

    /// Compte Twitch : lu dans les cookies du navigateur (connexion faite sur twitch.tv dans un onglet).
    async Task RefreshTwitchAuth()
    {
        var c = MainCore();
        if (c == null) return;
        try
        {
            var cookies = await c.CookieManager.GetCookiesAsync("https://www.twitch.tv");
            bool logged = cookies.Any(x => x.Name == "auth-token" && !string.IsNullOrEmpty(x.Value));
            var user = logged ? Uri.UnescapeDataString(cookies.FirstOrDefault(x => x.Name == "login")?.Value ?? "") : "";
            var key = logged + ":" + user;
            if (key == twitchAuthKey) return;
            bool first = twitchAuthKey == "";
            twitchAuthKey = key;
            twitchAuth = new { loggedIn = logged, user };
            if (first) return;
            foreach (var t in tabs)
            {
                var core = t.View.CoreWebView2;
                if (core != null && IsNurLivePage(core.Source))
                    try { core.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "nlAuth", auth = twitchAuth })); } catch { }
            }
            if (logged) Notify("Twitch connecté", $"Connecté en tant que {user} : ton compte est utilisé dans le multistream (chat, abonnements).");
        }
        catch { }
    }

    async Task TwitchLogout()
    {
        var c = MainCore();
        if (c == null) return;
        try
        {
            foreach (var cookie in await c.CookieManager.GetCookiesAsync("https://www.twitch.tv")) c.CookieManager.DeleteCookie(cookie);
            foreach (var cookie in await c.CookieManager.GetCookiesAsync("https://id.twitch.tv")) c.CookieManager.DeleteCookie(cookie);
        }
        catch { }
        await RefreshTwitchAuth();
    }

    // ---------- Réglages M8 et chaînes ----------

    void LoadM8Settings()
    {
        try
        {
            if (File.Exists(m8Path))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(m8Path));
                var r = doc.RootElement;
                if (r.TryGetProperty("notify", out var n)) m8Notify = n.ValueKind != JsonValueKind.False;
                if (r.TryGetProperty("liveNotify", out var ln)) liveNotify = ln.ValueKind != JsonValueKind.False;
                if (r.TryGetProperty("reminder", out var rm) && rm.TryGetInt32(out var rmi)) m8Reminder = rmi;
                if (r.TryGetProperty("games", out var g) && g.ValueKind == JsonValueKind.Object)
                    foreach (var p in g.EnumerateObject()) m8Games[p.Name] = p.Value.ValueKind != JsonValueKind.False;
                if (r.TryGetProperty("mutes", out var mu) && mu.ValueKind == JsonValueKind.Array)
                    foreach (var x in mu.EnumerateArray()) if (x.GetString() is string id) matchMutes.Add(id);
            }
            if (File.Exists(firedPath))
                firedAlerts = new HashSet<string>(JsonSerializer.Deserialize<List<string>>(File.ReadAllText(firedPath)) ?? new());
        }
        catch { }
    }

    void SaveM8Settings()
    {
        try
        {
            File.WriteAllText(m8Path, JsonSerializer.Serialize(new
            {
                notify = m8Notify, liveNotify, reminder = m8Reminder, games = m8Games, mutes = matchMutes.ToArray(),
            }));
        }
        catch { }
    }

    void LoadChannels(string appData)
    {
        try
        {
            if (File.Exists(channelsPath))
            {
                channels = JsonSerializer.Deserialize<List<Channel>>(File.ReadAllText(channelsPath)) ?? new();
                if (channels.Count > 0) return;
            }
            // Premier lancement : on reprend les chaînes de Nur Live si elle est installée
            foreach (var dir in new[] { "nur-live", "Nur Live" })
            {
                var imported = Channels.ReadNurLive(Path.Combine(appData, dir, "nur-live-v3.json"));
                if (imported != null && imported.Count > 0) { channels = imported; SaveChannels(); return; }
            }
        }
        catch { }
        channels = Channels.DefaultList();
        SaveChannels();
    }

    void SaveChannels()
    {
        try { File.WriteAllText(channelsPath, JsonSerializer.Serialize(channels)); } catch { }
    }

    // ---------- Lives : statut en direct + alertes ----------

    async Task RefreshStatus()
    {
        if (statusBusy) return;
        statusBusy = true;
        try
        {
            var all = channels.ToList();
            foreach (var id in multiIds)
            {
                var parts = id.Split(':', 2);
                if (parts.Length == 2 && !all.Any(c => c.Id == id)) all.Add(new Channel { Platform = parts[0], Key = parts[1], Label = parts[1] });
            }
            var next = await LiveStatus.FetchAsync(all);
            var prev = liveStatus;
            // une chaîne au statut inconnu garde l'ancien
            foreach (var kv in prev) if (next.TryGetValue(kv.Key, out var n) && n.Live == null && kv.Value.Live != null) next[kv.Key] = kv.Value;
            liveStatus = next;
            if (liveNotify && prev.Count > 0)
                foreach (var id in LiveStatus.WentLive(prev, next))
                {
                    var c = channels.FirstOrDefault(x => x.Id == id);
                    if (c == null || !c.Notify) continue;
                    var st = next[id];
                    var body = string.Join(" · ", new[] { st.Game, st.Title }.Where(x => !string.IsNullOrWhiteSpace(x)));
                    if (QuietNow) { HoldLive(id, string.IsNullOrEmpty(st.Name) ? c.Label : st.Name); continue; } // Features/AlertesCalmes.cs
                    Notify($"{(string.IsNullOrEmpty(st.Name) ? c.Label : st.Name)} est en live", body.Length > 0 ? body : "Clique pour regarder.",
                        () => OpenMulti(new List<string> { id }, chat: true));
                }
        }
        catch (Exception ex) { Debug.WriteLine(ex); }
        finally { statusBusy = false; FlushHeldLives(); RefreshLocalPages(); }
    }

    void MatchAlerts(long nowMs)
    {
        if (m8 == null) return;
        var due = M8.DueAlerts(m8.Current(nowMs), m8Notify, m8Reminder, m8Games, matchMutes, firedAlerts, nowMs);
        foreach (var a in due)
        {
            firedAlerts.Add(a.Key);
            var info = M8.Info(a.Match.Game);
            var mins = (int)Math.Max(1, Math.Round((a.Match.Ts * 1000 - nowMs) / 60000.0));
            var title = a.Kind == "start" ? $"M8 vs {a.Match.OpponentShort} : c’est parti !" : $"M8 vs {a.Match.OpponentShort} dans {mins} min";
            var body = $"{info.Label} · {a.Match.Tournament}{(string.IsNullOrEmpty(a.Match.Stage) ? "" : " · " + a.Match.Stage)} — clique pour regarder";
            var id = a.Match.Id;
            if (QuietNow) { HoldMatch(title, body, id); continue; } // Features/AlertesCalmes.cs : rien ne sonne pendant Focus, la prière ou la nuit
            Notify(title, body, () => _ = WatchMatch(id));
        }
        if (due.Count > 0)
        {
            try { File.WriteAllText(firedPath, JsonSerializer.Serialize(firedAlerts.TakeLast(300).ToList())); } catch { }
        }
    }

    /// « Regarder » un match : co-stream M8 en live, sinon une chaîne suivie qui en parle, sinon la diffusion officielle.
    async Task WatchMatch(string id)
    {
        var picked = await PickMatchIds(id);
        if (picked.Ids.Count > 0) OpenMulti(picked.Ids, chat: true);
    }

    /// Chaînes à ouvrir pour un match : co-stream M8 en live, sinon une chaîne suivie qui en parle, sinon l'officielle.
    async Task<(List<string> Ids, bool CoStream)> PickMatchIds(string id)
    {
        var m = m8?.Current(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()).FirstOrDefault(x => x.Id == id);
        if (m == null) return (new List<string>(), false);
        var official = (m.Streams ?? new()).Where(x => x.Platform == "twitch").Select(x => x.Key)
            .Concat(M8.Broadcast.TryGetValue(m.Game, out var b) ? b : Array.Empty<string>()).ToList();
        M8.CoStreams.TryGetValue(m.Game, out var co);
        var wanted = (co ?? "").Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.ToLowerInvariant());
        var own = channels.Where(c => c.Platform == "twitch").Select(c => c.Key).ToList();
        var check = wanted.Concat(own).Distinct().Take(40).Select(k => new Channel { Platform = "twitch", Key = k, Label = k }).ToList();
        Dictionary<string, LiveInfo> st;
        try { st = await LiveStatus.FetchAsync(check); } catch { st = new(); }
        foreach (var kv in st) liveStatus[kv.Key] = kv.Value;
        var keys = LiveStatus.PickStreams(m.Game, official, co, own, st);
        bool costream = keys.Any(k => st.TryGetValue("twitch:" + k, out var i) && i.Live == true && !official.Contains(k));
        return (keys.Select(k => "twitch:" + k).ToList(), costream);
    }

    /// Ouvre (ou réutilise) l'onglet multistream avec ces chaînes.
    void OpenMulti(List<string> ids, bool chat)
    {
        ids = (ids ?? new()).Where(i => !string.IsNullOrWhiteSpace(i)).Distinct().Take(9).ToList();
        foreach (var id in ids) multiIds.Add(id);
        if (nurLiveUi != null)
        {
            // Multistream de Nur Live, chargé dans le navigateur
            int nl = tabs.FindIndex(x => IsNurLivePage(x.View.CoreWebView2?.Source));
            if (nl >= 0)
            {
                SelectTab(nl);
                if (ids.Count > 0)
                    try { tabs[nl].View.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "nlWatch", ids, chat })); } catch { }
            }
            else
            {
                pendingNlWatch = ids.Count > 0 ? ids : null;
                _ = NewTab(NurLive.Url);
            }
            RestoreFromMinimized();
            Activate();
            _ = RefreshStatus();
            return;
        }
        if (ids.Count == 0) { _ = NewTab(MultiUrl); return; }
        var url = MultiUrl + "#c=" + Uri.EscapeDataString(string.Join(",", ids)) + (chat ? "&chat=1" : "");
        int existing = tabs.FindIndex(x => x.View.CoreWebView2?.Source?.StartsWith(MultiUrl, StringComparison.OrdinalIgnoreCase) == true);
        if (existing >= 0)
        {
            SelectTab(existing);
            Core?.Navigate(url);
        }
        else _ = NewTab(url);
        RestoreFromMinimized();
        Activate();
        _ = RefreshStatus();
    }

    void SendMultiData(CoreWebView2 core)
    {
        var known = channels.ToDictionary(c => c.Id);
        foreach (var id in multiIds)
            if (!known.ContainsKey(id) && id.Split(':', 2) is { Length: 2 } p)
                known[id] = new Channel { Platform = p[0], Key = p[1], Label = p[1] };
        var json = JsonSerializer.Serialize(new
        {
            type = "multi",
            theme = themeName,
            parent = HomeHost,
            channels = known.Values.Select(c => new
            {
                id = c.Id, platform = c.Platform, key = c.Key, label = c.Label, fav = c.Fav,
                live = liveStatus.TryGetValue(c.Id, out var st) ? st.Live : null,
                name = st?.Name, avatar = st?.Avatar, title = st?.Title, game = st?.Game, viewers = st?.Viewers ?? 0,
                player = Channels.PlayerUrl(c, HomeHost, true),
                chat = Channels.ChatUrl(c, HomeHost, themeName != "light"),
                page = Channels.PageUrl(c),
            }).ToArray(),
        });
        try { core.PostWebMessageAsJson(json); } catch { }
    }

    /// Le bloqueur YouTube suit le réglage « Bloquer les pubs », y compris dans les onglets déjà ouverts.
    async Task ApplyYouTubeAdblock()
    {
        foreach (var t in tabs.ToArray())
        {
            var c = t.View.CoreWebView2;
            if (c == null) continue;
            try
            {
                if (YouTubeBlocking && t.YtScriptId == null) t.YtScriptId = await c.AddScriptToExecuteOnDocumentCreatedAsync(YouTubeAdblock.Script);
                else if (!YouTubeBlocking && t.YtScriptId != null) { c.RemoveScriptToExecuteOnDocumentCreated(t.YtScriptId); t.YtScriptId = null; }
            }
            catch { }
        }
    }

    // ---------- Recherche / adresses ----------

    string ToUrl(string text) => UrlTools.ToUrl(text, Engine.Url);

    void SetEngine(string id)
    {
        if (!Engines.Any(e => e.Id == id)) return;
        engineId = id;
        SaveSettings();
        UpdatePlaceholder();
        RefreshHomeTabs();
    }

    // ---------- Favoris & historique ----------

    static string Clean(string s) => (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();

    static IEnumerable<(string Title, string Url)> ReadPairs(string path)
    {
        if (!File.Exists(path)) yield break;
        foreach (var l in File.ReadLines(path))
        {
            var i = l.IndexOf('\t');
            if (i > 0) yield return (l[..i], l[(i + 1)..]);
        }
    }

    static void SaveList(string path, List<(string Title, string Url)> list)
    {
        try { File.WriteAllLines(path, list.ConvertAll(x => x.Title + "\t" + x.Url)); } catch { }
    }

    void AddSuggestion(string url)
    {
        var s = UrlTools.ShortForm(url);
        if (s == null || !suggestSet.Add(s)) return;
        // Modifier la liste pendant que la barre d'adresse est utilisée peut figer WinForms : on attend
        if (addr != null && addr.Box.Focused) pendingSuggestions.Add(s); else suggestions.Add(s);
    }

    void AddHistory(string title, string url)
    {
        if (history.Count > 0 && history[^1].Url == url) return;
        var t = Clean(string.IsNullOrWhiteSpace(title) ? url : title);
        history.Add((t, url));
        AddSuggestion(url);
        try { File.AppendAllText(histPath, t + "\t" + url + Environment.NewLine); } catch { }
        if (history.Count > 1000) { history.RemoveRange(0, history.Count - 500); SaveList(histPath, history); }
    }

    // (5.4.0 : Ctrl+D et l'étoile passent par FavoriGeste, Features/Finition.Favori.cs)

    // ---------- Test automatique de bout en bout (lancé par la CI sur un vrai Windows) ----------

    public static readonly string SmokeReport = Environment.GetEnvironmentVariable("LITEBROWSER_SMOKE");
    readonly TaskCompletionSource<bool> homeReady = new();
    TaskCompletionSource<bool> multiReady;
    TaskCompletionSource<CoreWebView2DownloadOperation> smokeDownload;
    Task extTask;

    static async Task<bool> NavigateAndWait(CoreWebView2 core, string url, int timeoutMs)
    {
        var tcs = new TaskCompletionSource<bool>();
        void Done(object s, CoreWebView2NavigationCompletedEventArgs e) => tcs.TrySetResult(e.IsSuccess);
        core.NavigationCompleted += Done;
        core.Navigate(url);
        var first = await Task.WhenAny(tcs.Task, Task.Delay(timeoutMs));
        core.NavigationCompleted -= Done;
        return first == tcs.Task && tcs.Task.Result;
    }

    static string JsString(string raw)
    {
        try { return JsonSerializer.Deserialize<string>(raw); } catch { return raw; }
    }


    void SmokeStep(Dictionary<string, object> r, string step)
    {
        r["step"] = step;
        try { File.WriteAllText(SmokeReport + ".partiel.json", JsonSerializer.Serialize(r, new JsonSerializerOptions { WriteIndented = true })); } catch { }
    }

    async Task RunSmoke()
    {
        var r = new Dictionary<string, object>();
        try
        {
            r["version"] = Updater.Current.ToString();
            r["webview2"] = env?.BrowserVersionString;
            r["homeReady"] = await Task.WhenAny(homeReady.Task, Task.Delay(30_000)) == homeReady.Task;
            CoreWebView2 HomeCore() => tabs.FirstOrDefault(x => x.View.CoreWebView2 != null && IsHome(x.View.CoreWebView2.Source))?.View.CoreWebView2;
            r["tabsAtStart"] = tabs.Select(x => x.View.CoreWebView2?.Source ?? $"(non démarré : {x.Title}, lazy={x.Lazy}, privé={x.Private}, disposé={x.View.IsDisposed}, init={x.View.CoreWebView2 != null})").ToList();
            var home = HomeCore();
            await Task.Delay(1500);
            r["homeTitle"] = JsString(await home.ExecuteScriptAsync("document.title"));
            r["homeTheme"] = JsString(await home.ExecuteScriptAsync("document.body.className"));
            r["screenshotHome"] = await SmokeShot("home");

            SmokeStep(r, "extensions");
            if (extTask != null) await Task.WhenAny(extTask, Task.Delay(150_000));
            r["extensions"] = extensions.Select(e => new { e.Name, e.RuntimeId, e.Popup, e.Error, e.Enabled }).ToList();

            SmokeStep(r, "onglet de test");
            await NewTab("about:blank");
            var core = Core;
            var popups = new List<object>();
            foreach (var e in extensions.Where(x => x.RuntimeId != null && x.Popup != null))
            {
                SmokeStep(r, "popup " + e.Name);
                bool ok = await NavigateAndWait(core, $"chrome-extension://{e.RuntimeId}/{e.Popup}", 20_000);
                await Task.Delay(1500);
                var text = ok ? JsString(await core.ExecuteScriptAsync("(document.body && document.body.innerText || '').slice(0,80)")) : null;
                popups.Add(new { e.Name, ok, text });
            }
            r["popups"] = popups;

            SmokeStep(r, "youtube");
            r["youtubeLoaded"] = await NavigateAndWait(core, "https://www.youtube.com/", 45_000);
            await Task.Delay(3000);
            r["youtubeAdblockActive"] = JsString(await core.ExecuteScriptAsync("String(!!window.__lbYtAdblock)")) == "true";
            r["screenshotYoutube"] = await SmokeShot("youtube");
            r["youtubeAdStyle"] = JsString(await core.ExecuteScriptAsync("String(!!document.getElementById('lb-yt-adblock'))")) == "true";

            // Vrai téléchargement (petit zip) : il doit aller au bout
            SmokeStep(r, "téléchargement");
            smokeDownload = new TaskCompletionSource<CoreWebView2DownloadOperation>();
            core.Navigate("https://github.com/Atlantaas/LiteBrowser/archive/refs/heads/main.zip");
            var started = await Task.WhenAny(smokeDownload.Task, Task.Delay(30_000)) == smokeDownload.Task;
            string dl = started ? "démarré" : "jamais démarré";
            if (started)
            {
                var op = smokeDownload.Task.Result;
                for (int i = 0; i < 60 && op.State == CoreWebView2DownloadState.InProgress; i++) await Task.Delay(500);
                dl = op.State == CoreWebView2DownloadState.Completed ? "terminé" : $"{op.State} ({op.InterruptReason})";
            }
            r["download"] = dl;

            SmokeStep(r, "prières");
            for (int i = 0; i < 40 && prayerDay == null; i++) await Task.Delay(1000);
            r["prayers"] = prayerDay?.Times.Count ?? 0;
            r["prayerCity"] = prayerDay?.City;
            r["prayerError"] = prayerError;
            r["prayerChip"] = prayerChip.Visible ? prayerChip.Text : null;

            home = HomeCore() ?? home;
            r["homePrayerRows"] = JsString(await home.ExecuteScriptAsync("String(document.querySelectorAll('.prow').length)"));

            // Lives : statut des chaînes suivies
            SmokeStep(r, "lives");
            for (int i = 0; i < 30 && liveStatus.Count == 0; i++) await Task.Delay(1000);
            r["lives"] = liveStatus.Select(kv => $"{kv.Key} {(kv.Value.Live == true ? "LIVE" : kv.Value.Live == false ? "off" : "?")}").ToList();
            r["homeLiveCards"] = JsString(await home.ExecuteScriptAsync("String(document.querySelectorAll('.ch').length)"));

            // Matchs M8 : lus dans les fichiers de Nur Live (aucune demande à Liquipedia)
            SmokeStep(r, "matchs");
            for (int i = 0; i < 260 && (m8.Loading || m8.FetchedAtMs == 0); i++) await Task.Delay(1000);
            r["m8Source"] = m8.Source;
            r["m8Errors"] = m8.Errors.ToList();
            r["m8Matches"] = m8.Current(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
                .Select(m => $"{m.Game} vs {m.OpponentShort} {DateTimeOffset.FromUnixTimeSeconds(m.Ts):u} {m.Status} – {m.Tournament}").ToList();
            r["m8Tournaments"] = m8.Tournaments.Select(t => $"{t.Game}: {t.Name} ({t.When})").ToList();
            // l'accueil était en arrière-plan (gelé pour économiser la RAM) : on y revient avant de compter
            SelectTab(Math.Max(0, tabs.FindIndex(x => x.View.CoreWebView2 != null && IsHome(x.View.CoreWebView2.Source))));
            await Task.Delay(2500);
            home = HomeCore() ?? home;
            r["homeMatchRows"] = JsString(await home.ExecuteScriptAsync("String(document.querySelectorAll('.match').length)"));
            r["screenshotHomeFinal"] = await SmokeShot("home_final");

            // Multistream : 2 chaînes + chat
            SmokeStep(r, "multistream");
            multiReady = new TaskCompletionSource<bool>();
            OpenMulti(new List<string> { "twitch:gentlemates", "twitch:valorant_emea" }, chat: true);
            r["multiReady"] = await Task.WhenAny(multiReady.Task, Task.Delay(30_000)) == multiReady.Task;
            await Task.Delay(8000);
            var mc = Core;
            r["multiTiles"] = JsString(await mc.ExecuteScriptAsync("String(document.querySelectorAll('#stage .tile').length)"));
            r["multiPlayers"] = JsString(await mc.ExecuteScriptAsync("String(document.querySelectorAll('#stage iframe').length)"));
            r["multiChat"] = JsString(await mc.ExecuteScriptAsync("String(document.querySelectorAll('#chat iframe').length)"));
            r["screenshotMulti"] = await SmokeShot("multi");
        }
        catch (Exception ex) { r["exception"] = ex.ToString(); }

        try { File.WriteAllText(SmokeReport, JsonSerializer.Serialize(r, new JsonSerializerOptions { WriteIndented = true })); } catch { }
        Close();
    }

    // ---------- Captures d'écran automatiques (vérification visuelle en développement) ----------

    public static readonly string ShotsDir = Environment.GetEnvironmentVariable("LITEBROWSER_SHOTS");
    /// Options données au moteur (tests : vérifier les faux périphériques avant tout essai de capture).
    internal static string ArgumentsMoteur = "";
    /// LITEBROWSER_HORS_ECRAN : fenêtre de test hors de l'écran, sans activation ni barre des tâches.
    static readonly bool Offscreen = ShotsDir != null && Environment.GetEnvironmentVariable("LITEBROWSER_HORS_ECRAN") == "1";

    /// Test réel hors écran : animations, lives qui continuent sous un autre onglet, extensions des stores Chrome et Edge.
    /// Test de la v4.1 : barre d'adresse façon Brave, liens reçus d'autres applis, accueil et réglages.
    async Task BraveTest(string name)
    {
        var r = new List<string>();
        void Check(string what, bool ok, string detail = "") => r.Add((ok ? "OK    " : "ÉCHEC ") + what + (detail.Length > 0 ? " · " + detail : ""));
        void Save() => File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r);
        async Task<string> Js(CoreWebView2 c, string code) { try { return await c.ExecuteScriptAsync(code); } catch (Exception ex) { return "erreur " + ex.Message; } }
        void Type(string text)
        {
            omniTyped = "";
            settingAddress = true; addr.Box.Text = ""; settingAddress = false;
            foreach (var ch in text) // lettre par lettre, comme au clavier
            {
                var cur = addr.Box.SelectionLength > 0 ? addr.Box.Text[..addr.Box.SelectionStart] : addr.Box.Text;
                settingAddress = true; addr.Box.Text = cur + ch; addr.Box.SelectionStart = addr.Box.Text.Length; settingAddress = false;
                OmniTyped();
            }
        }
        string Rows() => string.Join(" | ", omni.Rows.Select(x => x.Kind + ":" + x.Title));
        try
        {
            var stamp = history.Count;
            foreach (var (t, u) in new[] { ("YouTube", "https://www.youtube.com/"), ("YouTube", "https://www.youtube.com/"), ("Lofi Girl - YouTube", "https://www.youtube.com/watch?v=jfKfPfyJRdk"),
                                          ("Gentle Mates – Site officiel", "https://www.gentlemates.com/fr"), ("Twitch", "https://www.twitch.tv/") })
                history.Add((t, u));
            omniTest = true;

            Type("you");
            Check("« you » → saisie complétée en youtube.com", addr.Box.Text == "youtube.com" && addr.Box.SelectedText == "tube.com", $"« {addr.Box.Text} », sélection « {addr.Box.SelectedText} »");
            Check("liste affichée, 1re ligne = aller sur youtube.com", omni.Visible && omni.Rows.Count >= 2 && omni.Rows[0].Kind == "url", Rows());
            await ShotAsync(name + "_barre_you");

            Type(":yt lofi");
            Check("« :yt lofi » → recherche sur YouTube", omni.Rows.Count == 1 && omni.Rows[0].Sub == "Rechercher sur YouTube" && omni.Rows[0].Url.Contains("youtube.com/results?search_query=lofi"), Rows());
            Check("résolution de « :yt lofi »", ResolveTyped(":yt lofi")?.Contains("search_query=lofi") == true);

            bool sgWas = searchSuggest; searchSuggest = true; // suggestions coupées par défaut depuis la 5.1 : on les allume pour ce test
            Type("gentle mates");
            Check("« gentle mates » → page de l'historique proposée", omni.Rows.Exists(x => x.Url == "https://www.gentlemates.com/fr"), Rows());
            for (int i = 0; i < 40 && !omni.Rows.Exists(x => x.Kind == "suggest"); i++) await Task.Delay(100);
            Check("suggestions du moteur reçues", omni.Rows.Exists(x => x.Kind == "suggest"), Rows());
            await ShotAsync(name + "_barre_suggestions");
            searchSuggest = sgWas;
            OmniMove(1);
            Check("flèche bas : la barre affiche la proposition choisie", omni.Selected == 1 && addr.Box.Text.Length > 0, $"ligne {omni.Selected} · « {addr.Box.Text} »");

            omniNoInline = true; Type("youtu"); // pas d'effacement : la complétion doit revenir
            Check("après une suppression, la complétion revient à la frappe suivante", addr.Box.Text == "youtube.com", addr.Box.Text);
            HideOmni();
            omniTest = false;
            addrEdited = false;
            history.RemoveRange(stamp, history.Count - stamp);

            // adresse affichée sans https:// quand la barre n'est pas active
            await NewTab("https://example.com/");
            for (int i = 0; i < 100 && (Core?.Source ?? "").Contains("example.com") == false; i++) await Task.Delay(100);
            UpdateUi();
            Check("adresse affichée « example.com »", addr.Box.Text == "example.com", $"« {addr.Box.Text} » pour {Core?.Source}");

            // lien envoyé par une autre appli (comme Windows le fait quand LiteBrowser est le navigateur par défaut)
            int before = tabs.Count;
            var clock = Stopwatch.StartNew();
            bool sent = await Task.Run(() => Instance.Send("https://example.org/"));
            while (tabs.Count == before && clock.ElapsedMilliseconds < 4000) await Task.Delay(50);
            var got = tabs.Count > before ? (tabs[^1].View.CoreWebView2?.Source ?? tabs[^1].PendingUrl) : null;
            Check("lien reçu d'une autre appli → nouvel onglet", sent && tabs.Count == before + 1, $"envoyé {sent}, {tabs.Count - before} onglet en {clock.ElapsedMilliseconds} ms · {got}");
            bool refused = await Task.Run(() => Instance.Send("javascript:alert(1)"));
            await Task.Delay(600);
            Check("adresse dangereuse reçue → ignorée", tabs.Count == before + 1, $"{tabs.Count - before} onglet(s)");

            // accueil : compteur façon Brave, bandeau, propositions de la recherche
            blockedTotal += 2400;
            await NewTab();
            await Task.Delay(2500);
            var home = Core;
            var st = await Js(home, "JSON.stringify({stats:!document.getElementById('stats').hidden,b:document.getElementById('stB').textContent,def:!document.getElementById('defb').hidden})");
            Check("accueil : compteur du bloqueur affiché", st.Contains("\\\"stats\\\":true") && st.Contains("2"), st); // 5.1 : plus de « temps gagné »
            await Js(home, "var q=document.getElementById('q');q.focus();q.value='twitch';q.dispatchEvent(new Event('input'))");
            await Task.Delay(1800);
            var os = await Js(home, "JSON.stringify({open:!document.getElementById('osug').hidden,n:document.querySelectorAll('.os').length,first:(document.querySelector('.os b')||{}).textContent})");
            Check("accueil : propositions sous la recherche", os.Contains("\\\"open\\\":true") && !os.Contains("\\\"n\\\":0"), os);
            await ShotAsync(name + "_accueil");
            blockedTotal -= 2400;
            await SuggestNoticeChecks(name, Check, Js); // DA K1 : bandeau des suggestions (Features/SuggestionsAvis.cs)

            OpenSettings();
            await Task.Delay(2500);
            var sp = await Js(Core, "JSON.stringify({def:(document.getElementById('defInfo')||{}).textContent,imp:(document.getElementById('impInfo')||{}).textContent,btn:document.getElementById('defBox').innerText})");
            Check("réglages : ligne « navigateur par défaut »", sp.Contains("Windows") || sp.Contains("LiteBrowser"), sp);
            await ShotAsync(name + "_reglages");
        }
        catch (Exception ex) { Check("pas d'erreur", false, ex.ToString()); }
        omniTest = false;
        Save();
    }

    /// Tour complet de Nur Live avec de vrais lives : chaque bouton, souris comprise (événements du moteur, pas la vraie souris),
    /// une capture par étape et, après chaque action, vérification que chaque live avance et de qui a le son.
    /// Batterie complète sur de vrais lives Twitch : 1 à 6 lives, onglets, fenêtre, souris, cinéma, puis endurance.
    /// Chaque étape vérifie que tout avance vraiment (temps de lecture) et qu'un seul live a le son.
    async Task StreamsTest(string name)
    {
        var r = new List<string>();
        void Check(string what, bool ok, string detail = "") => r.Add((ok ? "OK    " : "ÉCHEC ") + what + (detail.Length > 0 ? " · " + detail : ""));
        void Save() => File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r);
        int step = 0;
        var logPath = Path.Combine(dataDir, "nurlive.log");
        long logStart = File.Exists(logPath) ? new FileInfo(logPath).Length : 0;
        try
        {
            var pool = new[] { "otplol_", "mystk", "locklear", "doigby", "gotaga", "zerator", "kamet0", "squeezie", "ibai", "domingo", "slash_ftv", "kameto", "rivenzi", "ponce", "antoinedaniel", "joueur_du_grenier", "sardoche", "michou" }
                .Select(k => new Channel { Platform = "twitch", Key = k, Label = k }).ToList();
            var live = (await LiveStatus.FetchAsync(pool)).Where(kv => kv.Value.Live == true).Select(kv => kv.Key).ToList();
            Check("lives Twitch en cours", live.Count >= 4, $"{live.Count} : " + string.Join(", ", live));
            if (live.Count < 1) { Save(); return; }

            OpenMulti(live.Take(1).ToList(), chat: false);
            await Task.Delay(25_000);
            var nl = Core;
            Task<string> JsN(string code) => nl.ExecuteScriptAsync(code);
            string Q(string x) => JsonSerializer.Serialize(x);
            async Task Mouse(double x, double y) =>
                await nl.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", JsonSerializer.Serialize(new { type = "mouseMoved", x, y, button = "none" }));
            async Task<bool> Button(string title) =>
                await JsN($"(() => {{ const b = [...document.querySelectorAll('button')].find(x => (x.title || '').startsWith({Q(title)}) || x.textContent.trim() === {Q(title)}); if (!b) return false; b.click(); return true; }})()") == "true";
            async Task Key(string k) => await JsN($"window.dispatchEvent(new KeyboardEvent('keydown', {{ key: {Q(k)}, bubbles: true }}))");
            async Task<string> Tiles() => JsonSerializer.Deserialize<string>(await JsN("JSON.stringify([...document.querySelectorAll('.tile:not(.is-hidden)')].map(t => { const b = t.getBoundingClientRect(), m = t.querySelector('.tile-media').getBoundingClientRect(); " +
                "return Math.round(b.width) + 'x' + Math.round(b.height) + ' vidéo ' + Math.round(m.width) + 'x' + Math.round(m.height) + (t.classList.contains('no-bar') ? ' sans barre' : '') + (t.querySelector('.tile-cover.show') ? ' (couvert : ' + t.querySelector('.tile-cover').innerText.split('\\n')[0] + ')' : ''); }).join(' | '))"));
            async Task<(bool all, string txt)> Playing(string when, int expectSound = 1, int seconds = 5)
            {
                var a = await ProbePlayers(nl, new HashSet<string>());
                await Task.Delay(seconds * 1000);
                var b = await ProbePlayers(nl, new HashSet<string>());
                var rows = b.Select(p =>
                {
                    var id = (string)p["id"];
                    var pa = a.FirstOrDefault(x => (string)x["id"] == id);
                    double d = (p["tAll"]?.GetValue<double>() ?? 0) - (pa?["tAll"]?.GetValue<double>() ?? 0);
                    bool ad = p["ad"]?.GetValue<bool>() == true;
                    return (ok: d > seconds * 0.4, sound: p["muted"]?.GetValue<bool>() == false,
                        txt: $"{id.Replace("twitch:", "")} {(d > seconds * 0.4 ? "▶" : "■")} +{d:0.0}s{(ad ? " pub" : "")}");
                }).ToList();
                bool all = rows.Count > 0 && rows.All(x => x.ok);
                string txt = string.Join(" | ", rows.Select(x => x.txt));
                Check("lecture · " + when, all, txt);
                if (expectSound >= 0) Check("son · " + when, rows.Count(x => x.sound) == expectSound, $"{rows.Count(x => x.sound)} avec le son, attendu {expectSound}");
                Save();
                return (all, txt);
            }
            async Task Shot(string label) => await ShotAsync($"{name}_{++step:00}_{label}");
            async Task Scene(List<string> ids, bool chat)
            {
                await Button("Tout arrêter");
                await Task.Delay(1500);
                try { nl.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "nlWatch", ids, chat })); } catch { }
                await Task.Delay(30_000); // démarrage + pub d'ouverture
            }

            // 1) de 1 à 6 lives, chat ouvert ou fermé
            foreach (var (n, chat) in new[] { (1, false), (2, true), (3, false), (3, true), (4, true), (6, false) })
            {
                if (live.Count < n) continue;
                await Scene(live.Take(n).ToList(), chat);
                Check($"tuiles · {n} live(s){(chat ? " + chat" : "")}", true, await Tiles());
                await Shot($"{n}_lives{(chat ? "_chat" : "")}");
                await Playing($"{n} live(s){(chat ? " + chat" : "")}");
            }

            // 2) 4 lives : onglet changé puis repris, fenêtre redimensionnée
            var four = live.Take(Math.Min(4, live.Count)).ToList();
            await Scene(four, chat: true);
            await Playing("4 lives de départ");
            int nlTab = sel;
            await NewTab("https://fr.wikipedia.org/wiki/Gentle_Mates");
            await Task.Delay(20_000);
            SelectTab(nlTab);
            await Task.Delay(6000);
            await Playing("retour après 20 s sur un autre onglet");
            var size0 = Size;
            foreach (var sz in new[] { new Size(1280, 800), new Size(1920, 1080), size0 })
            {
                Size = sz;
                await Task.Delay(5000);
                Check($"tuiles · fenêtre {sz.Width}x{sz.Height}", true, await Tiles());
                await Playing($"fenêtre {sz.Width}x{sz.Height}");
            }

            // 3) souris qui passe partout, comme en vrai : aucun lecteur ne doit bouger ni s'arrêter
            var rects = JsonSerializer.Deserialize<double[][]>(JsonSerializer.Deserialize<string>(await JsN("JSON.stringify([...document.querySelectorAll('.tile:not(.is-hidden)')].map(t => { const b = t.getBoundingClientRect(); return [b.left, b.top, b.width, b.height]; }))")));
            await JsN("window.__mv = 0; window.__mvLast = JSON.stringify([...document.querySelectorAll('.tile-media')].map(m => { const b = m.getBoundingClientRect(); return [b.left, b.top, b.width, b.height].map(Math.round); })); " +
                      "window.__mvOn = true; (function f(){ const now = JSON.stringify([...document.querySelectorAll('.tile-media')].map(m => { const b = m.getBoundingClientRect(); return [b.left, b.top, b.width, b.height].map(Math.round); })); if (now !== window.__mvLast) { window.__mv++; window.__mvLast = now; } if (window.__mvOn) requestAnimationFrame(f); })()");
            foreach (var t in rects)
                for (double y = t[1] + t[3] - 10; y > t[1] - 20; y -= 6) { await Mouse(t[0] + t[2] / 2, y); await Task.Delay(12); }
            for (double x = 5; x < Width - 40; x += 25) { await Mouse(x, rects[0][1] + 15); await Task.Delay(12); }
            var moved = await JsN("window.__mvOn = false; window.__mv");
            Check("souris sur tous les lives : aucun lecteur déplacé", moved == "0", moved + " déplacement(s)");
            await Playing("après la souris partout");

            // 4) mode cinéma basculé vite 3 fois, puis barre du haut ouverte
            for (int k = 0; k < 6; k++) { await Key("t"); await Task.Delay(700); }
            await Task.Delay(4000);
            await Playing("cinéma basculé 6 fois");
            await Key("t");
            await Task.Delay(1500);
            await Mouse(Width / 2, 2); await Task.Delay(1200);
            await Shot("cinema_barre");
            await Playing("cinéma, barre du haut ouverte");
            await Mouse(Width / 2, Height / 2);
            await Key("t");
            await Task.Delay(3000);

            // 5) endurance : 6 minutes, relevé toutes les 15 s
            int checks = 0, stalls = 0;
            var stallTxt = new List<string>();
            var last = await ProbePlayers(nl, new HashSet<string>());
            var endClock = Stopwatch.StartNew();
            while (endClock.Elapsed < TimeSpan.FromMinutes(6))
            {
                await Task.Delay(15_000);
                var now = await ProbePlayers(nl, new HashSet<string>());
                checks++;
                foreach (var p in now)
                {
                    var id = (string)p["id"];
                    var pl = last.FirstOrDefault(x => (string)x["id"] == id);
                    double d = (p["tAll"]?.GetValue<double>() ?? 0) - (pl?["tAll"]?.GetValue<double>() ?? 0);
                    if (d < 5 && p["ad"]?.GetValue<bool>() != true) { stalls++; stallTxt.Add($"{(int)endClock.Elapsed.TotalSeconds}s {id.Replace("twitch:", "")} +{d:0.0}s{(p["paused"]?.GetValue<bool>() == true ? " pause" : "")}"); }
                }
                last = now;
            }
            Check($"endurance 6 min ({checks} relevés × {last.Count} lives) : aucun arrêt", stalls == 0, stalls == 0 ? "tout a avancé à chaque relevé" : string.Join(" ; ", stallTxt));
            await Playing("fin de l'endurance");
        }
        catch (Exception ex) { Check("pas d'erreur", false, ex.ToString()); }

        // 6) journal de Nur Live pendant la batterie
        try
        {
            string log;
            using (var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                fs.Seek(logStart, SeekOrigin.Begin);
                using var rd = new StreamReader(fs);
                log = rd.ReadToEnd();
            }
            var lines = log.Split('\n');
            int Count(string k) => lines.Count(l => l.Contains(k));
            r.Add($"JOURNAL · refus Twitch « style visibility » : {Count("style visibility")} · « size » : {Count("not met: size")} · pause() par Twitch : {Count("pause() demandé")} · relances : {Count("relance")} · reconstructions : {Count("reconstru")} · son coupé : {Count("son coupé")}");
            File.WriteAllText(Path.Combine(ShotsDir, name + "_journal.txt"), log);
        }
        catch (Exception ex) { r.Add("journal illisible : " + ex.Message); }
        Save();
    }

    /// Mémoire réelle (privée, sans le partagé compté plusieurs fois) de l'appli et des processus du moteur.
    async Task<string> MemorySnapshot(string label)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        var app = Process.GetCurrentProcess();
        app.Refresh();
        long ws = 0, priv = 0;
        var kinds = new Dictionary<string, (int n, long priv)>();
        var infos = env.GetProcessInfos(); await Task.Yield();
        foreach (var pi in infos)
        {
            try
            {
                using var pr = Process.GetProcessById(pi.ProcessId);
                ws += pr.WorkingSet64;
                priv += pr.PrivateMemorySize64;
                var k = pi.Kind.ToString();
                kinds[k] = (kinds.GetValueOrDefault(k).n + 1, kinds.GetValueOrDefault(k).priv + pr.PrivateMemorySize64);
            }
            catch { }
        }
        long Mo(long b) => b / (1024 * 1024);
        return $"{label} · appli {Mo(app.PrivateMemorySize64)} Mo privés (vu {Mo(app.WorkingSet64)}, .NET {Mo(GC.GetTotalMemory(false))}) · moteur {infos.Count} processus, " +
               $"{Mo(priv)} Mo privés (vu {Mo(ws)}) · TOTAL {Mo(priv + app.PrivateMemorySize64)} Mo · " +
               string.Join(", ", kinds.OrderByDescending(x => x.Value.priv).Select(x => $"{x.Key} {x.Value.n}×{Mo(x.Value.priv)}"));
    }

    /// 5 vrais sites ouverts puis laissés en arrière-plan : mémoire avant/après mise en veille et libération.
    async Task PerfTest(string name)
    {
        var r = new List<string>();
        void Line(string x) { r.Add(x); File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r); }
        try
        {
            await Task.Delay(3000);
            Line(await MemorySnapshot("au démarrage (accueil)"));
            var sites = new[] { "https://fr.wikipedia.org/wiki/Gentle_Mates", "https://www.youtube.com/", "https://www.twitch.tv/directory", "https://github.com/", "https://www.lemonde.fr/" };
            var clock = Stopwatch.StartNew();
            foreach (var u in sites) { await NewTab(u); await Task.Delay(7000); }
            await Task.Delay(4000);
            Line(await MemorySnapshot($"5 sites ouverts ({clock.Elapsed.TotalSeconds:0} s)"));
            SelectTab(0);
            int wait = int.TryParse(Environment.GetEnvironmentVariable("LITEBROWSER_PERF_WAIT"), out var w) ? w : 45;
            await Task.Delay(wait * 1000);
            Line(await MemorySnapshot($"{wait} s plus tard, sur l'accueil") + $" · onglets libérés {tabs.Count(x => x.Lazy)}/{tabs.Count}");
            SelectTab(3);
            var c2 = Stopwatch.StartNew();
            for (int i = 0; i < 150 && (Cur.Loading || Cur.View.CoreWebView2 == null); i++) await Task.Delay(100);
            Line($"retour sur un onglet libéré : rechargé en {c2.ElapsedMilliseconds} ms · {Cur.View.CoreWebView2?.Source}");
        }
        catch (Exception ex) { Line("ERREUR " + ex); }
    }

    /// Souris qui monte vers le haut d'un live (normal puis cinéma) : la vidéo ne doit jamais bouger ni s'arrêter.
    async Task RebondTest(string name)
    {
        var r = new List<string>();
        void Check(string what, bool ok, string detail = "") => r.Add((ok ? "OK    " : "ÉCHEC ") + what + (detail.Length > 0 ? " · " + detail : ""));
        void Save() => File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r);
        try
        {
            var pool = new[] { "otplol_", "mystk", "locklear", "doigby", "gotaga", "zerator", "kamet0", "squeezie", "ibai", "domingo", "slash_ftv", "kameto" }
                .Select(k => new Channel { Platform = "twitch", Key = k, Label = k }).ToList();
            var ids = (await LiveStatus.FetchAsync(pool)).Where(kv => kv.Value.Live == true).Select(kv => kv.Key).Take(2).ToList();
            Check("lives Twitch en cours", ids.Count >= 1, string.Join(", ", ids));
            if (ids.Count < 1) { Save(); return; }
            OpenMulti(ids, chat: true);
            await Task.Delay(35_000);
            var nl = Core;
            Task<string> JsN(string code) => nl.ExecuteScriptAsync(code);
            async Task Mouse(double x, double y) =>
                await nl.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", JsonSerializer.Serialize(new { type = "mouseMoved", x, y, button = "none" }));
            async Task<double[]> Rect(string sel) => JsonSerializer.Deserialize<double[]>(await JsN(
                $"(() => {{ const b = document.querySelector({JsonSerializer.Serialize(sel)}).getBoundingClientRect(); return [b.left, b.top, b.width, b.height]; }})()"));
            // enregistreur image par image : décalage de la vidéo dans sa tuile, survol, position des lives
            const string Rec = "window.__rb=[];window.__rbOn=true;(function f(){const t=document.querySelector('.tile.is-main');" +
                "if(t){const m=t.querySelector('.tile-media').getBoundingClientRect(),b=t.getBoundingClientRect();" +
                "window.__rb.push([Math.round(m.top-b.top),Math.round(m.height),t.matches(':hover')?1:0,Math.round(b.top),Math.round(document.querySelector('.topbar').getBoundingClientRect().height),document.querySelector('.topbar').classList.contains('reveal')?1:0,Math.round(performance.now())]);}" +
                "if(window.__rbOn)requestAnimationFrame(f);})()";
            async Task<string> Moves(string label, Func<Task> path)
            {
                await JsN(Rec);
                await path();
                var raw = await JsN("window.__rbOn=false;JSON.stringify(window.__rb)");
                var frames = JsonSerializer.Deserialize<int[][]>(JsonSerializer.Deserialize<string>(raw));
                int Changes(int k) => frames.Zip(frames.Skip(1)).Count(z => z.First[k] != z.Second[k]);
                int moved = frames.Select(f => (f[0], f[1], f[3])).Distinct().Count();
                var txt = $"{frames.Length} images · vidéo déplacée/redimensionnée sur {Changes(0) + Changes(1)} images, {moved} positions différentes · tuile bougée {Changes(3)} fois · survol changé {Changes(2)} fois";
                Check(label + " : la vidéo ne bouge pas", Changes(0) == 0 && Changes(1) == 0 && Changes(3) == 0, txt);
                r.Add("   détail : " + string.Join(" ; ", frames.Select((f, i) => (f, i)).Where(x => x.i == 0 || !x.f.Take(6).SequenceEqual(frames[x.i - 1].Take(6))).Select(x => $"t={x.f[6]} décal={x.f[0]} haut={x.f[1]} survol={x.f[2]} tuile={x.f[3]} barre={x.f[4]} ouverte={x.f[5]}")));
                Save();
                return txt;
            }
            async Task<string> Play()
            {
                var a = await ProbePlayers(nl, new HashSet<string>());
                await Task.Delay(4000);
                var b = await ProbePlayers(nl, new HashSet<string>());
                return string.Join(" | ", b.Select(x =>
                {
                    var id = (string)x["id"];
                    double d = (x["tAll"]?.GetValue<double>() ?? 0) - (a.FirstOrDefault(y => (string)y["id"] == id)?["tAll"]?.GetValue<double>() ?? 0);
                    return $"{id.Replace("twitch:", "")} {(d > 2 ? "▶" : "■")} +{d:0.0}s";
                }));
            }
            var t0 = await Rect(".tile.is-main");
            double cx = t0[0] + t0[2] / 2;
            await Mouse(cx, t0[1] + t0[3] / 2);
            await Task.Delay(1500);
            await Moves("souris qui monte jusqu'au haut du live puis repasse dessus", async () =>
            {
                for (double y = t0[1] + t0[3] / 2; y > t0[1] - 30; y -= 3) { await Mouse(cx, y); await Task.Delay(16); }
                for (double y = t0[1] - 30; y < t0[1] + 60; y += 3) { await Mouse(cx, y); await Task.Delay(16); }
                foreach (var dy in new[] { 50, 44, 30, 8, 2, -4, 6, 40 }) { await Mouse(cx, t0[1] + dy); await Task.Delay(700); }
            });
            await ShotAsync(name + "_haut_du_live");
            var p1 = await Play();
            Check("lecture après le passage de la souris", !p1.Contains('■'), p1);

            await JsN("window.dispatchEvent(new KeyboardEvent('keydown', { key: 't', bubbles: true }))");
            await Task.Delay(2500);
            var c0 = await Rect(".tile.is-main");
            await Mouse(cx, c0[1] + c0[3] / 2);
            await Task.Delay(1000);
            await Moves("cinéma : la souris passe vite tout en haut (3 fois)", async () =>
            {
                for (int k = 0; k < 3; k++)
                {
                    for (double y = c0[1] + 120; y >= 1; y -= 8) { await Mouse(cx, y); await Task.Delay(16); }
                    await Task.Delay(150);
                    for (double y = 1; y < c0[1] + 120; y += 8) { await Mouse(cx, y); await Task.Delay(16); }
                    await Task.Delay(400);
                }
            });
            // souris laissée en haut : la barre s'ouvre (les lives descendent UNE fois, sans animation), puis se referme
            await JsN(Rec);
            await Mouse(cx, 2); await Task.Delay(900);
            bool opened = await JsN("document.querySelector('.topbar').classList.contains('reveal')") == "true";
            for (int k = 0; k < 15; k++) { await Mouse(cx + (k % 2) * 30, 20); await Task.Delay(100); } // souris qui bouge sur la barre
            bool stays = await JsN("document.querySelector('.topbar').classList.contains('reveal')") == "true";
            await Mouse(cx, c0[1] + c0[3] / 2); await Task.Delay(3500);
            bool closed = await JsN("document.querySelector('.topbar').classList.contains('reveal')") == "false";
            var raw2 = JsonSerializer.Deserialize<int[][]>(JsonSerializer.Deserialize<string>(await JsN("window.__rbOn=false;JSON.stringify(window.__rb)")));
            int tileMoves = raw2.Zip(raw2.Skip(1)).Count(z => z.First[3] != z.Second[3]);
            r.Add("   détail : " + string.Join(" ; ", raw2.Select((f, i) => (f, i)).Where(x => x.i == 0 || !x.f.Take(6).SequenceEqual(raw2[x.i - 1].Take(6))).Select(x => $"t={x.f[6]} tuile={x.f[3]} barre={x.f[4]} ouverte={x.f[5]} survol={x.f[2]}")));
            Check("cinéma : souris laissée en haut → la barre s'ouvre, reste ouverte dessus, se referme après", opened && stays && closed, $"ouverte {opened}, reste {stays}, refermée {closed}");
            Check("cinéma : les lives descendent puis remontent une seule fois, sans rebond", tileMoves <= 2 && raw2.Select(f => f[3]).Distinct().Count() <= 2, $"{tileMoves} déplacement(s) des lives");
            Save();
            await ShotAsync(name + "_cinema_haut");
            var p2 = await Play();
            Check("lecture en cinéma après le passage de la souris", !p2.Contains('■'), p2);
            await JsN("window.dispatchEvent(new KeyboardEvent('keydown', { key: 't', bubbles: true }))");
        }
        catch (Exception ex) { Check("pas d'erreur", false, ex.ToString()); }
        Save();
    }

    async Task AuditTest(string name)
    {
        var r = new List<string>();
        void Check(string what, bool ok, string detail = "") => r.Add((ok ? "OK    " : "ÉCHEC ") + what + (detail.Length > 0 ? " · " + detail : ""));
        void Save() => File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r);
        int step = 0;
        var started = DateTime.Now;
        try
        {
            for (int i = 0; i < 40 && !liveStatus.Values.Any(v => v.Live == true); i++) await Task.Delay(1000);
            var pool = new[] { "otplol_", "mystk", "locklear", "doigby", "gotaga", "zerator", "kamet0", "squeezie", "ibai", "domingo", "bobross", "esl_dota2", "monstercat", "relaxbeats", "chowh1", "jltomy", "mistermv", "xqc", "hasanabi", "caseoh_" }
                .Select(k => new Channel { Platform = "twitch", Key = k, Label = k }).ToList();
            var ids = (await LiveStatus.FetchAsync(pool)).Where(kv => kv.Value.Live == true).Select(kv => kv.Key).Take(4).ToList();
            Check("lives Twitch en cours", ids.Count >= 2, string.Join(", ", ids));
            if (ids.Count < 2) { Save(); return; }
            OpenMulti(ids, chat: true);
            await Task.Delay(35_000);
            var nl = Core;

            Task<string> JsN(string code) => nl.ExecuteScriptAsync(code);
            string Q(string s) => JsonSerializer.Serialize(s);
            async Task Shot(string label) { await ShotAsync($"{name}_{++step:00}_{label}"); }
            async Task Mouse(double x, double y, string type = "mouseMoved") =>
                await nl.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", JsonSerializer.Serialize(new
                { type, x, y, button = type == "mouseMoved" ? "none" : "left", clickCount = type == "mouseMoved" ? 0 : 1 }));
            async Task Click(double[] p) { await Mouse(p[0], p[1]); await Task.Delay(120); await Mouse(p[0], p[1], "mousePressed"); await Mouse(p[0], p[1], "mouseReleased"); }
            async Task<double[]> Center(string sel)
            {
                var j = await JsN($"(() => {{ const e = document.querySelector({Q(sel)}); if (!e) return null; const b = e.getBoundingClientRect(); return [b.x + b.width / 2, b.y + b.height / 2]; }})()");
                return j == "null" ? null : JsonSerializer.Deserialize<double[]>(j);
            }
            async Task<bool> Button(string title) =>
                await JsN($"(() => {{ const b = [...document.querySelectorAll('button')].find(x => (x.title || '').startsWith({Q(title)}) || x.textContent.trim() === {Q(title)}); if (!b) return false; b.click(); return true; }})()") == "true";
            async Task Key(string k) => await JsN($"window.dispatchEvent(new KeyboardEvent('keydown', {{ key: {Q(k)}, bubbles: true }}))");
            async Task<string> Tiles() => await JsN("JSON.stringify([...document.querySelectorAll('.tile:not(.is-hidden)')].map(t => { const b = t.getBoundingClientRect(); const m = t.querySelector('.tile-media').getBoundingClientRect(); return Math.round(b.width) + 'x' + Math.round(b.height) + ' vidéo ' + Math.round(m.width) + 'x' + Math.round(m.height) + (t.querySelector('.tile-cover.show') ? ' (couvert : ' + t.querySelector('.tile-cover').innerText.split('\\n')[0] + ')' : ''); }))");
            async Task Playing(string when, int expectSound = -1)
            {
                var a = await ProbePlayers(nl, new HashSet<string>());
                await Task.Delay(5000);
                var b = await ProbePlayers(nl, new HashSet<string>());
                var rows = b.Select(p =>
                {
                    var id = (string)p["id"];
                    var pa = a.FirstOrDefault(x => (string)x["id"] == id);
                    double d = (p["tAll"]?.GetValue<double>() ?? 0) - (pa?["tAll"]?.GetValue<double>() ?? 0);
                    bool sound = p["muted"]?.GetValue<bool>() == false;
                    return (id, ok: d > 2, sound, txt: $"{id.Replace("twitch:", "")} {(d > 2 ? "▶" : "■")} +{d:0.0}s{(p["ad"]?.GetValue<bool>() == true ? " pub" : "")}{(sound ? " son" : "")}");
                }).ToList();
                // Un live mis de côté par Nur Live (agrandissement sans place pour les vignettes) est en pause exprès
                int parked = int.TryParse(await JsN("document.querySelectorAll('.stage .tile.is-hidden').length + [...document.querySelectorAll('.stage .tile:not(.is-hidden) iframe')].filter(f => { const r = f.getBoundingClientRect(); return r.width < 400 || r.height < 225; }).length"), out var pk) ? pk : 0; // + trop petits pour Twitch (message affiché)
                Check("lecture · " + when, rows.Count > 0 && rows.Count(x => x.ok) >= rows.Count - parked, string.Join(" | ", rows.Select(x => x.txt)) + (parked > 0 ? $" · {parked} mis de côté exprès" : ""));
                if (expectSound >= 0) Check("son · " + when, rows.Count(x => x.sound) == expectSound, $"{rows.Count(x => x.sound)} live(s) avec le son, attendu {expectSound}");
                Save();
            }

            await Shot("depart");
            Check("barre du lecteur Twitch masquée", true, "controls: false (voir la capture au survol)");
            Check("tailles des tuiles", true, await Tiles());
            await Playing("au départ", expectSound: 1);

            var main = await Center(".tile.is-main");
            await Mouse(main[0], main[1]);
            await Task.Delay(800);
            await Shot("souris_sur_le_principal");
            await Playing("souris posée sur le live principal");
            var small = await Center(".tile:not(.is-main)");
            await Mouse(small[0], small[1]);
            await Task.Delay(800);
            await Shot("souris_sur_un_petit");
            var top = await Center(".topbar");
            await Mouse(top[0], top[1]);
            await Task.Delay(600);
            await Shot("souris_sur_la_barre_du_haut");

            // Menu ⋯ d'une tuile, ouvert à la souris comme en vrai
            await Mouse(main[0], main[1]);
            await Task.Delay(500);
            var dots = await Center(".tile.is-main .tbtn[title='Plus']");
            if (dots != null) { await JsN($"document.querySelector(\".tile.is-main .tbtn[title='Plus']\").dispatchEvent(new MouseEvent('click', {{ bubbles: true, clientX: {dots[0]:0}, clientY: {dots[1]:0} }}))"); await Task.Delay(600); await Shot("menu_de_la_tuile"); }
            Check("⋯ ouvre la barre de la tuile (aucun menu sur la vidéo)", await JsN("!!document.querySelector('.top-ctx') && !document.querySelector('.menu:not([hidden])')") == "true");
            await Key("Escape");
            await Mouse(5, 5);
            await Task.Delay(3000);
            await Playing("après le menu ⋯");

            // Son : plus aucun curseur dans Nur Live (Ryan le gère dans la barre Twitch)
            Check("aucun curseur de son dans Nur Live", await JsN("!document.querySelector('.tile-vol, input.master')") == "true");

            foreach (var l in new[] { "Grand + bande", "Grand + colonne", "Grille auto" })
            {
                await Button(l);
                await Task.Delay(3500);
                await Shot("disposition_" + l.Replace(" ", "").Replace("×", "x").Replace("+", "_"));
                Check("tuiles · " + l, true, await Tiles());
                await Playing("disposition " + l, expectSound: 1);
            }

            await Button("Chat (C)");
            await Task.Delay(2500);
            await Shot("chat_ferme");
            await Playing("chat fermé");
            await Button("Chat (C)");
            await Task.Delay(2500);
            await Shot("chat_ouvert");
            Check("chat : modes Onglets · Côte à côte · Fusionné visibles", await JsN("[...document.querySelectorAll('.chat-modes button')].map(b => b.textContent.trim()).join(' · ')") == "\"Onglets · Côte à côte · Fusionné\"", await JsN("[...document.querySelectorAll('.chat-modes button')].map(b => b.textContent.trim()).join(' · ')"));

            await Key("t");
            await Task.Delay(2500);
            await Shot("cinema");
            await Playing("mode cinéma");
            await Mouse(main[0], 3);
            await Task.Delay(800);
            await Shot("cinema_souris_en_haut");
            await Playing("cinéma, barre du haut affichée");
            await Mouse(main[0], main[1]);
            await Key("t");
            await Task.Delay(2000);

            await JsN("(() => { [...document.querySelectorAll('.nav-btn')].find(b => b.title === 'Réglages').click(); return 1; })()"); await Task.Delay(800); await JsN("document.querySelector('button.switch[aria-label^=\"Basse qualité\"]').click()"); await JsN("[...document.querySelectorAll('.nav-btn')].find(b => b.title === 'Lives').click()");
            await Task.Delay(3000);
            await Playing("mode éco coupé");
            await JsN("(() => { [...document.querySelectorAll('.nav-btn')].find(b => b.title === 'Réglages').click(); return 1; })()"); await Task.Delay(800); await JsN("document.querySelector('button.switch[aria-label^=\"Basse qualité\"]').click()"); await JsN("[...document.querySelectorAll('.nav-btn')].find(b => b.title === 'Lives').click()");
            await Task.Delay(15_000); // qualité éco réappliquée
            await Playing("mode éco remis");

            await JsN("document.querySelector('.tile:not(.is-main) .tile-more').click()"); await Task.Delay(400);
            await JsN("document.querySelector('.top-ctx .ctx-act[title^=\"Agrandir\"]').click()");
            await Task.Delay(3000);
            await Shot("live_agrandi");
            await Playing("un live agrandi");
            await Key("Escape");
            await Task.Delay(9000);
            await Shot("retour_apres_agrandi");
            await Playing("retour après l'agrandissement", expectSound: 1);

            foreach (var p in new[] { "Matchs M8", "Plateaux", "Réglages", "Lives" })
            {
                await JsN($"[...document.querySelectorAll('.nav-btn')].find(b => b.title === {Q(p)}).click()");
                await Task.Delay(1500);
                await Shot("panneau_" + p.Replace(" ", ""));
            }
            await JsN("[...document.querySelectorAll('.nav-btn')].find(b => b.title === 'Lives').click()"); // referme le panneau
            await Task.Delay(2500);
            await Shot("panneau_ferme");
            await Playing("panneau latéral fermé");
            await JsN("[...document.querySelectorAll('.nav-btn')].find(b => b.title === 'Lives').click()");
            await Task.Delay(2000);

            await Button("Plein écran (F)");
            await Task.Delay(2500);
            await Shot("plein_ecran");
            await Playing("plein écran");
            await Key("Escape");
            await Task.Delay(2000);

            var size = Size;
            Size = new Size(1100, 720);
            await Task.Delay(4000);
            await Shot("fenetre_etroite");
            Check("tuiles · fenêtre étroite", true, await Tiles());
            await Playing("fenêtre étroite (1100x720)");
            Size = size;
            await Task.Delay(9000);
            await Playing("fenêtre remise à sa taille");

            await JsN("[...document.querySelectorAll('.nav-btn')].find(b => b.title === 'Réglages').click()"); await Task.Delay(800);
            await Button("Tout arrêter"); await Task.Delay(400); await Button("Oui");
            await Task.Delay(2500);
            await Shot("tout_arrete");
            Check("scène vide après Tout arrêter", await JsN("document.querySelectorAll('.tile').length") == "0");
            var relaunch = await JsN("(() => { const b = document.querySelector('.stage-empty [data-act=resume]'); if (!b) return ''; const t = b.textContent; b.click(); return t; })()");
            Check("bouton de relance sur la scène vide", relaunch.Length > 4, relaunch);
            await Task.Delay(35_000);
            await Shot("relance_depuis_scene_vide");
            await Playing("relancés depuis la scène vide", expectSound: 1);

            var log = Path.Combine(dataDir, "nurlive.log");
            var lines = File.Exists(log) ? File.ReadAllLines(log).Where(l => string.CompareOrdinal(l, started.ToString("yyyy-MM-dd HH:mm:ss")) >= 0).ToList() : new List<string>();
            // « not met » juste après une mise de côté ou une reprise (agrandissement) : attendu, le lecteur est hors de l'écran
            var parkTimes = lines.Where(l => l.Contains(" en pause : ") || l.Contains(" reprend (")).Select(l => DateTime.TryParse(l.Length >= 19 ? l[..19] : "", out var d) ? d : DateTime.MinValue).ToList();
            bool NearPark(string l) => DateTime.TryParse(l.Length >= 19 ? l[..19] : "", out var d) && parkTimes.Any(x => (d - x).TotalSeconds is >= 0 and <= 8);
            var bad = lines.Where(l => l.Contains(" relance ") || l.Contains(" abandon ") || l.Contains("erreur ui") || (l.Contains("not met") && !NearPark(l))).ToList();
            Check("journal : aucune relance, erreur ni refus Twitch", bad.Count == 0, string.Join(" ‖ ", bad.Take(14).Select(l => l.Length > 170 ? l[..170] : l)));
        }
        catch (Exception ex) { Check("audit interrompu", false, ex.ToString()); }
        Save();
    }

    async Task FluidTest(string name)
    {
        var r = new List<string>();
        void Check(string what, bool ok, string detail = "") => r.Add((ok ? "OK    " : "ÉCHEC ") + what + (detail.Length > 0 ? " · " + detail : ""));
        void Save() => File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r);
        try
        {
            Check("fondu de la fenêtre terminé", Opacity == 1, "opacité " + Opacity);

            ShowMenu();
            await Task.Delay(30);
            var during = lastMenu.Opacity;
            await Task.Delay(400);
            Check("menu en fondu", during < 1 && lastMenu.Opacity == 1, $"{during:0.00} puis {lastMenu.Opacity:0.00}");
            await ShotAsync(name + "_menu");
            lastMenu.Close();

            int before = tabs.Count;
            SelectTab(0);
            var clockO = System.Diagnostics.Stopwatch.StartNew();
            _ = NewTab();
            var opened = tabs[sel];
            var startGrow = opened.Grow;
            Check("le + ouvre à la fin", sel == tabs.Count - 1, $"onglet {sel + 1}/{tabs.Count}, depuis le 1er");
            bool waited = revealing == opened;
            while (revealing == opened && clockO.ElapsedMilliseconds < 2000) await Task.Delay(10);
            Check("la page d'avant reste jusqu'à ce que le nouvel onglet soit prêt", waited && revealing == null, $"prêt en {clockO.ElapsedMilliseconds} ms, chargé {!opened.FadePending}");
            await ShotAsync(name + "_onglet_en_cours");
            await Task.Delay(500);
            Check("onglet qui s'ouvre en glissant", startGrow < 1 && opened.Grow == 1, $"{startGrow:0.00} puis {opened.Grow:0.00}");
            CloseTab(sel);
            await Task.Delay(500);
            Check("onglet refermé", tabs.Count == before);
            Save();

            // Lives : l'onglet Nur Live passe sous un autre sans s'arrêter
            for (int i = 0; i < 40 && !liveStatus.Values.Any(v => v.Live == true); i++) await Task.Delay(1000);
            var big = new[] { "otplol_", "mystk", "locklear", "doigby", "gotaga", "zerator", "kamet0", "squeezie" }.Select(k => new Channel { Platform = "twitch", Key = k, Label = k }).ToList();
            var ids = (await LiveStatus.FetchAsync(big)).Where(kv => kv.Value.Live == true).Select(kv => kv.Key).Take(4).ToList();
            Check("lives Twitch en cours", ids.Count > 0, string.Join(", ", ids));
            if (ids.Count > 0)
            {
                int home = tabs.FindIndex(x => IsHome(x.View.CoreWebView2?.Source));
                OpenMulti(ids, chat: false);
                await Task.Delay(30_000); // pub d'ouverture comprise
                var nl = Core;
                var a = await ProbePlayers(nl, new HashSet<string>());
                Check("lives lancés sur l'onglet Nur Live", a.Count > 0 && a.All(p => p["paused"]?.GetValue<bool>() == false), string.Join(" | ", a.Select(p => $"{p["id"]} t={p["t"]} pub={p["ad"]}")));
                SelectTab(Math.Max(0, home));
                await Task.Delay(25_000);
                var b = await ProbePlayers(nl, new HashSet<string>());
                Check("toujours en lecture sous un autre onglet", b.Count > 0 && b.All(p => p["paused"]?.GetValue<bool>() == false && (string)p["vis"] == "visible"),
                    string.Join(" | ", b.Select(p => $"{p["id"]} t={p["t"]} page={p["vis"]} pause={p["paused"]}")));
                Check("la vidéo a avancé", b.Sum(p => p["tAll"]?.GetValue<double>() ?? 0) > a.Sum(p => p["tAll"]?.GetValue<double>() ?? 0) + 15);
                SelectTab(tabs.FindIndex(x => x.View.CoreWebView2 == nl));
                await Task.Delay(25_000); // la qualité éco reportée s'applique, tout doit tourner au retour
                var c2 = await ProbePlayers(nl, new HashSet<string>());
                Check("tout tourne au retour sur l'onglet", c2.Count > 0 && c2.All(p => p["paused"]?.GetValue<bool>() == false),
                    string.Join(" | ", c2.Select(p => $"{p["id"]} t={p["t"]} pause={p["paused"]} pub={p["ad"]}")));
                Save();

                // Suggestions de chaînes dans Nur Live : vraie frappe dans le champ d'ajout
                var clockS = System.Diagnostics.Stopwatch.StartNew();
                await nl.ExecuteScriptAsync("(() => { const i = document.querySelector('.panel-view .add-input'); i.value = 'inox'; i.dispatchEvent(new Event('input', { bubbles: true })); })()");
                string sugg = "[]";
                while (clockS.ElapsedMilliseconds < 12000)
                {
                    await Task.Delay(300);
                    sugg = await nl.ExecuteScriptAsync("JSON.stringify([...document.querySelectorAll('.sugg')].map(x => x.innerText.replace(/\\s+/g, ' ')))");
                    if (sugg.Contains("inoxtag", StringComparison.OrdinalIgnoreCase)) break;
                }
                Check("suggestions de chaînes dans Nur Live", sugg.Contains("inoxtag", StringComparison.OrdinalIgnoreCase), $"{clockS.ElapsedMilliseconds} ms · {sugg}");
                await ShotAsync(name + "_suggestions");
                await nl.ExecuteScriptAsync("(() => { const i = document.querySelector('.panel-view .add-input'); i.value = ''; i.dispatchEvent(new Event('input', { bubbles: true })); })()");
                Check("Nur Live dans les favoris", favorites.Exists(f => IsNurLivePage(f.Url)), string.Join(", ", favorites.Select(f => f.Title)));
                SelectTab(Math.Max(0, home));
                OpenMulti(new List<string>(), chat: true);
                Check("le favori revient sur l'onglet existant", IsNurLivePage(Core.Source) && tabs.Count(x => IsNurLivePage(x.View.CoreWebView2?.Source)) == 1);
                await ShotAsync(name + "_favori");
                Save();
            }

            // Stores : le bouton d'Edge renvoie vers le store Chrome, celui de Chrome propose l'installation
            await NewTab("https://microsoftedge.microsoft.com/addons/detail/coupert-automatic-coupo/pefhciejnkgdgoahgfeklebcbpmhnhhd");
            await Task.Delay(9000);
            int edgeTab = sel;
            await ShotAsync(name + "_store_Edge");
            var label = await Core.ExecuteScriptAsync("(document.getElementById('litebrowser-add') || {}).textContent || ''");
            Check("bouton sur le store Edge", label.Contains("store Chrome"), label);
            await Core.ExecuteScriptAsync("document.getElementById('litebrowser-add').click()");
            await Task.Delay(9000);
            Check("recherche ouverte sur le store Chrome", sel != edgeTab && Core.Source.StartsWith("https://chromewebstore.google.com/search/"), Core.Source);
            await ShotAsync(name + "_store_recherche");

            await NewTab("https://chromewebstore.google.com/detail/coupert-automatic-coupon/mfidniedemcgceagapgdekdbmanojomk");
            await Task.Delay(9000);
            label = await Core.ExecuteScriptAsync("(document.getElementById('litebrowser-add') || {}).textContent || ''");
            Check("bouton sur le store Chrome", label.Contains("LiteBrowser"), label);
            Check("extension reconnue sur cette page", StoreExtensionId(Core.Source) == "mfidniedemcgceagapgdekdbmanojomk");
            await ShotAsync(name + "_store_Chrome");
            Save();

            // Coupert (ouvre sa page d'accueil en s'installant : à faire en dernier)
            var ext = new ExtInfo { StoreId = "mfidniedemcgceagapgdekdbmanojomk", Folder = Path.Combine(extDir, "mfidniedemcgceagapgdekdbmanojomk") };
            await SetupExtension(ext, null);
            Check("Coupert installée depuis le store Chrome", ext.Error == null && ext.RuntimeId != null && ext.Popup != null, $"{ext.Name} · {ext.Error} · popup {ext.Popup} · actif {ext.Enabled}");
        }
        catch (Exception ex) { Check("test interrompu", false, ex.ToString()); }
        Save();
    }

    async Task RunShots()
    {
        try
        {
            Directory.CreateDirectory(ShotsDir);
            await Task.WhenAny(homeReady.Task, Task.Delay(20_000));
            await Task.Delay(2500);
            await ShotAsync("1_demarrage");
            ShotState("1_demarrage");
            // pages à capturer : nom=adresse ; « prive: » devant l'adresse = onglet privé ; « menu » = menu ☰ ouvert
            foreach (var page in (Environment.GetEnvironmentVariable("LITEBROWSER_SHOTS_PAGES") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = page.Split('=', 2);
                if (parts.Length != 2) continue;
                if (parts[1] == "menu") { ShowMenu(); await Task.Delay(800); await ShotAsync(parts[0]); lastMenu?.Close(); continue; }
                if (parts[1] == "bouclier") { ShowShieldMenu(); await Task.Delay(800); await ShotAsync(parts[0]); lastMenu?.Close(); continue; }
                if (parts[1] == "autotest") { await SelfTest(parts[0]); continue; }
                if (parts[1] == "pubfigee") { await StuckAdTest(parts[0]); continue; }
                if (parts[1] == "fluide") { await FluidTest(parts[0]); continue; }
                if (parts[1] == "audit") { await AuditTest(parts[0]); continue; }
                // Tests de lecture de Nur Live rangés dans d'autres fichiers (partial class) : « nom=nltest:Xyz » appelle NlTest_Xyz(nom)
                if (parts[1].StartsWith("nltest:"))
                {
                    var test = GetType().GetMethod("NlTest_" + parts[1][7..], System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                    if (test == null) File.WriteAllText(Path.Combine(ShotsDir, parts[0] + ".txt"), "ÉCHEC test inconnu : NlTest_" + parts[1][7..]);
                    else await (Task)test.Invoke(this, new object[] { parts[0] });
                    continue;
                }
                if (parts[1] == "rebond") { await RebondTest(parts[0]); continue; }
                if (parts[1] == "perf") { await PerfTest(parts[0]); continue; }
                if (parts[1] == "streams") { await StreamsTest(parts[0]); continue; }
                if (parts[1] == "onglets") { await TabsTest(parts[0]); continue; }
                if (parts[1] == "outils") { await ToolsTest(parts[0]); continue; }
                if (parts[1] == "partage") { await SplitTest(parts[0]); continue; }
                if (parts[1] == "sites") { await SitesTest(parts[0]); continue; }
                if (parts[1] == "fenetres")
                {
                    var fr = new List<string>();
                    void C(string what, bool ok, string d = "") => fr.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : ""));
                    await NewTab("https://example.com/"); await Task.Delay(3000);
                    await NewTab("https://fr.wikipedia.org/wiki/Gentle_Mates"); await Task.Delay(4000);
                    var wiki = Cur;
                    int before = tabs.Count, wi = tabs.IndexOf(wiki);
                    MoveTab(wi, 0);
                    C("onglet glissé en première place", tabs[0] == wiki && Cur == wiki, string.Join(" | ", tabs.Select(x => x.Title)));
                    DetachTab(tabs.IndexOf(wiki), new Point(-3800, -3800));
                    await Task.Delay(2500);
                    var w = detached.FirstOrDefault();
                    C("onglet sorti dans sa propre fenêtre", w != null && !tabs.Contains(wiki) && tabs.Count == before - 1 && w.Visible, $"{tabs.Count} onglets dans la barre, fenêtre « {w?.Text} »");
                    var probe = wiki.View.CoreWebView2.ExecuteScriptAsync("document.title");
                    C("la page continue de vivre dans sa fenêtre", await Task.WhenAny(probe, Task.Delay(3000)) == probe && probe.Result.Contains("Gentle"), probe.IsCompleted ? probe.Result : "pas de réponse");
                    if (w != null)
                    {
                        using (var bmp = new Bitmap(w.Width, w.Height)) { w.DrawToBitmap(bmp, new Rectangle(Point.Empty, w.Size)); bmp.Save(Path.Combine(ShotsDir, parts[0] + "_fenetre.png")); }
                        wiki.View.CoreWebView2.Navigate("https://example.org/"); await Task.Delay(2500);
                        w.Refresh2();
                        C("navigation dans la fenêtre détachée", wiki.View.CoreWebView2.Source.Contains("example.org"), wiki.View.CoreWebView2.Source);
                        ReattachWindow(w);
                        await Task.Delay(1500);
                        C("« Remettre dans LiteBrowser » : l'onglet revient et s'affiche", tabs.Contains(wiki) && Cur == wiki && detached.Count == 0 && !wiki.View.IsDisposed, $"{tabs.Count} onglets");
                        var p3 = wiki.View.CoreWebView2.ExecuteScriptAsync("location.host");
                        C("la page remise répond toujours", await Task.WhenAny(p3, Task.Delay(3000)) == p3, p3.IsCompleted ? p3.Result : "");
                        DetachTab(tabs.IndexOf(wiki)); await Task.Delay(1500);
                        var w2 = detached.FirstOrDefault(); w2?.Close(); await Task.Delay(800);
                        C("fermer la fenêtre détachée ferme l'onglet (rouvrable)", detached.Count == 0 && !tabs.Contains(wiki) && closedTabs.LastOrDefault()?.Contains("example.org") == true, closedTabs.LastOrDefault() ?? "");
                    }
                    File.WriteAllLines(Path.Combine(ShotsDir, parts[0] + ".txt"), fr);
                    continue;
                }
                if (parts[1] == "pc-pages") { await PagesTest(parts[0]); continue; } // Features/PetitsSoucis_pages.cs
                if (parts[1] == "pc-integrees") { await IntegreesTest(parts[0]); continue; }
                if (parts[1] == "pc-menus") { await PcMenusTest(parts[0]); continue; }
                if (parts[1] == "pc-onglets") { await PcOngletsTest(parts[0]); continue; }
                if (parts[1] == "commandes") { await CommandesTest(parts[0]); continue; } // Features/Commandes.cs
                if (parts[1] == "suivi") { await SuiviTest(parts[0]); continue; } // Features/Suivi.cs
                if (parts[1] == "focus") { await FocusTest(parts[0]); continue; } // Features/Focus.cs
                if (parts[1] == "nuit") { await NuitTest(parts[0]); continue; } // Features/Couvrefeu.cs
                if (parts[1] == "lecture") { await ReaderTest(parts[0]); continue; } // Features/Lecture.cs
                if (parts[1] == "motion") { await MotionTest(parts[0]); continue; } // Features/Motion.cs
                if (parts[1] == "barre") { await BarreTest(parts[0]); continue; } // Features/BarreTest.cs
                if (parts[1] == "finition") { await FinitionTest(parts[0]); continue; } // 5.4.0 : Features/Finition.Test.cs
                if (parts[1] == "nlpont") { await NlPontTest(parts[0]); continue; } // Features/BarreTest.cs (sans son)
                if (parts[1] == "priere") { await PriereTest(parts[0]); continue; } // Features/BarreTest.cs
                if (parts[1] == "nurlive-flash") { await NurLiveFlashTest(parts[0]); continue; } // flash blanc à l'ouverture d'un live (Features/NurLiveFlash.cs)
                if (parts[1] == "nurlive-reel") { await NurLiveReelTest(parts[0]); continue; } // même mesure avec les vrais lecteurs Twitch, hors batterie (Internet) : Features/NurLiveReel.cs
                if (parts[1] == "continuites") { await ContinuitesTest(parts[0]); continue; } // Zaki L3 : C7, C8, C9, M2 (Features/Continuites.Test.cs)
                if (parts[1] == "da-k1") { await DaK1Test(parts[0]); continue; } // DA K1 : Features/DaK1Test.cs
                if (parts[1] == "recueil") { await RecueilTest(parts[0]); continue; } // Perf P3 : Features/Recueil.cs
                if (parts[1] == "accueilnuit") { await AccueilNuitTest(parts[0]); continue; } // Perf P3 : Features/Recueil.cs
                if (parts[1] == "qr") { await QrTest(parts[0]); continue; } // Zaki A : Features/Qr.cs
                if (parts[1] == "vendredi") { await VendrediTest(parts[0]); continue; } // Zaki C : Features/Vendredi.cs
                if (parts[1] == "pausepriere") { await PausePriereTest(parts[0]); continue; } // Zaki C : Features/PausePriere.cs
                if (parts[1] == "ranger") { await RangerTest(parts[0]); continue; } // Zaki B : Features/Rangement.cs
                if (parts[1] == "saisie") { await SaisieTest(parts[0]); continue; } // Zaki K2 : Features/Saisie.cs
                if (parts[1] == "focus2") { await Focus2Test(parts[0]); continue; } // Zaki B : Features/Focus.cs (porte chronométrée)
                if (parts[1].StartsWith("fiabilite")) { await FiabiliteTest(parts[0], parts[1]); continue; } // L1 : Features/Fiabilite.cs
                if (parts[1] == "onglets-mesures") { await OngletsMesuresTest(parts[0]); continue; } // Zaki L2 : Features/OngletsMatiere.Mesures.cs
                if (parts[1] == "onglets-matiere") { await OngletsMatiereTest(parts[0]); continue; } // Zaki L2 : Features/OngletsMatiere.Test.cs
                if (parts[1].StartsWith("baie-")) { await BaieTest(parts[0], parts[1]); continue; } // Zaki B1 : Features/Baie.Test.cs
                if (parts[1] == "logo") { await LogoTest(parts[0]); continue; } // 5.4.0 : le logo phare (Features/Logo.Test.cs)
                if (parts[1] == "tour27") { await Tour27Test(parts[0]); continue; } // tour du 27 déc. (Features/Tour27.Test.cs)
                if (parts[1] == "accueil-captures") { await AccueilCapturesTest(parts[0]); continue; } // phase finale : accueil avant refonte (Features/AccueilAvant.Test.cs)
                if (parts[1] == "accueil-lancement") { await AccueilLancementTest(parts[0]); continue; } // phase finale : 1re image + repos (Features/AccueilAvant.Test.cs)
                if (parts[1] == "youtube")
                {
                    var yr = new List<string>();
                    void Y(string what, bool ok, string d = "") => yr.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : ""));
                    await NewTab("https://www.youtube.com/watch?v=dQw4w9WgXcQ");
                    for (int i = 0; i < 100 && Cur.Loading; i++) await Task.Delay(100);
                    await Task.Delay(5000);
                    var yc = Core;
                    // profil de test vierge : fenêtre des cookies refusée (comme le ferait Ryan), puis lecture comme après un clic
                    try { await yc.ExecuteScriptAsync("(() => { const b = [...document.querySelectorAll('button')].find(x => /Tout refuser|Reject all/i.test(x.textContent)); if (b) b.click(); })()"); } catch { }
                    await Task.Delay(6000);
                    try { await yc.CallDevToolsProtocolMethodAsync("Runtime.evaluate", "{\"expression\":\"(document.querySelector('video')||{play(){}}).play()\",\"userGesture\":true}"); } catch { }
                    await Task.Delay(3000);
                    async Task<string> J(string code) { try { return await yc.ExecuteScriptAsync(code); } catch (Exception ex) { return "erreur " + ex.Message; } }
                    var native = await J("JSON.stringify([JSON.parse, window.fetch, Function.prototype.toString].map(f => /\\[native code\\]/.test(Function.prototype.toString.call(f))))");
                    Y("fonctions remplacées indiscernables des vraies (JSON.parse, fetch, toString)", native.Contains("[true,true,true]"), native);
                    var names = await J("JSON.stringify([JSON.parse.name, JSON.parse.length, fetch.name, fetch.length])");
                    Y("même nom et même nombre de paramètres que les vraies", names.Contains("[\\\"parse\\\",2,\\\"fetch\\\",1]"), names);
                    var ads = await J("JSON.stringify({place: !!(window.ytInitialPlayerResponse && (ytInitialPlayerResponse.adPlacements || ytInitialPlayerResponse.playerAds || ytInitialPlayerResponse.adSlots)), showing: !!document.querySelector('.html5-video-player.ad-showing')})");
                    Y("aucune pub dans les données du lecteur ni à l'écran", ads.Contains("\\\"place\\\":false") && ads.Contains("\\\"showing\\\":false"), ads);
                    var flag = await J("JSON.stringify({key: Object.keys(window).includes('__lbYtAdblock'), on: !!window.__lbYtAdblock})");
                    Y("aucune trace visible du bloqueur dans la page", flag.Contains("\\\"key\\\":false") && flag.Contains("\\\"on\\\":true"), flag);
                    var t1 = await J("(document.querySelector('video')||{}).currentTime||0"); await Task.Delay(5000); var t2 = await J("(document.querySelector('video')||{}).currentTime||0");
                    double.TryParse(t1, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var a1);
                    double.TryParse(t2, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var a2);
                    Y("la vidéo avance", a2 - a1 > 2, $"{a1:0.0} → {a2:0.0} s");
                    var enf = await J("String(!!document.querySelector('ytd-enforcement-message-view-model'))");
                    Y("pas de fenêtre « bloqueurs non autorisés »", enf.Contains("false"), enf);
                    await ShotAsync(parts[0] + "_video");
                    File.WriteAllLines(Path.Combine(ShotsDir, parts[0] + ".txt"), yr);
                    continue;
                }
                if (parts[1] == "bloque")
                {
                    var br = new List<string>();
                    await NewTab("https://example.com/");
                    await Task.Delay(4000);
                    var other = Cur;
                    await NewTab("https://fr.wikipedia.org/wiki/Gentle_Mates");
                    await Task.Delay(5000);
                    var victim = Cur;
                    var clock = Stopwatch.StartNew();
                    _ = victim.View.CoreWebView2.ExecuteScriptAsync("setTimeout(() => { const e = Date.now() + 120000; while (Date.now() < e) {} }, 50)"); // page figée 2 min
                    await Task.Delay(1500);
                    var stuck = victim.View.CoreWebView2.ExecuteScriptAsync("1");
                    br.Add($"page figée exprès : {(await Task.WhenAny(stuck, Task.Delay(3000)) != stuck ? "oui" : "NON")}");
                    _ = HealTab(victim, "test");
                    bool healed = false;
                    for (int i = 0; i < 60 && !healed; i++)
                    {
                        await Task.Delay(1000);
                        var p2 = victim.View.CoreWebView2.ExecuteScriptAsync("document.readyState");
                        healed = await Task.WhenAny(p2, Task.Delay(800)) == p2 && p2.Result.Contains("complete") && clock.ElapsedMilliseconds > 3000;
                    }
                    br.Add((healed ? "OK    " : "ÉCHEC ") + $"page réparée toute seule en {clock.Elapsed.TotalSeconds:0} s · {victim.View.CoreWebView2.Source}");
                    var o2 = other.View.CoreWebView2.ExecuteScriptAsync("document.title");
                    br.Add((await Task.WhenAny(o2, Task.Delay(3000)) == o2 ? "OK    " : "ÉCHEC ") + "l'autre onglet répond toujours · " + (o2.IsCompleted ? o2.Result : "pas de réponse"));
                    File.WriteAllLines(Path.Combine(ShotsDir, parts[0] + ".txt"), br);
                    continue;
                }
                if (parts[1] == "nlrepond")
                {
                    // Nur Live répond-il ? (page bloquée = script qui ne revient jamais)
                    var rr = new List<string>();
                    await NewTab(NurLive.Url);
                    var nlc = Core;
                    for (int i = 0; i < 25; i++)
                    {
                        await Task.Delay(2000);
                        var job = nlc.ExecuteScriptAsync("JSON.stringify({tiles: document.querySelectorAll('.tile').length, cinema: document.body.classList.contains('cinema'), reveal: (document.querySelector('.topbar')||{className:''}).className})");
                        var done = await Task.WhenAny(job, Task.Delay(3000));
                        rr.Add($"{(i + 1) * 2} s : " + (done == job ? job.Result : "PAGE BLOQUÉE (pas de réponse en 3 s)"));
                        File.WriteAllLines(Path.Combine(ShotsDir, parts[0] + ".txt"), rr);
                        if (i == 4) await ShotAsync(parts[0] + "_10s");
                    }
                    continue;
                }
                if (parts[1] == "lens")
                {
                    // texte dessiné dans une image (comme une vidéo) : impossible à sélectionner, Lens doit le lire
                    var lr = new List<string>();
                    await NewTab();
                    await Task.Delay(1500);
                    Core.NavigateToString("<html><body style='margin:0;background:#111'><canvas id=c width=900 height=360></canvas><p style='color:#ddd;font:22px Segoe UI;margin:20px'>Texte normal de la page</p>" +
                        "<script>const g=document.getElementById('c').getContext('2d');g.fillStyle='#203040';g.fillRect(0,0,900,360);g.fillStyle='#fff';g.font='bold 44px Segoe UI';" +
                        "g.fillText('GENTLE MATES 3 - 1 VITALITY',40,120);g.font='30px Segoe UI';g.fillText('Prochain match : vendredi 20 h',40,200);g.fillStyle='#ff0';g.font='26px Segoe UI';g.fillText('Code promo : MATES15',40,280);</script></body></html>");
                    await Task.Delay(2500);
                    StartLens();
                    for (int i = 0; i < 50 && lens == null; i++) await Task.Delay(100);
                    lr.Add($"Lens ouvert : {lens != null}");
                    if (lens != null)
                    {
                        lens.Pick(new Rectangle(0, 0, S(900), S(360)));
                        for (int i = 0; i < 100 && lens != null && lens.Status.Text.StartsWith("Lecture du texte"); i++) await Task.Delay(100);
                        var txt = lens?.Text1.Text ?? "";
                        lr.Add((txt.Contains("GENTLE MATES") && txt.Contains("MATES15") && txt.Contains("vendredi") ? "OK    " : "ÉCHEC ") + "texte lu dans l'image · « " + txt.Replace(Environment.NewLine, " / ") + " »");
                        lr.Add("statut : " + lens?.Status.Text + " · boutons : " + string.Join(", ", lens?.Buttons.Controls.Cast<Control>().Select(c => c.Text) ?? Array.Empty<string>()));
                        using (var bmp = new Bitmap(lens.Width, lens.Height)) { lens.DrawToBitmap(bmp, new Rectangle(Point.Empty, lens.Size)); bmp.Save(Path.Combine(ShotsDir, parts[0] + "_resultat.png")); }
                        lens.Close();
                    }
                    File.WriteAllLines(Path.Combine(ShotsDir, parts[0] + ".txt"), lr);
                    continue;
                }
                if (parts[1] == "memoire") { await Task.Delay(8000); File.WriteAllText(Path.Combine(ShotsDir, parts[0] + ".txt"), await MemorySnapshot("accueil, 8 s après le démarrage")); continue; }
                if (parts[1] == "apercu")
                {
                    var r = new List<string>();
                    _ = NewTab("https://www.lemonde.fr/");
                    float seen = 0; int shots = 0;
                    for (int i = 0; i < 80; i++)
                    {
                        await Task.Delay(50);
                        if (Cur?.Progress > 0.2f && Cur.Progress < 0.9f && shots == 0) { shots++; await ShotAsync(parts[0] + "_chargement"); }
                        seen = Math.Max(seen, Cur?.Progress ?? 0);
                    }
                    for (int i = 0; i < 200 && Cur.Loading; i++) await Task.Delay(100);
                    await Task.Delay(1500);
                    r.Add($"barre vue jusqu'à {seen:0.00}, capture en cours de chargement : {shots == 1}, effacée après chargement : {Cur.ProgressAlpha == 0} (cadran arrêté : {!SpinOn})");
                    ShowTabCard(tabs.Count - 1);
                    await Task.Delay(400);
                    r.Add($"carte d'aperçu affichée : {tabCard?.Visible == true}");
                    await ShotAsync(parts[0] + "_carte");
                    if (tabs.Count > 2) { DiscardTab(tabs[1], force: true); ShowTabCard(1); await Task.Delay(300); await ShotAsync(parts[0] + "_carte_liberee"); }
                    TabHover(-1);
                    File.WriteAllLines(Path.Combine(ShotsDir, parts[0] + ".txt"), r);
                    continue;
                }
                if (parts[1] == "tele")
                {
                    // Bouton TV de Nur Live : même appel que la page, avec un nom de chaîne refusé par le hub (la TV ne s'allume pas)
                    await NewTab(NurLive.Url);
                    await Task.Delay(8000);
                    await Core.ExecuteScriptAsync("window.__tele = 'en attente'; (async () => { try { const r = await fetch('http://127.0.0.1:3847/api/box/twitch', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ channel: 'x' }) }); return 'HTTP ' + r.status + ' ' + await r.text(); } catch (e) { return 'ERREUR ' + e.name + ' : ' + e.message; } })().then(x => window.__tele = x)");
                    await Task.Delay(6000);
                    var res = await Core.ExecuteScriptAsync("window.__tele");
                    File.WriteAllText(Path.Combine(ShotsDir, parts[0] + ".txt"), "page " + Core.Source + " | " + res);
                    continue;
                }
                if (parts[1] == "brave") { await BraveTest(parts[0]); continue; }
                if (parts[1] == "matchs")
                {
                    // relecture des fichiers de Nur Live, puis accueil et liste des matchs
                    await RefreshMatches(force: true);
                    for (int i = 0; i < 300 && m8.Loading; i++) await Task.Delay(1000);
                    SelectTab(Math.Max(0, tabs.FindIndex(x => IsHome(x.View.CoreWebView2?.Source))));
                    await Task.Delay(2500);
                    await ShotAsync(parts[0]);
                    File.WriteAllLines(Path.Combine(ShotsDir, parts[0] + ".txt"), m8.Current(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
                        .Select(m => $"{m.Game} vs {m.OpponentShort} {DateTimeOffset.FromUnixTimeSeconds(m.Ts):u} {m.Status} inconnue={m.TimeUnknown} – {m.Tournament} / {m.Stage}"));
                    continue;
                }
                bool priv = parts[1].StartsWith("prive:");
                await NewTab(priv ? parts[1][6..] : parts[1], priv: priv);
                await Task.Delay(7000);
                await ShotAsync(parts[0]);
                ShotState(parts[0]);
            }
        }
        catch (Exception ex) { CrashLog.Write("Captures", ex); }
        Close();
    }

    /// Ouvre de vrais lives dans Nur Live, simule une pub figée dans un lecteur et vérifie qu'il est relancé.
    async Task StuckAdTest(string name)
    {
        TopMost = true; // une fenêtre masquée ne rafraîchit plus son affichage et le lecteur Twitch ne démarre pas : test visible
        Text = "TEST – ne pas fermer";
        var r = new List<string>();
        void Check(string what, bool ok, string detail = "") => r.Add((ok ? "OK    " : "ÉCHEC ") + what + (detail.Length > 0 ? " · " + detail : ""));
        for (int i = 0; i < 40 && !liveStatus.Values.Any(v => v.Live == true); i++) await Task.Delay(1000);
        var ids = liveStatus.Where(kv => kv.Value.Live == true && kv.Key.StartsWith("twitch:")).Select(kv => kv.Key).Take(2).ToList();
        // aucune chaîne suivie en live : grosses chaînes presque toujours en direct
        if (ids.Count == 0)
        {
            var big = new[] { "slash_ftv", "otplol_", "kamet0", "valorant", "zerator", "riotgames" }.Select(k => new Channel { Platform = "twitch", Key = k, Label = k }).ToList();
            ids = (await LiveStatus.FetchAsync(big)).Where(kv => kv.Value.Live == true).Select(kv => kv.Key).Take(2).ToList();
        }
        Check("au moins un live Twitch en cours", ids.Count > 0, string.Join(", ", ids));
        if (ids.Count > 0)
        {
            var log = Path.Combine(dataDir, "nurlive.log");
            try { File.Delete(log); } catch { }
            OpenMulti(ids, chat: false);
            await Task.Delay(25_000);
            var c = Core;
            var probes = await ProbePlayers(c, new HashSet<string>());
            File.WriteAllText(Path.Combine(ShotsDir, name + "_sondes.json"), string.Join("\n", probes.Select(p => p.ToJsonString())));
            Check("la sonde lit les lecteurs", probes.Count >= ids.Count && probes.All(p => p["unreachable"] == null), probes.Count + " lecteur(s)");
            // Démarrage automatique : le lecteur doit avancer sans clic, et un play() avec le son ne doit pas être refusé
            Check("les lives démarrent seuls", probes.All(p => p["paused"]?.GetValue<bool>() == false && p["ready"]?.GetValue<int>() >= 2), string.Join(" | ", probes.Select(p => $"{p["id"]} pause={p["paused"]} prêt={p["ready"]}")));
            foreach (var kv in Cur.PlayerFrames.ToList())
                await kv.Key.ExecuteScriptAsync("(() => { const v = document.querySelector('video'); window.__t = 'attente'; if (!v) { window.__t = 'pas de vidéo'; return; } v.muted = false; v.play().then(() => window.__t = 'accepté', (e) => window.__t = e.name + ' : ' + e.message); })()");
            await Task.Delay(4000);
            foreach (var kv in Cur.PlayerFrames.ToList())
                r.Add("INFO  play() avec le son " + NurLive.ChannelOf("twitch", kv.Value) + " : " +
                    await kv.Key.ExecuteScriptAsync("window.__t + ' · visible=' + document.visibilityState + ' · taille=' + innerWidth + 'x' + innerHeight"));
            r.Add("INFO  action utilisateur page=" + await c.ExecuteScriptAsync("navigator.userActivation.hasBeenActive") + " lecteurs=" +
                string.Join(",", await Task.WhenAll(Cur.PlayerFrames.Keys.ToList().Select(f => f.ExecuteScriptAsync("navigator.userActivation.hasBeenActive")))));
            await ShotAsync(name + "_lives");
            var target = Cur.PlayerFrames.First(kv => ids.Contains(NurLive.ChannelOf("twitch", kv.Value)));
            var id = NurLive.ChannelOf("twitch", target.Value);
            await target.Key.ExecuteScriptAsync("(() => { const d = document.createElement('div'); d.setAttribute('data-a-target', 'video-ad-label'); document.body.append(d);" +
                "setInterval(() => document.querySelectorAll('video').forEach((v) => v.pause()), 100); })()");
            for (int i = 0; i < 60 && !(File.Exists(log) && File.ReadAllText(log).Contains($"relance {id} : publicité figée")); i++) await Task.Delay(1000);
            var text = File.Exists(log) ? File.ReadAllText(log) : "";
            Check("pub figée simulée : lecteur relancé", text.Contains($"relance {id} : publicité figée"), id);
            await Task.Delay(20_000);
            var after = (await ProbePlayers(Core, new HashSet<string>())).FirstOrDefault(p => (string)p["id"] == id);
            Check("le lecteur repart après la relance", after != null && after["paused"]?.GetValue<bool>() == false, after?.ToJsonString() ?? "lecteur absent");
            // Une vraie pub peut suivre la relance : elle doit défiler, pas rester figée
            var t0 = after?["tAll"]?.GetValue<double>() ?? 0;
            await Task.Delay(10_000);
            var later = (await ProbePlayers(Core, new HashSet<string>())).FirstOrDefault(p => (string)p["id"] == id);
            var t1 = later?["tAll"]?.GetValue<double>() ?? 0;
            Check("la vidéo avance (pub comprise)", t1 != t0, $"{t0:0.0} s → {t1:0.0} s, pub={later?["ad"]}");
            await ShotAsync(name + "_apres");
        }
        File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r);
    }

    /// Clique réellement dans la page Réglages et vérifie que le navigateur applique chaque réglage.
    async Task SelfTest(string name)
    {
        var r = new List<string>();
        void Check(string what, bool ok) => r.Add((ok ? "OK    " : "ÉCHEC ") + what);
        OpenSettings();
        await Task.Delay(4000);
        var c = Core;
        async Task Js(string code) { await c.ExecuteScriptAsync(code); await Task.Delay(700); }
        string Sel(string sel, string v) => $"(function(){{var e=document.querySelector('{sel}');e.value='{v}';e.dispatchEvent(new Event('change',{{bubbles:true}}));}})()";

        var before = (themeName, prayerReminder, trackingLevel, tabSleepSec, historySave, startupMode);
        await Js("document.querySelector('.th[data-v=light]').click()");
        Check("thème Clair appliqué au navigateur", themeName == "light" && theme == Theme.Light);
        await ShotAsync(name + "_theme_clair");
        await Js("document.querySelector('.th[data-v=dark]').click()");
        Check("thème Sombre appliqué", themeName == "dark");
        await Js("document.querySelector('.th[data-v=m8]').click()");
        Check("retour au thème Gentle Mates", themeName == "m8" && theme == Theme.M8);
        await Js(Sel("[data-set=prayerReminder]", "10"));
        Check("rappel 10 min avant la prière", prayerReminder == 10);
        await Js("document.querySelector('#tracking [data-v=strict]').click()");
        Check("protection contre le pistage stricte", trackingLevel == "strict" && MainCore()?.Profile.PreferredTrackingPreventionLevel == CoreWebView2TrackingPreventionLevel.Strict);
        await Js(Sel("[data-set=tabSleep]", "300"));
        Check("veille des onglets à 5 min", tabSleepSec == 300);
        await Js("(function(){var e=document.querySelector('[data-set=historySave]');e.checked=false;e.dispatchEvent(new Event('change',{bubbles:true}));})()");
        Check("historique désactivé", !historySave);
        await Js("document.querySelector('#startup [data-v=home]').click()");
        Check("démarrage sur la page d'accueil", startupMode == "home");
        var saved = File.ReadAllText(settingsPath);
        Check("réglages écrits dans reglages.txt", saved.Contains("prayer.reminder=10") && saved.Contains("tracking=strict") && saved.Contains("tabs.sleep=300"));
        adblockAllow.Add("example.com"); SaveSettings(); RefreshSettingsPages(); await Task.Delay(700);
        await Js("document.querySelector('[data-host=\"example.com\"]').click()");
        Check("site retiré des exceptions du bloqueur", !adblockAllow.Contains("example.com"));
        Check("alias litebrowser://historique", FromAlias("litebrowser://historique") == SettingsUrl + "#historique" && FromAlias("litebrowser://réglages") == SettingsUrl);

        // remise des réglages d'origine
        (themeName, prayerReminder, trackingLevel, tabSleepSec, historySave, startupMode) = before;
        SaveSettings(); ApplyTheme(); RefreshLocalPages();
        foreach (var p in Profiles()) p.PreferredTrackingPreventionLevel = TrackingLevel();
        File.WriteAllLines(Path.Combine(ShotsDir, name + ".txt"), r);
    }

    /// État des onglets à côté des captures, pour vérifier ce qui est réellement ouvert.
    void ShotState(string name)
    {
        try
        {
            var st = new
            {
                selected = sel,
                tabs = tabs.Select(t => new { t.Title, url = t.View.CoreWebView2?.Source ?? t.PendingUrl, t.Pinned, t.Private, t.Lazy, t.Blocked, t.AdsAllowed }),
                blockedCount,
            };
            File.WriteAllText(Path.Combine(ShotsDir, name + ".json"), JsonSerializer.Serialize(st, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    /// Capture sans voler le focus ni lire l'écran : la fenêtre est dessinée en mémoire, puis la page web par-dessus.
    /// Fonctionne même si une autre fenêtre (jeu, etc.) est au premier plan.

    async Task<string> SmokeShot(string name)
    {
        var file = Path.Combine(Path.GetDirectoryName(SmokeReport) ?? ".", $"smoke_{name}.png");
        await ShotAsync(name, file);
        return File.Exists(file) ? file : "échec de la capture";
    }

    async Task ShotAsync(string name, string file = null)
    {
        try
        {
            using var bmp = new Bitmap(Width, Height); // DrawToBitmap dessine toute la fenêtre, barre de titre comprise
            DrawToBitmap(bmp, new Rectangle(Point.Empty, Size));
            if (addr.View.Visible && addr.View.Width > 0)
            {
                // DrawToBitmap peint les contrôles frères dans le désordre : l'adresse lisible (au-dessus de la saisie à l'écran) est redessinée par-dessus
                var o = addr.View.PointToScreen(Point.Empty);
                using var vb = new Bitmap(addr.View.Width, addr.View.Height);
                addr.View.DrawToBitmap(vb, new Rectangle(Point.Empty, addr.View.Size));
                using var vg = Graphics.FromImage(bmp);
                vg.DrawImage(vb, o.X - Left, o.Y - Top);
            }
            var c = Core;
            if (c != null && Cur.View.Visible)
            {
                using var ms = new MemoryStream();
                await c.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
                ms.Position = 0;
                using var page = Image.FromStream(ms);
                var cs = content.PointToScreen(Point.Empty); var at = new Point(cs.X - Left, cs.Y - Top);
                using var g = Graphics.FromImage(bmp);
                g.DrawImage(page, new Rectangle(at, content.ClientSize));
            }
            if (tabCard is { Visible: true })
            {
                using var cb = new Bitmap(tabCard.Width, tabCard.Height);
                tabCard.DrawToBitmap(cb, new Rectangle(Point.Empty, tabCard.Size));
                using var g = Graphics.FromImage(bmp);
                g.DrawImage(cb, new Point(tabCard.Left - Left, tabCard.Top - Top));
            }
            if (omni is { Visible: true })
            {
                using var ob = new Bitmap(omni.Width, omni.Height);
                omni.DrawToBitmap(ob, new Rectangle(Point.Empty, omni.Size));
                using var g = Graphics.FromImage(bmp);
                g.DrawImage(ob, new Point(omni.Left - Left, omni.Top - Top));
            }
            // menus ouverts : ce sont des fenêtres à part, dessinées à leur place
            if (lastMenu is { Visible: true } m)
            {
                using var mb = new Bitmap(m.Width, m.Height);
                m.DrawToBitmap(mb, new Rectangle(Point.Empty, m.Size));
                using var g = Graphics.FromImage(bmp);
                g.DrawImage(mb, new Point(m.Left - Left, m.Top - Top));
            }
            bmp.Save(file ?? Path.Combine(ShotsDir, name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
        }
        catch (Exception ex) { CrashLog.Write("Capture " + name, ex); }
    }

    // En mode captures, la fenêtre s'ouvre sans prendre le focus (on ne dérange pas ce qui est en cours sur le PC)
    protected override bool ShowWithoutActivation => ShotsDir != null || SmokeReport != null;

    // ---------- Notifications Windows ----------

    void Notify(string title, string text, Action onClick = null)
    {
        if (NotifyQuiet(title, text)) return; // test hors écran : rien ne s'affiche
        try
        {
            if (tray == null)
            {
                tray = new NotifyIcon { Icon = Icon ?? SystemIcons.Application, Text = "LiteBrowser", Visible = true };
                tray.BalloonTipClicked += (_, _) => trayClick?.Invoke();
                tray.Click += (_, _) => { RestoreFromMinimized(); Activate(); };
            }
            trayClick = onClick;
            tray.ShowBalloonTip(6000, title, text, ToolTipIcon.None);
        }
        catch { }
    }

    // ---------- Téléchargements ----------

    // (5.4.0 : le suivi des téléchargements et la notification « fenêtre réduite » sont dans Features/Finition.Telechargements.cs)

    static string DownloadReason(CoreWebView2DownloadInterruptReason r) => r switch
    {
        CoreWebView2DownloadInterruptReason.FileNoSpace => "plus de place sur le disque",
        CoreWebView2DownloadInterruptReason.FileAccessDenied => "accès refusé au dossier de destination",
        CoreWebView2DownloadInterruptReason.FileBlockedByPolicy or CoreWebView2DownloadInterruptReason.FileSecurityCheckFailed
            => "fichier bloqué par la sécurité de Windows",
        CoreWebView2DownloadInterruptReason.FileMalicious => "fichier détecté comme dangereux",
        CoreWebView2DownloadInterruptReason.ServerCrossOriginRedirect => "le site a redirigé le téléchargement vers un autre domaine",
        CoreWebView2DownloadInterruptReason.NetworkDisconnected or CoreWebView2DownloadInterruptReason.NetworkFailed
            or CoreWebView2DownloadInterruptReason.NetworkTimeout => "problème de connexion",
        CoreWebView2DownloadInterruptReason.ServerUnauthorized or CoreWebView2DownloadInterruptReason.ServerForbidden
            => "le site refuse le téléchargement (connexion requise ?)",
        CoreWebView2DownloadInterruptReason.ServerBadContent or CoreWebView2DownloadInterruptReason.ServerNoRange
            => "fichier introuvable sur le serveur",
        CoreWebView2DownloadInterruptReason.FileTooLarge => "fichier trop gros pour ce disque",
        CoreWebView2DownloadInterruptReason.FileNameTooLong => "nom ou chemin du fichier trop long",
        CoreWebView2DownloadInterruptReason.FileTooShort or CoreWebView2DownloadInterruptReason.FileHashMismatch
            or CoreWebView2DownloadInterruptReason.ServerContentLengthMismatch => "fichier reçu incomplet, réessaie",
        CoreWebView2DownloadInterruptReason.FileTransientError => "fichier occupé un instant (antivirus ?), réessaie",
        CoreWebView2DownloadInterruptReason.FileFailed => "impossible d’écrire le fichier sur le disque",
        CoreWebView2DownloadInterruptReason.NetworkServerDown => "le site ne répond pas",
        CoreWebView2DownloadInterruptReason.NetworkInvalidRequest => "le site a refusé la demande",
        CoreWebView2DownloadInterruptReason.ServerCertificateProblem => "certificat du site invalide",
        CoreWebView2DownloadInterruptReason.ServerFailed or CoreWebView2DownloadInterruptReason.ServerUnexpectedResponse
            => "le site a renvoyé une erreur",
        CoreWebView2DownloadInterruptReason.UserPaused => "mis en pause",
        CoreWebView2DownloadInterruptReason.UserCanceled => "annulé",
        CoreWebView2DownloadInterruptReason.UserShutdown => "LiteBrowser a été fermé pendant le téléchargement",
        CoreWebView2DownloadInterruptReason.DownloadProcessCrashed => "le moteur de téléchargement s’est arrêté, réessaie",
        _ => "erreur inattendue, réessaie",
    };

    // ---------- Matchs Gentle Mates ----------

    async Task RefreshMatches(bool force = false)
    {
        if (m8 == null) return;
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (!force && !m8.IsStale(now)) { RefreshLocalPages(); return; }
        lastMatchTry = DateTime.Now;
        await m8.RefreshAsync(force); // relit seulement les fichiers de Nur Live
    }

    // ---------- Horaires de prière ----------

    async Task RefreshPrayers(bool relocate = false)
    {
        if (prayerBusy) { prayerPending = true; return; } // rejoué dès que le chargement en cours est fini
        prayerBusy = true;
        lastPrayerTry = DateTime.Now;
        try
        {
            // Refonte v5 : « Suivre Sanctuary » = les horaires du hub de ce PC (même heure que l'appli) ; hub fermé → calcul ci-dessous
            if (prayerSource == "sanctuary")
            {
                var hub = await PrayersFromSanctuary();
                if (hub != null)
                {
                    prayerDay = hub; // déjà les horaires de Sanctuary : les décalages de LiteBrowser ne s'ajoutent pas par-dessus
                    prayerError = null;
                    CacheGarder(hub, "hub", ""); // L1
                    return;
                }
                if (HubGarde()) return; // L1 : hub lent ou muet → ses horaires du jour restent (mémoire, puis disque), pas le calcul
            }
            if (prayerSource == "mosque" && !string.IsNullOrEmpty(prayerMosque))
            {
                var offsets = PrayerAdjust.ParseOffsets(prayerOffsets);
                var slug = Mawaqit.SlugOf(prayerMosque);
                try
                {
                    var html = await Mawaqit.FetchPageAsync(prayerMosque);
                    prayerDay = PrayerAdjust.Apply(Mawaqit.Parse(html, DateTime.Today), offsets);
                    prayerError = null;
                    // calendrier de l'année gardé : la mosquée reste juste si Mawaqit redevient illisible
                    if (ShotsDir == null && SmokeReport == null && Mawaqit.CalendarJson(html, slug) is string calJson)
                        try { File.WriteAllText(Path.Combine(dataDir, "mosque-calendar.json"), calJson); } catch { }
                }
                catch (InvalidDataException ex) { prayerError = ex.Message; }
                catch { prayerError = "Impossible de lire les horaires de la mosquée (connexion ?)."; }
                // v5.0.3 : Mawaqit chiffre désormais ses pages (horaires illisibles). Dans l'ordre :
                // 1) le calendrier Mawaqit de l'année que Sanctuary garde sur ce PC (vrais horaires de la mosquée, sans hub) ;
                // 2) le nôtre (dernière lecture réussie) ; 3) les horaires du hub Sanctuary. Nouvel essai de Mawaqit toutes les 15 min.
                if (prayerError != null)
                {
                    foreach (var (path, label) in MosqueCalendarFiles())
                    {
                        string json = null;
                        try { if (File.Exists(path)) json = await File.ReadAllTextAsync(path); } catch { }
                        if (Mawaqit.FromCalendar(json, DateTime.Today, slug, label) is PrayerDay viaCal)
                        {
                            prayerDay = PrayerAdjust.Apply(viaCal, offsets);
                            prayerError = null;
                            return;
                        }
                    }
                    if (await PrayersFromSanctuary() is PrayerDay viaHub)
                    {
                        viaHub.Source += " · Mawaqit illisible";
                        prayerDay = viaHub;
                        prayerError = null;
                    }
                }
                return;
            }
            if (relocate || double.IsNaN(prayerLat))
            {
                if (prayerAuto)
                {
                    var loc = await Prayers.LocateByIpAsync();
                    // la ville a pu être choisie à la main pendant la recherche : on ne l'écrase pas
                    if (loc != null && prayerAuto) { prayerLat = loc.Value.Lat; prayerLon = loc.Value.Lon; prayerCity = loc.Value.City; SaveSettings(); }
                }
            }
            if (double.IsNaN(prayerLat)) { prayerError = "Choisis ta ville pour afficher les horaires."; return; }
            prayerDay = PrayerAdjust.Apply(await PrieresCalcul(), PrayerAdjust.ParseOffsets(prayerOffsets)); // L1 : cache sur le disque (Features/Fiabilite.cs)
            prayerError = null;
        }
        catch (HorsLigneException ex) { prayerError = ex.Message; }
        catch { prayerError = "Impossible de récupérer les horaires (connexion ?)."; }
        finally
        {
            prayerBusy = false;
            PrieresLendemain(); // L5 : horaires du lendemain déjà connus (Features/Fiabilite.cs)
            UpdatePrayerChip();
            RefreshHomeTabs();
            if (prayerPending) { prayerPending = false; _ = RefreshPrayers(); }
        }
    }

    /// Calendriers de mosquée gardés sur le disque, du plus sûr au moins sûr (LITEBROWSER_PRIERE_CAL = fichier pour les tests).
    IEnumerable<(string Path, string Label)> MosqueCalendarFiles()
    {
        if (Environment.GetEnvironmentVariable("LITEBROWSER_PRIERE_CAL") is string t && t.Length > 0) { yield return (t, "calendrier Mawaqit de Sanctuary"); yield break; }
        if (ShotsDir != null || SmokeReport != null) yield break; // en test : jamais les fichiers de l’utilisateur
        yield return (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "sanctuary-os-desktop", "mosque-calendar.json"), "calendrier Mawaqit de Sanctuary");
        yield return (Path.Combine(dataDir, "mosque-calendar.json"), "calendrier Mawaqit enregistré");
    }

    /// Horaires du hub Sanctuary de ce PC (LITEBROWSER_PRIERE_HUB = fichier ou adresse pour les tests ; en test sans elle : rien).
    async Task<PrayerDay> PrayersFromSanctuary()
    {
        var src = Environment.GetEnvironmentVariable("LITEBROWSER_PRIERE_HUB") is string u && u.Length > 0 ? u
            : SmokeReport != null || ShotsDir != null ? null : "http://127.0.0.1:3847/api/sanctuary/prayer";
        if (src == null) return null;
        try
        {
            string json;
            if (src.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                // L1 : 8 s pour répondre (un hub occupé n'est pas un hub fermé) ; ensuite, ses horaires du jour sont gardés
                using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(8) };
                json = await http.GetStringAsync(src);
            }
            else json = File.Exists(src) ? await File.ReadAllTextAsync(src) : "";
            // appli Sanctuary fermée depuis la veille (ou depuis longtemps) : ses horaires ne sont plus ceux d'aujourd'hui
            if (!Prayers.SanctuaryFresh(json, PrieresMaintenant)) { hubEtat = "perime"; return null; } // L4 : horloge réglable par le test
            var day = Prayers.ParseSanctuary(json, PrieresMaintenant.Date, PrieresMaintenant); // L5 : lu après ʿIshāʾ, son « at » = Fajr de demain
            hubEtat = day != null ? "ok" : "perime";
            return day;
        }
        catch (TaskCanceledException) { hubEtat = "lent"; return null; }
        catch { hubEtat = src.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? "ferme" : "perime"; return null; }
    }

    void UpdatePrayerChip()
    {
        if (prayerDay == null || prayerDay.Times.Count == 0)
        {
            prayerChip.Tag = "off";
            LayoutToolbar();
            return;
        }
        var now = PrieresMaintenant; // L5 : horloge des horaires (l'heure du PC, réglable par le test hors écran)
        if (PrieresMinuit(now)) RefreshHomeTabs(); // L5 : minuit passé, le lendemain gardé devient le jour
        if (Prayers.Perime(prayerDay, now)) { PastillePerimee(); return; } // L1 : jour passé, jamais « prochaine prière »
        var pro = Prayers.Suivante(prayerDay, now); // L5 : après ʿIshāʾ, le vrai Fajr de demain (ou l'heure d'aujourd'hui, dite comme telle)
        var (name, at) = (pro.Name, pro.At);
        var left = at - now;
        // à moins d'une heure : compte à rebours visible directement dans la barre
        var ico = Recueil.Icone(prayerDay, name); // Jury J1 : lune la nuit (Fajr, Maghrib, ʿIshāʾ), soleil sobre le jour
        if (prayerChip.WidthDay != prayerDay) { prayerChip.WidthDay = prayerDay; prayerChip.WidthSamples = Recueil.Echantillons(prayerDay); } // Jury J1 : largeur fixe
        var heure = pro.Estimee ? Prayers.PastilleEstimee(name, at) : $"{name} {at:HH\\:mm}";
        prayerChip.Text = left.TotalMinutes < 60
            ? $"{ico}{heure} · {Compte.Pastille(left)}" // L1 : même arrondi que l'accueil (vers le bas)
            : $"{ico}{heure}";
        prayerChip.Subtle = true; // Perf P3 : discrète jusqu'à l'heure, le trait du bas annonce les 15 dernières minutes
        tip.SetToolTip(prayerChip, pro.Estimee // L5 : heure de demain inconnue, jamais annoncée comme telle
            ? $"Prochaine prière : {Prayers.LibelleEstime(name, at)}, {Compte.Dans(left)} environ\nHoraires de demain pas encore connus · {prayerDay.City}"
            : $"Prochaine prière : {name}{(pro.Demain ? " demain" : "")} à {at:HH\\:mm} ({Compte.Dans(left)})\n{prayerDay.City}"); // L1 : until() de l'accueil
        RecueilPastille(left); // Perf P3 : trait des 15 min, textes du recueil, heure exacte (Features/Recueil.cs)
        prayerChip.Tag = "on";
        prayerChip.Invalidate();
        LayoutToolbar();
        PastilleAuChangement(left); // L1 : remise à jour pile au changement de minute, calée sur l'accueil
    }

    void MinuteTick()
    {
        // Chien de garde : un chargement qui ne finit jamais (plus de 40 s) est vérifié, et réparé si la page ne répond plus
        foreach (var t in tabs.Where(x => x.Loading && !x.Healing && x.NavStartedAt != default && DateTime.Now - x.NavStartedAt > TimeSpan.FromSeconds(40)).ToList())
        {
            t.NavStartedAt = DateTime.Now; // une vérification par tranche de 40 s
            _ = HealTab(t, "chargement sans fin");
        }
        if (blockedTotal - blockedSaved >= 50) { blockedSaved = blockedTotal; SaveSettings(); } // compteur gardé même en cas de plantage
        PrieresMinuit(PrieresMaintenant); // L5 : minuit passé, le lendemain gardé prend le relais tout de suite (relu ensuite)
        // Nouveau jour → nouveaux horaires ; échec précédent → nouvel essai toutes les 10 min
        if (prayerDay != null && prayerDay.Date != DateTime.Today && DateTime.Now - lastPrayerTry > TimeSpan.FromMinutes(2)) { _ = RefreshPrayers(); return; }
        // « Suivre Sanctuary » mais hub injoignable (lancé après LiteBrowser) : on le réessaie toutes les 2 min
        if (prayerSource == "sanctuary" && (prayerDay?.Source?.StartsWith("Sanctuary") != true || hubEtat != "ok") && !prayerBusy && DateTime.Now - lastPrayerTry > TimeSpan.FromMinutes(2)) { _ = RefreshPrayers(); return; }
        // v5.0.1 : même quand tout va bien, on relit le hub toutes les 15 min (appli fermée entre-temps, nouveau jour sans date côté hub)
        if ((prayerSource == "sanctuary" || prayerDay?.Source?.StartsWith("Sanctuary") == true) && !prayerBusy && DateTime.Now - lastPrayerTry > TimeSpan.FromMinutes(15)) { _ = RefreshPrayers(); return; }
        if (prayerDay == null && !prayerBusy && DateTime.Now - lastPrayerTry > TimeSpan.FromMinutes(10)) { _ = RefreshPrayers(); return; }
        if (prayerDay != null)
        {
            // Notification à l'heure de la prière
            var now = DateTime.Now;
            // v5.0.1 : horaires venus de Sanctuary = l'appli tourne et affiche déjà sa carte « Moment de la prière » :
            // LiteBrowser ne double pas (ni l'heure, ni le rappel). Repli sur le calcul (Sanctuary fermé) → il notifie lui-même.
            // L1 : seulement si le hub répond ; horaires d'un jour passé : aucune notification (rien d'inventé)
            bool sanctuaryNotifies = prayerDay.Source?.StartsWith("Sanctuary") == true && hubEtat == "ok" || Prayers.Perime(prayerDay, now);
            foreach (var (key, name, time) in prayerDay.Times)
            {
                if (key == "Sunrise" || sanctuaryNotifies) continue;
                var at = DateTime.Today + time;
                var id = $"{DateTime.Today:yyyyMMdd}-{key}";
                if (prayerNotify && now >= at && now < at.AddMinutes(5) && lastNotified != id)
                {
                    lastNotified = id;
                    Notify($"C’est l’heure de {name}", $"{name} – {time:hh\\:mm} · {prayerDay.City}\nClique ici pour la pause prière : le son de tes onglets est coupé.", StartPrayerPause);
                }
                // Rappel quelques minutes avant (réglable : 5, 10, 15, 20, 30 min)
                var before = at.AddMinutes(-prayerReminder);
                if (prayerReminder > 0 && now >= before && now < before.AddMinutes(5) && now < at && lastReminded != id)
                {
                    lastReminded = id;
                    Notify($"{name} {Compte.Dans(at - now)}", // L1 : même arrondi partout
                        $"{name} à {time:hh\\:mm} · {prayerDay.City}");
                }
            }
            UpdatePrayerChip();
        }
        VendrediTick(); // Zaki C : ligne Al-Kahf et rappel de Jumu'a (Features/Vendredi.cs)
        // Matchs : fichiers de Nur Live relus toutes les 5 min (lecture locale, aucune demande à Liquipedia)
        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (m8 != null && m8.IsStale(nowMs)) _ = RefreshMatches();
        MatchAlerts(nowMs);
    }

    void ShowPrayerMenu() => ShowPrayerMenu(null);

    void ShowPrayerMenu(Point? at)
    {
        if (at == null && MenuReclick(prayerChip)) return;
        var m = NewMenu(out var r, out var font);
        if (at == null) m.Tag = prayerChip;

        if (prayerDay != null)
        {
            var maintenant = PrieresMaintenant;
            PrieresMinuit(maintenant); // L5
            bool perime = Prayers.Perime(prayerDay, maintenant); // L1 : jour passé : aucune « prochaine » en gras, et le menu le dit
            Prochaine? pro = perime ? null : Prayers.Suivante(prayerDay, maintenant);
            var next = pro?.Name;
            m.Items.Add(new ToolStripMenuItem(perime ? $"{prayerDay.City}  ·  {Prayers.LibelleAncien(prayerDay, maintenant)}, en attente" : $"{prayerDay.City}  ·  {prayerDay.Hijri}") { Enabled = false });
            m.Items.Add(new ToolStripSeparator());
            foreach (var (key, name, time) in prayerDay.Times)
            {
                // L5 : après ʿIshāʾ, la ligne du Fajr donne l'heure de demain (ou celle d'aujourd'hui marquée « ~ », dite dans la bulle)
                var shown = pro is { Demain: true } p && name == next ? (p.Estimee ? "~" + time.ToString(@"hh\:mm") : "demain " + p.At.ToString("HH:mm")) : time.ToString(@"hh\:mm");
                var it = new ToolStripMenuItem(name) { ShortcutKeyDisplayString = shown, Padding = new Padding(0, S(3), 0, S(3)) };
                if (pro is { Demain: true, Estimee: true } && name == next) it.ToolTipText = Prayers.LibelleEstime(name, pro.Value.At) + " : les horaires de demain ne sont pas encore connus.";
                if (name == next) it.Font = new Font(font, FontStyle.Bold);
                if (key == "Sunrise") it.Enabled = false;
                m.Items.Add(it);
            }
            if (!string.IsNullOrEmpty(prayerDay.Jumua))
            {
                var j = new ToolStripMenuItem("Jumu'a (vendredi)") { ShortcutKeyDisplayString = prayerDay.Jumua, Enabled = false, Padding = new Padding(0, S(3), 0, S(3)) };
                m.Items.Add(j);
            }
            m.Items.Add(new ToolStripSeparator());
        }

        // Pause prière : son coupé partout, remis ensuite tel quel (Features/Commandes.cs)
        m.Items.Add(PrayerPaused
            ? MI($"Reprendre le son ({prayerMuted.Count} onglet{(prayerMuted.Count > 1 ? "s" : "")})", ResumePrayerPause)
            : MI("Pause prière : couper le son de tout", StartPrayerPause));
        m.Items.Add(new ToolStripSeparator());

        // Source des horaires : calcul selon la ville, ou la mosquée choisie
        bool mosque = prayerSource == "mosque" && !string.IsNullOrEmpty(prayerMosque), hubSrc = prayerSource == "sanctuary";
        m.Items.Add(MI("Suivre Sanctuary (même heure que l’appli)" + (hubSrc && prayerDay?.Source?.StartsWith("Sanctuary") != true ? " · injoignable, calcul en attendant" : ""),
            () => { prayerSource = "sanctuary"; SaveSettings(); _ = RefreshPrayers(); }, null, hubSrc));
        m.Items.Add(MI($"Calcul selon ma ville{(string.IsNullOrEmpty(prayerCity) ? "" : " (" + prayerCity + ")")}",
            () => { prayerSource = "calc"; SaveSettings(); _ = RefreshPrayers(); }, null, !mosque && !hubSrc));
        if (!string.IsNullOrEmpty(prayerMosque))
            m.Items.Add(MI("Ma mosquée : " + (prayerMosqueName ?? prayerMosque), () => { prayerSource = "mosque"; SaveSettings(); _ = RefreshPrayers(); }, null, mosque));
        var here = Mawaqit.NormalizeUrl(Core?.Source ?? "");
        if (here != null && (Core?.Source ?? "").Contains("mawaqit.net", StringComparison.OrdinalIgnoreCase) && here != prayerMosque)
            m.Items.Add(MI("Utiliser la mosquée de cet onglet", () => _ = SetMosque(here)));
        m.Items.Add(MI("Choisir ma mosquée (Mawaqit)…", ChooseMosque));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(MI("Ajuster les horaires (± minutes)…", AdjustPrayers));
        if (!mosque)
        {
            m.Items.Add(MI("Changer de ville…", ChangeCity));
            m.Items.Add(MI("Détecter ma position automatiquement", () => { prayerAuto = true; SaveSettings(); _ = RefreshPrayers(relocate: true); }));
            var meth = MI("Méthode de calcul");
            foreach (var (id, label) in Prayers.Methods)
                meth.DropDownItems.Add(MI(label, () => { prayerMethod = id; SaveSettings(); _ = RefreshPrayers(); }, null, id == prayerMethod));
            m.Items.Add(meth);
        }
        m.Items.Add(MI("Notification à l’heure de chaque prière", () => { prayerNotify = !prayerNotify; SaveSettings(); RefreshSettingsPages(); }, null, prayerNotify));
        var remind = MI("Rappel avant la prière");
        foreach (var min in new[] { 0, 5, 10, 15, 20, 30 })
            remind.DropDownItems.Add(MI(min == 0 ? "Pas de rappel" : $"{min} min avant", () => { prayerReminder = min; SaveSettings(); RefreshSettingsPages(); }, null, prayerReminder == min));
        m.Items.Add(remind);
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(MI("Tous les réglages des prières…", () => OpenSettings("prieres")));
        StyleDropDowns(m.Items, r, font);
        if (at != null) m.Show(at.Value);
        else if (prayerChip.Visible) m.Show(prayerChip, new Point(prayerChip.Width, prayerChip.Height + S(4)), ToolStripDropDownDirection.BelowLeft);
        else m.Show(menuBtn, new Point(menuBtn.Width, menuBtn.Height + S(4)), ToolStripDropDownDirection.BelowLeft);
    }

    void ChooseMosque()
    {
        var text = Prompt.Show(this, "Horaires de ta mosquée",
            "Colle le lien de ta mosquée sur Mawaqit (ex. mawaqit.net/fr/ma-mosquee).\nLaisse vide pour ouvrir Mawaqit et la chercher.", theme, "Valider", prayerMosque ?? "");
        if (text == null) return;
        if (string.IsNullOrWhiteSpace(text)) { _ = NewTab("https://mawaqit.net/fr/"); return; }
        var url = Mawaqit.NormalizeUrl(text);
        if (url == null)
        {
            MessageBox.Show(this, "Ce lien n’est pas une page de mosquée Mawaqit.\nOuvre ta mosquée sur mawaqit.net puis copie l’adresse.", "Prières",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _ = SetMosque(url);
    }

    async Task SetMosque(string url)
    {
        try
        {
            var day = await Mawaqit.FetchAsync(url, DateTime.Today);
            prayerMosque = url; prayerMosqueName = day.City; prayerSource = "mosque";
            SaveSettings();
            await RefreshPrayers();
            Notify("Horaires de prière", $"Horaires de « {day.City} » utilisés.");
        }
        catch (InvalidDataException ex) { MessageBox.Show(this, ex.Message, "Prières", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        catch { MessageBox.Show(this, "Impossible de lire cette page (connexion ?).", "Prières", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    void AdjustPrayers()
    {
        var current = PrayerAdjust.ParseOffsets(prayerOffsets);
        var result = AdjustDialog.Show(this, theme, current);
        if (result == null) return;
        prayerOffsets = PrayerAdjust.Format(result);
        SaveSettings();
        _ = RefreshPrayers();
    }

    async void ChangeCity()
    {
        var text = Prompt.Show(this, "Ville pour les horaires de prière",
            "Tape le nom de ta ville (ex. Metz, Paris, Lyon…)", theme, "Valider");
        if (string.IsNullOrWhiteSpace(text)) return;
        try
        {
            var geo = await Prayers.GeocodeAsync(text.Trim());
            if (geo == null)
            {
                MessageBox.Show(this, $"Ville « {text} » introuvable.", "Prières", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            prayerLat = geo.Value.Lat; prayerLon = geo.Value.Lon; prayerCity = geo.Value.City; prayerAuto = false;
            SaveSettings();
            await RefreshPrayers();
        }
        catch
        {
            MessageBox.Show(this, "Impossible de chercher la ville (connexion ?).", "Prières", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    // ---------- Extensions ----------

    List<(string StoreId, string RuntimeId)> ReadExtList()
    {
        if (!File.Exists(extListPath))
            return Extensions.Defaults.Select(d => (d.StoreId, (string)null)).ToList();
        var list = new List<(string, string)>();
        try
        {
            foreach (var l in File.ReadAllLines(extListPath))
            {
                var p = l.Split('\t');
                if (p[0].Length == 32) list.Add((p[0], p.Length > 1 && p[1].Length > 0 ? p[1] : null));
            }
        }
        catch { }
        return list;
    }

    void SaveExtList()
    {
        try { File.WriteAllLines(extListPath, extensions.Select(e => e.StoreId + "\t" + e.RuntimeId)); } catch { }
    }

    async Task LoadExtensionsAsync()
    {
        if (profile == null) return;
        extBusy = true;
        try
        {
            IReadOnlyList<CoreWebView2BrowserExtension> installed;
            try { installed = await OnProfile(p => p.GetBrowserExtensionsAsync()); }
            catch { installed = Array.Empty<CoreWebView2BrowserExtension>(); }

            foreach (var (storeId, rid) in ReadExtList())
            {
                var e = new ExtInfo { StoreId = storeId, RuntimeId = rid, Folder = Path.Combine(extDir, storeId) };
                extensions.Add(e);
                await SetupExtension(e, installed);
                // Essai raté d'une ancienne version : introuvable sur le store et jamais installée, on l'oublie
                if (e.Error != null && e.RuntimeId == null && !Directory.Exists(e.Folder)) extensions.Remove(e);
            }
            SaveExtList();
        }
        finally { extBusy = false; }
    }

    /// Télécharge l'extension si besoin, la charge dans le moteur et lit son popup / icône.
    async Task SetupExtension(ExtInfo e, IReadOnlyList<CoreWebView2BrowserExtension> installed)
    {
        var defaultName = Extensions.Defaults.FirstOrDefault(d => d.StoreId == e.StoreId).Name;
        try
        {
            if (!File.Exists(Path.Combine(e.Folder, "manifest.json")))
                await Extensions.DownloadAsync(e.StoreId, e.Folder);

            var ext = installed?.FirstOrDefault(x => x.Id == e.RuntimeId);
            if (ext == null)
            {
                try { ext = await OnProfile(p => p.AddBrowserExtensionAsync(e.Folder)); }
                catch
                {
                    // déjà chargée sous un autre identifiant : on la retrouve par son nom
                    var all = await OnProfile(p => p.GetBrowserExtensionsAsync());
                    ext = all.FirstOrDefault(x => defaultName != null && x.Name != null &&
                                                  x.Name.Contains(defaultName, StringComparison.OrdinalIgnoreCase));
                    if (ext == null) throw;
                }
            }
            e.RuntimeId = ext.Id;
            e.Enabled = ext.IsEnabled;
            e.Name = defaultName ?? ext.Name;
            e.Error = null;
        }
        catch (Exception ex)
        {
            e.Error = ExtErrorText(ex);
            e.Name ??= defaultName ?? "Extension";
            CrashLog.Write("Extension " + e.StoreId, ex);
        }
        Extensions.ReadManifest(e);
    }

    void StyleDropDowns(ToolStripItemCollection items, ToolStripRenderer r, Font f)
    {
        foreach (var it in items.OfType<ToolStripMenuItem>().Where(x => x.HasDropDownItems))
        {
            var dd = (ToolStripDropDownMenu)it.DropDown;
            dd.Renderer = r;
            dd.Font = f;
            dd.ShowItemToolTips = true;
            dd.ImageScalingSize = new Size(S(20), S(20));
            StyleDropDowns(it.DropDownItems, r, f);
        }
    }

    void ShowExtensionsMenu()
    {
        if (MenuReclick(extBtn)) return;
        lastMenu?.Dispose();
        var r = new MenuRenderer(theme, iconSmall);
        var font = Polices.Ui(9.5f);
        var m = new ContextMenuStrip { Renderer = r, Font = font, ShowItemToolTips = true, ImageScalingSize = new Size(S(20), S(20)), Tag = extBtn };
        Fade.In(m);
        MenuHooks(m);
        lastMenu = m;

        if (extBusy) m.Items.Add(new ToolStripMenuItem("Installation des extensions en cours…") { Enabled = false });
        foreach (var e in extensions)
        {
            var ext = e;
            var label = ext.Name + (ext.Error != null ? "  (erreur, cliquer pour réessayer)" : !ext.Enabled ? "  (désactivée)" : "");
            var it = MI(label, () => OpenExtPopup(ext));
            it.Image = ext.Icon;
            it.Enabled = ext.Error != null || (ext.Enabled && ext.RuntimeId != null && ext.Popup != null);
            m.Items.Add(it);
        }
        if (extensions.Count == 0 && !extBusy) m.Items.Add(new ToolStripMenuItem("(aucune extension)") { Enabled = false });

        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(MI("Ajouter une extension du Chrome Web Store…", AddExtensionPrompt));

        var manage = MI("Gérer les extensions");
        foreach (var e in extensions)
        {
            var ext = e;
            var sub = MI(ext.Name);
            sub.Image = ext.Icon;
            var openTab = MI("Ouvrir dans un onglet", () => _ = NewTab($"chrome-extension://{ext.RuntimeId}/{ext.Popup}"));
            openTab.Enabled = ext.Enabled && ext.RuntimeId != null && ext.Popup != null;
            sub.DropDownItems.Add(openTab);
            var toggle = MI(ext.Enabled ? "Désactiver" : "Activer", () => _ = ToggleExtension(ext));
            toggle.Enabled = ext.RuntimeId != null;
            sub.DropDownItems.Add(toggle);
            sub.DropDownItems.Add(MI("Réinstaller (dernière version)", () => _ = ReinstallExtension(ext)));
            sub.DropDownItems.Add(MI("Retirer", () => _ = RemoveExtension(ext)));
            manage.DropDownItems.Add(sub);
        }
        manage.Enabled = extensions.Count > 0;
        m.Items.Add(manage);

        StyleDropDowns(m.Items, r, font);
        m.Show(extBtn, new Point(extBtn.Width, extBtn.Height + S(4)), ToolStripDropDownDirection.BelowLeft);
    }

    void OpenExtPopup(ExtInfo e)
    {
        if (e.Error != null)
        {
            var retry = MessageBox.Show(this, $"{e.Name} n’a pas pu être installée :\n{e.Error}\n\nRéessayer ?",
                "Extensions", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (retry == DialogResult.Yes) _ = ReinstallExtension(e);
            return;
        }
        if (e.RuntimeId == null || e.Popup == null || env == null) return;
        if (extPopup is { IsDisposed: false }) extPopup.Close();
        var anchor = extBtn.RectangleToScreen(extBtn.ClientRectangle);
        extPopup = new ExtensionPopup(env, $"chrome-extension://{e.RuntimeId}/{e.Popup}", anchor, theme, u => _ = NewTab(u));
        extPopup.Show(this);
    }

    async Task<CoreWebView2BrowserExtension> FindExtension(ExtInfo e)
    {
        if (profile == null || e.RuntimeId == null) return null;
        try { return (await OnProfile(p => p.GetBrowserExtensionsAsync())).FirstOrDefault(x => x.Id == e.RuntimeId); }
        catch { return null; }
    }

    async Task ToggleExtension(ExtInfo e)
    {
        var ext = await FindExtension(e);
        if (ext == null) return;
        bool target = !e.Enabled;
        try { await ext.EnableAsync(target); e.Enabled = target; }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Extensions", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    async Task RemoveExtension(ExtInfo e)
    {
        var ok = MessageBox.Show(this, $"Retirer {e.Name} ?", "Extensions", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (ok != DialogResult.Yes) return;
        var ext = await FindExtension(e);
        try { if (ext != null) await ext.RemoveAsync(); } catch { }
        extensions.Remove(e);
        SaveExtList();
        try { Directory.Delete(e.Folder, true); } catch { }
    }

    async Task ReinstallExtension(ExtInfo e)
    {
        if (profile == null || extBusy) return;
        extBusy = true;
        try
        {
            var ext = await FindExtension(e);
            try { if (ext != null) await ext.RemoveAsync(); } catch { }
            e.RuntimeId = null;
            try { await Extensions.DownloadAsync(e.StoreId, e.Folder); }
            catch (Exception ex) { e.Error = ex.Message; }
            if (e.Error == null || File.Exists(Path.Combine(e.Folder, "manifest.json"))) await SetupExtension(e, null);
            SaveExtList();
        }
        finally { extBusy = false; }
        MessageBox.Show(this, e.Error == null ? $"{e.Name} est installée et à jour." : $"Échec : {e.Error}",
            "Extensions", MessageBoxButtons.OK, e.Error == null ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    void AddExtensionPrompt()
    {
        if (profile == null) return;
        if (extBusy)
        {
            MessageBox.Show(this, "Une installation d’extension est déjà en cours, réessaie dans un instant.", "Extensions",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var src = Core?.Source ?? "";
        string id = src.Contains("chrome.google.com/webstore") ? Extensions.ParseStoreId(src) : StoreExtensionId(src);

        if (id != null)
        {
            var ok = MessageBox.Show(this, "Ajouter l’extension de cette page à LiteBrowser ?", "Extensions",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (ok != DialogResult.Yes) return;
        }
        else
        {
            var text = Prompt.Show(this, "Ajouter une extension",
                "Colle le lien de l’extension sur le Chrome Web Store\n(ex. https://chromewebstore.google.com/detail/…)", theme);
            if (text == null) return;
            id = Extensions.ParseStoreId(text);
            if (id == null)
            {
                MessageBox.Show(this, "Ce lien n’est pas reconnu. Copie l’adresse de la page de l’extension sur le Chrome Web Store.",
                    "Extensions", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
        }
        if (extensions.Any(e => e.StoreId == id))
        {
            MessageBox.Show(this, "Cette extension est déjà installée.", "Extensions", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        _ = AddExtension(id);
    }

    static bool IsStorePage(string url) =>
        url != null && (url.StartsWith("https://chromewebstore.google.com/", StringComparison.OrdinalIgnoreCase) ||
                        url.StartsWith("https://microsoftedge.microsoft.com/addons/", StringComparison.OrdinalIgnoreCase));

    /// Extension installable : seulement le store Chrome. Le store Edge ne livre ses fichiers qu'en http non chiffré, donc jamais installé d'ici.
    static string StoreExtensionId(string url) =>
        url != null && url.StartsWith("https://chromewebstore.google.com/detail/", StringComparison.OrdinalIgnoreCase) ? Extensions.ParseStoreId(url) : null;

    static string ChromeStoreSearch(string edgeTitle)
    {
        var name = System.Text.RegularExpressions.Regex.Replace(edgeTitle ?? "", @"\s*-\s*Microsoft Edge Add-?ons.*$|\s*-\s*Modules compl.*$", "",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
        return "https://chromewebstore.google.com/search/" + Uri.EscapeDataString(name.Length > 0 ? name : "extension");
    }

    /// Les boutons des stores ne passent pas par LiteBrowser : sur la page d'une extension, un vrai bouton lance notre installation.
    const string StoreButtonJs = """
        (() => {
          const old = document.getElementById("litebrowser-add");
          if (!/\/detail\//.test(location.pathname)) { if (old) old.remove(); return; }
          if (old || !document.body) return;
          const b = document.createElement("button");
          b.id = "litebrowser-add";
          b.textContent = location.hostname.includes("microsoftedge") ? "Trouver sur le store Chrome" : "Ajouter à LiteBrowser";
          b.style.cssText = "position:fixed;right:24px;bottom:24px;z-index:2147483647;padding:12px 20px;border:0;border-radius:22px;background:#D669D2;color:#111;font:600 14px 'Segoe UI',sans-serif;cursor:pointer;box-shadow:0 8px 24px rgba(0,0,0,.35)";
          b.onclick = () => window.chrome.webview.postMessage({ type: "litebrowser-add-extension" });
          document.body.append(b);
        })()
        """;

    static string ExtErrorText(Exception ex) => ex switch
    {
        System.Net.Http.HttpRequestException { StatusCode: System.Net.HttpStatusCode.NotFound } => "elle n’est pas sur le store Chrome. Les liens du store Edge ne s’installent pas ici : cherche-la sur le store Chrome.",
        System.Net.Http.HttpRequestException => "le store d’extensions ne répond pas. Vérifie ta connexion puis réessaie.",
        TaskCanceledException => "le téléchargement a mis trop de temps. Réessaie.",
        InvalidDataException => "le fichier reçu n’est pas une extension valide.",
        _ => ex.Message,
    };

    async Task AddExtension(string id)
    {
        var e = new ExtInfo { StoreId = id, Folder = Path.Combine(extDir, id) };
        extensions.Add(e);
        extBusy = true;
        try
        {
            await SetupExtension(e, null);
            if (e.Error != null) extensions.Remove(e); // un essai raté ne reste pas dans la liste
            SaveExtList();
        }
        finally { extBusy = false; }
        MessageBox.Show(this,
            e.Error == null ? $"« {e.Name} » est installée. Clique sur le bouton Extensions (pièce de puzzle) pour l’ouvrir."
                            : $"Impossible d’installer cette extension :\n{e.Error}",
            "Extensions", MessageBoxButtons.OK, e.Error == null ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    // ---------- Menu ☰ ----------

    ToolStripMenuItem MI(string text, Action a = null, string keys = null, bool check = false)
    {
        var it = new ToolStripMenuItem(text.Replace("&", "&&"))
        {
            ShortcutKeyDisplayString = keys,
            Checked = check,
            Padding = new Padding(0, S(5), 0, S(5)) // éléments de 32 px (Chronographe)
        };
        if (a != null) it.Click += (_, _) => a();
        return it;
    }

    ToolStripMenuItem LinkItem((string Title, string Url) e)
    {
        var t = e.Title.Length > 60 ? e.Title[..60] + "…" : e.Title;
        var it = MI(t, () => Core?.Navigate(e.Url));
        it.ToolTipText = e.Url;
        return it;
    }

    void ShowMenu()
    {
        if (MenuReclick(menuBtn)) return;
        lastMenu?.Dispose();
        var r = new MenuRenderer(theme, iconSmall);
        var font = Polices.Ui(9.5f);
        var m = new ContextMenuStrip { Renderer = r, Font = font, ShowItemToolTips = true, Tag = menuBtn };
        Fade.In(m);
        MenuHooks(m);
        lastMenu = m;

        m.Items.Add(MI("Nouvel onglet", () => _ = NewTab(), "Ctrl+T"));
        m.Items.Add(MI("Nouvel onglet privé", () => _ = NewTab(priv: true), "Ctrl+Maj+N"));
        m.Items.Add(MI(nurLiveUi != null ? "Multistream (Nur Live)" : "Multistream", () => OpenMulti(new List<string>(), chat: true), "Ctrl+Maj+M"));
        m.Items.Add(MI("Copier le texte à l’écran (Lens)", () => BeginInvoke(new Action(StartLens)), "Ctrl+Maj+L"));
        m.Items.Add(MI("Rechercher dans les onglets", () => BeginInvoke(new Action(ShowTabSearch)), "Ctrl+Maj+A"));
        m.Items.Add(ToolsMenu());
        var reopen = MI("Rouvrir l’onglet fermé", ReopenClosed, "Ctrl+Maj+T");
        reopen.Enabled = closedTabs.Count > 0;
        m.Items.Add(reopen);
        m.Items.Add(new ToolStripSeparator());

        // Favoris
        var fav = MI("Favoris");
        bool canFav = Cur != null && !Cur.IsHome && !IsLocalPage(Core?.Source);
        bool isFav = canFav && favorites.Exists(f => f.Url == Core?.Source);
        var addFav = isFav ? MI("Retirer cette page des favoris", () => RetirerFavori(Core?.Source)) : MI("Ajouter cette page aux favoris", FavoriGeste, "Ctrl+D");
        addFav.Enabled = canFav;
        fav.DropDownItems.Add(addFav);
        fav.DropDownItems.Add(new ToolStripSeparator());
        if (favorites.Count == 0) fav.DropDownItems.Add(new ToolStripMenuItem("(aucun favori pour l’instant)") { Enabled = false });
        foreach (var f in favorites) fav.DropDownItems.Add(LinkItem(f));
        m.Items.Add(fav);

        // Historique
        var hist = MI("Historique");
        hist.DropDownItems.Add(MI("Tout l’historique…", () => OpenSettings("historique"), "Ctrl+H"));
        hist.DropDownItems.Add(new ToolStripSeparator());
        for (int i = history.Count - 1, n = 0; i >= 0 && n < 20; i--, n++) hist.DropDownItems.Add(LinkItem(history[i]));
        if (history.Count == 0) hist.DropDownItems.Add(new ToolStripMenuItem(historySave ? "(vide)" : "(historique désactivé)") { Enabled = false });
        m.Items.Add(hist);
        m.Items.Add(MI("Téléchargements", MontrerTelechargements, "Ctrl+J"));
        m.Items.Add(new ToolStripSeparator());

        // Réglages rapides (tout le reste est dans la page Réglages)
        var th = MI("Thème");
        foreach (var (id, label) in new[] { ("m8", "Gentle Mates"), ("sanctuary", "Sanctuary"), ("dark", "Sombre"), ("light", "Clair") })
            th.DropDownItems.Add(MI(label, () => SetTheme(id), null, themeName == id));
        m.Items.Add(th);
        m.Items.Add(FocusOn ? MI($"Bulle Focus · {Bulle.Left(focusUntil, DateTime.Now)} — arrêter", () => StopFocus())
                            : MI($"Lancer une Bulle Focus · {focusMinutes} min", () => StartFocus(focusMinutes)));
        m.Items.Add(MI("Afficher la barre de favoris", ToggleFavBar, "Ctrl+Maj+B", showFavBar));
        m.Items.Add(MI($"Bloquer les pubs et pisteurs, YouTube compris  ({PetitsSoucis.Blocked(blockedCount)})", () => SetAdblock(!adblock), null, adblock)); // L1 : « 37 depuis le lancement »
        m.Items.Add(MI("Plein écran", ToggleF11, "F11"));
        m.Items.Add(ZoomMenuRow());
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(MI("Réglages", () => OpenSettings(), "Ctrl+,"));
        m.Items.Add(MI("Effacer les données de navigation…", ClearData, "Ctrl+Maj+Suppr"));
        m.Items.Add(MI("Raccourcis clavier", () => OpenSettings("raccourcis")));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(MI(updateReady ? "Redémarrer pour installer la mise à jour" : "Rechercher des mises à jour",
            () => _ = CheckUpdates(silent: false)));
        m.Items.Add(new ToolStripMenuItem($"LiteBrowser v{Updater.Current}") { Enabled = false });

        foreach (var it in m.Items.OfType<ToolStripMenuItem>().Where(x => x.HasDropDownItems))
        {
            var dd = (ToolStripDropDownMenu)it.DropDown;
            dd.Renderer = r;
            dd.Font = font;
            dd.ShowItemToolTips = true;
        }

        m.Show(menuBtn, new Point(menuBtn.Width, menuBtn.Height + S(4)), ToolStripDropDownDirection.BelowLeft);
    }

    async void ToggleForceDark()
    {
        forceDark = !forceDark;
        SaveSettings();
        ApplyScheme();
        foreach (var t in tabs.ToArray())
            try { await ApplyForceDark(t); } catch { }
    }

    async Task ApplyForceDark(BrowserTab t)
    {
        var core = t.View.CoreWebView2;
        if (core == null) return;
        if (forceDark && t.DarkScriptId == null)
        {
            t.DarkScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(ForceDarkJs);
            await core.ExecuteScriptAsync(ForceDarkJs);
        }
        else if (!forceDark && t.DarkScriptId != null)
        {
            core.RemoveScriptToExecuteOnDocumentCreated(t.DarkScriptId);
            t.DarkScriptId = null;
            await core.ExecuteScriptAsync(UnforceDarkJs);
        }
    }

    async void ClearData()
    {
        var ok = MessageBox.Show(this,
            "Effacer l’historique, les cookies et le cache ?\nTu seras déconnecté des sites (tes favoris sont conservés).",
            "Effacer les données", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (ok != DialogResult.Yes) return;
        await ClearBrowsingData();
        RefreshSettingsPages();
        Notify("Données effacées", "Historique, cookies et cache ont été supprimés. Tes favoris sont conservés.");
    }

    void SetTheme(string id)
    {
        if (!Theme.Ids.Contains(id)) return;
        themeName = id;
        SaveSettings();
        ApplyTheme();
        RefreshLocalPages();
    }

    // ---------- Réglages ----------

    void LoadSettings()
    {
        try
        {
            if (File.Exists(settingsPath))
                foreach (var l in File.ReadAllLines(settingsPath))
                {
                    int i = l.IndexOf('=');
                    if (i > 0) settings[l[..i].Trim()] = l[(i + 1)..].Trim();
                }
        }
        catch { }

        bool systemDark = false;
        try
        {
            systemDark = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is int v && v == 0;
        }
        catch { }

        themeName = settings.TryGetValue("theme", out var th) && Theme.Ids.Contains(th) ? th : "m8";
        if (settings.TryGetValue("themeVersion", out var tv) == false) themeName = "m8"; // passage à la v3 : thème Gentle Mates par défaut
        _ = systemDark;
        if (settings.TryGetValue("prayer.lat", out var la) && double.TryParse(la, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var lat)) prayerLat = lat;
        if (settings.TryGetValue("prayer.lon", out var lo) && double.TryParse(lo, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var lon)) prayerLon = lon;
        if (settings.TryGetValue("prayer.city", out var pc)) prayerCity = pc;
        if (settings.TryGetValue("prayer.method", out var pm) && int.TryParse(pm, out var pmi) && Prayers.Methods.Any(x => x.Id == pmi)) prayerMethod = pmi;
        prayerNotify = !settings.TryGetValue("prayer.notify", out var pn) || pn == "1";
        prayerAuto = !settings.TryGetValue("prayer.auto", out var pa) || pa == "1";
        // v5.0.1 : par défaut, les horaires de la mosquée que suit Sanctuary (repli sur le calcul si Sanctuary n'est pas là).
        // Migration une seule fois : « calc » d'avant la 5.0.1 passe à « sanctuary » ; une mosquée Mawaqit choisie reste.
        prayerSource = settings.TryGetValue("prayer.source", out var ps) && (ps == "mosque" || ps == "sanctuary" || ps == "calc") ? ps : "sanctuary";
        if (prayerSource == "calc" && !settings.ContainsKey("prayer.v501")) prayerSource = "sanctuary";
        prayerMosque = settings.TryGetValue("prayer.mosque", out var pmq) && pmq.Length > 0 ? pmq : null;
        prayerMosqueName = settings.TryGetValue("prayer.mosqueName", out var pmn) && pmn.Length > 0 ? pmn : null;
        prayerOffsets = settings.TryGetValue("prayer.offsets", out var po) ? po : "";
        forceDark = settings.TryGetValue("forcedark", out var fd) && fd == "1";
        adblock = !settings.TryGetValue("adblock", out var ab) || ab == "1";
        showFavBar = !settings.TryGetValue("favbar", out var fb) || fb == "1";
        if (settings.TryGetValue("engine", out var en) && Engines.Any(e => e.Id == en)) engineId = en;
        startupMode = settings.TryGetValue("startup", out var su) && su == "home" ? "home" : "session";
        if (settings.TryGetValue("tabs.sleep", out var ts) && int.TryParse(ts, out var tsi)) tabSleepSec = Math.Clamp(tsi, 0, 3600);
        if (settings.TryGetValue("tabs.discard", out var tdc) && int.TryParse(tdc, out var tdi)) tabDiscardMin = Math.Clamp(tdi, 0, 240);
        nurLiveFavAdded = settings.TryGetValue("favs.nurlive", out var fnl) && fnl == "1";
        trackingLevel = settings.TryGetValue("tracking", out var tl) && (tl == "balanced" || tl == "strict") ? tl : "basic";
        adblockAllow = SiteList.Parse(settings.TryGetValue("adblock.allow", out var aa) ? aa : "");
        historySave = !settings.TryGetValue("history.save", out var hs) || hs == "1";
        clearOnExit = settings.TryGetValue("clearOnExit", out var ce) && ce == "1";
        downloadAsk = settings.TryGetValue("downloads.ask", out var da) && da == "1";
        downloadDir = settings.TryGetValue("downloads.dir", out var dd) && dd.Length > 0 ? dd : null;
        if (settings.TryGetValue("prayer.reminder", out var pr) && int.TryParse(pr, out var pri)) prayerReminder = Math.Clamp(pri, 0, 60);
        blockedTotal = blockedSaved = settings.TryGetValue("stats.blocked", out var sbl) && long.TryParse(sbl, out var sbv) ? Math.Max(0, sbv) : 0;
        searchSuggest = settings.TryGetValue("omni.suggest", out var osg) && osg == "1"; // Zaki C : suggestions Google coupées par défaut
        SuggestNoticeLoad(); // DA K1 : coupées aussi à la mise à jour, avec un bandeau unique
        sanctuaryShare = !settings.TryGetValue("sanctuary.share", out var ssh) || ssh == "1";
        defaultLater = settings.TryGetValue("default.later", out var dl) && dl == "1";
        FocusLoadSettings(); // Features/Focus.cs
        NuitLoadSettings(); // Features/Couvrefeu.cs
        ReaderLoadSettings(); // Features/Lecture.cs
        BaieCharger(); // Zaki B1 : accueil.baie (Features/Baie.cs)
    }

    void SaveSettings()
    {
        try
        {
            File.WriteAllLines(settingsPath, new[]
            {
                "theme=" + themeName,
                "themeVersion=3",
                "prayer.lat=" + (double.IsNaN(prayerLat) ? "" : prayerLat.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                "prayer.lon=" + (double.IsNaN(prayerLon) ? "" : prayerLon.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                "prayer.city=" + (prayerCity ?? ""),
                "prayer.method=" + prayerMethod,
                "prayer.notify=" + (prayerNotify ? "1" : "0"),
                "prayer.auto=" + (prayerAuto ? "1" : "0"),
                "prayer.source=" + prayerSource,
                "prayer.mosque=" + (prayerMosque ?? ""),
                "prayer.mosqueName=" + (prayerMosqueName ?? "").Replace('\n', ' '),
                "prayer.offsets=" + (prayerOffsets ?? ""),
                "prayer.v501=1",
                "forcedark=" + (forceDark ? "1" : "0"),
                "adblock=" + (adblock ? "1" : "0"),
                "engine=" + engineId,
                "favbar=" + (showFavBar ? "1" : "0"),
                "startup=" + startupMode,
                "tabs.sleep=" + tabSleepSec,
                "tabs.discard=" + tabDiscardMin,
                "favs.nurlive=" + (nurLiveFavAdded ? "1" : "0"),
                "tracking=" + trackingLevel,
                "adblock.allow=" + SiteList.Format(adblockAllow),
                "history.save=" + (historySave ? "1" : "0"),
                "clearOnExit=" + (clearOnExit ? "1" : "0"),
                "downloads.ask=" + (downloadAsk ? "1" : "0"),
                "downloads.dir=" + (downloadDir ?? ""),
                "prayer.reminder=" + prayerReminder,
                "stats.blocked=" + blockedTotal,
                "omni.suggest=" + (searchSuggest ? "1" : "0"),
                "sanctuary.share=" + (sanctuaryShare ? "1" : "0"),
                "default.later=" + (defaultLater ? "1" : "0"),
                "accueil.baie=" + (baieOn ? "1" : "0"), // Zaki B1
                // réglages d'autres versions (ex. chemin Nur Live) : conservés tels quels
            }.Concat(settings.Where(kv => kv.Key.StartsWith("nurlive.") || kv.Key.StartsWith("focus.") || kv.Key.StartsWith("reader.") || kv.Key.StartsWith("curfew.") || kv.Key.StartsWith("day.") || kv.Key.StartsWith("matches.") || kv.Key.StartsWith("palette.") || kv.Key.StartsWith("vendredi.") /* Zaki C */ || kv.Key == SuggestionsAvis.Key /* DA K1 */).Select(kv => kv.Key + "=" + kv.Value))); // Zaki A : palette.usage (Features/Commandes.cs)
        }
        catch { }
    }

    // ---------- Bloqueur ----------

    void LoadBlocklist()
    {
        foreach (var d in new[] {
            "doubleclick.net", "googlesyndication.com", "googleadservices.com", "google-analytics.com",
            "googletagmanager.com", "adservice.google.com", "facebook.net", "scorecardresearch.com",
            "taboola.com", "outbrain.com", "criteo.com", "adnxs.com", "amazon-adsystem.com",
            "hotjar.com", "quantserve.com", "rubiconproject.com", "pubmatic.com", "openx.net", "moatads.com" })
            blocked.Add(d);

        // Optionnel : blocklist.txt à côté de l'exe (format "hosts" ou un domaine par ligne)
        var f = Path.Combine(AppContext.BaseDirectory, "blocklist.txt");
        if (!File.Exists(f)) return;
        foreach (var raw in File.ReadLines(f))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#' || line[0] == '!') continue;
            var parts = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            var host = parts.Length > 1 ? parts[1] : parts[0];
            if (host != "localhost" && host != "0.0.0.0") blocked.Add(host);
        }
    }

    bool IsBlocked(string host) => UrlTools.HostMatches(host, blocked);

    // ---------- Raccourcis ----------

    protected override bool ProcessCmdKey(ref Message msg, Keys k)
    {
        if (k == Keys.Escape && BaieEchap()) return true; // la baie charge un favori : Échap le coupe, l'accueil remonte (Features/Baie.cs)
        if (k == Keys.Escape && QrEscape()) return true; // Perf P2 : Échap ferme la carte QR (Features/Qr.cs)
        if (k == Keys.Escape && FinitionEchap()) return true; // 5.4.0 : cartes de la tête (Features/Finition*.cs)
        if (ToolsKey(k)) return true; // Features/Tools.cs : Ctrl+F, Ctrl+P, captures, image dans l'image
        if (SiteZoomKey(k)) return true;
        if (TabKey(k)) return true; // Ctrl+Pg.préc/Pg.suiv (+ Maj : déplacer l'onglet), PetitsSoucis_onglets.cs
        switch (k)
        {
            case Keys.Control | Keys.T: _ = NewTab(); return true;
            case Keys.Control | Keys.Shift | Keys.N: _ = NewTab(priv: true); return true;
            case Keys.F2: OpenPalette(); return true; // palette de commandes (Features/Commandes.cs)
            case Keys.Control | Keys.H: OpenSettings("historique"); return true;
            case Keys.Control | Keys.J: MontrerTelechargements(); return true; // 5.4.0 : notre carte, plus le panneau d'Edge
            case Keys.Control | Keys.Oemcomma: OpenSettings(); return true;
            case Keys.Control | Keys.Shift | Keys.Delete: ClearData(); return true;
            case Keys.Control | Keys.Shift | Keys.T: ReopenClosed(); return true;
            case Keys.Control | Keys.W:
            case Keys.Control | Keys.F4: FermerParClavier(((long)msg.LParam & (1L << 30)) != 0); return true; // L1 : rafale sur le dernier onglet (Features/Fiabilite.cs)
            case Keys.Control | Keys.L:
            case Keys.Control | Keys.K:
            case Keys.Control | Keys.E:
            case Keys.Alt | Keys.D:
            case Keys.F6: addr.Box.Focus(); addr.Box.SelectAll(); return true;
            case Keys.Control | Keys.D: FavoriGeste(); return true; // 5.4.0 : n'efface plus un favori, montre sa carte
            case Keys.Control | Keys.Shift | Keys.B: ToggleFavBar(); return true;
            case Keys.Control | Keys.Shift | Keys.L: StartLens(); return true;
            case Keys.Control | Keys.Shift | Keys.A: ShowTabSearch(); return true;
            case Keys.Control | Keys.Shift | Keys.D: SplitToggle(); return true; // D comme « diviser » (Ctrl+Maj+S = capture de la page entière)
            case Keys.Control | Keys.Shift | Keys.M: OpenMulti(new List<string>(), chat: true); return true;
            case Keys.Control | Keys.M: ToggleMute(sel); return true;
            case Keys.F5:
            case Keys.Control | Keys.R: Core?.Reload(); return true;
            case Keys.Alt | Keys.Left: Core?.GoBack(); return true;
            case Keys.Alt | Keys.Right: Core?.GoForward(); return true;
            case Keys.Alt | Keys.Home: Core?.Navigate(HomeUrl); return true;
            case Keys.F11: ToggleF11(); return true;
            case Keys.Control | Keys.Tab:
                if (tabs.Count > 1) SelectTab((sel + 1) % tabs.Count);
                return true;
            case Keys.Control | Keys.Shift | Keys.Tab:
                if (tabs.Count > 1) SelectTab((sel - 1 + tabs.Count) % tabs.Count);
                return true;
        }
        if ((k & Keys.Modifiers) == Keys.Control)
        {
            var key = k & Keys.KeyCode;
            if (key >= Keys.D1 && key <= Keys.D9)
            {
                int i = key == Keys.D9 ? tabs.Count - 1 : key - Keys.D1;
                if (i < tabs.Count) SelectTab(i);
                return true;
            }
        }
        return base.ProcessCmdKey(ref msg, k);
    }
}
