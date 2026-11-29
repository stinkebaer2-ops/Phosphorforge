# PhosphorForge – Fortschritt

Stand-Datei für nahtloses Weiterarbeiten. Abgehakt = funktioniert wirklich, Build + Tests grün.

**Aktueller Meilenstein:** alle Meilensteine M1–M16 abgeschlossen; offen ist nur die Prüfung auf Windows (siehe „Auf Windows prüfen“)

## Verifikations-Hinweis
Entwickelt wird in einer Linux-Cloud-Umgebung (.NET 10 SDK, `EnableWindowsTargeting`).
`dotnet build` und `dotnet test` (Core/Audio/Rendering) laufen dort. **Nicht** dort prüfbar:
Start der WPF-App, Audio-Ausgabe über WASAPI, MIDI-Geräte, GPU-Rendering, Inno Setup.
Diese Punkte sind pro Meilenstein unter „Auf Windows prüfen“ gelistet.

## Meilensteine

- [x] **M1 Gerüst** – Solution, DI, Logging, Git, build.ps1 → App startet, leeres Fenster, Tests laufen
  - [x] Solution + 4 Projekte + Testprojekt, Directory.Build.props (Version zentral)
  - [x] DI-Bootstrap, Serilog-Datei-Log, globale Exception-Handler
  - [x] Dunkles Hauptfenster mit Layout-Platzhaltern (Panels) – leer, aber echt
  - [x] build/build.ps1, .gitignore, erster Commit
  - Verifiziert (Linux): `dotnet build -c Release` 0 Warnungen, `dotnet test` 13/13 grün
  - **Auf Windows prüfen:** `build\build.ps1`, App startet mit dunklem Fenster, Log unter `%APPDATA%\PhosphorForge\logs`
- [x] **M2 Audio-Engine + Kreis + einfacher Scope** → Ton hörbar, Kreis sichtbar
  - [x] Lock-free MPSC-Command-Queue + SPSC-Scope-Ring, SmoothedValue, Phase in float64
  - [x] SignalEngine: Kreis, Größe, Frequenz, Gate, DC-Blocker, Soft-Clip, Volume, Swap/Invert, Mono-Check, Meter, CPU-Last
  - [x] WASAPI Shared/Exclusive, Gerätewahl, MMCSS „Pro Audio“, Wiederanlauf bei Geräteverlust/Standardwechsel
  - [x] Einfacher Scope (SkiaSharp → WriteableBitmap, Bildschirm-synchron), Regler im Inspector, Leertaste = Play/Stopp
  - Verifiziert (Linux): Build 0 Warnungen, 41 Tests grün (u. a. Kreisradius, Frequenz, keine Sprünge, 0 Byte Allokation im Render)
  - **Auf Windows prüfen:** Play drücken → Ton hörbar + grüner Kreis; Gerät abstecken → kein Absturz, Neustart; Exklusiv-Modus
- [x] **M3 Phosphor-Renderer** → Glow + Nachleuchten, 60 FPS
  - [x] HDR-Akkumulation, Helligkeit ∝ 1/Geschwindigkeit, Strahl über Frame-Grenzen durchgehend
  - [x] Exponentielles Nachleuchten, Bloom-Pyramide, Tonemapping mit Kern-Überstrahlung
  - [x] Looks: P31-Grün, Bernstein, Blau, Weiß, Retro-Vektor, Neon-Pink, eigene Farbe (Akzentfarbe der UI folgt)
  - [x] Regler: Intensität, Strahlbreite, Glow, Nachleuchten, Zoom, Raster, CRT (Krümmung, Rauschen, Zeilen), Qualität
  - [x] Automatische Qualitätsanpassung, FPS-/ms-Anzeige, einfacher Modus als Fallback
  - Verifiziert (Linux): 50 Tests grün. Messung hier (4 geteilte Kerne, 1200×1000, 192 kHz-Lissajous): ~25 ms/Frame bei voller Auflösung → Auto-Qualität greift; auf einem Desktop deutlich schneller erwartet
  - **Auf Windows prüfen:** Kreis leuchtet mit Glow und Nachleuchten, FPS-Anzeige ≈ 60 (Monitor-Hz)
