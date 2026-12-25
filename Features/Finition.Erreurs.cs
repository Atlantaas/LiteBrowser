// 5.4.0 « finition » : pages d'erreur sans l'éclair de la page d'Edge, rechargement quand le réseau revient.
// - Avant : la page d'erreur du moteur s'affichait telle quelle (blanche, au dessin d'Edge) le temps que LiteBrowser la repeigne
//   (script lancé à la fin de la navigation). Maintenant un script posé à la création de chaque document la masque dès le départ
//   sur les pages d'erreur (fond de la tête) ; BrandErrorJs la rend visible une fois repeinte. Filet de sécurité : visible
//   au bout de 1,5 s quoi qu'il arrive (jamais de page vide).
// - Quand Windows signale que le réseau est revenu, les onglets restés sur une page « inaccessible » se rechargent seuls
//   (après 1,5 s, le temps que le DNS réponde). Les pages de certificat refusé ne sont jamais rechargées.
using System;
using System.Drawing;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

partial class BrowserForm
{
    // Couleurs et schéma (clair ou sombre) du thème courant, sans transition ni animation d'opacité : la page d'erreur ne fond plus depuis le noir.
    const string MasqueErreurJs = @"(()=>{try{if(location.protocol!=='chrome-error:')return;window.__lbMasque=1;
const d=document.documentElement;d.style.cssText+=';visibility:hidden;background:{FOND};color-scheme:{SCHEMA};transition:none!important;animation:none!important;opacity:1!important';
setTimeout(()=>{d.style.visibility='visible';},1500);}catch(e){}})();";

    /// Thème clair (fond clair) : le schéma de couleurs des pages du moteur suit.
    bool ThemeClair => (theme.Strip.R * 299 + theme.Strip.G * 587 + theme.Strip.B * 114) / 1000 > 128;
    string MasqueErreur() => MasqueErreurJs.Replace("{FOND}", $"#{theme.Strip.R:X2}{theme.Strip.G:X2}{theme.Strip.B:X2}").Replace("{SCHEMA}", ThemeClair ? "light" : "dark");

    /// Script du masque posé sur chaque moteur (on le remplace quand le thème change).
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<CoreWebView2, string> masques = new();

    async Task PoserMasque(CoreWebView2 core)
    {
        try
        {
            if (masques.TryGetValue(core, out var ancien)) { core.RemoveScriptToExecuteOnDocumentCreated(ancien); masques.Remove(core); }
            var id = await core.AddScriptToExecuteOnDocumentCreatedAsync(MasqueErreur());
            masques.AddOrUpdate(core, id);
        }
        catch { }
    }

    /// Appelé par ApplyTheme : les prochaines pages d'erreur prennent les couleurs du nouveau thème dès leur première image.
    void FinitionTheme()
    {
        foreach (var t in tabs.Concat(detached.Select(w => w.Tab)))
        {
            CoreWebView2 c = null;
            try { c = t.View?.CoreWebView2; } catch { }
            if (c != null) _ = PoserMasque(c);
        }
    }

    /// Erreurs de réseau pour lesquelles la page dit qu'elle se rechargera seule.
    static bool ErreurReseau(CoreWebView2WebErrorStatus s) => s is CoreWebView2WebErrorStatus.Disconnected or CoreWebView2WebErrorStatus.HostNameNotResolved
        or CoreWebView2WebErrorStatus.Timeout or CoreWebView2WebErrorStatus.ConnectionReset or CoreWebView2WebErrorStatus.CannotConnect;

    bool reseauBranche;
    void BrancherReseau()
    {
        if (reseauBranche) return;
        reseauBranche = true;
        NetworkChange.NetworkAvailabilityChanged += ReseauChange;
        FormClosed += (_, _) => NetworkChange.NetworkAvailabilityChanged -= ReseauChange; // événement statique : jamais de fenêtre retenue
    }

    void ReseauChange(object sender, NetworkAvailabilityEventArgs e)
    {
        if (!e.IsAvailable || IsDisposed) return;
        try { BeginInvoke(async () => { await Task.Delay(1500); if (!IsDisposed) ReseauRevenu(); }); } catch { }
    }

    /// Recharge les onglets restés sur une page inaccessible ; renvoie leur nombre (tests).
    internal int ReseauRevenu()
    {
        int n = 0;
        foreach (var t in tabs.Concat(detached.Select(w => w.Tab)).ToList()) // fenêtres détachées comprises
            if (pageTrouble.TryGetValue(t, out var k) && k == "failed" && t.View?.CoreWebView2 is { } c)
                try { c.Reload(); n++; } catch { }
        return n;
    }
}
