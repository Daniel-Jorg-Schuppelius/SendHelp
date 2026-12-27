using System.Runtime.InteropServices;

namespace Hilfeknopf.Oberflaeche;

/// <summary>Eine Seite im Inhaltsbereich, aufgebaut wie die Seiten von DataSend. Passt sie nicht auf den Bildschirm, scrollt sie.</summary>
internal abstract class Seite : ScrollHostPanel {
    protected Seite(int breite = 802, int hoehe = 633) {
        Size = new Size(breite, hoehe);
        Dock = DockStyle.Fill;
        Font = Ui.BaseFont;
        Visible = false;
    }

    /// <summary>Hier beginnt die Eingabe, wenn die Seite aufgeht.</summary>
    public virtual Control? Eingabe => null;

    /// <summary>Erst nach dem Vergrößern des Fensters setzen, sonst rechnen die Anker mit der falschen Fläche.</summary>
    public void ScrollenAb(Size kleinste) {
        AutoScroll = true;
        AutoScrollMinSize = Dpi.S(kleinste);
    }
}

/// <summary>Die Teile, aus denen in DataSend und DataClean jede Seite besteht.</summary>
internal static class Rahmen {
    /// <summary>Kleine Zeile, große Zeile, Unterzeile.</summary>
    public static (Label Oben, Label Gross, Label Unten) Seitenkopf(Control seite, string oben, string gross, string unten) {
        var kopf = (Ui.Label(seite, oben, 20, 14, 767), Ui.Label(seite, gross, 16, 32, 771), Ui.Label(seite, unten, 21, 80, 766, subtle: true));
        (kopf.Item1.Font, kopf.Item1.Height) = (Ui.HeaderFont, 20);
        (kopf.Item2.Font, kopf.Item2.Height) = (Ui.HeroFont, 48);
        (kopf.Item3.Font, kopf.Item3.Height) = (Ui.SubtitleFont, 22);
        kopf.Item1.Anchor = kopf.Item2.Anchor = kopf.Item3.Anchor = Ui.AnchorTop;
        return kopf;
    }

    /// <summary>Drei Kennzahlen nebeneinander, dazwischen Trennlinien.</summary>
    public static StatCard[] Kennzahlen(Control seite, int y, params string[] titel) {
        var reihe = Reihe(seite, new Rectangle(24, y, 763, 46), titel.Length);
        return [.. titel.Select((t, i) => {
            var zahl = new StatCard { Caption = t, Value = "–", Dock = DockStyle.Fill, LeadingRule = i > 0, Margin = new Padding(i * 4, 0, 5, 0) };
            reihe.Controls.Add(zahl, i, 0);
            return zahl;
        })];
    }

    /// <summary>Beschriftung in einer Zeile mit Feldern oder Knöpfen, mittig zu deren Höhe von 32.</summary>
    public static Label Zeilentext(Control seite, string text, int x, int y, int breite, bool leise = false) {
        var zeile = Ui.Label(seite, text, x - 3, y, breite, leise); // Ein Label rückt seinen Text selbst um 3 ein.
        (zeile.Height, zeile.TextAlign) = (32, ContentAlignment.MiddleLeft);
        return zeile;
    }

    /// <summary>Gleich breite Knöpfe über die ganze Breite.</summary>
    public static void Knopfreihe(Control seite, Rectangle flaeche, params ThemedButton[] knoepfe) {
        var reihe = new TableLayoutPanel { Bounds = flaeche, Anchor = Ui.AnchorTop, ColumnCount = knoepfe.Length * 2 - 1, RowCount = 1, Margin = Padding.Empty };
        reihe.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        for (var i = 0; i < knoepfe.Length; i++) {
            if (i > 0) {
                reihe.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 10F));
            }
            reihe.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / knoepfe.Length));
            (knoepfe[i].Dock, knoepfe[i].Margin) = (DockStyle.Fill, Padding.Empty);
            reihe.Controls.Add(knoepfe[i], i * 2, 0);
        }
        seite.Controls.Add(reihe);
    }

    public static TableLayoutPanel Reihe(Control seite, Rectangle flaeche, int spalten) {
        var reihe = new TableLayoutPanel { Bounds = flaeche, Anchor = Ui.AnchorTop, ColumnCount = spalten, RowCount = 1, Margin = Padding.Empty };
        for (var i = 0; i < spalten; i++) {
            reihe.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / spalten));
        }
        reihe.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        seite.Controls.Add(reihe);
        return reihe;
    }

    /// <summary>Bereich mit Trennlinie und Überschrift.</summary>
    public static CardPanel Bereich(Control seite, string titel, int y, int hoehe, AnchorStyles anker) {
        var bereich = new CardPanel { Title = titel, Location = new Point(4, y), Size = new Size(seite.Width - 3, hoehe), Anchor = anker };
        seite.Controls.Add(bereich);
        return bereich;
    }

    /// <summary>Knöpfe unten rechts, der wichtigste links.</summary>
    public static void Knopfzeile(Control seite, int rechts, int y, params ThemedButton[] knoepfe) {
        foreach (var knopf in knoepfe.Reverse()) {
            knopf.Location = new Point(rechts - knopf.Width, y);
            knopf.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            seite.Controls.Add(knopf);
            rechts = knopf.Left - 10;
        }
        for (var i = 0; i < knoepfe.Length; i++) {
            knoepfe[i].TabIndex = 100 + i;
        }
    }

    /// <summary>Fußzeile über die ganze Breite, die Teile durch Striche getrennt.</summary>
    public static Panel Fusszeile(int breite, params Label[] teile) {
        var zeile = new Panel { Dock = DockStyle.Bottom, Size = new Size(breite, 44) };
        var fluss = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18, 13, 0, 0), WrapContents = false };
        var schrift = Dpi.Font("Segoe UI", 9.75F);
        foreach (var teil in teile) {
            if (fluss.Controls.Count > 0) {
                fluss.Controls.Add(new Panel { Size = new Size(1, 18), Margin = new Padding(14, 0, 14, 0), Tag = "separator" });
            }
            (teil.AutoSize, teil.UseMnemonic, teil.Font, teil.Margin) = (true, false, schrift, Padding.Empty);
            fluss.Controls.Add(teil);
        }
        zeile.Controls.Add(fluss);
        return zeile;
    }

    /// <summary>Holt das Fenster über alle anderen, ohne die Tastatur an sich zu ziehen.</summary>
    public static void NachVorn(Form fenster) {
        if (!fenster.Visible) {
            fenster.Show();
        }
        if (fenster.WindowState == FormWindowState.Minimized) {
            ShowWindow(fenster.Handle, 4); // SW_SHOWNOACTIVATE
        }
        ImmerOben(fenster, true);
    }

    public static void ImmerOben(Form fenster, bool an) {
        if (fenster.IsHandleCreated) {
            NativeMethods.SetWindowPos(fenster.Handle, an ? NativeMethods.HWND_TOPMOST : new IntPtr(-2), 0, 0, 0, 0,
                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOACTIVATE);
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr fenster, int befehl);
}
