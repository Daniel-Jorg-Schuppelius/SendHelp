using System.Globalization;
using Hilfeknopf.Vertrag;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Hilfeknopf.Server.Web;

public sealed class AnmeldenModel(Anmeldung anmeldung, Anmeldebremse bremse) : PageModel {
    public string? Fehler { get; private set; }
    public string? Name { get; private set; }
    public string? Zurueck { get; private set; }

    public void OnGet(string? zurueck) => Zurueck = zurueck;

    public IActionResult OnPost(string? name, string? kennwort, string? code, string? zurueck) {
        (Name, Zurueck) = (name, zurueck);
        var adresse = HttpContext.Connection.RemoteIpAddress;
        if (!bremse.Versuchen(adresse)) {
            Fehler = "Zu viele Fehlversuche. Bitte in einer Viertelstunde noch einmal versuchen.";
            Response.StatusCode = StatusCodes.Status429TooManyRequests;
            return Page();
        }
        if (anmeldung.Anmelden(name ?? "", kennwort ?? "", code ?? "") is not { } sitzung) {
            Fehler = "Name, Kennwort oder Einmalcode stimmt nicht. Jeder Einmalcode gilt nur einmal.";
            return Page();
        }
        bremse.Gelungen(adresse);
        Sitzung.Setzen(HttpContext, sitzung);
        // Nur eigene Seiten, sonst könnte ein Link nach der Anmeldung auf eine fremde führen.
        return Url.IsLocalUrl(zurueck) ? LocalRedirect(zurueck) : RedirectToPage("/Index");
    }
}

public sealed class AbmeldenModel(Anmeldung anmeldung) : PageModel {
    public IActionResult OnGet() => RedirectToPage("/Index");

    public IActionResult OnPost() {
        TempData.Clear();
        if (Sitzung.Lesen(HttpContext) is { } sitzung) {
            anmeldung.Abmelden(sitzung);
        }
        Sitzung.Loeschen(HttpContext);
        return RedirectToPage("/Anmelden");
    }
}

public sealed class IndexModel(Meldungen meldungen, Leitstand leitstand) : PageModel {
    public Leitstandansicht Stand { get; private set; } = null!;

    public void OnGet() => Stand = leitstand.Bauen(null)!;

    /// <summary>Der Knopf in den Listen. Danach geht es dorthin zurück, wo er stand.</summary>
    public IActionResult OnPostGesehen(Guid id, string? zurueck) {
        try {
            meldungen.StatusSetzen(id, MeldungsStatus.Gesehen, null, null, Weg.Pc);
        } catch (ApiFehler) {
            // Inzwischen woanders beantwortet oder gelöscht. Die neu geladene Liste zeigt den jetzigen Stand.
        }
        return Url.IsLocalUrl(zurueck) ? LocalRedirect(zurueck) : RedirectToPage();
    }
}

public sealed class MeldungenModel(Meldungen meldungen, Kunden kunden, Ansicht ansicht) : PageModel {
    public const int SucheZeichen = 200;
    private const string Merker = "Suche";

    public bool Alle { get; private set; }
    public bool Gesucht { get; private set; }
    public string? Suche { get; private set; }
    public Kunde? Kunde { get; private set; }
    public DateOnly? Woche { get; private set; }
    public MeldungsStatus? Status { get; private set; }
    public Dringlichkeit? Dringlichkeit { get; private set; }
    public IReadOnlyList<Kunde> Kunden { get; private set; } = [];
    public bool Gefiltert => Kunde is not null || Dringlichkeit is not null || Woche is not null;
    public IReadOnlyList<Listenzeile> Liste { get; private set; } = [];

