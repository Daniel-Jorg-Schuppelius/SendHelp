# SendHelp

Das Windows-Programm des Betreuers zu [GetHelp](https://github.com/Daniel-Jorg-Schuppelius/GetHelp): Es sitzt im Infobereich, meldet Störungen von
Kunden sofort und zeigt Chat und Computerangaben dazu.

Der Dienst und die Webübersicht liegen in [SendHelpWeb](https://github.com/Daniel-Jorg-Schuppelius/SendHelpWeb), dort steht auch das
[Konzept](https://github.com/Daniel-Jorg-Schuppelius/SendHelpWeb/blob/main/KONZEPT.md).

| Ordner | Inhalt |
|---|---|
| `src/SendHelp.Empfaenger` | Das Programm |
| `bibliotheken` | Submodule: [netDesktopClasses](https://github.com/DSchuppelius/netDesktopClasses) (Oberfläche, Updates) und [netSendHelpClasses](https://github.com/Daniel-Jorg-Schuppelius/netSendHelpClasses) (Chat, Computerangaben, Schnittstelle) |
| `installer` | Setup |
| `tests` | Das Programm wird gegen den echten Dienst aus SendHelpWeb geprüft |

## Bauen

Gebraucht werden Windows und das .NET-10-SDK. Das Programm baut für sich allein, die Bibliotheken kommen als Submodule mit:

```powershell
git clone --recurse-submodules https://github.com/Daniel-Jorg-Schuppelius/SendHelp
cd SendHelp
dotnet run --project src/SendHelp.Empfaenger
```

Für die Tests und die Projektmappe gehört SendHelpWeb in den Ordner daneben:

```powershell
git clone https://github.com/Daniel-Jorg-Schuppelius/SendHelpWeb ../SendHelpWeb
dotnet test
```

Einen neuen Stand der Bibliotheken übernimmt `git submodule update --remote`, danach testen und einchecken. Bis dahin bleibt der bisherige.

## Release

Ein Tag wie `v0.16.0` testet und baut auf GitHub und legt einen Entwurf für das Release an. Das Tag bestimmt
die Version, der Server für die Tests kommt aus dem Zweig `main` von SendHelpWeb. Schlägt ein Test fehl, entsteht kein Entwurf. Danach fehlt nur noch die signierte Datei vom eigenen PC:

1. `./bauen.ps1` ausführen.
2. Den Entwurf auf GitHub bearbeiten, `SendHelp-Setup-<Version>.exe` und `SendHelp.exe` aus `ausgabe` dazulegen und veröffentlichen.

| Datei | Inhalt |
|---|---|
| `SendHelp-Setup-<Version>.exe` | Installer für den PC des Betreuers |
| `SendHelp.exe` | Dasselbe Programm einzeln. Daraus aktualisieren sich installierte SendHelp, es läuft auch ohne Installation |

Der Signaturschlüssel liegt absichtlich nicht bei GitHub. SendHelp und GetHelp nehmen nur Updates an, die mit demselben Schlüssel signiert
sind wie das laufende Programm. Wer nur das GitHub-Konto hat, kann deshalb nichts verteilen. Geht der Schlüssel verloren, muss die nächste
Version überall von Hand installiert werden. Unter Actions lässt sich der Ablauf auch von Hand starten, dann entsteht kein Release.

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

Der Knopf für die Fernwartung öffnet AnyDesk oder TeamViewer, je nachdem, was beim Kunden läuft. Hat er mehreres, fragt SendHelp nach.

## Lizenz

[Apache 2.0](LICENSE)