- [x] **M4 Shape-Engine**
  - [x] 13 Primitive: Kreis, Ellipse, Linie, Rechteck, Vieleck, Stern, Spirale, Herz, Unendlich, Lissajous, Rosenkurve, Spirograph innen/außen
  - [x] Formel-Shape x(t), y(t): NCalc-Syntaxbaum → eigener LINQ-Compiler → Delegate, gecacht, Fehler mit Position, nie Absturz
  - [x] Transform (Position, Rotation, Skalierung, Scherung), Zeichnen ab/bis, Gewichtung, Multi-Shape-Szenen
  - [x] Bogenlängen-Abtastung, Pfad-Optimierung (Nearest-Neighbor + 2-opt mit Umkehr), Blanking, Ecken-Verweilen
  - [x] Oversampling 1x/2x/4x mit Halbband-Dezimation, weiche Überblendung bei Szenenwechsel
  - [x] App: Shape-Liste (hinzufügen, duplizieren, löschen, sortieren, aktiv), Inspector mit allen Parametern, Formelfehler live
  - Verifiziert (Linux): 132 Tests grün, 0 Byte Allokation auch mit Live-Formel und 4x Oversampling
  - **Auf Windows prüfen:** Shapes hinzufügen/ändern ohne Knackser, Formelfehler wird rot markiert
- [x] **M5 Text, SVG-Import, Freihand**
  - [x] Eigene Single-Stroke-Schrift „PhosphorStroke“ (A–Z, a–z, Umlaute, ß, Ziffern, Satzzeichen), Text-Shape mit Ausrichtung, Zeichen-/Zeilenabstand, mehrzeilig
  - [x] Laufschrift (Marquee) mit Fensterbreite und Tempo
  - [x] SVG-Import: path (alle Befehle inkl. Bögen), rect/circle/ellipse/line/polyline/polygon, verschachtelte Transformationen, Normalisierung; Dialog „SVG importieren…“
  - [x] Freihand-Zeichnen direkt auf dem Scope (Modus „✎ Zeichnen“), geglättet, mehrere Striche
  - Verifiziert (Linux): Build 0 Warnungen, 155 Tests grün
  - **Auf Windows prüfen:** Text-Shape tippen (Enter = neue Zeile), SVG laden, auf dem Scope zeichnen
- [x] **M6 3D-Meshes + OBJ-Import**
  - [x] 8 eingebaute Körper: Würfel, Tetraeder, Oktaeder, Dodekaeder, Ikosaeder, Kugel, Torus, Zylinder
  - [x] Drehung X/Y/Z, Dauerrotation in °/s, Perspektive, Größe – live pro Sample, ohne Neukompilieren
  - [x] Kanten-Deduplizierung + Kanten-Filter (ebene Dreiecksdiagonalen weg), Zug-Optimierung über Euler-Wege (minimale Sprungzahl)
  - [x] OBJ-Import (v, f mit v/vt/vn, negative Indizes, l), robust gegen kaputte Zeilen; „Importieren…“ für SVG und OBJ
  - [x] Auswahllisten im Inspector für Körper, Ausrichtung, Ja/Nein-Parameter
  - Verifiziert (Linux): Build 0 Warnungen, 180 Tests grün (u. a. jede Kante genau einmal, Würfel = 4 Züge, 0 Byte Allokation beim Drehen)
  - **Auf Windows prüfen:** 3D-Körper drehen sich flüssig, OBJ-Datei laden, Auswahllisten funktionieren
