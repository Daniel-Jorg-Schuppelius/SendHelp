using Hilfeknopf.Vertrag;
using Microsoft.Data.Sqlite;

namespace Hilfeknopf.Server;

public sealed record Arbeitsplatz(long Id, long KundeId);

public sealed record ArbeitsplatzZeile(
    long Id, string Kunde, string Rechner, string Benutzer, DateTime AngelegtUm, DateTime ZuletztUm, bool Gesperrt);

/// <param name="Anfang">Die ersten vier Zeichen, damit man Codes auseinanderhalten kann. Leer bei Codes von vor dem Umbau.</param>
/// <param name="Pcs">Wie viele PCs damit eingerichtet wurden.</param>
public sealed record CodeZeile(long Id, string Anfang, DateTime GueltigBis, int Pcs);

/// <summary>Ein PC, auf dem der Client mit einem Kundencode eingerichtet wurde.</summary>
public sealed record GeraetZeile(long Id, long KundeId, string Rechner, DateTime AngelegtUm, DateTime ZuletztUm, bool Gesperrt, int Benutzer);

public sealed record EmpfaengerZeile(long Id, string Name, DateTime? ZuletztUm, bool Gesperrt);

/// <summary>Was mit einem Kunden oder Arbeitsplatz zusammen verschwindet.</summary>
/// <param name="Minuten">Erfasste Zeit. Sie gehört zum Kunden, ein einzelner Arbeitsplatz nimmt keine mit.</param>
public sealed record Umfang(int Arbeitsplaetze, int Meldungen, int Offene, int Minuten = 0, int Termine = 0);

/// <summary>Kunden, Arbeitsplätze und Empfänger: wer mit dem Dienst reden darf.</summary>
public sealed class Zugaenge(Datenbank datenbank, TimeProvider uhr, Grenzwerte grenzen) {
    /// <summary>So lange gilt ein Kundencode, zur Auswahl beim Erzeugen. Der Name steht in Formular und Befehl.</summary>
    public static readonly IReadOnlyList<(string Name, string Text, TimeSpan Dauer)> Codedauern = [
        ("1h", "1 Stunde", TimeSpan.FromHours(1)), ("1d", "1 Tag", TimeSpan.FromDays(1)), ("1w", "1 Woche", TimeSpan.FromDays(7))];

    public const string Codestandard = "1d";

    private DateTime Jetzt => uhr.GetUtcNow().UtcDateTime;

    /// <returns>Der Text zur Dauer, etwa "1 Tag".</returns>
    public static string Dauertext(string dauer) => Codedauer(dauer).Text;

    private static (string Name, string Text, TimeSpan Dauer) Codedauer(string dauer) =>
        Codedauern.FirstOrDefault(d => d.Name == dauer) is { Name: not null } d ? d : throw ApiFehler.Ungueltig("Ein Code gilt 1h, 1d oder 1w.");

    /// <returns>Der erste Kundencode.</returns>
    public string KundeAnlegen(string name, string dauer = Codestandard) {
        Codedauer(dauer);
        using var db = datenbank.Oeffnen();
        using var tx = db.BeginTransaction();
        if (db.Wert<long>("SELECT COUNT(*) FROM kunden WHERE name = $name", ("$name", name)) > 0) {
            throw ApiFehler.Konflikt($"Den Kunden \"{name}\" gibt es schon.");
        }
        db.Ausfuehren("INSERT INTO kunden (name, code_hash, code_gueltig_bis) VALUES ($name, lower(hex(randomblob(32))), 0)", ("$name", name));
        var code = CodeSpeichern(db, name, dauer);
        tx.Commit();
        return code;
    }

    /// <summary>Ein weiterer Code. Die bisherigen gelten bis zu ihrem Ablauf weiter.</summary>
    public string CodeAnlegen(string name, string dauer = Codestandard) {
        using var db = datenbank.Oeffnen();
        return CodeSpeichern(db, name, dauer);
    }