    public IActionResult OnGet(bool alle, long? kunde, bool gesucht, string? woche, MeldungsStatus? status, Dringlichkeit? dringlichkeit) {
        if (kunde is { } id && (Kunde = kunden.Lesen(id)) is null || woche is not null && (Woche = Zeiten.TagLesen(woche)) is not { Year: > 2000 and < 9000 }) {
            return NotFound();
        }
        Suche = gesucht ? TempData.Peek(Merker) as string : null;
        Gesucht = Suche is not null;
        Status = !Gesucht && status is { } s && Enum.IsDefined(s) ? s : null;
        Dringlichkeit = dringlichkeit is { } d && Enum.IsDefined(d) ? d : null;
        Alle = (alle && Status is null) || Gesucht;
        Kunden = kunden.Liste();
        Liste = meldungen.Liste(!Alle && Status is not MeldungsStatus.Erledigt, kunde, Suche, Woche is { } tag ? (ansicht.Tagesbeginn(tag), ansicht.Tagesbeginn(tag.AddDays(7))) : null,
            dringlichkeit: Dringlichkeit, status: Status);
        return Page();
    }

    public IActionResult OnPost(string? suche, long? kunde, Dringlichkeit? dringlichkeit) {
        if (string.IsNullOrWhiteSpace(suche)) {
            TempData.Remove(Merker);
            return RedirectToPage(new { kunde, dringlichkeit });
        }
        TempData[Merker] = suche.Trim() is { Length: > SucheZeichen } lang ? lang[..SucheZeichen] : suche.Trim();
        return RedirectToPage(new { kunde, dringlichkeit, gesucht = true });
    }
}

public sealed class AuswertungModel(Statistik statistik) : PageModel {
    public Auswertung Zahlen { get; private set; } = null!;

    public void OnGet() => Zahlen = statistik.Rechnen();
}

/// <summary>
/// Sucht überall zugleich. Der Begriff kommt nur per POST und steht damit in keiner Adresse und keinem Protokoll.
/// Das Skript holt sich aus derselben Seite nur die Treffer.
/// </summary>
public sealed class SucheModel(Kunden kunden, Meldungen meldungen) : PageModel {
    public const int Mindestens = 2;

    public string? Suche { get; private set; }
    public IReadOnlyList<Kunde> Kunden { get; private set; } = [];
    public IReadOnlyList<(long KundeId, string Kunde, string Rechner, string Benutzer)> Computer { get; private set; } = [];
    public IReadOnlyList<Listenzeile> Meldungen { get; private set; } = [];

    public void OnGet() { }

    public void OnPost(string? suche) {
        Suche = suche?.Trim() is { Length: > MeldungenModel.SucheZeichen } lang ? lang[..MeldungenModel.SucheZeichen] : suche?.Trim();
        if (Suche is not { Length: >= Mindestens }) {
            return;
        }
        Kunden = kunden.Suchen(Suche, 6);
        Computer = kunden.ComputerSuchen(Suche, 6);
        Meldungen = meldungen.Liste(nurOffene: false, suche: Suche, hoechstens: 8);
    }
}

/// <summary>Anrufe und Mails selbst notieren.</summary>
public sealed class NeuModel(Kunden kunden, Meldungen meldungen, Uhren uhren) : PageModel {
    public IReadOnlyList<(Kunde Kunde, IReadOnlyList<Computer> Computer)> Kunden { get; private set; } = [];
    public string? Fehler { get; private set; }

    /// <summary>"k1" für einen Kunden, "c1-7" für dessen Computer 7.</summary>
    public string? Wo { get; private set; }
    public string? Text { get; private set; }
    public string? Rueckruf { get; private set; }
    public Herkunft Herkunft { get; private set; } = Herkunft.Telefon;
    public Dringlichkeit Dringlichkeit { get; private set; } = Dringlichkeit.Stoert;
    public bool UhrStarten { get; private set; } = true;

    public void OnGet(long? kunde) {
        Wo ??= kunde is null ? null : string.Create(CultureInfo.InvariantCulture, $"k{kunde}");
        Kunden = [.. kunden.Liste().Select(k => (k, (IReadOnlyList<Computer>)kunden.Computer(k.Id)))];
    }

