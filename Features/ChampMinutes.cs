// L3 · Champ de minutes aux couleurs du thème (fenêtre « Ajuster les horaires de prière »).
// Le NumericUpDown de Windows gardait sa bordure et ses flèches blanches sur l'obsidienne : ce champ dessine le même cadre que
// les boîtes de saisie (CadreChamp : fond du champ, filet 1 px, 2 px d'accent au focus) et deux boutons « − » et « + » dessinés.
// Clavier : flèches haut / bas (±1), Page haut / bas (±5) ; molette de la souris ; un bouton tenu répète.
using System;
using System.Drawing;
using System.Windows.Forms;

sealed class PasMinutes : Control
{
    readonly Theme t;
    public readonly TextBox Champ;
    readonly Timer repete = new() { Interval = 400 };
    int valeur, survol = -1, appui = -1;
    public int Minimum { get; init; } = -120;
    public int Maximum { get; init; } = 120;
    public bool FocusPourTest { get; set; }

    public PasMinutes(Theme theme, int v)
    {
        t = theme ?? Theme.M8;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        TabStop = false;
        Champ = new TextBox { BorderStyle = BorderStyle.None, BackColor = t.Field, ForeColor = t.Text, TextAlign = HorizontalAlignment.Right, AccessibleRole = AccessibleRole.SpinButton };
        Controls.Add(Champ);
        Value = v;
        Champ.GotFocus += (_, _) => Invalidate();
        Champ.LostFocus += (_, _) => { Lire(); Invalidate(); };
        Champ.KeyDown += (_, e) =>
        {
            int d = e.KeyCode switch { Keys.Up => 1, Keys.Down => -1, Keys.PageUp => 5, Keys.PageDown => -5, _ => 0 };
            if (d == 0) return;
            Lire(); Value = valeur + d; Champ.SelectAll();
            e.Handled = e.SuppressKeyPress = true;
        };
        Champ.KeyPress += (_, e) => { if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar) && e.KeyChar != '-') e.Handled = true; };
        Champ.MouseWheel += (_, e) => Roule(e.Delta);
        repete.Tick += (_, _) => { repete.Interval = 60; if (appui >= 0) Value = valeur + (appui == 1 ? 1 : -1); };
    }

    public int Value
    {
        get { Lire(); return valeur; }
        set
        {
            int v = Math.Clamp(value, Minimum, Maximum);
            valeur = v;
            var s = v.ToString();
            if (Champ.Text != s) Champ.Text = s;
            AccessibleName = $"{v} minutes";
        }
    }

    /// Ce qui est écrit dans le champ (vide ou « - » = 0, hors limites = ramené aux limites).
    void Lire()
    {
        var s = Champ.Text.Trim();
        valeur = int.TryParse(s, out var v) ? Math.Clamp(v, Minimum, Maximum) : (s is "" or "-" ? 0 : valeur);
    }

    void Roule(int delta) { if (delta != 0) { Lire(); Value = valeur + Math.Sign(delta); } }
    protected override void OnMouseWheel(MouseEventArgs e) { Roule(e.Delta); base.OnMouseWheel(e); }

    int Bouton => LogicalToDeviceUnits(26);
    /// 0 = « − », 1 = « + », -1 = ailleurs.
    int Zone(Point p) => p.X >= Width - Bouton ? 1 : p.X >= Width - 2 * Bouton ? 0 : -1;

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        int pad = LogicalToDeviceUnits(8);
        var b = new Rectangle(pad, (Height - Champ.Height) / 2, Math.Max(10, Width - 2 * Bouton - 2 * pad), Champ.Height);
        if (Champ.Bounds != b) Champ.Bounds = b;
    }

    protected override void OnMouseMove(MouseEventArgs e) { int z = Zone(e.Location); if (z != survol) { survol = z; Invalidate(); } base.OnMouseMove(e); }
    protected override void OnMouseLeave(EventArgs e) { survol = -1; appui = -1; repete.Stop(); Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Champ.Focus();
        if (e.Button != MouseButtons.Left) return;
        appui = Zone(e.Location);
        if (appui < 0) { Champ.SelectAll(); return; }
        Lire(); Value = valeur + (appui == 1 ? 1 : -1);
        repete.Interval = 400; repete.Start();
        Invalidate();
    }
    protected override void OnMouseUp(MouseEventArgs e) { appui = -1; repete.Stop(); Invalidate(); base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        CadreChamp.Dessiner(g, this, t, Champ.Focused || FocusPourTest);
        int b = Bouton, h = Height, x0 = Width - 2 * b;
        using var filet = new Pen(t.FieldBorder);
        g.DrawLine(filet, x0, LogicalToDeviceUnits(6), x0, h - 1 - LogicalToDeviceUnits(6));
        for (int i = 0; i < 2; i++)
        {
            var r = new Rectangle(x0 + i * b, 0, b, h);
            if (survol == i || appui == i)
            {
                var fond = Rectangle.Inflate(r, -LogicalToDeviceUnits(3), -LogicalToDeviceUnits(4));
                using var hb = new SolidBrush(t.Hover);
                g.FillRectangle(hb, fond);
            }
            // « − » et « + » dessinés au trait (1,5 px), centrés sur le pixel
            using var trait = new Pen(survol == i ? t.Text : t.Sub, Math.Max(1.5f, LogicalToDeviceUnits(3) / 2f));
            float cx = r.X + r.Width / 2f - .5f, cy = h / 2f - .5f, l = LogicalToDeviceUnits(5);
            g.DrawLine(trait, cx - l, cy, cx + l, cy);
            if (i == 1) g.DrawLine(trait, cx, cy - l, cx, cy + l);
        }
    }

    protected override void Dispose(bool disposing) { if (disposing) repete.Dispose(); base.Dispose(disposing); }
}
