// « Continuer sur le téléphone » (idée A2 de Zaki) : le QR code de la page dans une petite carte sous la barre d'adresse.
// Le téléphone vise le code et rouvre la page : sans compte, sans cloud, sans le hub. Le QR est fait ici (Features/Qr.Logique.cs).
// Ouverture : icône QR du champ d'adresse (à côté du bouclier) ou palette F2 (« qr », « tel », « téléphone »).
// Refus clairs : onglet privé, pages de LiteBrowser (et Nur Live), adresses qui ne sont pas du web ; adresse trop longue = message dans la carte.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using LiteCore;

partial class BrowserForm
{
    const string QrGlyph = "\uED14"; // QRCode (Segoe Fluent Icons / MDL2 Assets)
    QrCard qrCard;
    BrowserTab qrTab;
    string qrUrl;
    string qrLastMessage; // pour le test hors écran
    bool qrHooked;
    // Perf P2 : adresse donnée au téléphone (une adresse locale prend l'IP du PC sur le Wi-Fi) et page dont le focus ferme la carte
    string qrShareUrl;
    Microsoft.Web.WebView2.WinForms.WebView2 qrView;
    /// IPv4 du PC sur le réseau local (remplaçable par le test hors écran : jamais de vraie carte réseau dans le test).
    Func<string> qrLanIp = QrLanIpReelle;