    public IActionResult OnPost(string? wo, string? text, string? rueckruf, Herkunft? herkunft, Dringlichkeit? dringlichkeit, bool uhrStarten) {
        (Wo, Text, Rueckruf, UhrStarten) = (wo, text, rueckruf, uhrStarten);
        Herkunft = herkunft is { } h && Enum.IsDefined(h) ? h : Herkunft.Telefon;
        Dringlichkeit = dringlichkeit is { } d && Enum.IsDefined(d) ? d : Dringlichkeit.Stoert;
        var ziel = WoLesen(wo);
        Fehler = ziel is null ? "Bitte einen Kunden wählen."
            : string.IsNullOrWhiteSpace(text) ? "Bitte kurz schreiben, worum es geht."
            : text.Length > Grenzen.Text ? "Der Text ist zu lang."
            : rueckruf?.Length > Grenzen.Rueckrufnummer ? "Die Rückrufnummer ist zu lang."
            : null;
        if (Fehler is null) {
            if (meldungen.SelbstAnlegen(ziel!.Value.Kunde, ziel.Value.Platz, Herkunft, Dringlichkeit, text!, rueckruf) is { } id) {
                if (uhrStarten) {
                    uhren.Starten(id);
                }
                return RedirectToPage("/Meldung", new { id });
            }
            Fehler = "Diesen Kunden oder Computer gibt es nicht mehr.";
        }
        OnGet(null);
        return Page();
    }

    private static (long Kunde, long? Platz)? WoLesen(string? wo) {
        static long? Zahl(string text) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var zahl) ? zahl : null;
        return wo is ['k', .. var nur] && Zahl(nur) is { } kunde ? (kunde, null)
            : wo is ['c', .. var beide] && beide.Split('-') is [var k, var c] && Zahl(k) is { } von && Zahl(c) is { } platz ? (von, platz) : null;
    }
}

public sealed class MeldungModel(Meldungen meldungen, Zeiten zeiten, Uhren uhren, Leitstand leitstand, Ansicht ansicht) : PageModel {
    public Leitstandansicht Stand { get; private set; } = null!;

    public IActionResult OnGet(Guid id) => Zeigen(id, e => e);

    /// <summary>Notiz, Zeit und auf Wunsch der Status in einem Schritt. Erst wird alles geprüft, dann gespeichert.</summary>
    /// <param name="ausUhr">Was die Uhr beim Absenden anzeigte. Steht in Minuten dasselbe, hat niemand etwas eingetippt.</param>
    public IActionResult OnPostAbschliessen(Guid id, string? notiz, string? minuten, string? ausUhr, string? hinweis, bool erledigt) {
        if (meldungen.Einzelheiten(id) is not { } e) {
            return NotFound();
        }
        int? dauer = int.TryParse(minuten, NumberStyles.None, CultureInfo.InvariantCulture, out var zahl) ? zahl : null;
        var fehler = notiz?.Length > KundenGrenzen.Notiz ? "Die Notiz ist zu lang."
            : hinweis?.Length > Grenzen.Hinweis ? "Der Hinweis ist zu lang."
            : !string.IsNullOrWhiteSpace(minuten) && dauer is not (>= 1 and <= Zeiten.MinutenHoechstens) ? "Bitte 1 bis 1440 Minuten angeben."
            : null;
        if (fehler is not null) {
            return Zeigen(id, x => x with { Fehler = fehler, Notiz = notiz, Minuten = dauer, Schlusshinweis = hinweis });
        }
        if (erledigt) {
            try {
                meldungen.StatusSetzen(id, MeldungsStatus.Erledigt, null, hinweis, Weg.Pc);
            } catch (ApiFehler) {
                return NotFound(); // Gerade gelöscht.
            }
        }
        meldungen.NotizSetzen(id, notiz);
        if (!erledigt && dauer is not null && minuten == ausUhr) {
            // Nur die Notiz gespeichert, die Arbeit geht weiter: Die Uhr behält ihre Zeit.
        } else if (dauer is { } m) {
            zeiten.Eintragen(e.KundeId, id, ansicht.Heute, m, null, uhren.Beginn(id));
            uhren.Verwerfen(id);
        } else if (erledigt && string.IsNullOrEmpty(ausUhr)) {
            uhren.Abrechnen(id, e.KundeId); // Die Uhr lief erst nach dem Laden der Seite los.
        } else if (erledigt) {
            uhren.Verwerfen(id); // Das Feld war gefüllt und wurde absichtlich geleert.
        }
        return erledigt && e.Meldung.Status != MeldungsStatus.Erledigt
            ? RedirectToPage("/Index") // Weiter mit dem, was als Nächstes dran ist.
            : RedirectToPage("/Meldung", null, new { id }, "abschluss");
    }

