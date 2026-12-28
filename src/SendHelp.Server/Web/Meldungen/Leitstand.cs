using SendHelp.Vertrag;

namespace SendHelp.Server.Web;

/// <summary>Eine Meldung mit allem, was in der Mitte und rechts im Leitstand steht.</summary>
/// <param name="Computer">Letzte bekannte Angaben zu dem Computer, auch aus anderen Meldungen.</param>
/// <param name="AnyDesk">Aus der Meldung, sonst vom letzten Mal.</param>
public sealed record Einzelansicht(
    MeldungEinzelheiten Einzelheiten, Kunde Kunde, Computer? Computer, IReadOnlyList<AnyDeskZiel> AnyDesk, IReadOnlyList<Laufwerk> Laufwerke,
    IReadOnlyList<Listenzeile> Fruehere, IReadOnlyList<Zeiteintrag> Zeiten, Uhrstand? Uhr) {
    /// <summary>Offene Termine des Kunden, auch ohne Bezug zu dieser Meldung.</summary>
    public IReadOnlyList<Termin> Termine { get; init; } = [];
    public required Terminformular NeuerTermin { get; init; }

    public IReadOnlyList<Gespraechszeile> Gespraech { get; init; } = [];

    public string? Fehler { get; init; }

    public required Bausteinauswahl Antworten { get; init; }
    public required Bausteinauswahl Loesungen { get; init; }

    // Was in den Formularen stand, falls etwas nicht stimmte.
    public string? Hinweis { get; init; }
    public string? Rueckfrage { get; init; }
    public string? Notiz { get; init; } = Einzelheiten.Notiz;
    public string? Schlusshinweis { get; init; }
    public int? Minuten { get; init; }

    /// <summary>Der Fehler betrifft den Abschluss. Sein Menü steht dann gleich offen.</summary>
    public bool BeimAbschluss { get; init; }

    /// <summary>Ändert er sich, lädt eine offene Seite die Meldung neu. Uhr und Rückfragen gehören nicht dazu, sie haben ihren eigenen.</summary>
    public string Stand => $"{Einzelheiten.Meldung.Id:N}.{Einzelheiten.Meldung.StatusUm.Ticks}.{Einzelheiten.Meldung.Status}.{Einzelheiten.Meldung.HatScreenshot}.{Zeiten.Count}.{Einzelheiten.Anrufe}.{Gespraech.Count > 0}.{Termine.Sum(t => t.Id * 31 + t.Beginn.Ticks)}";
}

/// <param name="Notiz">Id der Meldung, wenn sich ihre gespeicherte Notiz als Baustein übernehmen lässt.</param>
public sealed record Bausteinauswahl(Bausteinart Art, IReadOnlyList<Baustein> Eigene, IReadOnlyList<FruehereLoesung> Fruehere, Guid? Notiz);

/// <param name="Start">Nichts ausgewählt: Gezeigt wird, was als Nächstes dran ist.</param>
public sealed record Leitstandansicht(
    IReadOnlyList<Listenzeile> Offene, IReadOnlyList<Listenzeile> Erledigte, IReadOnlyList<Betriebspunkt> Stoerungen, IReadOnlyList<Termin> Termine, Einzelansicht? Einzeln, bool Start);

/// <summary>Trägt zusammen, was die drei Spalten zeigen.</summary>
public sealed class Leitstand(Meldungen meldungen, Kunden kunden, Zeiten zeiten, Uhren uhren, Betrieb betrieb, Bausteine bausteine, Termine termine, Ansicht ansicht) {
    /// <param name="id">Null nimmt die erste offene Meldung.</param>
    /// <returns>Null, wenn es die gewünschte Meldung nicht gibt.</returns>
    public Leitstandansicht? Bauen(Guid? id) {
        var offene = meldungen.Liste(nurOffene: true);
        var einzeln = (id ?? offene.FirstOrDefault()?.Meldung.Id) is { } gewaehlt ? Einzeln(gewaehlt) : null;
        return id is not null && einzeln is null ? null : new Leitstandansicht(
            offene, meldungen.ErledigtSeit(ansicht.Tagesbeginn(ansicht.Heute), 20), [.. betrieb.Pruefen().Where(p => p.Gut == false)],
            termine.Anstehend(ansicht.Tagesbeginn(ansicht.Heute.AddDays(1))), einzeln, id is null);
    }

    private Einzelansicht? Einzeln(Guid id) {
        if (meldungen.Einzelheiten(id) is not { } e || kunden.Lesen(e.KundeId) is not { } kunde) {
            return null;
        }
        var computer = kunden.Computer(e.KundeId).Find(c => c.Id == e.PlatzId);
        var laufwerke = Kunden.Laufwerke(e.Diagnose);
        var eigene = bausteine.Liste();
        return new Einzelansicht(e, kunde, computer, e.Meldung.AnyDesk.Count > 0 ? e.Meldung.AnyDesk : computer?.AnyDesk ?? [],
            laufwerke.Count > 0 ? laufwerke : computer?.Laufwerke ?? [], meldungen.VomSelbenComputer(e, 6), zeiten.ZurMeldung(id), uhren.Stand(id)) {
            Termine = termine.ZumKunden(e.KundeId, jeReihe: true),
            Gespraech = meldungen.Gespraech(id),
            NeuerTermin = new(null, e.KundeId, id, ansicht.Terminvorschlag(null), e is { Herkunft: null, Meldung.Status: not MeldungsStatus.Erledigt }),
            Antworten = new(Bausteinart.Antwort, [.. eigene.Where(b => b.Art == Bausteinart.Antwort)], [], null),
            Loesungen = new(Bausteinart.Loesung, [.. eigene.Where(b => b.Art == Bausteinart.Loesung)],
                bausteine.Aehnliche(id, e.Meldung.Text, e.Meldung.Kunde, 5), string.IsNullOrWhiteSpace(e.Notiz) ? null : id),
        };
    }
}