    static string QrLanIpReelle()
    {
        try
        {
            var cartes = new List<(string, string, string, bool, bool)>();
            foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.NetworkInterfaceType is System.Net.NetworkInformation.NetworkInterfaceType.Loopback or System.Net.NetworkInformation.NetworkInterfaceType.Tunnel) continue;
                var p = ni.GetIPProperties();
                bool gw = p.GatewayAddresses.Any(g => g.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !g.Address.Equals(System.Net.IPAddress.Any));
                foreach (var a in p.UnicastAddresses)
                    if (a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                        cartes.Add((a.Address.ToString(), ni.Name, ni.Description, ni.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up, gw));
            }
            return QrPartage.ChoisirIp(cartes);
        }
        catch { return null; }
    }

    /// Icône QR du champ : seulement sur une vraie page web d'un onglet normal (jamais un bouton qui ne sert à rien).
    void UpdateQrButton()
    {
        var t = Cur;
        var src = Core?.Source ?? "";
        bool web = t != null && !t.IsHome && !t.Private && (src.StartsWith("http://") || src.StartsWith("https://")) && !IsLocalPage(src);
        addr.Qr.Visible = web;
        addr.Qr.Open = qrCard is { Visible: true };
        tip.SetToolTip(addr.Qr, "Continuer sur le téléphone (QR code de la page)");
        // la carte montre l'adresse d'une page précise : changer d'onglet ou de page la referme
        if (qrCard is { Visible: true } && (t != qrTab || src != qrUrl)) HideQrCard();
    }

    /// Icône : ouvre ou referme. Palette : ouvre toujours (ou remet à jour).
    void ToggleQrCard(bool fromPalette = false)
    {
        if (!fromPalette && qrCard is { Visible: true }) { HideQrCard(); return; }
        var t = Cur;
        var url = t?.View?.CoreWebView2?.Source ?? "";
        // Perf P2 : 127.0.0.1, localhost, *.local n'existent pas sur le téléphone → l'IP du PC sur le Wi-Fi (cherchée seulement là)
        string ip = QrPartage.EstLocale(url) ? qrLanIp?.Invoke() : null;
        var refus = QrPartage.Verifier(url, t?.Private == true, t?.IsHome == true || IsLocalPage(url), ip, out var partage);
        if (refus != QrPartage.Refus.Aucun && refus != QrPartage.Refus.TropLong)
        {
            HideQrCard();
            qrLastMessage = QrPartage.Message(refus, url);
            ToolMessage("Continuer sur le téléphone", qrLastMessage);
            return;
        }
        qrLastMessage = refus == QrPartage.Refus.TropLong ? QrPartage.Message(refus, partage) : null;
        if (qrCard == null || qrCard.IsDisposed)
        {
            qrCard = new QrCard(iconFont);
            qrCard.CopyClicked += () => { if (qrShareUrl != null) clipSet(qrShareUrl); };
            qrCard.CloseClicked += () => HideQrCard(backToPage: true);
            qrCard.Relaid += PlaceQrCard; // nouvel écran (autre échelle) : la carte se refait et se replace
        }
        if (!qrHooked)
        {
            qrHooked = true;
            LocationChanged += (_, _) => PlaceQrCard();
            Resize += (_, _) => { if (WindowState == FormWindowState.Minimized) HideQrCard(); else PlaceQrCard(); };
            // Perf P2 : la carte ne prend jamais le focus (WS_EX_NOACTIVATE), elle ne voit donc rien seule : la fenêtre la ferme
            Deactivate += (_, _) => HideQrCard();               // la fenêtre perd le focus
            addr.Box.GotFocus += (_, _) => HideQrCard();        // le champ d'adresse prend le focus
            DpiChanged += (_, _) => { if (qrCard is { Visible: true }) { qrCard.Relayout(); PlaceQrCard(); } };
        }
        qrTab = t; qrUrl = url; qrShareUrl = partage;
        bool wifi = partage != url;
        var m = refus == QrPartage.Refus.Aucun ? QrCode.Encode(partage, QrPartage.MaxVersion) : null;
        var host = QrPartage.Hote(partage);
        if (wifi && Uri.TryCreate(partage, UriKind.Absolute, out var pu) && !pu.IsDefaultPort) host += ":" + pu.Port;
        qrCard.Set(partage, host, m, qrLastMessage, theme, wifi ? QrPartage.NoteWifi : null);
        PlaceQrCard();
        // un clic dans la page doit fermer la carte : la page rend le focus à la fenêtre pour que ce clic le lui reprenne
        if (qrView != t?.View)
        {
            if (qrView != null) qrView.GotFocus -= QrPageFocused;
            qrView = t?.View;
            if (qrView != null) qrView.GotFocus += QrPageFocused;
        }
        // (la palette vient de donner le focus à la page : ce focus-là arrive un peu après et ne ferme pas la carte)
        qrOpenedAt = DateTime.UtcNow;
        var view = qrView;
        BeginInvoke(new Action(async () =>
        {
            await Task.Delay(250);
            if (qrCard is { Visible: true } && qrView == view && view != null && !view.IsDisposed && (view.Focused || view.ContainsFocus))
            { ActiveControl = null; if (!Focused) Focus(); }
        }));
        if (!qrCard.Visible)
        {
            qrCard.Opacity = 0;
            qrCard.Show(this);
            // L3 · C7 : la carte naît de l'icône QR (de la barre d'adresse si l'icône est cachée), coins de 12 px comme sa forme
            var depuis = addr.Qr.Visible ? addr.Qr.RectangleToScreen(addr.Qr.ClientRectangle) : addr.RectangleToScreen(addr.ClientRectangle);
            Apparition.Ouvrir(qrCard, depuis, this, qrCard.LogicalToDeviceUnits(12));
        }
        else qrCard.Invalidate();
        addr.Qr.Open = true;
    }

    DateTime qrOpenedAt;
    void QrPageFocused(object sender, EventArgs e) { if ((DateTime.UtcNow - qrOpenedAt).TotalMilliseconds > 400) HideQrCard(); }

    /// Échap (ProcessCmdKey de la fenêtre) : ferme la carte si elle est ouverte. Vrai si la touche a servi.
    bool QrEscape()
    {
        if (qrCard is not { Visible: true }) return false;
        HideQrCard(backToPage: true);
        return true;
    }

    void HideQrCard() => HideQrCard(false);

    /// <paramref name="backToPage"/> : Échap ou « × » rendent le focus à la page (un clic dans la page l'a déjà).
    void HideQrCard(bool backToPage)
    {
        bool was = qrCard != null && !qrCard.IsDisposed && qrCard.Visible;
        if (was) { Apparition.Fermer(qrCard, this); qrCard.Hide(); } // L3 · C7 : 120 ms, opacité seule
        if (addr?.Qr != null) addr.Qr.Open = false;
        var v = qrView;
        if (v != null) { v.GotFocus -= QrPageFocused; qrView = null; }
        if (was && backToPage && v != null && !v.IsDisposed && v == Cur?.View && !addr.Box.Focused) { try { v.Focus(); } catch { } }
    }

    void PlaceQrCard()
    {
        if (qrCard == null || qrCard.IsDisposed || !qrCard.Visible && qrUrl == null) return;
        // sous l'icône QR, aligné à droite sur la fin du champ ; plein écran (barre masquée) : en haut à droite de la page
        var p = toolbar.Visible ? addr.PointToScreen(new Point(addr.Width - qrCard.Width, addr.Height + S(8)))
              : content.PointToScreen(new Point(content.Width - qrCard.Width - S(12), S(12)));
        qrCard.Location = p;
    }

    // ================== Test hors écran « nom=qr » ==================

    /// Capture de la fenêtre avec la carte par-dessus (c'est une fenêtre à part, que ShotAsync ne voit pas).
    async Task QrShot(string name)
    {
        var file = System.IO.Path.Combine(ShotsDir, name + ".png");
        await ShotAsync(name);
        if (qrCard is not { Visible: true } || !System.IO.File.Exists(file)) return;
        try
        {
            Bitmap shot;
            using (var src = Image.FromFile(file)) shot = new Bitmap(src);
            using (shot)
            {
                using (var cb = new Bitmap(qrCard.Width, qrCard.Height))
                {
                    qrCard.DrawToBitmap(cb, new Rectangle(Point.Empty, qrCard.Size));
                    using var g = Graphics.FromImage(shot);
                    g.DrawImage(cb, new Point(qrCard.Left - Left, qrCard.Top - Top));
                }
                shot.Save(file, System.Drawing.Imaging.ImageFormat.Png);
            }
            // la carte seule, à l'échelle 1, pour un décodeur externe
            using var only = new Bitmap(qrCard.Width, qrCard.Height);
            qrCard.DrawToBitmap(only, new Rectangle(Point.Empty, qrCard.Size));
            only.Save(System.IO.Path.Combine(ShotsDir, name + "_carte.png"), System.Drawing.Imaging.ImageFormat.Png);
        }
        catch (Exception ex) { CrashLog.Write("Capture QR " + name, ex); }
    }

    async Task QrTest(string name)
    {
        var r = new List<string>();
        void C(string what, bool ok, string d = "") => r.Add((ok ? "OK    " : "ÉCHEC ") + what + (d.Length > 0 ? " · " + d : ""));
        async Task Load(string url, bool priv = false)
        {
            await NewTab(url, priv: priv);
            for (int i = 0; i < 160 && (Cur.Loading || Core?.Source == null || Core.Source == "about:blank"); i++) await Task.Delay(50);
            await Task.Delay(200);
            UpdateUi();
        }
        var copied = new List<string>();
        var realClip = clipSet;
        clipSet = s => copied.Add(s); // jamais le vrai presse-papiers
        try
        {
            // ---- une vraie page
            await Load("https://example.com/");
            C("icône QR visible dans le champ sur une page web", addr.Qr.Visible && addr.Qr.Width > 0, $"{addr.Qr.Visible} {addr.Qr.Bounds}");
            C("… à gauche du bouclier", !addr.Shield.Visible || addr.Qr.Right <= addr.Shield.Left, $"qr={addr.Qr.Bounds} bouclier={addr.Shield.Bounds}");
            ToggleQrCard();
            await Task.Delay(400);
            C("la carte s'ouvre sur example.com", qrCard is { Visible: true } && qrUrl == Core.Source && qrCard.Matrix != null, qrUrl ?? "");
            C("… elle affiche l'hôte de la page", qrCard?.Host == "example.com", qrCard?.Host ?? "");
            C("jury 4 · titre de la carte en Lora (dessiné par GDI+)", qrCard?.TitleFamily.StartsWith("Lora") == true, qrCard?.TitleFamily ?? "");
            C("… sous la barre d'adresse", qrCard != null && qrCard.Top >= addr.PointToScreen(Point.Empty).Y + addr.Height, $"{qrCard?.Top} / {addr.PointToScreen(Point.Empty).Y + addr.Height}");
            C("… l'icône reste allumée tant que la carte est ouverte", addr.Qr.Open);
            var m = qrCard?.Matrix;
            var again = QrCode.Encode(qrUrl, out int ver, out int mask, QrPartage.MaxVersion);
            bool same = m != null && again != null && m.GetLength(0) == again.GetLength(0);
            if (same) for (int y = 0; y < m.GetLength(0) && same; y++) for (int x = 0; x < m.GetLength(1); x++) if (m[y, x] != again[y, x]) { same = false; break; }
            C("… matrice du QR = celle de l'encodeur (version et masque)", same, $"version {ver}, masque {mask}, {m?.GetLength(0)} modules");
            // la matrice se relit sur le dessin : chaque module lu au centre de son carré, noir ou albâtre
            if (qrCard != null && m != null)
            {
                using var bmp = new Bitmap(qrCard.Width, qrCard.Height);
                qrCard.DrawToBitmap(bmp, new Rectangle(Point.Empty, qrCard.Size));
                int n = m.GetLength(0), sc = qrCard.ModulePx, bad = 0, dark = 0;
                var o = qrCard.QrOrigin;
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        var px = bmp.GetPixel(o.X + x * sc + sc / 2, o.Y + y * sc + sc / 2);
                        bool d = px.GetBrightness() < .5f;
                        if (d) dark++;
                        if (d != m[y, x]) bad++;
                    }
                C("… la matrice se relit sur la carte (module par module)", bad == 0 && dark > 0, $"{bad} module(s) faux sur {n * n}, {sc} px par module");
                var light = bmp.GetPixel(o.X + sc / 2 + Enumerable.Range(0, n).First(x => !m[0, x]) * sc, o.Y + sc / 2);
                C("… modules clairs en albâtre #F3EFE6", light.R == 0xF3 && light.G == 0xEF && light.B == 0xE6, $"#{light.R:X2}{light.G:X2}{light.B:X2}");
                var quiet = bmp.GetPixel(o.X - 2 * sc, o.Y + n * sc / 2);
                C("… zone blanche de 4 modules autour", quiet.R == 255 && quiet.G == 255 && quiet.B == 255 && qrCard.QuietPx >= 4 * sc, $"#{quiet.R:X2}{quiet.G:X2}{quiet.B:X2}, {qrCard.QuietPx} px");
                C("… modules d'au moins 3 px (lisible par un téléphone)", sc >= 3, sc + " px");
            }
            await QrShot(name + "_1_carte");
            qrCard?.ClickCopy();
            C("« Copier le lien » copie l'adresse complète", copied.LastOrDefault() == qrUrl, copied.LastOrDefault() ?? "(rien)");
            C("… et le bouton le confirme", qrCard?.CopyLabel == "Lien copié", qrCard?.CopyLabel ?? "");
            ToggleQrCard();
            await Task.Delay(200);
            C("l'icône referme la carte", qrCard is not { Visible: true } && !addr.Qr.Open);

            // ---- Perf P2 : la carte (qui ne prend jamais le focus) se ferme par la fenêtre
            ToggleQrCard(); await Task.Delay(400);
            C("la carte s'ouvre à l'échelle de son écran", qrCard is { Visible: true } && qrCard.LayoutDpi == qrCard.DeviceDpi, $"{qrCard?.LayoutDpi} / {qrCard?.DeviceDpi}");
            var esc = new Message();
            bool used = ProcessCmdKey(ref esc, Keys.Escape);
            await Task.Delay(200);
            C("Échap ferme la carte", used && qrCard is not { Visible: true } && !addr.Qr.Open);
            ToggleQrCard(); await Task.Delay(700);
            C("… rouverte, elle ne se ferme pas toute seule (le focus ne part pas dans le champ)", qrCard is { Visible: true } && !addr.Box.Focused, $"champ={addr.Box.Focused}");
            Cur.View.Focus(); await Task.Delay(400);
            C("un clic dans la page (focus sur la page) ferme la carte", qrCard is not { Visible: true } && !addr.Qr.Open, $"page={Cur.View.Focused || Cur.View.ContainsFocus}");
            ToggleQrCard(); await Task.Delay(700);
            addr.Box.Focus(); await Task.Delay(300);
            C("le focus sur le champ d'adresse ferme la carte", qrCard is not { Visible: true });
            Cur.View.Focus(); await Task.Delay(200);
            ToggleQrCard(); await Task.Delay(700);
            OnDeactivate(EventArgs.Empty); await Task.Delay(200);
            C("la fenêtre qui perd le focus ferme la carte", qrCard is not { Visible: true });
            C("… et Échap, carte fermée, est laissé à la page", !QrEscape());

            // ---- palette F2 : « qr », « tel », « téléphone »
            var rq = PaletteRows(">qr"); var rt = PaletteRows(">tel"); var rp = PaletteRows(">téléphone");
            C("palette : « qr », « tel » et « téléphone » donnent la carte en premier", rq.FirstOrDefault()?.Cmd == "qr" && rt.FirstOrDefault()?.Cmd == "qr" && rp.FirstOrDefault()?.Cmd == "qr",
                $"{rq.FirstOrDefault()?.Cmd} {rt.FirstOrDefault()?.Cmd} {rp.FirstOrDefault()?.Cmd}");
            addr.Box.Focus(); addr.Box.Text = ">tel"; await Task.Delay(300);
            RunPaletteRow(omni.Rows[0]); await Task.Delay(500);
            C("… Entrée ouvre la carte", qrCard is { Visible: true } && qrUrl?.StartsWith("https://example.com") == true);
            C("… et compte l'action (réglage palette.usage)", PaletteUsage.TryGetValue("qr", out var nq) && nq == 1 && settings.TryGetValue("palette.usage", out var pu) && pu.Contains("qr:1"), settings.TryGetValue("palette.usage", out var pu2) ? pu2 : "(absent)");
            bool saved = System.IO.File.ReadAllLines(settingsPath).Any(l => l.StartsWith("palette.usage=") && System.Text.RegularExpressions.Regex.IsMatch(l, @"(=|,)qr:1(,|$)"));
            C("… compteur écrit dans le fichier des réglages", saved);

            // ---- changer de page referme la carte
            Core.Navigate("https://example.org/");
            for (int i = 0; i < 160 && Core.Source?.StartsWith("https://example.org") != true; i++) await Task.Delay(50);
            await Task.Delay(200); UpdateUi();
            C("aller sur une autre page referme la carte", qrCard is not { Visible: true }, Core.Source ?? "");

            // ---- adresse trop longue : 3 000 caractères
            var longUrl = "https://example.com/?q=" + new string('a', 3000 - "https://example.com/?q=".Length);
            await Load(longUrl);
            ToggleQrCard();
            await Task.Delay(400);
            C("adresse de 3 000 caractères : la carte s'ouvre sans QR", qrCard is { Visible: true } && qrCard.Matrix == null, $"{Core.Source?.Length} caractères");
            C("… avec un message clair", qrCard?.Error?.Contains("trop longue") == true && qrCard.Error.Contains("3 000"), qrCard?.Error ?? "");
            await QrShot(name + "_2_trop_longue");
            copied.Clear();
            qrCard?.ClickCopy();
            C("… « Copier le lien » marche quand même", copied.LastOrDefault() == Core.Source);
            HideQrCard();

            // ---- Perf P2 : adresse locale → l'IP du PC sur le Wi-Fi (IP simulée : le test ne lit pas les vraies cartes réseau)
            qrLanIp = () => "192.168.1.50";
            await Load("http://localhost:3999/chemin?x=1");
            C("localhost : icône QR visible", addr.Qr.Visible, Core.Source ?? "");
            ToggleQrCard(); await Task.Delay(400);
            const string lan = "http://192.168.1.50:3999/chemin?x=1";
            C("localhost : le QR donne l'adresse du PC sur le Wi-Fi", qrCard is { Visible: true } && qrCard.Url == lan && qrCard.Host == "192.168.1.50:3999", $"{qrCard?.Url} · {qrCard?.Host}");
            C("… et la carte le dit (« Adresse du PC sur ton Wi-Fi »)", qrCard?.Note == QrPartage.NoteWifi, qrCard?.Note ?? "(rien)");
            var lanM = QrCode.Encode(lan, QrPartage.MaxVersion);
            bool sameLan = qrCard?.Matrix != null && lanM != null && qrCard.Matrix.GetLength(0) == lanM.GetLength(0);
            if (sameLan) for (int y = 0; y < lanM.GetLength(0) && sameLan; y++) for (int x = 0; x < lanM.GetLength(1); x++) if (qrCard.Matrix[y, x] != lanM[y, x]) { sameLan = false; break; }
            C("… matrice = celle de l'adresse Wi-Fi", sameLan);
            await QrShot(name + "_5_wifi");
            copied.Clear(); qrCard?.ClickCopy();
            C("… « Copier le lien » copie l'adresse Wi-Fi", copied.LastOrDefault() == lan, copied.LastOrDefault() ?? "(rien)");
            HideQrCard();
            qrLanIp = () => null; // PC sans réseau local
            lastToolMessage = null;
            ToggleQrCard(); await Task.Delay(300);
            C("localhost sans Wi-Fi : refus clair « Cette adresse n'existe que sur ce PC »", qrCard is not { Visible: true } && lastToolMessage == "Continuer sur le téléphone" && qrLastMessage?.StartsWith("Cette adresse n’existe que sur ce PC") == true, qrLastMessage ?? "");
            qrLanIp = QrLanIpReelle;

            // ---- onglet privé : refusé
            await Load("https://example.com/", priv: true);
            C("onglet privé : pas d'icône QR", !addr.Qr.Visible);
            lastToolMessage = null;
            ToggleQrCard(fromPalette: true);
            await Task.Delay(300);
            C("… la palette est refusée, avec un message clair", qrCard is not { Visible: true } && lastToolMessage == "Continuer sur le téléphone" && qrLastMessage?.Contains("privé") == true, qrLastMessage ?? "");
            await ShotAsync(name + "_3_prive");

            // ---- page Réglages (litebrowser) : refusée
            OpenSettings();
            for (int i = 0; i < 160 && !IsSettings(Core?.Source); i++) await Task.Delay(50);
            await Task.Delay(300); UpdateUi();
            C("Réglages : pas d'icône QR", !addr.Qr.Visible);
            lastToolMessage = null;
            ToggleQrCard(fromPalette: true);
            await Task.Delay(300);
            C("… la palette est refusée, avec un message clair", qrCard is not { Visible: true } && lastToolMessage == "Continuer sur le téléphone" && qrLastMessage?.Contains("page de LiteBrowser") == true, qrLastMessage ?? "");
            await ShotAsync(name + "_4_reglages");
        }
        catch (Exception ex) { C("le test a planté", false, ex.Message); }
        finally { clipSet = realClip; qrLanIp = QrLanIpReelle; HideQrCard(); }
        System.IO.File.WriteAllLines(System.IO.Path.Combine(ShotsDir, name + ".txt"), r);
    }
}