    public IActionResult OnPostRueckfrage(Guid id, Guid kennung, string? text) {
        var fehler = string.IsNullOrWhiteSpace(text) ? "Bitte eine Nachricht schreiben." : text.Length > Grenzen.Nachricht ? "Die Nachricht ist zu lang." : null;
        try {
            if (fehler is null) {
                meldungen.Nachfragen(id, kennung == Guid.Empty ? Guid.NewGuid() : kennung, text!);
                return RedirectToPage("/Meldung", null, new { id });
            }
        } catch (ApiFehler e) when (e.Status != StatusCodes.Status404NotFound) {
            fehler = e.Message;
        } catch (ApiFehler) {
            return NotFound();
        }
        return Zeigen(id, x => x with { Fehler = fehler, Rueckfrage = text ?? "" });
    }

    public IActionResult OnPostUhr(Guid id, bool starten) {
        if (starten) {
            uhren.Starten(id);
        } else {
            uhren.Anhalten(id);
        }
        return RedirectToPage("/Meldung", null, new { id });
    }

    public IActionResult OnPostZeit(Guid id, string? tag, int? minuten, string? wofuer, string? beginn) {
        if (meldungen.Einzelheiten(id) is not { } e) {
            return NotFound();
        }
        if (ansicht.ZeitPruefen(tag, minuten, wofuer, beginn: beginn) is { } fehler) {
            return Zeigen(id, x => x with { Fehler = fehler });
        }
        zeiten.Eintragen(e.KundeId, id, Zeiten.TagLesen(tag)!.Value, minuten!.Value, wofuer, Zeiten.UhrLesen(beginn));
        return RedirectToPage("/Meldung", null, new { id }, "zeit");
    }

    public IActionResult OnPostZeitLoeschen(Guid id, long zeit) {
        if (zeiten.ZurMeldung(id).Exists(z => z.Id == zeit)) {
            zeiten.Loeschen(zeit);
        }
        return RedirectToPage("/Meldung", null, new { id }, "zeit");
    }

    public IActionResult OnPost(Guid id, MeldungsStatus? status, string? rueckrufUm, string? hinweis, string? wann) {
        var schnell = ansicht.Schnellzusage(wann);
        status = schnell is null ? status : MeldungsStatus.Rueckruf;
        try {
            var aenderung = new StatusAenderung(status, status == MeldungsStatus.Rueckruf ? schnell ?? ansicht.AusEingabe(rueckrufUm) : null, hinweis);
            Endpunkte.Pruefen(aenderung, ansicht.Jetzt);
            meldungen.StatusSetzen(id, aenderung.Status!.Value, aenderung.RueckrufUm?.UtcDateTime, hinweis, Weg.Pc);
            if (status == MeldungsStatus.Erledigt && meldungen.Einzelheiten(id) is { } fertig) {
                uhren.Abrechnen(id, fertig.KundeId);
            }
            return RedirectToPage("/Meldung", new { id }); // Neu laden soll nichts noch einmal senden.
        } catch (ApiFehler e) when (e.Status != StatusCodes.Status404NotFound) {
            var fehler = status == MeldungsStatus.Rueckruf && e.Status == StatusCodes.Status400BadRequest
                ? "Die Rückrufzeit muss in den nächsten 14 Tagen liegen." : e.Message;
            return Zeigen(id, x => x with { Fehler = fehler, Hinweis = hinweis });
        } catch (ApiFehler) {
            return NotFound();
        }
    }

    private IActionResult Zeigen(Guid id, Func<Einzelansicht, Einzelansicht> eingaben) {
        if (leitstand.Bauen(id) is not { Einzeln: { } einzeln } gefunden) {
            return NotFound();
        }
        Stand = gefunden with { Einzeln = eingaben(einzeln) };
        return Page();
    }
}
