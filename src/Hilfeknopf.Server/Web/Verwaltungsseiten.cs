using Hilfeknopf.Server.Alarm;
using Hilfeknopf.Vertrag;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Hilfeknopf.Server.Web;

/// <summary>Kundencode oder Schlüssel, der nur in dieser einen Antwort steht.</summary>
public sealed record Einmalig(string Titel, string Wert, string Hinweis) {
    public static Einmalig Kundencode(string kunde, string code, string dauer) => new($"Kundencode für {kunde}", code,
        $"Er wird nur jetzt angezeigt und gilt {Zugaenge.Dauertext(dauer)}, auch für mehrere PCs. Gebraucht wird er nur beim Installieren.");
}

public sealed class KundenModel(Kunden kunden, Zugaenge zugaenge) : PageModel {
    public IReadOnlyList<Kunde> Liste { get; private set; } = [];
    public Einmalig? Neu { get; private set; }
    public string? Fehler { get; private set; }
    public string? Name { get; private set; }

    public void OnGet() => Liste = kunden.Liste();

    public IActionResult OnPost(string? name, string dauer = Zugaenge.Codestandard) {
        Name = name = name?.Trim() ?? "";
        if (name.Length is 0 or > Grenzen.Name) {
            Fehler = "Bitte einen Namen angeben.";
        } else {
            try {
                Neu = Einmalig.Kundencode(name, zugaenge.KundeAnlegen(name, dauer), dauer);
            } catch (ApiFehler e) {
                Fehler = e.Message;
            }
        }
        OnGet();
        return Page();
    }
}

public sealed class KundeModel(Kunden kunden, Meldungen meldungen, Zeiten zeiten, Termine termine, Ansicht ansicht) : PageModel {
    public Kunde Kunde { get; private set; } = null!;
    public IReadOnlyList<Computer> Computer { get; private set; } = [];
    public IReadOnlyList<Listenzeile> Verlauf { get; private set; } = [];
    public IReadOnlyList<Zeiteintrag> Zeiten { get; private set; } = [];
    public IReadOnlyList<Zeiteintrag> ZeitenVormonat { get; private set; } = [];
    public IReadOnlyList<Termin> Termine { get; private set; } = [];
    public IReadOnlyList<Kontaktperson> Personen { get; private set; } = [];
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

    private RedirectToPageResult Zurueck(long id, string? stelle = null) => RedirectToPage("/Kunde", null, new { id }, stelle);
}

/// <summary>Was man selten braucht: Kundencode, Anruf, Zugänge und Löschen.</summary>
public sealed class KundeneinstellungenModel(Kunden kunden, Zugaenge zugaenge) : PageModel {
    public Kunde Kunde { get; private set; } = null!;
    public IReadOnlyList<Computer> Computer { get; private set; } = [];
    public IReadOnlyList<GeraetZeile> Pcs { get; private set; } = [];
    public IReadOnlyList<CodeZeile> Codes { get; private set; } = [];
    public Einmalig? Neu { get; private set; }
    public string? Fehler { get; private set; }

    public IActionResult OnGet(long id) {
        if (kunden.Lesen(id) is not { } kunde) {
            return NotFound();
        }
        (Kunde, Computer, Pcs, Codes) = (kunde, kunden.Computer(id), zugaenge.Geraete(id), zugaenge.Codes(id));
        return Page();
    }

    public IActionResult OnPostCode(long id, string dauer = Zugaenge.Codestandard) {
        if (kunden.Lesen(id) is not { } kunde) {
            return NotFound();
        }
        try {
            Neu = Einmalig.Kundencode(kunde.Name, zugaenge.CodeAnlegen(kunde.Name, dauer), dauer);
        } catch (ApiFehler e) {
            Fehler = e.Message;
        }
        return OnGet(id);
    }

    public IActionResult OnPostCodeBeenden(long id, long code) {
        zugaenge.CodeBeenden(id, code);
        return Zurueck(id, "codes");
    }

    public IActionResult OnPostPcSperren(long id, long pc, bool sperren) {
        zugaenge.GeraetSperren(id, pc, sperren);
        return Zurueck(id, "pcs");
    }