- [x] **M7 Synth**
  - [x] 8 Stimmen (einstellbar 1–8, 1 = Mono/Legato), ADSR, Glide (auch nur legato), Unisono 1–4 mit Verstimmung, Anschlagdynamik
  - [x] Pitch-Bend (Bereich einstellbar), Haltepedal, „Alle Noten aus“; Dauerton (Drone) als eigene Quelle
  - [x] Mischen als Summe oder Zeitscheiben; Formeln bekommen note, velocity, env, freq der jeweiligen Stimme
  - [x] MIDI-Eingang (Gerät + Kanal wählbar, neu einlesen), PC-Tastatur (QWERTZ, Bild auf/ab = Oktave), Klick-Klaviatur mit Glissando und Anzeige aller klingenden Noten
  - Verifiziert (Linux): Build 0 Warnungen, 199 Tests grün (u. a. 440 Hz exakt, Stimmenklau, Legato, Haltepedal, 0 Byte Allokation mit 8 Stimmen × 4 Unisono × 4x Oversampling)
  - **Auf Windows prüfen:** Tastatur Y–M spielt Töne, Klaviatur klicken, MIDI-Keyboard anschließen und auswählen, Dauerton aus/an
- [x] **M8 Modulation**
  - [x] 4 LFOs (7 Wellenformen, 0,01–50 Hz, Phase, bi-/unipolar, Neustart), 8 benennbare Makros, Modrad (CC1)
  - [x] Modulationsmatrix: Quellen LFO/Makro/Modrad/Anschlag/Hüllkurve/Key-Track/Pitch-Bend → Tonhöhe, Größe, Lautstärke, Gesamtbild (X/Y/Drehen/Skalieren), jeder Shape-Parameter
  - [x] Transform-Ziele live im Audio-Thread, Form-Parameter per Neuberechnung (~30 Hz) auf einer Kopie
  - [x] Kontextmenü an jedem Regler: Standardwert, MIDI-Learn, Zuordnung entfernen, „Modulieren mit …“; Liste der MIDI-Zuordnungen
  - Verifiziert (Linux): Build 0 Warnungen, 215 Tests grün (u. a. LFO-Tempo exakt, Makro → Oktave, Shape-Drehung um den Mittelpunkt, 0 Byte Allokation mit Modulation)
  - **Auf Windows prüfen:** Rechtsklick auf Regler, „Modulieren mit LFO 1“, MIDI-Learn mit einem Drehregler, Reiter „Modulation“ unten
- [x] **M9 Effekte**
  - [x] 10 Effekte: Drehen, Wirbel, Welle, Kaleidoskop, Spiegeln/Falten, Raster, Sättigung/Wavefolder, Zittern, Tiefpass, Echo (mit Drehung je Echo)
  - [x] Kette pro Shape (relativ zum Shape-Mittelpunkt, mit Oversampling) und Master-Kette (Ausgaberate, Zustände bleiben beim Neubau erhalten)
  - [x] Bypass je Effekt, Umsortieren per Drag & Drop am Griff ⠿ oder mit ↑/↓, Löschen; Doppelklick/Kontextmenü setzt Parameter zurück
  - Verifiziert (Linux): Build 0 Warnungen, 225 Tests grün (u. a. Reihenfolge, Echo-Zeit exakt, Puffer-Übernahme, Kaleidoskop-Kopien, 0 Byte Allokation)
  - **Auf Windows prüfen:** Effekt hinzufügen, per Drag & Drop umsortieren, Bypass hörbar/sichtbar, Echo knackt nicht beim Drehen am Regler