/// Carte « Continuer sur le téléphone » sous la barre d'adresse : QR noir sur albâtre, zone blanche autour, hôte, « Copier le lien ».
/// Ne prend jamais le focus (même famille que la carte d'autorisations de Features/Sites.cs).
sealed class QrCard : Form
{
    public event Action CopyClicked, CloseClicked, Relaid;
    public bool[,] Matrix { get; private set; }
    public string Host { get; private set; } = "";
    public string Error { get; private set; }
    /// Perf P2 : « Adresse du PC sur ton Wi-Fi » quand l'adresse locale a été remplacée (null sinon).
    public string Note { get; private set; }
    public string Url { get; private set; }
    /// Échelle de la dernière mise en page (pour le test : elle suit l'écran de la carte).
    public int LayoutDpi { get; private set; }
    public string CopyLabel => copied ? "Lien copié" : "Copier le lien";
    public string TitleFamily => titleFont?.FontFamily.Name ?? "";
    public Point QrOrigin { get; private set; }
    public int ModulePx { get; private set; }
    public int QuietPx { get; private set; }

    static readonly Color Albatre = Color.FromArgb(0xF3, 0xEF, 0xE6), Encre = Color.FromArgb(0, 0, 0);
    Font glyphFont, titleFont, textFont, hostFont, btnFont, smallFont;
    readonly FontFamily iconFamily;
    readonly int fontDpi; // échelle des polices en points (celle du système) : sur un autre écran, elles sont mises à l'échelle
    Theme theme = Theme.M8;
    int hover; // 0 rien, 1 fermer, 2 copier
    bool copied;
    Rectangle rTitle, rSub, rPanel, rHost, rHint, rClose, rCopy;
    readonly System.Windows.Forms.Timer copiedTimer = new() { Interval = 1600 };