    public IActionResult OnPostAlarm(long id, string? ansage, bool nachts) {
        if (kunden.Lesen(id) is not { } kunde) {
            return NotFound();
        }
        if (ansage?.Length > Grenzen.Name) {
            Fehler = "Die Ansage ist zu lang.";
            return OnGet(id);
        }
        zugaenge.AnsageSetzen(kunde.Name, string.IsNullOrWhiteSpace(ansage) ? null : ansage.Trim());
        zugaenge.NachtsSetzen(kunde.Name, nachts);
        return Zurueck(id, "alarm");
    }

    public IActionResult OnPostSperren(long id, long platz, bool sperren) {
        if (kunden.Computer(id).Exists(c => c.Id == platz)) {
            zugaenge.ArbeitsplatzSperren(platz, sperren);
        }
        return Zurueck(id, "computer");
    }

    private RedirectToPageResult Zurueck(long id, string stelle) => RedirectToPage("/Kundeneinstellungen", null, new { id }, stelle);
}

/// <summary>Ein Monat oder alles, was noch nicht abgerechnet ist.</summary>
public sealed class ZeitenModel(Zeiten zeiten, Kunden kunden, Ansicht ansicht) : PageModel {
    public DateOnly Monat { get; private set; }
    public bool Offen { get; private set; }
    public long? Kunde { get; private set; }
    public bool IstAktuell => Monat.AddMonths(1) > ansicht.Heute;
    public IReadOnlyList<Zeiteintrag> Liste { get; private set; } = [];
    public IReadOnlyList<Kunde> Kunden { get; private set; } = [];

    public static string Kurz(DateOnly monat) => Zeiten.Tagestext(monat)[..7];

    /// <summary>Die Auswahl, wie sie in Adressen steht.</summary>
    public string Auswahl(DateOnly? monat, bool offen, long? kunde) =>
        (offen ? "?offen=true" : $"?monat={Kurz(monat ?? Monat)}") + (kunde is { } k ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"&kunde={k}") : "");

    public IActionResult OnGet(string? monat, bool offen, long? kunde) {
        if (monat is not null && Zeiten.TagLesen(monat + "-01") is not { Year: > 2000 and < 9000 }) {
            return NotFound();
        }
        (Offen, Kunde, Kunden) = (offen, kunde, kunden.Liste());
        Monat = Zeiten.TagLesen(monat + "-01") ?? new DateOnly(ansicht.Heute.Year, ansicht.Heute.Month, 1);
        Liste = offen ? zeiten.NichtAbgerechnet(kunde) : zeiten.Monat(Monat, kunde);
        return Page();
    }

    /// <param name="gruppe">Alle gezeigten Einträge eines Kunden. Was erst später dazukam, bleibt so offen.</param>
    /// <param name="wieder">Ebenso, aber um "abgerechnet" zurückzunehmen.</param>
    /// <param name="id">Sonst die angehakten.</param>
    public IActionResult OnPostAbrechnen(string? gruppe, string? wieder, long[] id, string? monat, bool offen, long? kunde) {
        zeiten.Abrechnen((wieder ?? gruppe)?.Split(',').Select(t => long.TryParse(t, out var nr) ? nr : 0) ?? id, wieder is null ? ansicht.Jetzt.UtcDateTime : null);
        return RedirectToPage(new { monat = offen ? null : monat, offen = offen ? "true" : null, kunde });
    }
}

public sealed class ZeitModel(Zeiten zeiten, Ansicht ansicht) : PageModel {
    public Zeiteintrag Eintrag { get; private set; } = null!;
    public string Zurueck { get; private set; } = "/zeiten";
    public string? Fehler { get; private set; }
    public string? Tag { get; private set; }
    public int? Minuten { get; private set; }
    public string? Wofuer { get; private set; }
    public string? Beginn { get; private set; }