    private string CodeSpeichern(SqliteConnection db, string name, string dauer) {
        var code = Schluessel.NeuerKundencode();
        var neu = db.Ausfuehren("INSERT INTO codes (kunde_id, anfang, hash, gueltig_bis) SELECT id, $anfang, $hash, $bis FROM kunden WHERE name = $name",
            ("$name", name), ("$anfang", code[..4]), ("$hash", Schluessel.HashKundencode(code)), ("$bis", (Jetzt + Codedauer(dauer).Dauer).Millisekunden()));
        return neu == 1 ? code : throw ApiFehler.Ungueltig($"Den Kunden \"{name}\" gibt es nicht.");
    }

    /// <summary>Alle noch gültigen Codes eines Kunden, der am längsten gültige zuerst.</summary>
    public List<CodeZeile> Codes(long kunde) {
        using var db = datenbank.Oeffnen();
        return db.Zeilen("""
            SELECT c.id, c.anfang, c.gueltig_bis, (SELECT COUNT(*) FROM geraete g WHERE g.code_id = c.id)
            FROM codes c WHERE c.kunde_id = $kunde AND c.gueltig_bis > $jetzt ORDER BY c.gueltig_bis DESC, c.id DESC
            """, z => new CodeZeile(z.GetInt64(0), z.GetString(1), z.Zeit("gueltig_bis"), z.GetInt32(3)), ("$kunde", kunde), ("$jetzt", Jetzt.Millisekunden()));
    }

    /// <summary>Der Code gilt sofort nicht mehr. Damit eingerichtete PCs bleiben angemeldet.</summary>
    public bool CodeBeenden(long kunde, long id) {
        using var db = datenbank.Oeffnen();
        return db.Ausfuehren("DELETE FROM codes WHERE id = $id AND kunde_id = $kunde", ("$id", id), ("$kunde", kunde)) == 1;
    }

    public List<GeraetZeile> Geraete(long kunde) => GeraeteLesen("g.kunde_id = $wert", kunde);

    public GeraetZeile? Geraet(long id) => GeraeteLesen("g.id = $wert", id).FirstOrDefault();

    private List<GeraetZeile> GeraeteLesen(string bedingung, long wert) {
        using var db = datenbank.Oeffnen();
        return db.Zeilen($"""
            SELECT g.id, g.kunde_id, g.rechner, g.angelegt_um, g.zuletzt_um, g.gesperrt,
                   (SELECT COUNT(*) FROM arbeitsplaetze a WHERE a.geraet_id = g.id)
            FROM geraete g WHERE {bedingung} ORDER BY g.rechner COLLATE NOCASE, g.id
            """, z => new GeraetZeile(z.GetInt64(0), z.GetInt64(1), z.Text("rechner"), z.Zeit("angelegt_um"), z.Zeit("zuletzt_um"),
                z.GetInt64(5) != 0, z.GetInt32(6)), ("$wert", wert));
    }

    /// <summary>Sperrt den PC mit allen seinen Benutzern, etwa ein verlorenes Notebook.</summary>
    public bool GeraetSperren(long kunde, long id, bool gesperrt = true) {
        using var db = datenbank.Oeffnen();
        return db.Ausfuehren("UPDATE geraete SET gesperrt = $gesperrt WHERE id = $id AND kunde_id = $kunde",
            ("$id", id), ("$kunde", kunde), ("$gesperrt", gesperrt ? 1 : 0)) == 1;
    }

    /// <summary>Löscht den PC mit allen seinen Benutzern und deren Meldungen.</summary>
    public bool GeraetLoeschen(long id) {
        using var db = datenbank.Oeffnen();
        using var tx = db.BeginTransaction();
        ArbeitsplaetzeEntfernen(db, "a.geraet_id", id);
        var geloescht = db.Ausfuehren("DELETE FROM geraete WHERE id = $id", ("$id", id));
        tx.Commit();
        return geloescht == 1;
    }