    const string Title = "Continuer sur le téléphone";
    const string SubQr = "Vise ce code avec l’appareil photo de ton téléphone : la page s’y ouvre.";
    const string SubLien = "Pas de QR code pour cette page, mais le lien est prêt à copier.";
    const string HintQr = "Le code est fait sur ce PC : rien ne passe par internet.";
    string Sub => Matrix != null ? SubQr : SubLien;
    string Hint => Note != null ? Note + " : le téléphone doit être sur le même réseau." : Matrix != null ? HintQr : "";

    public QrCard(Font icons)
    {
        iconFamily = icons.FontFamily;
        fontDpi = DeviceDpi;
        MakeFonts();
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AccessibleName = Title;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        copiedTimer.Tick += (_, _) => { copiedTimer.Stop(); copied = false; Invalidate(); };
    }

    protected override bool ShowWithoutActivation => true;
    protected override void Dispose(bool disposing)
    {
        if (disposing) { DisposeFonts(); copiedTimer.Dispose(); }
        base.Dispose(disposing);
    }

    void DisposeFonts() { glyphFont?.Dispose(); titleFont?.Dispose(); textFont?.Dispose(); hostFont?.Dispose(); btnFont?.Dispose(); smallFont?.Dispose(); }

    /// Polices à l'échelle de l'écran de la carte (en points, elles suivent sinon l'échelle du système).
    void MakeFonts()
    {
        float k = DeviceDpi / (float)Math.Max(1, fontDpi);
        glyphFont = new Font(iconFamily, 12f * k);
        titleFont = Polices.Titre(12.5f * k);
        textFont = Polices.Ui(9.5f * k);
        hostFont = Polices.Ui(10.5f * k, semi: true);
        btnFont = Polices.Ui(9.5f * k, semi: true);
        smallFont = Polices.Ui(8.5f * k);
    }