    public IActionResult OnGet(long id, string? zurueck) {
        if (zeiten.Eintrag(id) is not { } z) {
            return NotFound();
        }
        (Eintrag, Tag, Minuten, Wofuer, Beginn) = (z, Zeiten.Tagestext(z.Tag), z.Minuten, z.Wofuer, Zeiten.Uhrtext(z.Beginn));
        Zurueck = Url.IsLocalUrl(zurueck) ? zurueck! : $"/zeiten?monat={ZeitenModel.Kurz(z.Tag)}";
        return Page();
    }

    public IActionResult OnPost(long id, string? tag, int? minuten, string? wofuer, string? beginn, string? zurueck) {
        if (OnGet(id, zurueck) is NotFoundResult nichts) {
            return nichts;
        }
        Fehler = ansicht.ZeitPruefen(tag, minuten, wofuer, Eintrag.Tag, beginn);
        if (Fehler is null && !zeiten.Aendern(id, Zeiten.TagLesen(tag)!.Value, minuten!.Value, wofuer, Zeiten.UhrLesen(beginn))) {
            Fehler = "Der Eintrag ist schon abgerechnet.";
        }
        if (Fehler is null) {
            return LocalRedirect(Zurueck);
        }
        (Tag, Minuten, Wofuer, Beginn) = (tag, minuten, wofuer, beginn);
        return Page();
    }

    public IActionResult OnPostLoeschen(long id, string? zurueck) {
        if (OnGet(id, zurueck) is NotFoundResult nichts) {
            return nichts;
        }
        if (!zeiten.Loeschen(id)) {
            Fehler = "Der Eintrag ist schon abgerechnet.";
            return Page();
        }
        return LocalRedirect(Zurueck);
    }

    /// <summary>Nimmt "abgerechnet" zurück und bleibt auf der Seite, denn meist soll danach etwas geändert werden.</summary>
    public IActionResult OnPostOeffnen(long id, string? zurueck) {
        zeiten.Abrechnen([id], null);
        return RedirectToPage(new { id, zurueck });
    }
}

/// <summary>Alle PCs aller Kunden, damit Auffälliges nicht erst mit der nächsten Meldung auffällt.</summary>
public sealed class ComputerModel(Kunden kunden, Ansicht ansicht) : PageModel {
    /// <summary>So lange darf ein PC still sein, etwa über einen Urlaub.</summary>
    public const int StillTage = 14;

    public string? Art { get; private set; }
    public int Alle { get; private set; }
    public int Auffaellige { get; private set; }
    public int Stille { get; private set; }
    public IReadOnlyList<Computerzeile> Liste { get; private set; } = [];

    public bool Still(Computerzeile c) => !c.Gesperrt && ansicht.Jetzt.UtcDateTime - c.ZuletztUm > TimeSpan.FromDays(StillTage);

    public void OnGet(string? art) {
        Art = art is "auffaellig" or "still" ? art : null;
        var alle = kunden.Computeruebersicht();
        (Alle, Auffaellige, Stille) = (alle.Count, alle.Count(c => c.Daten.Auffaellig.Count > 0), alle.Count(Still));
        Liste = [.. alle.Where(c => Art switch { "auffaellig" => c.Daten.Auffaellig.Count > 0, "still" => Still(c), _ => true })];
    }
}

