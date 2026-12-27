using Hilfeknopf.Vertrag;

namespace Hilfeknopf.Empfaenger;

/// <summary>Fragt Server und Schlüssel ab und speichert sie erst, wenn der Server damit antwortet.</summary>
internal sealed class EinrichtenFenster : FuturisticForm {
    private readonly ThemedTextBox _server, _schluessel;
    private readonly ThemedButton _verbinden;
    private readonly Label _fehler;

    public Einstellungen? Ergebnis { get; private set; }

    public EinrichtenFenster(string? server) {
        Text = CaptionSubtitle = "Empfänger einrichten";
        ClientSize = new Size(520, 326);
        StartPosition = FormStartPosition.CenterScreen;
        Font = Ui.BaseFont;
        Icon = Programmsymbol.Laden();

        Ui.PageHeader(this, "Mit dem Server verbinden", "Gespeichert wird erst, wenn der Server antwortet.");
        Ui.Label(this, "Adresse des Servers", 22, 88);
        _server = Ui.TextBox(this, 24, 108, 472);
        _server.Text = server ?? "https://";
        Ui.Label(this, "Schlüssel des Empfängers", 22, 152);
        _schluessel = Ui.TextBox(this, 24, 172, 472);
        _schluessel.UseSystemPasswordChar = true;
        Ui.Label(this, "Den Schlüssel zeigt der Server bei „hilfeknopf-server empfaenger-anlegen <Name>“.", 22, 210, 476, subtle: true);
        _fehler = Ui.Label(this, "", 22, 236, 476);
        _verbinden = Ui.Button(this, "Verbinden", 120, ButtonKind.Primary);
        _verbinden.Location = new Point(256, 274);
        _verbinden.Click += async (_, _) => await VerbindenAsync();
        var abbrechen = Ui.Button(this, "Abbrechen", 110);
        abbrechen.Location = new Point(386, 274);
        abbrechen.DialogResult = DialogResult.Cancel;
        (AcceptButton, CancelButton) = (_verbinden, abbrechen);
    }

    private async Task VerbindenAsync() {
        var neu = new Einstellungen(_server.Text.Trim(), _schluessel.Text.Trim());
        if (!Serveradresse.Erlaubt(neu.Server)) {
            Melden("Die Adresse muss mit https:// beginnen.");
            return;
        }
        // Aus der Zwischenablage kommen leicht Zeichen mit, die in keinem Kopf der Anfrage stehen dürfen.
        if (neu.Schluessel.Length == 0 || neu.Schluessel.Any(z => !char.IsAscii(z) || char.IsControl(z) || z == ' ')) {
            Melden("Der Schlüssel ist unvollständig.");
            return;
        }
        _verbinden.Enabled = false;
        try {
            using var dienst = Betreuerdienst.Zu(neu);
            await dienst.SeitAsync(0);
            Ergebnis = neu;
            DialogResult = DialogResult.OK;
        } catch (DienstFehler e) {
            Melden(e.Message);
        } finally {
            _verbinden.Enabled = true;
        }
    }

    private void Melden(string text) {
        _fehler.ForeColor = AppTheme.Error;
        _fehler.Text = text;
    }
}