    public Umfang GeraetUmfang(long id) {
        using var db = datenbank.Oeffnen();
        return UmfangZu(db, "a.geraet_id", id);
    }

    /// <param name="ansage">Etwa eine Kundennummer statt des Namens, für Anruf und E-Mail. Null nimmt wieder den Namen.</param>
    public bool AnsageSetzen(string name, string? ansage) {
        using var db = datenbank.Oeffnen();
        return db.Ausfuehren("UPDATE kunden SET ansage = $ansage WHERE name = $name", ("$name", name), ("$ansage", ansage)) == 1;
    }

    /// <summary>Ob dringende Meldungen auch außerhalb der Servicezeiten anrufen.</summary>
    public bool NachtsSetzen(string name, bool nachts) {
        using var db = datenbank.Oeffnen();
        return db.Ausfuehren("UPDATE kunden SET nachts = $nachts WHERE name = $name", ("$name", name), ("$nachts", nachts ? 1 : 0)) == 1;
    }

    public string EmpfaengerAnlegen(string name) {
        using var db = datenbank.Oeffnen();
        using var tx = db.BeginTransaction();
        if (db.Wert<long>("SELECT COUNT(*) FROM empfaenger WHERE name = $name", ("$name", name)) > 0) {
            throw ApiFehler.Konflikt($"Den Empfänger \"{name}\" gibt es schon.");
        }
        var schluessel = Schluessel.Neu();
        db.Ausfuehren("INSERT INTO empfaenger (name, schluessel_hash) VALUES ($name, $hash)",
            ("$name", name), ("$hash", Schluessel.Hash(schluessel)));
        tx.Commit();
        return schluessel;
    }

    public bool EmpfaengerSperren(string name, bool gesperrt = true) {
        using var db = datenbank.Oeffnen();
        return db.Ausfuehren("UPDATE empfaenger SET gesperrt = $gesperrt WHERE name = $name", ("$name", name), ("$gesperrt", gesperrt ? 1 : 0)) == 1;
    }

    public bool EmpfaengerLoeschen(long id) {
        using var db = datenbank.Oeffnen();
        return db.Ausfuehren("DELETE FROM empfaenger WHERE id = $id", ("$id", id)) == 1;
    }

    public List<EmpfaengerZeile> Empfaenger() {
        using var db = datenbank.Oeffnen();
        return db.Zeilen("SELECT id, name, zuletzt_um, gesperrt FROM empfaenger ORDER BY name",
            z => new EmpfaengerZeile(z.GetInt64(0), z.GetString(1), z.ZeitOderNull("zuletzt_um"), z.GetInt64(3) != 0));
    }

    public bool ArbeitsplatzSperren(long id, bool gesperrt = true) {
        using var db = datenbank.Oeffnen();
        return db.Ausfuehren("UPDATE arbeitsplaetze SET gesperrt = $gesperrt WHERE id = $id", ("$id", id), ("$gesperrt", gesperrt ? 1 : 0)) == 1;
    }

    /// <returns>Null, wenn es den Kunden nicht gibt.</returns>
    public Umfang? KundeUmfang(string name) {
        using var db = datenbank.Oeffnen();
        return db.Wert<long>("SELECT id FROM kunden WHERE name = $name", ("$name", name)) is > 0 and var id ? KundeUmfangZu(db, id) : null;
    }

    public Umfang ArbeitsplatzUmfang(long id) {
        using var db = datenbank.Oeffnen();
        return UmfangZu(db, "a.id", id);
    }