- [x] **M10 Timeline**
  - [x] Transport in der Kopfleiste: ⏮ Anfang, ▶/⏸ (Leertaste), ⏹ Stopp, Position Takt.Schlag, BPM, Loop, Metronom; Audio-Knopf heißt jetzt „Audio an/aus“
  - [x] Lineal: Klick setzt den Abspielkopf, Umschalt+Ziehen setzt den Loop-Bereich; Strg+Mausrad Zoom, Umschalt+Mausrad scrollen, Scrollleiste, Ansicht folgt dem Abspielkopf
  - [x] Piano-Roll: Noten setzen/verschieben/verlängern/löschen, Raster (Takt bis 1/32, Triolen, frei), Vorhören beim Setzen
  - [x] Noten laufen sample-genau im Audio-Thread über den Synth (Polyphonie, Hüllkurven, Glide wie beim Live-Spiel)
  - [x] Automationsspuren für jeden Shape-Parameter, Makros 1–8 (damit alles Modulierbare), Dauerton-Frequenz, Bildgröße, Lautstärke; Kurven linear/weich/Stufe (Doppelklick auf Punkt)
  - [x] Metronom-Klick (Taktanfang höher), Lautstärke einstellbar, Stück-Ende ohne Loop hält an
  - Verifiziert (Linux): Build 0 Warnungen, 235 Tests grün (u. a. Kurvenformen, Notenzeitpunkte bei 120 BPM, Loop schlägt Noten neu an, Seek startet keine halben Noten, Metronom 1 Klick pro Schlag, Transport-Befehle der Engine)
  - **Auf Windows prüfen:** Noten zeichnen und abspielen (Leertaste), Loop per Umschalt+Ziehen im Lineal, Automationsspur „Stern: Zacken“ zeichnen und Regler mitlaufen sehen, Metronom hörbar
- [x] **M11 Projekte, Presets, Undo/Redo**
  - [x] Projektdatei .pfproj: ZIP mit `project.json` (Formatversion, Migrationskette) und `assets/` für große eingebettete Daten (SVG, OBJ, Freihand); speichert Szene, Signal, Synth, Modulation (LFOs, Makros, Matrix, MIDI-Zuordnungen), Master-Effekte, Look, Timeline
  - [x] Menü Datei (Neu, Öffnen, Zuletzt geöffnet, Speichern, Speichern unter, Presets speichern, Beenden) und Bearbeiten (Rückgängig/Wiederholen mit Beschreibung); Strg+N/O/S/Umschalt+S/Z/Y; Titel mit * bei ungespeicherten Änderungen; Rückfrage beim Schließen
  - [x] Undo/Redo für alle Änderungen (Regler, Shapes, Effekte, Modulation, Timeline, MIDI) – ein Regler-Zug = ein Schritt
  - [x] Autosave alle 2 Minuten (nur bei Änderungen, im Hintergrund), Notfall-Sicherung bei Absturz, Wiederherstellung beim nächsten Start
  - [x] Presets .pfpreset (Shape oder ganze Szene), Preset-Browser im Reiter „PRESETS“: Kategorien, Suche, Favoriten ★, Anwenden per Doppelklick, eigene Presets speichern/löschen
  - Verifiziert (Linux): Build 0 Warnungen, 249 Tests grün (u. a. Speichern→Laden identisch, Assets im ZIP, unbekannte Typen mit Hinweis, neuere Formatversion abgelehnt, Migrationen, atomares Schreiben, Preset-Suche/Sortierung, Undo-Grenzen)
  - **Auf Windows prüfen:** Projekt speichern/öffnen, Strg+Z nach Reglerzug und nach „Shape löschen“, App per Task-Manager beenden → Wiederherstellung angeboten, Preset speichern und wieder anwenden, Menüfarben lesbar
