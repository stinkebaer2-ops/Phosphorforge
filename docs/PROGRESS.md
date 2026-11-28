# PhosphorForge – Fortschritt

Stand-Datei für nahtloses Weiterarbeiten. Abgehakt = funktioniert wirklich, Build + Tests grün.

**Aktueller Meilenstein:** M2 (als Nächstes)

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
- [ ] **M2 Audio-Engine + Kreis + einfacher Scope** → Ton hörbar, Kreis sichtbar
  - Lock-free Command-Queue + SPSC-Scope-Ring, SmoothedParam, WASAPI-Ausgabe, Gerätewahl,
    Kreis-Shape, Phasen-Akkumulator (float64), DC-Blocker/Limiter/Volume, einfacher Scope
- [ ] **M3 Phosphor-Renderer** → Glow + Nachleuchten, 60 FPS
  - HDR-Akkumulation, Geschwindigkeits-Intensität, Persistence, Bloom, Tonemap, Look-Presets, CRT
- [ ] **M4 Shape-Engine** – alle Primitive, Formel-Shape (NCalc, gecacht), Multi-Shape-Szenen,
      Transform, Trace, Gewichtung, Bogenlängen-Abtastung, Pfad-Optimierung, Ecken-Verweilen, Oversampling
- [ ] **M5** Text (eigener Single-Stroke-Font), SVG-Import, Freihand
- [ ] **M6** 3D-Meshes (8 eingebaut) + OBJ-Import, Kanten-Deduplizierung, Zug-Optimierung
- [ ] **M7** Synth: MIDI, PC-Tastatur (QWERTZ), Klick-Klaviatur, 8 Stimmen, ADSR, Glide, Unisono, Drone
- [ ] **M8** Modulation: 4+ LFOs, Matrix, 8 Makros, MIDI-Learn, Kontextmenü an jedem Regler
- [ ] **M9** Effektkette pro Shape + Master, Drag & Drop, Bypass
- [ ] **M10** Timeline, Automation (linear/ease/step), Piano-Roll, Transport, Metronom
- [ ] **M11** Projekte (.pfproj), Presets (.pfpreset), Preset-Browser, Autosave, Undo/Redo komplett
- [ ] **M12** Export WAV/FLAC/MP4 (ffmpeg), Echtzeit-Aufnahme, Audio-Import
- [ ] **M13** UI-Feinschliff, Willkommensbildschirm, DE/EN, Shortcuts (F1), Vollbild (F11)
- [ ] **M14** 20 Presets + 3 Demo-Projekte
- [ ] **M15** Performance, Stresstests, Fehlerbehandlung, Golden-Tests
- [ ] **M16** Installer, Icon, Doku, Release-Build

## Log
- 2026-11-28: Spezifikation gelesen, ARCHITECTURE.md + PROGRESS.md angelegt, M1 begonnen.
- 2026-11-28: M1 abgeschlossen (Build Release 0 Warnungen, 13 Tests grün). App-Start nur auf Windows prüfbar.