public sealed class VerwaltungModel(
    Zugaenge zugaenge, Betrieb betrieb, Alarmspeicher speicher, Bestaetigung bestaetigung, ITelefon telefon, IMailversand mail) : PageModel {
    public IReadOnlyList<EmpfaengerZeile> Empfaenger { get; private set; } = [];
    public IReadOnlyList<Betriebspunkt> Punkte { get; private set; } = [];
    public bool AnrufMoeglich => telefon.Eingerichtet;
    public bool MailMoeglich => mail.Eingerichtet;
    public string? Getestet { get; private set; }
    public Einmalig? Neu { get; private set; }
    public string? Fehler { get; private set; }

    public bool Verbunden(EmpfaengerZeile e) => betrieb.Verbunden(e);

    public void OnGet(string? getestet) {
        Getestet = getestet;
        Empfaenger = zugaenge.Empfaenger();
        Punkte = betrieb.Pruefen();
    }

    public IActionResult OnPostEmpfaenger(string? name, string? code) {
        name = name?.Trim() ?? "";
        // Ein Empfänger liest dauerhaft alle Meldungen mit, auch nach dem Ende der Sitzung.
        if (name.Length is 0 or > Grenzen.Name) {
            Fehler = "Bitte einen Namen angeben.";
        } else if (zugaenge.Empfaenger().Exists(e => e.Name == name)) {
            Fehler = $"Den Empfänger „{name}“ gibt es schon.";
        } else if ((Fehler = bestaetigung.Fehler(HttpContext, code)) is null) {
            Neu = new Einmalig($"Schlüssel für {name}", zugaenge.EmpfaengerAnlegen(name), "Er wird nur jetzt angezeigt. Trag ihn im Empfänger-Programm ein.");
        }
        OnGet(null);
        return Page();
    }

    public IActionResult OnPostSperren(string? name, bool sperren) {
        zugaenge.EmpfaengerSperren(name ?? "", sperren);
        return RedirectToPage();
    }

    public IActionResult OnPostTesten(string? art) {
        if (art is not ("anruf" or "mail")) {
            return BadRequest();
        }
        speicher.TestWuenschen(art, betrieb.Jetzt);
        return RedirectToPage(new { getestet = art });
    }
}

/// <summary>Antworten und Lösungen zum Einfügen.</summary>
public sealed class BausteineModel(Bausteine bausteine, Meldungen meldungen) : PageModel {
    private static readonly (string Titel, string Text)[] Vorschlaege = [
        ("Gesehen", "Ich habe Ihre Meldung gesehen und melde mich so bald wie möglich."),
        ("AnyDesk öffnen", "Bitte öffnen Sie AnyDesk und lassen Sie den Computer eingeschaltet. Ich verbinde mich gleich."),
        ("Neu starten", "Bitte speichern Sie Ihre Arbeit und starten Sie den Computer einmal neu. Melden Sie sich, falls es danach noch nicht geht."),
        ("Behoben", "Das Problem ist behoben. Falls es wieder auftritt, melden Sie sich einfach noch einmal."),
        ("Termin vor Ort", "Das lässt sich nicht aus der Ferne lösen. Ich rufe Sie an, um einen Termin vor Ort abzustimmen."),
    ];

    public IReadOnlyList<Baustein> Liste { get; private set; } = [];
    public string? Fehler { get; private set; }
    public Bausteinart Art { get; private set; } = Bausteinart.Antwort;
    public string? Titel { get; private set; }
    public string? Text { get; private set; }

    /// <param name="aus">Meldung, deren Notiz als Vorlage dient. Gespeichert wird erst nach dem Durchsehen.</param>
    public void OnGet(Guid? aus) {
        if (aus is { } id && meldungen.Einzelheiten(id) is { Notiz: { } notiz } e) {
            var titel = e.Meldung.Text.ReplaceLineEndings(" ").Trim();
            (Art, Titel, Text) = (Bausteinart.Loesung, titel.Length > Bausteine.TitelZeichen ? titel[..Bausteine.TitelZeichen] : titel, notiz);
        }
        Liste = bausteine.Liste();
    }

    public IActionResult OnPostSpeichern(long? id, Bausteinart? art, string? titel, string? text) {
        if ((Fehler = bausteine.Speichern(id, art ?? (Bausteinart)(-1), titel, text)) is null) {
            return RedirectToPage();
        }
        OnGet(null);
        // Auch eine misslungene Änderung steht dann im Formular für einen neuen, damit nichts Getipptes verloren geht.
        (Art, Titel, Text) = (art ?? Bausteinart.Antwort, titel, text);
        return Page();
    }

    public IActionResult OnPostLoeschen(long id) {
        bausteine.Loeschen(id);
        return RedirectToPage();
    }

    public IActionResult OnPostVorschlaege() {
        foreach (var (titel, text) in Vorschlaege) {
            bausteine.Speichern(null, Bausteinart.Antwort, titel, text); // Gleichnamige bleiben, wie sie sind.
        }
        return RedirectToPage();
    }
}