- [x] **M12 Export, Aufnahme, Audio-Import**
  - [x] Export-Dialog (Datei → Exportieren…, Strg+E): WAV 16/24 Bit oder 32 Bit float, FLAC 16/24 Bit, Samplerate frei (8000–384000 Hz); Länge vorgeschlagen aus Timeline → Audiodatei → 10 s; Fortschrittsbalken, Abbrechen ohne halbe Dateien
  - [x] Offline-Rendering unabhängig vom Audiogerät (deterministisch, Automation und Modulation 120×/s, ohne Metronom/Loop)
  - [x] Eigener FLAC-Encoder und -Decoder (bit-genau mit ffmpeg gegengeprüft, MD5 stimmt)
  - [x] Video-Export MP4 (H.264 + AAC) über ffmpeg: 720p/1080p/1080×1080/1440p/4K, 30/60 fps, Phosphor-Look des Projekts; klare Anleitung, wenn ffmpeg fehlt; Pfad einstellbar und gespeichert
  - [x] Echtzeit-Aufnahme (● Aufnahme in der Transportleiste): WAV 32 Bit float, ohne Metronom-Klick, Schreiben im Hintergrund, verlorene Samples werden gemeldet
  - [x] Audiospur in der Timeline: WAV/MP3/FLAC importieren, „Anschauen“ (ersetzt das Signal) oder „Mischen“, Pegel, Versatz; die Datei wird im Projekt gespeichert
  - Verifiziert (Linux): Build 0 Warnungen, 273 Tests grün (u. a. Export-Längen, FLAC-Rundreise, Abbruch ohne Reste, Aufnahme = Ausgang ohne Klick, Audiospur gleich Datei, Video 1080p30 mit h264+aac per ffprobe)
  - **Auf Windows prüfen:** Export-Dialog (Audio + Video mit installiertem ffmpeg), MP3-Import (Media Foundation), Aufnahme starten/stoppen, Audiospur Anschauen/Mischen beim Abspielen
- [x] **M13 Oberfläche, Sprache, Startbildschirm**
  - [x] Deutsch/Englisch: alle Texte (Menüs, Regler, Shapes, Effekte, Meldungen, Fehlermeldungen beim Laden) über eine Übersetzungstabelle; Einstellung „Wie Windows / Deutsch / English“, wirkt nach Neustart
  - [x] Startbildschirm: Neues Projekt, Öffnen, zuletzt geöffnet, Demo-Projekte (als Vorlage, Original bleibt unverändert), „Beim Start anzeigen“
  - [x] F1 Tastenkürzel-Übersicht, F11 Vollbild (Esc beendet), Menü „Hilfe“ (Tastenkürzel, Startbildschirm, Über)
  - [x] Einstellungen (Strg+,): Sprache, Autosave-Abstand, ffmpeg-Pfad, Startbildschirm, Daten-Ordner öffnen, Layout zurücksetzen
  - [x] Gespeichertes Layout: Fensterposition/-größe/maximiert, Breite der Seitenleisten, Höhe und Sichtbarkeit der Timeline; zuletzt benutzte Audio- und MIDI-Geräte, MIDI-Kanal, Oktave
  - Verifiziert (Linux): Build 0 Warnungen, 277 Tests grün (u. a. jeder Text im Quelltext und in den Registern hat eine englische Übersetzung, keine verwaisten Einträge, Platzhalter und Zugriffstasten stimmen überein)
  - **Auf Windows prüfen:** Sprache auf English stellen und neu starten, Startbildschirm, F1/F11, Fenster verschieben → nach Neustart gleiche Position, Audio-Gerät bleibt gewählt
- [x] **M14** 20 Presets + 3 Demo-Projekte
  - [x] 20 Szenen-Presets (Animation, Geometrie, Formeln, 3D, Text, Klang) mit Beschreibung und Tags, alle Wunsch-Motive der Spezifikation
  - [x] Uhr mit echter Uhrzeit über neue Formelvariable `clock`
  - [x] 3 Demo-Projekte mit Noten, Wiederholung, Automation und Makros (Startbildschirm)
  - [x] Preset-Namen, Kategorien, Beschreibungen, Tags und Demo-Namen übersetzt
  - Verifiziert (Linux): Build 0 Warnungen, 302 Tests grün; alle Presets und Demos offline gerendert und als XY-Bild begutachtet
  - **Auf Windows prüfen:** Klang und Bild jedes Presets am echten Gerät
