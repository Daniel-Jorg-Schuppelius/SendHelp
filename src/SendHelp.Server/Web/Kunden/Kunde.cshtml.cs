using SendHelp.Vertrag;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace SendHelp.Server.Web;

public sealed class KundeModel(Kunden kunden, Meldungen meldungen, Zeiten zeiten, Termine termine, Statistik statistik, Ansicht ansicht) : PageModel {
    public Kunde Kunde { get; private set; } = null!;
    public IReadOnlyList<Computer> Computer { get; private set; } = [];
    public IReadOnlyList<Listenzeile> Verlauf { get; private set; } = [];
    public IReadOnlyList<Zeiteintrag> Zeiten { get; private set; } = [];
    public IReadOnlyList<Zeiteintrag> ZeitenVormonat { get; private set; } = [];
    public IReadOnlyList<Termin> Termine { get; private set; } = [];
    public IReadOnlyList<Kontaktperson> Personen { get; private set; } = [];
    public IReadOnlyList<Punkt> JeWoche { get; private set; } = [];
    public int NichtAbgerechnet { get; private set; }

    /// <summary>Was abgewiesen wurde, damit nichts Getipptes verloren geht.</summary>
    public Stammdaten? Eingabe { get; private set; }
    public Kontaktperson? PersonEingabe { get; private set; }
    public string? Fehler { get; private set; }

    public IActionResult OnGet(long id) {
        if (kunden.Lesen(id) is not { } kunde) {
            return NotFound();
        }
        Kunde = kunde;
        Computer = kunden.Computer(id);
        // Offenes steht immer oben, auch wenn es schon länger liegt.
        Verlauf = [.. meldungen.Liste(nurOffene: true, id), .. meldungen.Liste(nurOffene: false, id).Where(z => z.Meldung.Status == MeldungsStatus.Erledigt).Take(12)];
        Zeiten = zeiten.Monat(ansicht.Heute, id);
        Termine = termine.ZumKunden(id, erledigte: 5, jeReihe: true);
        Personen = kunden.Personen(id);
        JeWoche = statistik.JeWoche(id);
        NichtAbgerechnet = zeiten.NichtAbgerechnet(id).Sum(z => z.Minuten);
        ZeitenVormonat = zeiten.Monat(ansicht.Heute.AddMonths(-1), id);
        return Page();
    }

    public IActionResult OnPostKontakt(long id, Stammdaten daten) {
        if (kunden.Lesen(id) is null) {
            return NotFound();
        }
        if (kunden.StammdatenSpeichern(id, daten) is { } fehler) {
            Eingabe = daten;
            return MitFehler(id, fehler);
        }
        return Zurueck(id);
    }

    /// <param name="person">Null legt jemanden neu an.</param>
    public IActionResult OnPostPerson(long id, long? person, string? name, string? aufgabe, string? telefon, string? mail) {
        if (kunden.Lesen(id) is null) {
            return NotFound();
        }
        if (kunden.PersonSpeichern(id, person, name, aufgabe, telefon, mail) is { } fehler) {
            PersonEingabe = new Kontaktperson(person ?? 0, name ?? "", aufgabe, telefon, mail);
            return MitFehler(id, fehler);
        }
        return Zurueck(id);
    }

    public IActionResult OnPostPersonLoeschen(long id, long person) {
        kunden.PersonLoeschen(id, person);
        return Zurueck(id);
    }

    public IActionResult OnPostZeit(long id, string? tag, int? minuten, string? wofuer, string? beginn) {
        if (ansicht.ZeitPruefen(tag, minuten, wofuer, beginn: beginn) is { } fehler) {
            return MitFehler(id, fehler);
        }
        if (kunden.Lesen(id) is null) {
            return NotFound();
        }
        zeiten.Eintragen(id, null, Server.Zeiten.TagLesen(tag)!.Value, minuten!.Value, wofuer, Server.Zeiten.UhrLesen(beginn));
        return Zurueck(id, "zeit");
    }

    private IActionResult MitFehler(long id, string fehler) {
        Fehler = fehler;
        return OnGet(id);
    }

    private RedirectToPageResult Zurueck(long id, string? stelle = null) => RedirectToPage("/Kunden/Kunde", null, new { id }, stelle);
}
