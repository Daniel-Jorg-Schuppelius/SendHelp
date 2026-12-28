# SendHelp

Die Seite des Betreuers zu [GetHelp](https://github.com/Daniel-Jorg-Schuppelius/GetHelp): Dienst für den eigenen Linux-Server, Webübersicht und
Windows-Programm.

Kunden melden Störungen vom PC aus, der Betreuer sieht sie sofort. Reagiert am PC niemand,
ruft der Dienst an. Wie alles zusammenhängt, steht im [Konzept](KONZEPT.md).

| Ordner | Inhalt |
|---|---|
| `src/SendHelp.Server` | Dienst: Schnittstelle `/api/v1`, Webübersicht (`Web`), SQLite-Datenbank, Verwaltungsbefehle |
| `src/SendHelp.Server/<Thema>` | Regeln und Datenbankzugriffe nach Themen: `Alarm`, `Betrieb`, `Kunden`, `Meldungen`, `Termine`, `Zeiten`, `Zugang` |
| `src/SendHelp.Server/Web/<Thema>` | Die Seiten dazu, jede mit ihrer Logik daneben (`Kunde.cshtml`, `Kunde.cshtml.cs`). Gemeinsames liegt direkt in `Web` |
| `src/SendHelp.Empfaenger` | Empfänger im Infobereich, am PC des Betreuers |
| `src/SendHelp.Oberflaeche` | Oberfläche, gemeinsam mit GetHelp. `DataSend` ist aus DataSend übernommen |
| `src/SendHelp.Vertrag` | Datenklassen der Schnittstelle, auch für Client und Empfänger |
| `installer` | Setup für den Empfänger |
| `betrieb` | systemd-Dienst, Einstellungen und Apache-Zeilen für den Server |
| `tests` | Dienst, Webübersicht und Empfänger |

## Starten

Gebraucht wird das .NET-10-SDK.

```powershell
dotnet test
dotnet run --project src/SendHelp.Server
```

Der Dienst lauscht auf `http://127.0.0.1:8095` und ist nur vom eigenen Rechner erreichbar. `/health`
antwortet ohne Anmeldung.

## Aussehen der Weboberfläche ändern

`uebersicht.css` entsteht mit Tailwind CSS aus `stil/stil.css`, `chart.js` ist eine Kopie von Chart.js. Beide liegen fertig im
Repository, zum Bauen braucht es also kein Node.js. Nach einer Änderung an `stil/stil.css` oder an den Klassen einer Seite:

```powershell
npm --prefix stil ci
npm --prefix stil run bauen
```

## Release

Ein Tag wie `v0.15.1` testet und baut auf GitHub und legt einen Entwurf für das Release an, mit dem Paket für den Server. Das Tag bestimmt
die Version. Schlägt ein Test fehl, entsteht kein Entwurf. Danach fehlt nur noch die signierte Datei vom eigenen PC:

1. `./bauen.ps1` ausführen.
2. Den Entwurf auf GitHub bearbeiten, `SendHelp-Setup-<Version>.exe` und `SendHelp.exe` aus `ausgabe` dazulegen und veröffentlichen.

| Datei | Inhalt |
|---|---|
| `SendHelp-Setup-<Version>.exe` | Installer für den PC des Betreuers |
| `SendHelp.exe` | Dasselbe Programm einzeln. Daraus aktualisieren sich installierte SendHelp, es läuft auch ohne Installation |
| `sendhelp-server-<Version>-linux-x64.tar.gz` | Dienst für den Linux-Server |

Der Signaturschlüssel liegt absichtlich nicht bei GitHub. SendHelp und GetHelp nehmen nur Updates an, die mit demselben Schlüssel signiert
sind wie das laufende Programm. Wer nur das GitHub-Konto hat, kann deshalb nichts verteilen. Geht der Schlüssel verloren, muss die nächste
Version überall von Hand installiert werden. Unter Actions lässt sich der Ablauf auch von Hand starten, dann entsteht kein Release.

## Verwalten

```powershell
dotnet run --project src/SendHelp.Server -- kunde-anlegen "Muster GmbH"
dotnet run --project src/SendHelp.Server -- empfaenger-anlegen "Büro"
dotnet run --project src/SendHelp.Server -- betreuer-anlegen "Daniel"
dotnet run --project src/SendHelp.Server -- arbeitsplaetze
```

Weitere Befehle: `code-anlegen "Muster GmbH" 1h|1d|1w`, `arbeitsplatz-sperren`, `empfaenger-sperren`, `betreuer-zuruecksetzen`.
Kundencode, Schlüssel und Kennwort werden nur einmal angezeigt; gespeichert ist nur der Hashwert.

Endgültig löschen, etwa am Vertragsende. Ohne `ja` zeigen beide Befehle nur, was wegfällt:

```powershell
dotnet run --project src/SendHelp.Server -- kunde-loeschen "Muster GmbH" ja    # mit allen Arbeitsplätzen und Meldungen
dotnet run --project src/SendHelp.Server -- arbeitsplatz-loeschen 12 ja
```

Die Schlüssel gelten danach sofort nicht mehr, laufende Empfänger nehmen die Meldungen aus der Liste. Wer später
eine ältere Sicherung zurückspielt, muss das Löschen wiederholen.

## Webübersicht

Sie liegt auf der Startseite des Dienstes. `betreuer-anlegen` zeigt ein Kennwort und ein Geheimnis für eine
Authenticator-App. Beides ist zum Anmelden nötig. Das Geheimnis liegt lesbar in der Datenbank, weil der Dienst
die Einmalcodes damit nachrechnet. Eine Sitzung endet nach 12 Stunden, `betreuer-zuruecksetzen` beendet alle
sofort. Nach zehn Fehlversuchen ist die Adresse für 15 Minuten gesperrt.

| Bereich | Inhalt |
|---|---|
| Übersicht | Startseite: was gerade drängt, die nächsten Aufgaben mit passendem Knopf, der heutige Tag, auffällige Computer, Meldungen je Woche und Stand der Dienste |
| Leitstand | Links alles Offene oder alles von heute, das Dringende zuerst. Daneben die gewählte Meldung mit Chat, Verlauf und Notiz, Computer, Kunde und Bildschirmfoto auf Reitern, rechts das Wichtigste zum Computer, Uhr, frühere Lösungen und nächster Termin |
| Neue Meldung | Anrufe, Mails und Gespräche selbst notieren, mit oder ohne Computer |
| Meldungen | Im Leitstand unter „Alle“: Suche über Text, Notiz, Hinweis, Nachrichten, Kunde, Computer und Benutzer, Filter nach Kunde, Dringlichkeit und Stand, einzelne Woche per Klick im Graphen |
| Termine | Woche mit Terminen und zugesagten Rückrufen, einmalig oder wiederkehrend, anlegen, ändern, absagen, Zeit übernehmen, Datei für Outlook |
| Kunden | Anlegen, Kundenakte mit Reitern für Meldungen, Computer, Zeiten, Termine, Kontakte und Einstellungen |
| Einstellungen eines Kunden | Kundencodes für eine Stunde, einen Tag oder eine Woche, PCs und ihre Benutzer sperren oder löschen, Name im Anruf, Anruf nachts, Kunden löschen |
| Computer | Alle PCs aller Kunden: volle Laufwerke, ausstehende Neustarts und solche, die sich 14 Tage nicht gemeldet haben |
| Zeiten | Je Monat und Kunde oder alles noch nicht Abgerechnete, ändern, als abgerechnet markieren, auch als CSV für Excel oder als Datei für workDiary |
| Auswertung | Meldungen je Woche und Kunde, Zeit je Monat, Vergleich mit dem Vormonat |
| Suchen (Strg+K) | Kunden, Ansprechpartner, Telefonnummern in jeder Schreibweise, Computer und Meldungen |
| Textbausteine | Antworten an Kunden und Lösungen für die Notiz, in der Meldung mit einem Klick einzufügen; zu erreichen über Verwaltung und Meldung |
| Servicezeiten | Tage, Uhrzeiten, Feiertage nach Bundesland, Urlaub, Hinweis für Kunden; zu erreichen über Verwaltung |
| Zugriffe | Adressen, die den Dienst aufgerufen haben, mit Zugang, falschen Anmeldungen und einzelnen Anfragen; zu erreichen über Verwaltung |
| Verwaltung | Empfänger, Testanruf, Testmail, Stand der Sicherung |

- Löschen und das Einrichten eines Empfängers verlangen einen frischen Einmalcode. Der von der Anmeldung gilt nicht noch einmal.
- Angaben zu Computern stammen aus der letzten Meldung mit Diagnose und verschwinden mit ihr.
- Die Reaktionszeit ist der Median und zählt nur Meldungen, die in der Servicezeit eingingen.
- Der Vormonat zählt im Vergleich nur bis zum selben Tag.
- Erfasste Zeiten bleiben drei Jahre (`Loeschfristen:Zeit`), auch wenn die Meldung schon gelöscht ist. Mit dem Kunden verschwinden sie.
- Abgerechnete Zeiten lassen sich nicht ändern oder entfernen, bis „abgerechnet“ zurückgenommen ist.
- „Erledigt“ bleibt in der Meldung immer sichtbar und klappt Notiz, Hinweis an den Kunden und Minuten auf. „Nur speichern“ legt die
  Notiz ab, ohne abzuschließen, sie steht dann im Verlauf. Blau ist nur der nächste sinnvolle Schritt.
- „Nachricht an den Kunden“ in der Meldung schickt ihm eine Rückfrage, er antwortet im Fenster seiner Meldung. Das braucht den Client
  ab 0.5.0. Ältere zeigen die Frage nicht an, dann steht sie im Leitstand weiter als „noch nicht beim Kunden“.
- Ab Client 0.6.0 geht bei einer Rückfrage unten rechts ein kleines Fenster mit Frage und Antwortfeld auf, ohne die Tastatur zu
  übernehmen, und nach einem Neustart noch einmal, solange die Antwort fehlt. „Ganze Meldung öffnen“ zeigt den Verlauf.
- „Beim Kunden angekommen“ heißt: auf seinem PC gespeichert und angezeigt, nicht gelesen. Der Kunde kann erst nach einer Rückfrage
  schreiben, und nur, solange die Meldung offen ist. Eine Antwort löst Ton und Hinweis aus, keinen Anruf und keine E-Mail.
- Termine von heute stehen auf der Übersicht. Im Leitstand und an der Glocke erscheinen sie, wenn sie gleich beginnen, eine Viertelstunde vorher mit Ton. Vergangene bleiben eine Woche stehen, bis sie abgehakt sind.
- Auf Wunsch liest der Kunde den Termin als Hinweis in seiner Meldung. Damit gilt sie als gesehen und ein zugesagter Rückruf
  als eingelöst. Auch eine Absage steht dann dort. „Worum geht es“ und die Notiz sieht er nie.
- Termine bleiben ein Jahr (`Loeschfristen:Termin`). In die Datei für Outlook kommen Kunde, Titel und Notiz, nie der Meldungstext.
- Wiederkehrende Termine legt der Dienst 400 Tage im Voraus an. Am 31. beginnende fallen in kurzen Monaten auf den letzten Tag.
  Liegt einer auf einem freien Tag, rückt er auf Wunsch auf den nächsten Arbeitstag, und fällt aus, wenn der nächste der Reihe
  dann schon dran wäre. Spätere Änderungen an Servicezeiten und Urlaub verschieben bereits angelegte Termine nicht.
- „Diesen und alle folgenden“ ändert auch später einzeln Angepasste. Einzeln Abgesagte bleiben abgesagt, solange Tag und Rhythmus gleich bleiben.
- Die Datei für workDiary passt zum Import „Projektzeiten“. Jede Zeit trägt eine feste Kennung, zweimal eingelesen entsteht nichts
  doppelt. Fehlt eine Uhrzeit, schlägt der Dienst den nächsten freien Platz ab Beginn der Servicezeit vor und trägt ihn beim
  Herunterladen ein. Als abgerechnet gelten die Zeiten erst nach „Als abgerechnet markieren“.
- Der Suchbegriff steht verschlüsselt in einem Cookie und nicht in der Adresse, damit er nicht im Protokoll des Webservers landet.
- Den Stand der Sicherung liest der Dienst am Zeitstempel von `letzte-sicherung` neben der Datenbank ab. Das Skript
  `betrieb/sendhelp-tresor` setzt ihn nach jeder geprüften Sicherung.
- Neue Meldungen erscheinen ohne Neuladen und mit Ton. Dafür liegt immer eine Anfrage an `/live` bis zu 25 Sekunden beim
  Dienst. Den Ton erlaubt der Browser erst nach dem ersten Klick auf der Seite.
- Es läuft höchstens eine Uhr. „Anrufen“ und „AnyDesk“ in der Meldung starten sie, „Erledigt“ trägt ihre Minuten ein, auch
  vom Empfänger aus. „Nur speichern“ lässt sie weiterlaufen, außer die Minuten wurden von Hand geändert.
- Selbst notierte Meldungen lösen keinen Anruf aus, der Kunde sieht sie nicht, und sie zählen nicht zur Reaktionszeit.
- Unter „Einfügen“ über der Notiz stehen auch Notizen erledigter Meldungen mit ähnlichem Problem, von allen Kunden. Verglichen werden
  die Wörter des Meldungstextes. Sie verschwinden mit der jeweiligen Meldung.
- Textbausteine gehören zu keinem Kunden und bleiben, wenn einer gelöscht wird. Kundennamen und Kennwörter gehören nicht hinein.
- Der Browser führt nur Skripte von diesem Server aus, fremde sperrt die Richtlinie (CSP). Außer Live-Ansicht, Ton, Strg+K, dem
  Einfügen von Textbausteinen und den Diagrammen geht alles auch ohne Skript. Unter jedem Diagramm stehen die Zahlen als Tabelle.

## Empfänger einrichten

`SendHelp-Setup-<Version>.exe` installiert nach `%LOCALAPPDATA%\Programs\SendHelp`, nur für den angemeldeten Benutzer und ohne
Administratorrechte. Ein laufendes SendHelp beendet es vorher, auch eines aus einem anderen Ordner.

Den Schlüssel gibt es auf der Webseite unter „Verwaltung“ bei „Empfänger einrichten“ oder mit `empfaenger-anlegen`. Er wird nur einmal
angezeigt. Beim ersten Start fragt SendHelp danach und nach der Adresse des Servers. Beides liegt dann über DPAPI verschlüsselt im Benutzerprofil.

- „Kann nicht arbeiten“ holt das Fenster nach vorn und klingelt, bis jemand antwortet.
- „Stört“ zeigt einen Hinweis mit kurzem Ton und erinnert einmal nach einer Stunde.
- „Frage“ erhöht nur die Zahl am Symbol.
- Links stehen alle offenen Meldungen, Unbeantwortetes und Dringendes zuerst. Rechts steht die gewählte mit Telefon, E-Mail, AnyDesk
  und Abgleichnummer. „Rückruf in“ und „Erledigt“ sind immer unten. Blau ist nur der nächste sinnvolle Schritt.
- „Chat“ zeigt das Gespräch mit Zustellstand, Enter sendet. Die Antwort des Kunden zeigt einen Hinweis mit kurzem Ton, ein Klick darauf
  öffnet die Meldung. Weiterschreiben oder „Antwort gelesen“ hakt sie ab. Angefangenes bleibt je Meldung stehen, bis das Programm endet,
  und wer gerade schreibt, wird auch von einer dringenden Meldung nicht weggeholt.
- „Computer“ zeigt alle technischen Angaben und das Bildschirmfoto. Hat der Kunde keine mitgeschickt, stammen sie aus seiner letzten
  früheren Meldung, erkennbar am Stand.
- „Mit Windows starten“ steht im Menü des Symbols (Rechtsklick) und gilt für den angemeldeten Benutzer. Das Setup schaltet es auf Wunsch
  gleich ein und trägt dabei die installierte Datei ein, auch wenn vorher eine andere eingetragen war.
- Neue Versionen sucht SendHelp beim Start und einmal am Tag auf GitHub. Eingespielt wird erst nach einem Klick auf „Update auf …
  einspielen“ im Menü des Symbols. Ein neues Setup ist dafür nicht nötig.
- Beim Deinstallieren bleibt die Verbindung zum Server gespeichert, außer man lässt sie auf Nachfrage mit löschen.
- Der Empfänger braucht auf dem Server mindestens Version 0.9.0.

Der AnyDesk-Knopf öffnet den Client, der auf diesem PC für `anydesk:`-Links eingetragen ist.

## Einstellungen des Dienstes

Sie stehen in `src/SendHelp.Server/appsettings.json`: Adresse, Pfad der Datenbank, Grenzwerte und
Servicezeiten. Ein relativer Pfad zählt ab dem Ordner des Programms. Die Servicezeiten
von dort gelten nur, bis auf der Webseite unter Verwaltung zum ersten Mal andere gespeichert werden. Feiertage zählen erst, wenn dort ein
Bundesland gewählt ist. Örtliche, etwa das Augsburger Friedensfest, trägt man als freien Tag ein. An freien Tagen ruft Dringendes nur bei
Kunden mit „Anruf nachts“ an.

## Anruf und E-Mail

Reagiert am PC niemand, ruft der Dienst bei „Ich kann nicht arbeiten“ nach 60 Sekunden an, danach noch zweimal im
Abstand von fünf Minuten, und schreibt dann eine E-Mail. Ist kein Empfänger verbunden, geht es sofort los.

| Taste | Wirkung |
|---|---|
| 1 | Gesehen |
| 2 | Rückruf in zehn Minuten |
| 3 | Ansage wiederholen |

Ohne Taste gilt der Anruf als unbeantwortet, auch wenn die Mailbox abnimmt. „Stört“ ergibt nach 75 Minuten eine
E-Mail. Ohne verbundenen Empfänger schreiben „Stört“ und „Frage“ sofort. Außerhalb der Servicezeiten schreibt auch
Dringendes nur eine E-Mail, außer nach `kunde-nachts <Name> ja`.

Gebraucht werden zwei Pakete aus Debian: `baresip-core` und `libttspico-utils` (aus `non-free`). Die Werte stehen in
`einstellungen.env`. Ohne sie bleibt der Teil aus.

Natürlicher klingt die Ansage mit [Piper](https://github.com/OHF-Voice/piper1-gpl) (GPL 3), das ebenfalls nur auf dem Server läuft. `Anruf__Piper`
nennt das Programm, `Anruf__Stimme` die Stimme, etwa `de_DE-thorsten-medium.onnx` aus den
[Piper-Stimmen](https://huggingface.co/rhasspy/piper-voices). Scheitert Piper oder braucht es länger als 15 Sekunden, spricht pico2wave. SendHelp startet Piper mit
`ORT_DISABLE_TELEMETRY=1`, weil die Bibliothek onnxruntime sonst Nutzungsdaten an Microsoft meldet. Wer Piper von Hand startet, setzt das selbst.

```bash
verwalten testanruf                    # ruft sofort an und zeigt das Ergebnis
verwalten testmail
verwalten kunde-ansage "Steuerbüro X" 4711  # Nummer statt Name in Ansage und E-Mail
```

Jeden Montag um 9:30 Uhr kommt ein Testanruf. Bleibt er ohne Taste, folgt eine E-Mail. `Anruf__Testtag=` schaltet
ihn ab.

## Auf dem Server

Vorlagen für einen Debian-Server liegen in `betrieb`. Sie gehen von `/srv/sendhelp` und einem Benutzer `sendhelp` aus, beides ist anzupassen.
In dem Ordner liegen `programm`, `daten`, `einstellungen.env` (Vorlage: `einstellungen.env.beispiel`) und `verwalten`. .NET bringt das
Programm selbst mit; Updates von .NET kommen deshalb nur mit einem neuen Paket auf den Server.

Das Paket `sendhelp-server-<Version>-linux-x64.tar.gz` steht bei jedem [Release](https://github.com/Daniel-Jorg-Schuppelius/SendHelp/releases).
Es enthält `programm` und die Vorlagen aus `betrieb`.

```bash
systemctl status sendhelp
journalctl -u sendhelp
runuser -u sendhelp -- /srv/sendhelp/verwalten betreuer-anlegen "Daniel"
```

Eine neue Version erweitert die Datenbank beim ersten Start. Ältere Programme öffnen sie danach nicht mehr, deshalb gehört vor jedes Update
eine Sicherung.

### Verschlüsselter Bereich

`daten` und `einstellungen.env` liegen in `tresor.img`, einem mit LUKS verschlüsselten Bereich von zum Beispiel 20 GB. Der Server
öffnet ihn beim Start selbst (`sendhelp-tresor.service`). Der Schlüssel hat zwei Hälften:
eine in `/etc/sendhelp` auf dem Server, die andere auf der Synology. Ist die Synology nicht erreichbar, wartet der
Dienst auf sie.

```bash
sendhelp-tresor auslagern nas.example.org:/volume1/sendhelp   # Hälfte auf die Synology bringen
sendhelp-tresor notschluessel                                   # Ersatz zum Ausdrucken
```

Geht eine Hälfte verloren und gibt es keinen Notschlüssel auf Papier, sind Daten **und** Sicherungen weg.

### Sicherung

Jede Nacht um 23:30 Uhr (`sendhelp-sicherung.timer`) gehen Datenbank und Einstellungen verschlüsselt auf die Synology,
in `/volume1/sendhelp/sicherung`. Jede Sicherung wird zurückgelesen und verglichen, Stände älter als 14 Tage
verschwinden danach. Scheitert eine, kommt eine E-Mail an `Mail__An`.

```bash
systemctl start sendhelp-sicherung          # jetzt sichern
sendhelp-tresor sicherungen
sendhelp-tresor wiederherstellen <Name>     # nur die Datenbank; die vorherige bleibt 14 Tage daneben liegen
```

Ist der Server verloren, reicht auf jedem Linux der Notschlüssel (gpg fragt danach, mit den Bindestrichen eingeben):

```bash
gpg -d sendhelp-<Datum>.tar.gpg | tar -x
```

### Löschfristen

| Was | Wann |
|---|---|
| Bildschirmfoto | sofort beim Erledigen, spätestens 90 Tage nach dem Eingang |
| Diagnose | 30 Tage nach „erledigt“, spätestens 90 Tage nach dem Eingang |
| Meldung mit Verlauf | 365 Tage nach dem letzten Statuswechsel, auch wenn sie noch offen ist |
| Zugriffsprotokoll mit IP-Adressen | spätestens nach 30 Tagen, nie in den Sicherungen |
| Arbeitsplatz (Rechner- und Benutzername) | 365 Tage nach der letzten Verbindung, sobald es keine Meldung mehr von ihm gibt |

Der Dienst löscht stündlich und überschreibt das Gelöschte in der Datei. Die Fristen stehen unter `Loeschfristen` in
den Einstellungen. Ein so gelöschter Arbeitsplatz meldet sich nicht selbst neu an: deinstallieren und mit neuem
Kundencode installieren. Kunden verschwinden nur mit `kunde-loeschen`. In den
Sicherungen bleibt Gelöschtes noch bis zu 14 Tage länger.

### Zugriffsprotokoll

Der Dienst schreibt jede Anfrage mit Zeit, IP-Adresse des Besuchers, Methode, Pfad und Ergebnis nach
`daten/protokoll/zugriff-<Tag>.log`. Angaben nach dem Fragezeichen fehlen absichtlich. Hinter einem Proxy steht dort nur dann
die echte Adresse, wenn er in `VertrauteProxys` eingetragen ist. Die Frist steht unter `Loeschfristen:Zugriff`. Ab 100 MB am
Tag schreibt der Dienst nicht weiter und warnt im Journal. Ansehen lässt es sich auf der Webseite unter Verwaltung, „Zugriffe“.
Sie zeigt nur an und löscht nichts.

```bash
grep -h ' 203.0.113.7 ' daten/protokoll/*.log                # Was hat diese Adresse gemacht?
grep -hiE ' POST /anmelden (200|429)$' daten/protokoll/*.log   # Fehlgeschlagene Anmeldungen, bei Erfolg steht dort 302
```

## Vor dem Betrieb

- Davor gehört ein Reverse-Proxy mit HTTPS. Er muss `X-Forwarded-For` und `X-Forwarded-Proto` setzen und Anfragen
  bis 10 MB durchlassen. Steht er auf einem anderen Rechner, gehört seine Adresse in `VertrauteProxys`, sonst
  zählen alle Besucher als einer.

## Lizenz

[Apache 2.0](LICENSE)
