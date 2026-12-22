// Nur Live : « Points » = la VRAIE page twitch.tv du live principal, affichée à la place de sa tuile.
// Twitch ne donne les points de chaîne que sur twitch.tv ou dans l'appli, jamais dans un lecteur intégré (iframe).
// Ici, rien n'est simulé : une deuxième vue WebView2 (même profil, donc même compte) ouvre https://www.twitch.tv/<chaîne>
// et se pose au-dessus de la tuile, dans l'onglet Nur Live. Le coffre bonus reste à cliquer par Ryan (jamais de clic automatique).
// Nur Live retire d'abord le lecteur intégré de ce live : rien ne recouvre un lecteur intégré, et le live ne tourne pas en double.
// La page donne la place de la tuile par l'appel « twitchReal » ({channel, x, y, w, h, muted, shown} en pixels écran, ou null).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

partial class BrowserForm
{
    sealed class RealTwitch
    {
        public WebView2 View;
        public string Channel = "";
        public Rectangle Bounds;
        public bool Muted, Shown = true, Full, Paused;
        public int Load; // page chargée n°… (mode théâtre demandé une fois par page)
    }

    readonly Dictionary<BrowserTab, RealTwitch> realTwitch = new();

    static string TwitchChannelUrl(string ch) => ch != null && Regex.IsMatch(ch, "^[A-Za-z0-9_]{2,25}$") ? "https://www.twitch.tv/" + ch.ToLowerInvariant() : null;
    static bool IsTwitchHost(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https" && (u.Host == "twitch.tv" || u.Host.EndsWith(".twitch.tv"));

    /// Mode théâtre (lecteur + chat, sans les menus de Twitch) : le raccourci de Twitch, Alt+T, envoyé UNE fois par page
    /// quand la vidéo est là. Si Ryan en sort, on n'y touche plus.
    async Task RealTwitchTheatre(BrowserTab t, RealTwitch r)
    {
        int turn = ++r.Load;
        for (int i = 0; i < 200; i++)
        {
            await Task.Delay(1500);
            if (r.Load != turn || r.View.IsDisposed || !realTwitch.TryGetValue(t, out var x) || x != r) return;
            try
            {
                var core = r.View.CoreWebView2;
                var state = await core.ExecuteScriptAsync("(() => { const v = document.querySelector('video'); if (!v || v.readyState < 2) return 0; const b = v.getBoundingClientRect(); return b.left < 5 && b.top < 5 ? 2 : 1; })()");
                if (state == "2") return; // déjà en théâtre
                if (state != "1") continue;
                await Task.Delay(1500); // raccourcis de la page branchés
                if (r.Load != turn || r.View.IsDisposed) return;
                foreach (var type in new[] { "rawKeyDown", "keyUp" })
                    await core.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", "{\"type\":\"" + type + "\",\"modifiers\":1,\"key\":\"t\",\"code\":\"KeyT\",\"windowsVirtualKeyCode\":84}");
                return;
            }
            catch { return; }
        }
    }

    /// Appel de la page. Renvoie true quand la vraie page est en place (ou retirée), false si elle n'a pas pu démarrer.
    async Task<bool> SetRealTwitch(CoreWebView2 core, JsonElement a)
    {
        var t = tabs.FirstOrDefault(x => x.View.CoreWebView2 == core);
        if (t == null) return false;
        string url = a.ValueKind == JsonValueKind.Object && a.TryGetProperty("channel", out var c) ? TwitchChannelUrl(c.GetString()) : null;
        if (url == null) { DropRealTwitch(t); return a.ValueKind != JsonValueKind.Object; }
        int N(string k) => a.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? (int)Math.Round(v.GetDouble()) : 0;
        bool B(string k, bool d) => a.TryGetProperty(k, out var v) ? v.ValueKind == JsonValueKind.True : d;
        bool fresh = !realTwitch.TryGetValue(t, out var r);
        if (fresh) realTwitch[t] = r = new RealTwitch { View = new WebView2 { DefaultBackgroundColor = Color.Black, Visible = false, TabStop = false } };
        r.Bounds = new Rectangle(N("x"), N("y"), Math.Max(1, N("w")), Math.Max(1, N("h")));
        r.Muted = B("muted", false);
        r.Shown = B("shown", true);
        string channel = url[(url.LastIndexOf('/') + 1)..];
        bool go = r.Channel != channel;
        r.Channel = channel;
        if (fresh && !await StartRealTwitch(t, r)) return false;
        if (!realTwitch.TryGetValue(t, out var now) || now != r) return false; // retirée entre-temps
        if (r.View.CoreWebView2 == null) return true; // encore en train de s'ouvrir : le premier appel posera la dernière place et la dernière chaîne
        PlaceRealTwitch(t, r);
        if (go || fresh)
        {
            NlLog("points : vraie page twitch.tv/" + r.Channel);
            r.View.CoreWebView2.Navigate("https://www.twitch.tv/" + r.Channel);
        }
        return true;
    }

    async Task<bool> StartRealTwitch(BrowserTab t, RealTwitch r)
    {
        // Enfant de la vue de l'onglet : elle suit toute seule l'onglet (dessous, vue partagée, fenêtre à part, fermeture)
        t.View.Controls.Add(r.View);
        r.View.Bounds = r.Bounds;
        r.View.BringToFront();
        try
        {
            if (t.Private)
            {
                var o = env.CreateCoreWebView2ControllerOptions();
                o.ProfileName = "Prive";
                o.IsInPrivateModeEnabled = true;
                await r.View.EnsureCoreWebView2Async(env, o);
            }
            else await r.View.EnsureCoreWebView2Async(env);
        }
        catch (Exception ex) { CrashLog.Write("Nur Live points", ex); DropRealTwitch(t); return false; }
        if (r.View.IsDisposed || !realTwitch.TryGetValue(t, out var cur) || cur != r) return false;
        var core = r.View.CoreWebView2;
        var page = t.View.CoreWebView2;
        HookPageKeys(r.View); // F11, Ctrl+T… marchent aussi quand le clavier est dans Twitch
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Profile.PreferredColorScheme = Scheme();
        core.DOMContentLoaded += (_, _) => _ = RealTwitchTheatre(t, r);
        // Un lien vers un autre site ne remplace jamais le live : il s'ouvre dans un onglet à côté
        core.NavigationStarting += (_, e) =>
        {
            if (IsTwitchHost(e.Uri) || e.Uri == "about:blank") return;
            e.Cancel = true;
            if (e.IsUserInitiated && e.Uri.StartsWith("http")) _ = NewTab(e.Uri, background: true);
        };
        core.NewWindowRequested += (_, e) =>
        {
            var d = e.GetDeferral();
            _ = NewTab(e.Uri, e, d, priv: t.Private, background: true);
            string host = Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) ? u.Host : "";
            RealTwitchToast(t, "Page ouverte dans un onglet à côté" + (host != "" ? " (" + host + ")" : "") + " : Nur Live continue");
        };
        core.ContainsFullScreenElementChanged += (_, _) =>
        {
            r.Full = core.ContainsFullScreenElement;
            PlaceRealTwitch(t, r);
            if (t.Window != null) t.Window.SetFullscreen(r.Full); else PageFullscreenChanged(r.Full);
        };
        // Son : l'onglet Nur Live décide (onglet coupé, pause prière), la page coupe quand un autre live est écouté
        core.IsDocumentPlayingAudioChanged += (_, _) =>
        {
            bool inPage = false; try { inPage = page.IsDocumentPlayingAudio; } catch { }
            t.Audio = inPage || core.IsDocumentPlayingAudio;
            if (t.Audio) PrayerMute(t);
            strip.Invalidate();
        };
        page.IsMutedChanged += (_, _) => RealTwitchSound(t);
        t.View.Resize += (_, _) => { if (r.Full && !r.View.IsDisposed) PlaceRealTwitch(t, r); };
        core.ProcessFailed += (_, e) => BeginInvoke(new Action(() =>
        {
            if (!realTwitch.TryGetValue(t, out var x) || x != r) return;
            NlLog("points : page Twitch arrêtée (" + e.ProcessFailedKind + ")");
            if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited) { try { core.Reload(); } catch { } }
            else if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited) DropRealTwitch(t);
        }));
        // F5 ou départ de Nur Live : la vraie page s'en va avec elle (Nur Live la redemande à son retour)
        page.ContentLoading += (_, _) => { if (realTwitch.TryGetValue(t, out var x) && x == r) DropRealTwitch(t); };
        t.View.Disposed += (_, _) => realTwitch.Remove(t);
        return true;
    }

    void PlaceRealTwitch(BrowserTab t, RealTwitch r)
    {
        if (r.View.IsDisposed) return;
        if (r.Full) r.View.Bounds = t.View.ClientRectangle;
        else r.View.Bounds = r.Bounds;
        bool show = r.Shown || r.Full;
        bool hidden = !r.View.Visible;
        r.View.Visible = show;
        r.View.BringToFront();
        // Cachée (prière, vue Lives) : la vidéo est vraiment mise en pause, pas seulement muette ; elle repart quand la tuile revient
        if (show == hidden && r.View.CoreWebView2 != null)
        {
            r.Paused = !show;
            try { _ = r.View.CoreWebView2.ExecuteScriptAsync(show ? RealTwitchPlay : RealTwitchPause); } catch { }
        }
        // Tuile étroite : page un peu réduite, pour garder la vidéo ET le chat (avec le coffre) visibles
        double scale = r.View.DeviceDpi / 96.0, css = r.View.Width / Math.Max(1, scale);
        try { r.View.ZoomFactor = r.Full ? 1 : Math.Clamp(css / 1150.0, 0.6, 1); } catch { }
        RealTwitchSound(t);
    }

    void RealTwitchSound(BrowserTab t)
    {
        if (!realTwitch.TryGetValue(t, out var r) || r.View.IsDisposed || r.View.CoreWebView2 == null) return;
        try { r.View.CoreWebView2.IsMuted = ShotsDir != null || r.Muted || r.Paused || t.View.CoreWebView2?.IsMuted == true; } catch { }
    }

    const string RealTwitchPause = "(() => { window.__nlHidden = true; if (!window.__nlGuard) { window.__nlGuard = 1; document.addEventListener('play', e => { if (window.__nlHidden && e.target && e.target.pause) e.target.pause(); }, true); } for (const v of document.querySelectorAll('video')) { try { v.pause(); } catch (_) { } } return document.querySelectorAll('video').length; })()";
    const string RealTwitchPlay = "(() => { window.__nlHidden = false; for (const v of document.querySelectorAll('video')) { try { v.play(); } catch (_) { } } return document.querySelectorAll('video').length; })()";
    /// Pour les tests : la vidéo de la vraie page est-elle en pause ?
    public async Task<string> RealTwitchState(BrowserTab t)
    {
        if (!realTwitch.TryGetValue(t, out var r) || r.View.CoreWebView2 == null) return "aucune";
        try { return await r.View.CoreWebView2.ExecuteScriptAsync("JSON.stringify({vis: document.visibilityState, v: [...document.querySelectorAll('video')].map(v => ({paused: v.paused, t: Math.round(v.currentTime)}))})") + " visible=" + r.View.Visible + " muet=" + r.View.CoreWebView2.IsMuted; } catch (Exception ex) { return "erreur " + ex.Message; }
    }

    void RealTwitchToast(BrowserTab t, string text)
    {
        try { _ = t.View.CoreWebView2.ExecuteScriptAsync("window.dispatchEvent(new CustomEvent('nl-toast',{detail:{text:" + JsonSerializer.Serialize(text) + ",kind:'info'}}))"); } catch { }
    }

    void DropRealTwitch(BrowserTab t)
    {
        if (!realTwitch.Remove(t, out var r)) return;
        if (r.Full) { if (t.Window != null) t.Window.SetFullscreen(false); else PageFullscreenChanged(false); }
        try { if (!t.View.IsDisposed) t.View.Controls.Remove(r.View); r.View.Dispose(); } catch { }
        NlLog("points : vraie page retirée");
    }
}