/// <summary>Eine Seite für alles Endgültige: zeigt, was wegfällt, und verlangt den Einmalcode.</summary>
public sealed class LoeschenModel(Kunden kunden, Zugaenge zugaenge, Bestaetigung bestaetigung) : PageModel {
    public string Titel { get; private set; } = "";
    public string Name { get; private set; } = "";
    public IReadOnlyList<string> Folgen { get; private set; } = [];
    public string Zurueck { get; private set; } = "";
    public string? Fehler { get; private set; }

    public IActionResult OnGet(string art, long id) => Laden(art, id) ? Page() : NotFound();

    /// <param name="name">Was auf der Seite stand. Nummern vergibt die Datenbank nach dem Löschen neu.</param>
    public IActionResult OnPost(string art, long id, string? name, string? code) {
        if (!Laden(art, id) || name != Name) {
            return NotFound();
        }
        if ((Fehler = bestaetigung.Fehler(HttpContext, code)) is not null) {
            return Page();
        }
        switch (art) {
            case "kunde":
                zugaenge.KundeLoeschen(Name);
                break;
            case "computer":
                zugaenge.ArbeitsplatzLoeschen(id);
                break;
            case "pc":
                zugaenge.GeraetLoeschen(id);
                break;
            default:
                zugaenge.EmpfaengerLoeschen(id);
                break;
        }
        zugaenge.ResteEntfernen(); // Klappt es gerade nicht, holt es der Dienst innerhalb einer Stunde nach.
        return LocalRedirect(art == "kunde" ? "/kunden" : Zurueck);
    }

    private bool Laden(string art, long id) {
        switch (art) {
            case "kunde" when kunden.Lesen(id) is { } k: {
                var u = zugaenge.KundeUmfang(k.Name)!;
                (Titel, Name, Zurueck) = ("Kunden löschen", k.Name, $"/kunden/{id}");
                Folgen = [$"Computer: {u.Arbeitsplaetze}. Sie können sofort nichts mehr melden.", $"Meldungen: {u.Meldungen}, davon {u.Offene} offen",
                    $"Erfasste Zeit: {Zeiten.Dauer(u.Minuten)} Lade die Listen vorher herunter, wenn du sie noch brauchst.", $"Termine: {u.Termine}", "Kontakt, Notizen und Kundencode"];
                return true;
            }
            case "computer" when zugaenge.Arbeitsplaetze().Find(a => a.Id == id) is { } a: {
                var u = zugaenge.ArbeitsplatzUmfang(id);
                (Titel, Name) = ("Computer löschen", $"{a.Rechner}, {a.Benutzer} ({a.Kunde})");
                Zurueck = kunden.Liste().Find(k => k.Name == a.Kunde) is { } k ? $"/kunden/{k.Id}" : "/kunden";
                Folgen = [$"Meldungen: {u.Meldungen}, davon {u.Offene} offen", "Der Zugang gilt sofort nicht mehr.", "Erfasste Zeiten bleiben beim Kunden."];
                return true;
            }
            case "pc" when zugaenge.Geraet(id) is { } g && kunden.Lesen(g.KundeId) is { } k: {
                var u = zugaenge.GeraetUmfang(id);
                (Titel, Name, Zurueck) = ("PC löschen", $"{g.Rechner} ({k.Name})", $"/kunden/{k.Id}/einstellungen");
                Folgen = [$"Benutzer: {u.Arbeitsplaetze}. Niemand kann von diesem PC noch etwas melden.", $"Meldungen: {u.Meldungen}, davon {u.Offene} offen",
                    "Zum Wiederanmelden muss GetHelp dort mit einem neuen Kundencode installiert werden.", "Erfasste Zeiten bleiben beim Kunden."];
                return true;
            }
            case "empfaenger" when zugaenge.Empfaenger().Find(e => e.Id == id) is { } e:
                (Titel, Name, Zurueck) = ("Empfänger löschen", e.Name, "/verwaltung");
                Folgen = ["Der Schlüssel gilt sofort nicht mehr.", "Meldungen kommen an diesem PC nicht mehr an."];
                return true;
            default:
                return false;
        }
    }
}