    /// <summary>Löscht den Kunden mit allen Arbeitsplätzen und Meldungen. Seine Schlüssel und der Kundencode gelten sofort nicht mehr.</summary>
    /// <returns>Was gelöscht wurde, oder null, wenn es den Kunden nicht gibt.</returns>
    public Umfang? KundeLoeschen(string name) {
        using var db = datenbank.Oeffnen();
        using var tx = db.BeginTransaction();
        if (db.Wert<long>("SELECT id FROM kunden WHERE name = $name", ("$name", name)) is not (> 0 and var id)) {
            return null;
        }
        var umfang = KundeUmfangZu(db, id);
        ArbeitsplaetzeEntfernen(db, "a.kunde_id", id);
        db.Ausfuehren("DELETE FROM kunden WHERE id = $id", ("$id", id));
        tx.Commit();
        return umfang;
    }

    /// <returns>Falsch, wenn es den Arbeitsplatz nicht gibt.</returns>
    public bool ArbeitsplatzLoeschen(long id) {
        using var db = datenbank.Oeffnen();
        using var tx = db.BeginTransaction();
        var umfang = ArbeitsplaetzeEntfernen(db, "a.id", id);
        tx.Commit();
        return umfang.Arbeitsplaetze > 0;
    }

    /// <summary>Nach dem Löschen: entfernt die Reste auch aus dem Schreibprotokoll der Datenbank.</summary>
    public bool ResteEntfernen() => datenbank.WalLeeren();

    private Umfang ArbeitsplaetzeEntfernen(SqliteConnection db, string spalte, long id) {
        var umfang = UmfangZu(db, spalte, id);
        Loeschung.MeldungenEntfernen(db, Jetzt, $"arbeitsplatz_id IN (SELECT a.id FROM arbeitsplaetze a WHERE {spalte} = $id)", ("$id", id));
        db.Ausfuehren($"DELETE FROM arbeitsplaetze AS a WHERE {spalte} = $id", ("$id", id));
        return umfang;
    }

    private static Umfang KundeUmfangZu(SqliteConnection db, long id) => UmfangZu(db, "a.kunde_id", id) with {
        Minuten = (int)db.Wert<long>("SELECT COALESCE(SUM(minuten), 0) FROM zeiten WHERE kunde_id = $id", ("$id", id)),
        Termine = (int)db.Wert<long>("SELECT COUNT(*) FROM termine WHERE kunde_id = $id", ("$id", id)),
    };

    private static Umfang UmfangZu(SqliteConnection db, string spalte, long id) => db.Zeilen($"""
        SELECT COUNT(DISTINCT a.id) FILTER (WHERE a.intern = 0), COUNT(m.id), COUNT(m.id) FILTER (WHERE m.status <> 'Erledigt')
        FROM arbeitsplaetze a LEFT JOIN meldungen m ON m.arbeitsplatz_id = a.id WHERE {spalte} = $id
        """, z => new Umfang(z.GetInt32(0), z.GetInt32(1), z.GetInt32(2)), ("$id", id))[0];

    public List<ArbeitsplatzZeile> Arbeitsplaetze() {
        using var db = datenbank.Oeffnen();
        return db.Zeilen("""
            SELECT a.id, k.name AS kunde, a.rechner, a.benutzer, a.angelegt_um, a.zuletzt_um, a.gesperrt
            FROM arbeitsplaetze a JOIN kunden k ON k.id = a.kunde_id WHERE a.intern = 0 ORDER BY k.name, a.rechner, a.benutzer
            """,
            z => new ArbeitsplatzZeile(z.GetInt64(0), z.Text("kunde"), z.Text("rechner"), z.Text("benutzer"),
                z.Zeit("angelegt_um"), z.Zeit("zuletzt_um"), z.GetInt64(6) != 0));
    }

