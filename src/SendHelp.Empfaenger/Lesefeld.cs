namespace SendHelp.Empfaenger;

/// <summary>Gestalteter Text zum Lesen, Markieren und Kopieren. Adressen darin sind bewusst nicht anklickbar, der Text stammt vom Kunden.</summary>
internal abstract class Lesefeld : RichTextBox, IThemedControl {
    private const int WmSetRedraw = 0x000B;
    protected static readonly Font Schrift = Dpi.Font("Segoe UI", 10F);
    private string _stand = "";
    private int _breite;

    protected Lesefeld() {
        ReadOnly = true;
        TabStop = DetectUrls = false;
        BorderStyle = BorderStyle.None;
        ScrollBars = RichTextBoxScrollBars.Vertical;
        ApplyTheme();
    }

    public void ApplyTheme() {
        (BackColor, ForeColor) = (AppTheme.Surface, AppTheme.Text);
        if (IsHandleCreated) {
            AppTheme.ApplyNativeTheme(this);
            Neu();
        }
    }

    public void AnsEnde() {
        Select(TextLength, 0);
        ScrollToCaret();
    }

    /// <summary>Schreibt den ganzen Text mit <see cref="Absatz"/>.</summary>
    protected abstract void Schreiben();

    /// <summary>Nach einer neuen Breite, denn daran hängen die Einzüge.</summary>
    protected virtual void NachUmbruch() { }

    /// <summary>Baut den Text neu auf, wenn sich der Stand geändert hat.</summary>
    protected bool Aendern(string stand) {
        if (stand == _stand) {
            return false;
        }
        _stand = stand;
        Neu();
        return true;
    }

    protected void Absatz(string text, Font schrift, Color farbe, int links, int rechts, int haengend = 0) {
        Select(TextLength, 0);
        (SelectionIndent, SelectionRightIndent, SelectionHangingIndent) = (links, rechts, haengend);
        SelectionTabs = haengend > 0 ? [links + haengend] : [];
        (SelectionFont, SelectionColor) = (schrift, farbe);
        SelectedText = text + "\n";
    }

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        AppTheme.ApplyNativeTheme(this);
    }

    protected override void OnSizeChanged(EventArgs e) {
        base.OnSizeChanged(e);
        if (IsHandleCreated && Width != _breite && Width > 0) {
            _breite = Width; // Nicht ClientSize: Die ändert sich auch durch die Bildlaufleiste.
            Neu();
            NachUmbruch();
        }
    }

    private void Neu() {
        NativeMethods.SendMessage(Handle, WmSetRedraw, IntPtr.Zero, IntPtr.Zero);
        Clear();
        Schreiben();
        Select(0, 0);
        ScrollToCaret();
        NativeMethods.SendMessage(Handle, WmSetRedraw, new IntPtr(1), IntPtr.Zero);
        Invalidate();
    }
}
