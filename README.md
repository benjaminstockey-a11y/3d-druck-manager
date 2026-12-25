# 3D-Druck-Manager

Windows-Programm für die eigene 3D-Druck-Sammlung (Anycubic Kobra X, Anycubic Slicer Next):

- übernimmt neue 3D-Dateien automatisch in die Sammlung – aus *Downloads* (auch ZIPs) und von Desktop, Dokumente, 3D-Objekte, Bilder (mit Unterordnern, in den Einstellungen änderbar); Doppelte werden aussortiert, erneut am selben Ort gespeicherte Dateien aktualisieren die vorhandene
- neue Dateien bekommen lesbare Namen (ohne „+“ und „_“)
- bündelt zusammengehörige Dateien zu Projekten, Vorschaubild je Datei
- Gewicht/Druckzeit: im Hintergrund automatisch mit dem echten Anycubic Slicer Next (Kommandozeile, Kobra-X-Vorlage + vorgeschlagenes Profil) geslict; vorher geschätzt
- Gewicht/Druckzeit (vom Slicer oder geschätzt), Kosten und Verkaufspreis (Arbeitszeit auf alle Teile eines Drucks verteilt)
- öffnet Dateien im Slicer – auf Wunsch als 3MF mit Kobra-X-Vorlage und Profil (Standard, Fein, Stabil, Schnell, Stützen)

- Filament-Lager: Sorten mit vollen Rollen, Restgewicht, Mindestbestand, Preis, mehrere Shops je Sorte mit Preis (in der Liste nur Name und Preis, ★ = günstigster, Adresse dahinter), Gewicht der leeren Rolle + „Gewogen“ zum Ermitteln des Rests; „Gedruckt – Filament abziehen“; Etikett-Fotos per QR-Code vom Handy (eigener Google-Server in `server/Code.gs`, Handy-Seite in `docs/handy`, Google-Texterkennung über Drive) oder aus einem Ordner (Windows-Texterkennung)
- Ersatzteile & Zubehör (Kobra X, Kobra 3 V2, Zubehör) mit Anzahl, Mindestbestand, Preis, Shop-Link
- Assistent: bereitet Aufträge aus der Warteschlange für den Slicer vor. Liest die geladenen Filamente von Kobra X und Kobra 3 aus dem letzten Abgleich des Slicers (`AnycubicSlicerNext.conf`, nur lesend), lässt sie vor jedem Slicen bestätigen, schlägt Drucker, Filament und Einstellungen nach festen Regeln vor (Drucker, Filament und Profil je Modell änderbar), baut die Projekte aus den Anycubic-Profilen und slict sie ohne Fenster
- Abhaken im Assistenten: „✓ Gedruckt“ zieht Filament ab, schreibt die Historie und kürzt die Warteschlange; „✗ Hat nicht geklappt“ bucht nur den Verbrauch. Gute Einstellungen merkt sich das Programm je Modell
- Fertigstellung im Angebot: Vorschlag aus Warteschlange, Druckzeiten, Druckstunden am Tag und Puffer (Einstellungen), im Angebot änderbar

## Aufbau
- C# / WinForms, .NET Framework 4.x, gebaut mit dem in Windows enthaltenen `csc.exe` (`bauen.cmd`)
- `src/Bibliothek.cs` – Sammlung, Index, Projekte, Downloads-Überwachung
- `src/Analyse3D.cs` – Vorschaubilder, Gewicht/Druckzeit aus 3MF/G-Code/STL/OBJ
- `src/Slicer.cs` – Slicer finden, 3MF mit Profil bauen
- `src/SlicerProfile.cs` – geladene Filamente und Druckprofile des Slicers lesen, Projekteinstellungen zusammensetzen
- `src/Assistent.cs`, `src/AssistentAnsicht.cs` – Regeln, Projektbau, Slicen und Oberfläche des Assistenten
- `src/Abschluss.cs` – Druck abhaken, bewährte Einstellungen, Liefertermin
- `src/Updater.cs` – Auto-Update über GitHub-Releases
- Daten: `%APPDATA%\3D-Druck-Manager`, Programm: `%LOCALAPPDATA%\Programs\3D-Druck-Manager`

## Bauen (lokal)
`Programm bauen und installieren.bat` doppelklicken – baut und installiert/aktualisiert.

## Update veröffentlichen
Neue Versionsnummer in `VERSION`, auf `main` pushen. GitHub Actions baut die .exe und legt das Release `vX.Y.Z` an.
Mit Bindestrich (`1.2.0-test1`) ist es eine Testversion (nur mit „Testversionen erhalten“ in den Einstellungen).