    /// <summary>Tauscht beim Installieren den Kundencode gegen den dauerhaften Zugang dieses PCs.</summary>
    public RegistrierungAntwort GeraetAnmelden(string kundencode, string rechner) {
        using var db = datenbank.Oeffnen();
        using var tx = db.BeginTransaction();
        var kunde = KundeZumCode(db, kundencode);
        if (db.Wert<long>("SELECT COUNT(*) FROM geraete WHERE kunde_id = $kunde AND gesperrt = 0", ("$kunde", kunde.Id)) >= grenzen.ArbeitsplaetzeJeKunde) {
            throw ApiFehler.Konflikt("Für diesen Kunden sind schon zu viele PCs angemeldet.");
        }
        var schluessel = Schluessel.Neu();
        db.Ausfuehren("""
            INSERT INTO geraete (kunde_id, code_id, rechner, schluessel_hash, angelegt_um, zuletzt_um)
            VALUES ($kunde, $code, $rechner, $hash, $jetzt, $jetzt)
            """, ("$kunde", kunde.Id), ("$code", kunde.Code), ("$rechner", rechner), ("$hash", Schluessel.Hash(schluessel)), ("$jetzt", Jetzt.Millisekunden()));
        tx.Commit();
        return new RegistrierungAntwort(schluessel, kunde.Name);
    }

    /// <summary>Lebenszeichen eines PCs, an dem sich noch niemand angemeldet hat.</summary>
    public bool GeraetMeldetSich(string schluessel) {
        using var db = datenbank.Oeffnen();
        return db.Ausfuehren("UPDATE geraete SET zuletzt_um = $jetzt WHERE schluessel_hash = $hash AND gesperrt = 0",
            ("$jetzt", Jetzt.Millisekunden()), ("$hash", Schluessel.Hash(schluessel))) == 1;
    }

    /// <summary>Clients bis 0.7 und solche, deren PC beim Installieren den Server nicht erreicht hat, melden sich direkt mit dem Kundencode an.</summary>
    public RegistrierungAntwort Registrieren(string kundencode, string rechner, string benutzer) {
        using var db = datenbank.Oeffnen();
        using var tx = db.BeginTransaction();
        var kunde = KundeZumCode(db, kundencode);
        var antwort = ArbeitsplatzAnlegen(db, kunde.Id, kunde.Name, null, rechner, benutzer);
        tx.Commit();
        return antwort;
    }

    /// <param name="geraet">Der Zugang des PCs.</param>
    public RegistrierungAntwort RegistrierenAmGeraet(string geraet, string rechner, string benutzer) {
        using var db = datenbank.Oeffnen();
        using var tx = db.BeginTransaction();
        var pc = db.Zeilen("SELECT g.id, k.id, k.name FROM geraete g JOIN kunden k ON k.id = g.kunde_id WHERE g.schluessel_hash = $hash AND g.gesperrt = 0",
            z => (Id: z.GetInt64(0), KundeId: z.GetInt64(1), Kunde: z.GetString(2)), ("$hash", Schluessel.Hash(geraet)));
        if (pc.Count == 0) {
            throw ApiFehler.KeinZugang("Dieser PC ist nicht angemeldet oder gesperrt.");
        }
        var antwort = ArbeitsplatzAnlegen(db, pc[0].KundeId, pc[0].Kunde, pc[0].Id, rechner, benutzer);
        tx.Commit();
        return antwort;
    }

    private (long Id, string Name, long Code) KundeZumCode(SqliteConnection db, string kundencode) {
        var kunde = db.Zeilen("SELECT k.id, k.name, c.id FROM codes c JOIN kunden k ON k.id = c.kunde_id WHERE c.hash = $hash AND c.gueltig_bis > $jetzt",
            z => (z.GetInt64(0), z.GetString(1), z.GetInt64(2)),
            ("$hash", Schluessel.HashKundencode(kundencode)), ("$jetzt", Jetzt.Millisekunden()));
        return kunde.Count == 1 ? kunde[0] : throw ApiFehler.KeinZugang("Der Kundencode ist ungültig oder abgelaufen.");
    }