- [x] **M15** Performance, Stresstests, Fehlerbehandlung, Golden-Tests
  - [x] Lasttest nach Spezifikation (8 Stimmen, 10 Effekte, 96 kHz, Puffer 256) als Test und als „Hilfe → Leistungstest“ in der App
  - [x] Engine optimiert (schnelles sin/cos/tanh, geteilte 3D-Drehung): 26 % → ca. 20 % auf der Build-Maschine, 0 Allokationen, keine Aussetzer
  - [x] Golden-Tests: 8 Referenz-WAVs (Presets + Demo)
  - [x] Stresstests: Zufallsprojekte mit Extremwerten, NaN/∞-Formeln, Befehlsflut aus 4 Threads, schnelle Szenenwechsel
  - [x] Fehler im Audio-Thread → Stille + Protokoll statt Absturz; globale Fehlerbehandlung (seit M1) bleibt
  - Verifiziert (Linux): Build 0 Warnungen, 334 Tests grün
  - **Auf Windows prüfen:** „Hilfe → Leistungstest“ muss „Ziel erreicht“ (unter 15 %) melden
- [x] **M16** Installer, Icon, Doku, Release-Build
  - [x] Eigenes App-Icon (SVG, ICO 16–256 px, PNG), in der exe eingebettet
  - [x] build/publish.ps1: Tests → Single-File-exe (win-x64, ReadyToRun, self-contained) → Inno Setup → `dist/PhosphorForge-Setup-<Version>.exe`
  - [x] Installer: Startmenü, optionales Desktop-Symbol, Dateizuordnungen .pfproj/.pfpreset (Doppelklick öffnet bzw. übernimmt Presets), Deinstallation, Deutsch/Englisch
  - [x] Version zentral in Directory.Build.props (auch für den Installer)
  - [x] README.md, docs/USER_GUIDE.md (mit Tipps zu Tonhöhe, Flackern und Details), docs/ARCHITECTURE.md aktualisiert
  - Verifiziert (Linux): Build 0 Warnungen, Tests grün, `dotnet publish -r win-x64` (Single-File, ReadyToRun) erzeugt die exe samt presets/ und demos/; Handbuch-Formeln werden im Test kompiliert
  - **Auf Windows prüfen:** `build\publish.ps1` mit installiertem Inno Setup 6, Setup durchklicken, Doppelklick auf .pfproj/.pfpreset, Deinstallation

## Log
- 2026-11-28: Spezifikation gelesen, ARCHITECTURE.md + PROGRESS.md angelegt, M1 begonnen.
- 2026-11-28: M1 abgeschlossen (Build Release 0 Warnungen, 13 Tests grün). App-Start nur auf Windows prüfbar.
- 2026-11-28: M2 abgeschlossen (41 Tests grün). Ton/Scope nur auf Windows prüfbar.
- 2026-11-28: M3 abgeschlossen (50 Tests grün). FPS auf echter Hardware noch zu bestätigen.
- 2026-11-28: M4 abgeschlossen (132 Tests grün).
- 2026-11-28: M5 abgeschlossen (155 Tests grün).
- 2026-11-28: M6 abgeschlossen (180 Tests grün).
- 2026-11-28: M7 abgeschlossen (199 Tests grün).
- 2026-11-28: M8 abgeschlossen (215 Tests grün).
- 2026-11-28: M9 abgeschlossen (225 Tests grün).
- 2026-11-28: M10 abgeschlossen (235 Tests grün).
- 2026-11-28: M11 abgeschlossen (249 Tests grün).
- 2026-11-29: M12 abgeschlossen (273 Tests grün).
- 2026-11-29: M13 abgeschlossen (277 Tests grün).
- 2026-11-29: M14 abgeschlossen (302 Tests grün).
- 2026-11-29: M15 abgeschlossen (334 Tests grün).
- 2026-11-29: M16 abgeschlossen (342 Tests grün). Alle Meilensteine fertig; Windows-Prüfung steht aus.
