// 5.4.0 « finition » : F11 sans éclair.
// Avant : bords retirés, passage par « Normal » puis « Agrandi » : Windows jouait l'animation de restauration puis celle
// d'agrandissement (un éclair, un zoom de la fenêtre), à l'entrée comme à la sortie.
// Maintenant : les transitions de la fenêtre sont coupées le temps du changement (DWMWA_TRANSITIONS_FORCEDISABLED), et la
// fenêtre ne change d'état qu'une fois : en entrant, elle prend les bornes de son écran (comme Chrome) ; en sortant, elle
// retrouve ses bornes d'avant, puis « Agrandi » si elle l'était. Les transitions reviennent juste après.
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

partial class BrowserForm
{
    [DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute")] static extern int DwmAttribut(IntPtr hwnd, int attr, ref int value, int size);
    const int DWMWA_TRANSITIONS_FORCEDISABLED = 3;

    /// Tests : changements d'état de la fenêtre pendant le dernier passage F11, et transitions coupées pendant ce passage.
    internal int PleinEcranEtats;
    internal bool PleinEcranTransitionsCoupees;
    int transitionsCoupees; // compteur : deux F11 rapprochés ne rallument pas les transitions trop tôt

    void Transitions(bool actives)
    {
        if (!IsHandleCreated) return;
        int v = actives ? 0 : 1;
        try { DwmAttribut(Handle, DWMWA_TRANSITIONS_FORCEDISABLED, ref v, 4); } catch { }
    }

    void PleinEcranSansEclair(bool on)
    {
        PleinEcranEtats = 0;
        var etat0 = WindowState;
        void Etat(FormWindowState s) { if (WindowState != s) { WindowState = s; PleinEcranEtats++; } }
        transitionsCoupees++;
        Transitions(false);
        PleinEcranTransitionsCoupees = true;
        try
        {
            if (on)
            {
                prevState = WindowState;
                fullNormal = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds; // avant de retirer les bords
                var ecran = Screen.FromControl(this).Bounds;
                FormBorderStyle = FormBorderStyle.None;
                Etat(FormWindowState.Normal); // agrandie : un seul passage, sans animation (transitions coupées)
                if (Offscreen) OffscreenFullscreen(); else Bounds = ecran;
            }
            else
            {
                FormBorderStyle = FormBorderStyle.Sizable;
                if (fullNormal.Width > 0) Bounds = fullNormal; // F11 aller-retour : même taille, même place (et la place de restauration si elle était agrandie)
                if (prevState == FormWindowState.Maximized) Etat(FormWindowState.Maximized);
            }
        }
        finally { _ = RallumerTransitions(); }
    }

    async Task RallumerTransitions()
    {
        await Task.Delay(400); // le changement est fini à l'écran
        if (--transitionsCoupees > 0 || IsDisposed) return;
        Transitions(true);
    }
}
