// 5.4.0 « finition » : Ctrl+Maj+T garde l'historique de l'onglet.
// Avant : rouvrir un onglet fermé rechargeait seulement son adresse (Précédent vide, position dans la page perdue, formulaire vidé).
// Maintenant : les 3 derniers onglets fermés gardent leur page pendant 60 s, cachée, muette, ses vidéos en pause, et suspendue
// par le moteur (TrySuspendAsync). Ctrl+Maj+T la remet telle quelle, à sa place (historique, position, saisie).
// Au-delà de 60 s, ou au 4e onglet fermé, la page est vraiment libérée et on revient à l'adresse seule, comme avant.
// Jamais pour un onglet privé ni pour une page de LiteBrowser.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using LiteCore;
using Microsoft.Web.WebView2.Core;

partial class BrowserForm
{
    sealed class OngletGarde { public BrowserTab Tab; public string Url; public DateTime Quand; public bool Muet; }

    readonly List<OngletGarde> gardes = new();
    System.Windows.Forms.Timer gardeMinuteur;
    const int GardeMs = 60000, GardeMax = 3;

    /// Tests : adresses des onglets fermés dont la page est gardée.
    internal IReadOnlyList<string> OngletsGardes => gardes.Select(g => g.Url).ToList();
    /// Tests : fait comme si les 60 s étaient passées.
    internal void GardesExpirees() { foreach (var g in gardes.ToList()) Liberer(g); }

    // ---------- pages qui capturent : jamais gardées ----------

    /// Onglets dont la page a demandé la caméra, le micro ou l'écran : fermés, ils sont vraiment fermés (plus aucune capture).
    readonly HashSet<BrowserTab> capturants = new();

    // Signale toute demande de capture faite par la page (avant même la réponse de l'utilisateur).
    const string CaptureJs = @"(()=>{try{const md=navigator.mediaDevices;if(!md||md.__lbCapture)return;md.__lbCapture=1;
const dit=()=>{try{chrome.webview.postMessage({lbCapture:1})}catch(e){}};
for(const k of ['getUserMedia','getDisplayMedia']){const f=md[k];if(typeof f!=='function')continue;md[k]=function(...a){dit();return f.apply(this,a);};}}catch(e){}})();";

    /// Appelé par HookPages pour chaque onglet.
    async Task SuivreCapture(BrowserTab t, CoreWebView2 core)
    {
        core.PermissionRequested += (_, e) => { if (e.PermissionKind is CoreWebView2PermissionKind.Camera or CoreWebView2PermissionKind.Microphone) capturants.Add(t); };
        try { core.ScreenCaptureStarting += (_, _) => capturants.Add(t); } catch { } // moteur trop ancien : le script ci-dessous suffit
        core.WebMessageReceived += (_, e) => { try { if (e.WebMessageAsJson.StartsWith("{\"lbCapture\"")) capturants.Add(t); } catch { } };
        core.NavigationStarting += (_, _) => capturants.Remove(t); // nouvelle page : plus de capture de l'ancienne
        try { await core.AddScriptToExecuteOnDocumentCreatedAsync(CaptureJs); } catch { }
    }

    /// Appelé par CloseTab : garde la page de l'onglet au lieu de la détruire. Faux = à libérer tout de suite (comme avant).
    bool GarderFerme(BrowserTab t, string src)
    {
        if (capturants.Remove(t)) return false; // caméra, micro ou écran : on ferme vraiment
        if (closingDone || t.Private || string.IsNullOrEmpty(src) || IsLocalPage(src) || t.View == null || t.View.IsDisposed) return false;
        Microsoft.Web.WebView2.Core.CoreWebView2 c;
        try { c = t.View.CoreWebView2; } catch { return false; }
        if (c == null) return false;
        t.View.Visible = false;
        var g = new OngletGarde { Tab = t, Url = src, Quand = DateTime.UtcNow, Muet = c.IsMuted };
        try { c.IsMuted = true; _ = c.ExecuteScriptAsync("document.querySelectorAll('video,audio').forEach(m=>{try{m.pause()}catch(e){}})"); } catch { }
        gardes.Add(g);
        while (gardes.Count > GardeMax) Liberer(gardes[0]);
        _ = Suspendre(g);
        if (gardeMinuteur == null)
        {
            gardeMinuteur = new System.Windows.Forms.Timer { Interval = 5000 };
            gardeMinuteur.Tick += (_, _) =>
            {
                foreach (var x in gardes.Where(x => (DateTime.UtcNow - x.Quand).TotalMilliseconds > GardeMs).ToList()) Liberer(x);
                if (gardes.Count == 0) gardeMinuteur.Stop();
            };
            FormClosed += (_, _) => { gardeMinuteur.Stop(); gardeMinuteur.Dispose(); };
        }
        gardeMinuteur.Start();
        return true;
    }

    async Task Suspendre(OngletGarde g)
    {
        await Task.Delay(300); // le temps que les vidéos se mettent en pause
        if (!gardes.Contains(g)) return;
        try { await g.Tab.View.CoreWebView2.TrySuspendAsync(); } catch { }
    }

    void Liberer(OngletGarde g)
    {
        gardes.Remove(g);
        try { content.Controls.Remove(g.Tab.View); g.Tab.View.Dispose(); } catch { } // libère réellement les processus du moteur
        g.Tab.Icon?.Dispose();
    }

    /// Ctrl+Maj+T : l'onglet gardé pour cette adresse (le plus récent), réveillé, ou null.
    BrowserTab Reprendre(string url)
    {
        var g = gardes.LastOrDefault(x => x.Url == url);
        if (g == null) return null;
        gardes.Remove(g);
        try
        {
            var c = g.Tab.View.CoreWebView2;
            c.Resume();
            c.IsMuted = g.Muet;
            g.Tab.Muted = g.Muet; // l'icône dit toujours l'état réel (sans attendre l'évènement du moteur)
        }
        catch { Liberer(g); return null; }
        strip.Invalidate();
        return g.Tab;
    }

    /// Fin d'une pause (prière, couvre-feu) qui avait coupé le son de cet onglet : s'il est gardé (fermé il y a moins de 60 s),
    /// il retrouvera le son à sa réouverture ; sa page cachée, elle, reste muette. Vrai si l'onglet était gardé.
    bool GardeRemetSon(BrowserTab t)
    {
        var g = gardes.LastOrDefault(x => x.Tab == t);
        if (g == null) return false;
        g.Muet = false;
        return true;
    }

    /// Effacer l'historique : les pages gardées partent aussi.
    void LibererGardes() { foreach (var g in gardes.ToList()) Liberer(g); }
}