    /// Perf P2 : carte passée sur un écran d'une autre échelle (ou créée directement dessus) → polices et mise en page refaites.
    public void Relayout()
    {
        if (LayoutDpi == DeviceDpi || Url == null && Error == null) return;
        DisposeFonts();
        MakeFonts();
        Set(Url, Host, Matrix, Error, theme, Note);
        Relaid?.Invoke();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Relayout();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (LayoutDpi != 0 && LayoutDpi != DeviceDpi) BeginInvoke(new Action(Relayout));
    }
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
    const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_MOUSEACTIVATE) { m.Result = (IntPtr)MA_NOACTIVATE; return; } // un clic ne vole pas le focus à la page
        base.WndProc(ref m);
    }

    int Sc(int v) => LogicalToDeviceUnits(v);
    const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl;
    int TextH(string s, Font f, int w) => TextRenderer.MeasureText(s, f, new Size(w, 1000), Wrap).Height;

    public void Set(string url, string host, bool[,] matrix, string error, Theme t, string note = null)
    {
        Matrix = matrix; Host = host ?? ""; Error = error; theme = t; Note = note; Url = url; LayoutDpi = DeviceDpi;
        AccessibleDescription = error ?? ("QR code de " + Host);
        copied = false; copiedTimer.Stop(); hover = 0;
        int pad = Sc(16);
        // modules en pixels entiers (bords nets pour l'appareil photo), au moins 3 px, viser ~200 px de code
        int n = matrix?.GetLength(0) ?? 0;
        ModulePx = n == 0 ? 0 : Math.Max(3, Sc(200) / (n + 8));
        QuietPx = 4 * ModulePx;
        int panel = n == 0 ? 0 : n * ModulePx + 2 * QuietPx;
        int w = Math.Max(Sc(320), panel + 2 * pad), inner = w - 2 * pad;
        int y = pad + Sc(4);
        rTitle = new Rectangle(pad, y, inner - Sc(32), Polices.HauteurTitre(Title, titleFont, inner - Sc(32))); // jury J1 : mesuré comme il est dessiné (Lora, GDI+)
        rClose = new Rectangle(w - pad - Sc(28) + Sc(6), pad - Sc(4), Sc(28), Sc(28));
        y = rTitle.Bottom + Sc(2);
        rSub = new Rectangle(pad, y, inner, TextH(Sub, textFont, inner));
        y = rSub.Bottom + Sc(14);
        if (n > 0)
        {
            rPanel = new Rectangle((w - panel) / 2, y, panel, panel);
            QrOrigin = new Point(rPanel.X + QuietPx, rPanel.Y + QuietPx);
        }
        else
        {
            int eh = Math.Max(Sc(64), TextH(error ?? "", textFont, inner - Sc(48)) + Sc(28));
            rPanel = new Rectangle(pad, y, inner, eh);
            QrOrigin = Point.Empty;
        }
        y = rPanel.Bottom + Sc(12);
        rHost = new Rectangle(pad, y, inner, hostFont.Height + Sc(2));
        y = rHost.Bottom + Sc(2);
        rHint = new Rectangle(pad, y, inner, Hint.Length == 0 ? 0 : TextH(Hint, smallFont, inner));
        y = rHint.Bottom + Sc(Hint.Length == 0 ? 10 : 14);
        int bh = Sc(34), cw = TextRenderer.MeasureText("Copier le lien", btnFont).Width + Sc(36);
        rCopy = new Rectangle(w - pad - cw, y, cw, bh);
        int h = rCopy.Bottom + pad;
        Size = new Size(w, h);
        using (var path = G.Round(new RectangleF(0, 0, w, h), Sc(12))) Region = new Region(path);
        BackColor = theme.Bar;
        Invalidate();
    }

    public void ClickCopy()
    {
        CopyClicked?.Invoke();
        copied = true;
        copiedTimer.Stop(); copiedTimer.Start();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(theme.Bar);
        using (var path = G.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Sc(12)))
        using (var pen = new Pen(theme.FieldBorder)) g.DrawPath(pen, path);
        // jury J1 : plus de ligne d'accent en haut (elle doublait l'aiguille de la barre juste au-dessus) ; titre en Lora par GDI+
        Polices.DessinerTitre(g, Title, titleFont, rTitle, theme.Text);
        if (hover == 1) { using var hb = new SolidBrush(theme.Hover); using var cp = G.Round(rClose, rClose.Height / 2f); g.FillPath(hb, cp); }
        TextRenderer.DrawText(g, "\uE711", glyphFont, rClose, hover == 1 ? theme.Text : theme.Sub, G.Center); // Fermer
        TextRenderer.DrawText(g, Sub, textFont, rSub, theme.Sub, Wrap);

        if (Matrix != null)
        {
            // zone blanche (4 modules) puis le code : noir sur albâtre, pixels entiers sans lissage
            g.SmoothingMode = SmoothingMode.None;
            using (var white = new SolidBrush(Color.White)) g.FillRectangle(white, rPanel);
            int n = Matrix.GetLength(0), s = ModulePx;
            using (var alb = new SolidBrush(Albatre)) g.FillRectangle(alb, QrOrigin.X, QrOrigin.Y, n * s, n * s);
            using (var ink = new SolidBrush(Encre))
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                        if (Matrix[y, x]) g.FillRectangle(ink, QrOrigin.X + x * s, QrOrigin.Y + y * s, s, s);
            g.SmoothingMode = SmoothingMode.AntiAlias;
        }
        else
        {
            // pas de code : le message à la place, filet ocre
            using (var p = G.Round(new RectangleF(rPanel.X + .5f, rPanel.Y + .5f, rPanel.Width - 1, rPanel.Height - 1), Sc(10)))
            {
                using (var b = new SolidBrush(G.Mix(theme.Warn, theme.Bar, .88f))) g.FillPath(b, p);
                using var pen = new Pen(G.Mix(theme.Warn, theme.Bar, .45f)); g.DrawPath(pen, p);
            }
            var ic = new Rectangle(rPanel.X + Sc(12), rPanel.Y + Sc(12), Sc(24), Sc(24));
            TextRenderer.DrawText(g, "\uE7BA", glyphFont, ic, theme.Warn, G.Center); // Avertissement
            var tr = new Rectangle(rPanel.X + Sc(44), rPanel.Y + Sc(14), rPanel.Width - Sc(56), rPanel.Height - Sc(28));
            TextRenderer.DrawText(g, Error ?? "", textFont, tr, theme.Text, Wrap);
        }

        TextRenderer.DrawText(g, Host, hostFont, rHost, theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        TextRenderer.DrawText(g, Hint, smallFont, rHint, Note != null ? theme.Warn : theme.Sub, Wrap | TextFormatFlags.HorizontalCenter); // Wi-Fi : en ocre (à savoir)

        // « Copier le lien » (accent) ; une fois copié, le bouton le dit
        var fill = hover == 2 ? G.Mix(theme.Accent, theme.Text, .15f) : theme.Accent;
        using (var ap = G.Round(new RectangleF(rCopy.X + 0.5f, rCopy.Y + 0.5f, rCopy.Width - 1, rCopy.Height - 1), Sc(6))) // jury J1 : coins de 6 px comme les autres boutons
        using (var fb = new SolidBrush(fill)) g.FillPath(fb, ap);
        TextRenderer.DrawText(g, CopyLabel, btnFont, rCopy, fill.GetBrightness() > .6f ? Color.FromArgb(10, 10, 12) : Color.White, G.Center);
    }

    int HitAt(Point p) => rCopy.Contains(p) ? 2 : rClose.Contains(p) ? 1 : 0;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int h = HitAt(e.Location);
        if (h != hover) { hover = h; Invalidate(); }
        Cursor = h > 0 ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hover != 0) { hover = 0; Invalidate(); } }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        switch (HitAt(e.Location))
        {
            case 1: CloseClicked?.Invoke(); break;
            case 2: ClickCopy(); break;
        }
    }
}
