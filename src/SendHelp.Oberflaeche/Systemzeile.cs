using System.Globalization;
using System.Text.RegularExpressions;
using SendHelp.Vertrag;

namespace SendHelp.Oberflaeche;

/// <summary>
/// Eine Angabe zum Computer, zerlegt zum Anzeigen. Die Angaben kommen als Text; was hier nicht erkannt wird,
/// erscheint unverändert, denn ein älteres GetHelp schreibt sie womöglich anders.
/// </summary>
/// <param name="Zusatz">Leiser unter dem Wert.</param>
/// <param name="Belegt">Anteil für den Balken, in Prozent.</param>
/// <param name="Kopie">Was ein Klick in die Zwischenablage legt.</param>
internal sealed record Systemzeile(string Name, string Wert, string Zusatz, Systemstand Stand, int? Belegt, string Kopie, bool Gross = false) {
    /// <summary>Ab hier gilt ein Laufwerk als voll, wie auf dem Server.</summary>
    private const int Knapp = 10;

    private static readonly Regex Platz = new(@"^(?<menge>[\d.,]+ von [\d.,]+ GB frei) \((?<frei>\d{1,3})\s?%\)$", RegexOptions.CultureInvariant);
    private static readonly Regex Last = new(@"^(?<last>\d{1,3})\s?%$", RegexOptions.CultureInvariant);
    private static readonly Regex Nummer = new(@"^(?<id>\d{1,3}(?: ?\d{3}){2,3})(?: \((?<hinweis>.+)\))?$", RegexOptions.CultureInvariant);
    private static readonly Regex Netz = new(@"^(?<ip>[\d., ]+), (?<rest>Gateway .+)$", RegexOptions.CultureInvariant);

    public static IReadOnlyList<Systemzeile> Deuten(DiagnoseGruppe gruppe) {
        var zeilen = gruppe.Werte.Select(w => Deuten(gruppe.Schluessel, Einzeilig(w.Name), Einzeilig(w.Wert)));
        // Der Drucker mit dem Problem und der Standarddrucker sind die, um die es meistens geht.
        return gruppe.Schluessel == DiagnoseSchluessel.Drucker
            ? [.. zeilen.OrderByDescending(z => z.Stand == Systemstand.Warnung).ThenByDescending(z => z.Zusatz.Contains("Standarddrucker", StringComparison.Ordinal))]
            : [.. zeilen];
    }

    private static Systemzeile Deuten(string gruppe, string name, string wert) {
        var stand = wert is "" or "nicht ermittelt" or "keine" or "keine gefunden" ? Systemstand.Leise : Systemstand.Normal;
        var schlicht = new Systemzeile(name, wert, "", stand, null, wert.Length > 0 ? wert : name);
        switch (gruppe) {
            case DiagnoseSchluessel.Fernwartung when Nummer.Match(wert) is { Success: true } t:
                var hinweis = t.Groups["hinweis"].Value;
                var id = t.Groups["id"].Value;
                return schlicht with { Wert = id, Zusatz = hinweis, Stand = hinweis.Length > 0 ? Systemstand.Warnung : Systemstand.Normal, Kopie = id.Replace(" ", "", StringComparison.Ordinal), Gross = true };
            case DiagnoseSchluessel.Fernwartung when name.EndsWith(", Alias", StringComparison.Ordinal):
                return schlicht with { Name = "Alias" }; // Steht direkt unter seiner Nummer.
            case DiagnoseSchluessel.Leistung when Platz.Match(wert) is { Success: true } t && Prozent(t.Groups["frei"].Value) is { } frei:
                return schlicht with { Wert = $"{frei} % frei", Zusatz = t.Groups["menge"].Value, Belegt = 100 - frei,
                    Stand = frei >= Knapp ? Systemstand.Normal : name.StartsWith("Laufwerk", StringComparison.Ordinal) ? Systemstand.Fehler : Systemstand.Warnung };
            case DiagnoseSchluessel.Leistung when Last.Match(wert) is { Success: true } t && Prozent(t.Groups["last"].Value) is { } last:
                return schlicht with { Wert = $"{last} %", Belegt = last, Stand = last > 100 - Knapp ? Systemstand.Warnung : Systemstand.Normal };
            case DiagnoseSchluessel.Windows when name == "Neustart ausstehend" && wert == "ja":
                return schlicht with { Stand = Systemstand.Warnung };
            case DiagnoseSchluessel.Netzwerk when Netz.Match(wert) is { Success: true } t:
                return schlicht with { Wert = t.Groups["ip"].Value, Zusatz = t.Groups["rest"].Value };
            case DiagnoseSchluessel.Drucker when wert.Length > 0 && wert != "keine":
                return schlicht with { Name = "", Wert = name, Kopie = $"{name}: {wert}", Zusatz = wert,
                    Stand = wert.StartsWith("kein Fehler", StringComparison.Ordinal) ? Systemstand.Normal : Systemstand.Warnung };
            case DiagnoseSchluessel.Fehler when wert.Contains("-mal", StringComparison.Ordinal):
                return schlicht with { Name = "", Wert = name, Zusatz = wert, Kopie = $"{name}: {wert}" };
            default:
                return schlicht;
        }
    }

    private static int? Prozent(string text) => int.Parse(text, CultureInfo.InvariantCulture) is <= 100 and var zahl ? zahl : null;

    private static string Einzeilig(string text) => text.ReplaceLineEndings(" ").Replace('\t', ' ').Trim();
}

internal enum Systemstand { Normal, Leise, Warnung, Fehler }
