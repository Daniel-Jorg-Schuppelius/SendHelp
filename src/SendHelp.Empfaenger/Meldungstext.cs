using System.Globalization;
using SendHelp.Vertrag;

namespace SendHelp.Empfaenger;

/// <summary>Wie Zeiten, Dringlichkeit und Stand einer Meldung in Worten aussehen.</summary>
internal static class Meldungstext {
    public static string Dringlich(Dringlichkeit d) => d switch {
        Dringlichkeit.Arbeitsunfaehig => "Kann nicht arbeiten",
        Dringlichkeit.Stoert => "Stört",
        _ => "Frage",
    };

    public static string Stand(BetreuerMeldung m) => m.Status switch {
        _ when m.AntwortUm is { } um => $"Antwort da, {Zeit(um)}",
        MeldungsStatus.Angekommen => $"{Dringlich(m.Dringlichkeit)}, neu",
        MeldungsStatus.Gesehen => $"{Dringlich(m.Dringlichkeit)}, {(m.BestaetigtPer == Weg.Telefon ? "per Telefon bestätigt" : "gesehen")}",
        MeldungsStatus.Rueckruf => $"{Dringlich(m.Dringlichkeit)}, Rückruf {Zeit(m.RueckrufUm ?? m.StatusUm)}",
        _ => "Erledigt",
    };

    public static Color Farbe(BetreuerMeldung m) => m switch {
        { AntwortUm: not null } => AppTheme.Link,
        { Status: not MeldungsStatus.Angekommen } => AppTheme.SubtleText,
        { Dringlichkeit: Dringlichkeit.Arbeitsunfaehig } => AppTheme.Error,
        { Dringlichkeit: Dringlichkeit.Stoert } => AppTheme.Warning,
        _ => AppTheme.Text,
    };

    /// <summary>Unter dem Namen des Kunden.</summary>
    public static string Angaben(BetreuerMeldung m) =>
        $"{Stand(m)}{(m.Rechner is null ? "" : $", {m.Rechner}")}, eingegangen {Zeit(m.EingegangenUm)}{Verspaetung(m)}";

    // Ohne Internet liegt eine Meldung bis zu 24 Stunden beim Kunden. Zwei Minuten verzeihen eine ungenaue Uhr.
    private static string Verspaetung(BetreuerMeldung m) =>
        m.EingegangenUm - m.GeschriebenUm > TimeSpan.FromMinutes(2) ? $", verspätet, geschrieben {Zeit(m.GeschriebenUm)}" : "";

    public static string Zeit(DateTime utc) {
        var ort = DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();
        return ort.ToString(ort.Date == DateTime.Today ? "HH:mm" : "dd.MM. HH:mm", CultureInfo.InvariantCulture);
    }
}
