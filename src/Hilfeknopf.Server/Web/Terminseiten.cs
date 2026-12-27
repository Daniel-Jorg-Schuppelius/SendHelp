using System.Globalization;
using Hilfeknopf.Vertrag;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Hilfeknopf.Server.Web;

/// <summary>Was im Terminformular steht, auf der eigenen Seite und im Menü einer Meldung.</summary>
/// <param name="Beginn">Wie im Zeitfeld des Browsers, in Ortszeit.</param>
/// <param name="Mitteilbar">Der Kunde kann es in seiner Meldung lesen.</param>
/// <param name="Trotzdem">Beginn und Dauer, für die der Betreuer die Überschneidung schon gesehen hat.</param>
public sealed record Terminformular(long? Id, long? KundeId, Guid? MeldungId, string Beginn, bool Mitteilbar) {
    public int Minuten { get; init; } = 60;
    public Terminart Art { get; init; } = Terminart.VorOrt;
    public string? Titel { get; init; }
    public string? Notiz { get; init; }
    public bool Mitteilen { get; init; } = Mitteilbar;
    public string? Trotzdem { get; init; }

    /// <summary>Leer, wenn der Kunde feststeht.</summary>
    public IReadOnlyList<Kunde> Kunden { get; init; } = [];

    public static readonly int[] Dauern = [15, 30, 45, 60, 90, 120, 180, 240, 480];
}

/// <summary>Einen Termin anlegen, ändern, absagen und abhaken.</summary>
public sealed class TerminModel(Termine termine, Meldungen meldungen, Kunden kunden, Zeiten zeiten, Uhren uhren, Ansicht ansicht) : PageModel {
    public Terminformular Formular { get; private set; } = null!;
    public Termin? Termin { get; private set; }
    public string? Kunde { get; private set; }
    public string? Fehler { get; private set; }

    /// <summary>Vorschlag für die Zeiterfassung. Null, wenn die Meldung schon eigene Zeiten oder eine Uhr hat.</summary>
    public int? Minutenvorschlag { get; private set; }

    public IActionResult OnGet(long? id, long? kunde, Guid? meldung, string? tag) {
        if (id is not null) {
            return Bestehenden(id.Value) ? Page() : NotFound();
        }
        var e = meldung is { } m ? meldungen.Einzelheiten(m) : null;
        if (meldung is not null && e is null) {
            return NotFound();
        }
        Formular = new(null, e?.KundeId ?? kunde, meldung, ansicht.Terminvorschlag(Zeiten.TagLesen(tag)), Mitteilbar(e));
        return Fertig();
    }

    public IActionResult OnPost(
        long? id, long? kunde, Guid? meldung, string? beginn, int? minuten, Terminart? art, string? titel, string? notiz, bool mitteilen, string? trotzdem) {
        if (id is not null && !Bestehenden(id.Value)) {
            return NotFound();
        }
        var bisher = Termin;
        var e = (bisher?.MeldungId ?? meldung) is { } m ? meldungen.Einzelheiten(m) : null;
        if (id is null && meldung is not null && e is null) {
            return NotFound();
        }
        var gewaehlt = bisher?.KundeId ?? e?.KundeId ?? kunde;
        Formular = new(id, gewaehlt, e?.Meldung.Id, beginn ?? "", Mitteilbar(e)) {
            Minuten = minuten ?? 0, Art = art is { } a && Enum.IsDefined(a) ? a : Terminart.VorOrt, Titel = titel, Notiz = notiz, Mitteilen = mitteilen,
        };
        var um = ansicht.AusEingabe(beginn)?.UtcDateTime;
        // Einen alten Termin darf man noch ergänzen, aber nichts Neues weit in die Vergangenheit legen.
        var erlaubt = um is { } u && (u == bisher?.Beginn || u > ansicht.Jetzt.UtcDateTime.AddDays(-1) && u < ansicht.Jetzt.UtcDateTime.AddYears(2));
        Fehler = gewaehlt is null || kunden.Lesen(gewaehlt.Value) is null ? "Bitte einen Kunden wählen."
            : !erlaubt ? "Bitte eine Zeit in den nächsten zwei Jahren angeben."
            : minuten is not (>= 5 and <= Termine.MinutenHoechstens) ? "Bitte eine Dauer wählen."
            : titel?.Length > Termine.TitelZeichen || notiz?.Length > KundenGrenzen.Notiz ? "Ein Eintrag ist zu lang."
            : null;
        var gewarnt = string.Create(CultureInfo.InvariantCulture, $"{beginn}+{minuten}");
        if (Fehler is null && trotzdem != gewarnt && termine.Ueberschneidungen(um!.Value, minuten!.Value, id) is [var schon, ..]) {
            Fehler = $"Um diese Zeit liegt schon: {ansicht.Terminzeit(schon.Beginn)} bis {ansicht.Uhr(schon.Ende)}, {schon.Kunde}. Zum Speichern bitte noch einmal bestätigen.";
            Formular = Formular with { Trotzdem = gewarnt };
        }
        if (Fehler is not null) {
            return Fertig();
        }
        if (termine.Speichern(id, gewaehlt!.Value, e?.Meldung.Id, um!.Value, minuten!.Value, Formular.Art, titel, notiz) is not { } nummer) {
            return NotFound();
        }
        if (mitteilen && Formular.Mitteilbar) {
            meldungen.TerminMitteilen(e!.Meldung.Id, ansicht.Terminhinweis(um.Value, Formular.Art));
            termine.MitgeteiltSetzen(nummer);
        }
        return id is null && e is not null ? RedirectToPage("/Meldung", new { id = e.Meldung.Id }) : Woche(um.Value);
    }