    private RegistrierungAntwort ArbeitsplatzAnlegen(SqliteConnection db, long kunde, string name, long? geraet, string rechner, string benutzer) {
        // Sonst käme ein gesperrter Benutzer wieder herein, sobald er seine gemerkten Daten löscht.
        if (db.Wert<long>("SELECT COUNT(*) FROM arbeitsplaetze WHERE kunde_id = $kunde AND rechner = $rechner AND benutzer = $benutzer AND gesperrt = 1",
            ("$kunde", kunde), ("$rechner", rechner), ("$benutzer", benutzer)) > 0) {
            throw ApiFehler.KeinZugang("Dieser Arbeitsplatz ist gesperrt.");
        }
        var vorhanden = db.Wert<long>("SELECT COUNT(*) FROM arbeitsplaetze WHERE kunde_id = $kunde AND gesperrt = 0", ("$kunde", kunde));
        if (vorhanden >= grenzen.ArbeitsplaetzeJeKunde) {
            throw ApiFehler.Konflikt("Für diesen Kunden sind schon zu viele Arbeitsplätze angemeldet.");
        }
        var schluessel = Schluessel.Neu();
        db.Ausfuehren("""
            INSERT INTO arbeitsplaetze (kunde_id, geraet_id, rechner, benutzer, schluessel_hash, angelegt_um, zuletzt_um)
            VALUES ($kunde, $geraet, $rechner, $benutzer, $hash, $jetzt, $jetzt)
            """,
            ("$kunde", kunde), ("$geraet", geraet), ("$rechner", rechner), ("$benutzer", benutzer),
            ("$hash", Schluessel.Hash(schluessel)), ("$jetzt", Jetzt.Millisekunden()));
        if (geraet is not null) {
            db.Ausfuehren("UPDATE geraete SET zuletzt_um = $jetzt WHERE id = $id", ("$jetzt", Jetzt.Millisekunden()), ("$id", geraet));
        }
        return new RegistrierungAntwort(schluessel, name);
    }

    public Arbeitsplatz? ArbeitsplatzZu(string schluessel) {
        using var db = datenbank.Oeffnen();
        var hash = Schluessel.Hash(schluessel);
        var treffer = db.Zeilen("""
            SELECT id, kunde_id, zuletzt_um FROM arbeitsplaetze a WHERE schluessel_hash = $hash AND gesperrt = 0
                AND NOT EXISTS (SELECT 1 FROM geraete g WHERE g.id = a.geraet_id AND g.gesperrt = 1)
            """,
            z => (Platz: new Arbeitsplatz(z.GetInt64(0), z.GetInt64(1)), Zuletzt: z.Zeit("zuletzt_um")), ("$hash", hash));
        if (treffer.Count == 0) {
            return null;
        }
        // Der Client fragt alle zehn Sekunden. Eine Schreibung je Minute reicht für "zuletzt gesehen".
        if (Jetzt - treffer[0].Zuletzt > TimeSpan.FromMinutes(1)) {
            db.Ausfuehren("UPDATE arbeitsplaetze SET zuletzt_um = $jetzt WHERE schluessel_hash = $hash",
                ("$jetzt", Jetzt.Millisekunden()), ("$hash", hash));
            db.Ausfuehren("UPDATE geraete SET zuletzt_um = $jetzt WHERE id = (SELECT geraet_id FROM arbeitsplaetze WHERE schluessel_hash = $hash)",
                ("$jetzt", Jetzt.Millisekunden()), ("$hash", hash));
        }
        return treffer[0].Platz;
    }

    /// <summary>Prüft den Schlüssel und merkt sich den Zeitpunkt als Lebenszeichen.</summary>
    public bool EmpfaengerMeldetSich(string schluessel) {
        using var db = datenbank.Oeffnen();
        return db.Ausfuehren("UPDATE empfaenger SET zuletzt_um = $jetzt WHERE schluessel_hash = $hash AND gesperrt = 0",
            ("$jetzt", Jetzt.Millisekunden()), ("$hash", Schluessel.Hash(schluessel))) == 1;
    }
}