    public IActionResult OnPostErledigt(long id, string? minuten) {
        if (!Bestehenden(id)) {
            return NotFound();
        }
        int? dauer = int.TryParse(minuten, NumberStyles.None, CultureInfo.InvariantCulture, out var zahl) ? zahl : null;
        if (!string.IsNullOrWhiteSpace(minuten) && dauer is not (>= 1 and <= Zeiten.MinutenHoechstens)) {
            Fehler = "Bitte 1 bis 1440 Minuten angeben.";
            return Page();
        }
        var t = Termin!;
        if (!t.Erledigt) { // Ein doppelter Klick trägt die Zeit nicht zweimal ein.
            termine.ErledigtSetzen(id);
            if (dauer is { } d) {
                var tag = ansicht.Tag(t.Beginn);
                zeiten.Eintragen(t.KundeId, t.MeldungId, tag > ansicht.Heute ? ansicht.Heute : tag, d, t.Titel);
            }
        }
        return t.MeldungId is { } m ? RedirectToPage("/Meldung", new { id = m }) : Woche(t.Beginn);
    }

    public IActionResult OnPostLoeschen(long id) {
        if (!Bestehenden(id)) {
            return NotFound();
        }
        var t = Termin!;
        termine.Loeschen(id);
        if (t is { Mitgeteilt: true, Mitteilbar: true, Erledigt: false, MeldungId: { } m }) {
            meldungen.TerminMitteilen(m, $"Der Termin am {ansicht.Terminlang(t.Beginn)} fällt aus.");
        }
        return Woche(t.Beginn);
    }

    private static bool Mitteilbar(MeldungEinzelheiten? e) => e is { Herkunft: null, Meldung.Status: not MeldungsStatus.Erledigt };

    private bool Bestehenden(long id) {
        if (termine.Lesen(id) is not { } t) {
            return false;
        }
        (Termin, Kunde) = (t, t.Kunde);
        Formular = new(id, t.KundeId, t.MeldungId, ansicht.Eingabe(t.Beginn), t.Mitteilbar) {
            Minuten = t.Minuten, Art = t.Art, Titel = t.Titel, Notiz = t.Notiz, Mitteilen = t is { Mitteilbar: true, Mitgeteilt: true },
        };
        Minutenvorschlag = t.MeldungId is { } m && (zeiten.ZurMeldung(m).Count > 0 || uhren.Stand(m) is not null) ? null : t.Minuten;
        return true;
    }

    private PageResult Fertig() {
        // Steht der Kunde durch die Meldung oder den Termin fest, gibt es nichts zu wählen.
        Kunde = Formular is { MeldungId: null, Id: null } ? null : kunden.Lesen(Formular.KundeId ?? 0)?.Name;
        Formular = Formular with { Kunden = Kunde is null ? kunden.Liste() : [] };
        return Page();
    }

    private RedirectToPageResult Woche(DateTime um) => RedirectToPage("/Termine", new { woche = Zeiten.Tagestext(Ansicht.Montag(ansicht.Tag(um))) });
}

public sealed record Kalendertag(DateOnly Tag, IReadOnlyList<Termin> Termine, IReadOnlyList<Listenzeile> Rueckrufe);

public sealed class TermineModel(Termine termine, Meldungen meldungen, Ansicht ansicht) : PageModel {
    public DateOnly Montag { get; private set; }
    public IReadOnlyList<Kalendertag> Tage { get; private set; } = [];

    public IActionResult OnGet(string? woche) {
        if (woche is not null && Zeiten.TagLesen(woche) is not { Year: > 2000 and < 9000 }) {
            return NotFound();
        }
        Montag = Ansicht.Montag(Zeiten.TagLesen(woche) ?? ansicht.Heute);
        var liste = termine.Zwischen(ansicht.Tagesbeginn(Montag), ansicht.Tagesbeginn(Montag.AddDays(7)));
        var rueckrufe = meldungen.Liste(nurOffene: true).Where(z => z.Meldung is { Status: MeldungsStatus.Rueckruf, RueckrufUm: not null }).ToList();
        Tage = [.. Enumerable.Range(0, 7).Select(i => Montag.AddDays(i)).Select(tag => new Kalendertag(tag,
            [.. liste.Where(t => ansicht.Tag(t.Beginn) == tag)],
            [.. rueckrufe.Where(z => ansicht.Tag(z.Meldung.RueckrufUm!.Value) == tag).OrderBy(z => z.Meldung.RueckrufUm)]))
            // Das Wochenende steht nur da, wenn dort etwas liegt.
            .Where(t => t.Tag.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) || t.Tag == ansicht.Heute || t.Termine.Count + t.Rueckrufe.Count > 0)];
        return Page();
    }
}
