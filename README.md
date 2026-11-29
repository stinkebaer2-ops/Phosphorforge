# PhosphorForge

![PhosphorForge-Icon](assets/icon-256.png)

**PhosphorForge** ist ein Studio für Oszilloskop-Musik unter Windows. Der linke Kanal zeichnet die
X-Achse, der rechte die Y-Achse: Was du hörst, ist genau das Bild, das ein Oszilloskop im XY-Modus zeigt.
Formen, Text, 3D-Körper und Formeln werden zu Klang, und Noten, LFOs und Effekte bewegen das Bild.

## Funktionen

- **Echtzeit-Engine** mit WASAPI (geteilt oder exklusiv), bis 192 kHz, Oversampling 1×/2×/4×,
  DC-Blocker, Limiter und Mono-Check. Keine Speicheranforderung im Audio-Thread.
- **Phosphor-Scope** mit Glow, Nachleuchten, Bloom, CRT-Effekten und sechs Looks (oder eigener Farbe).
- **Shapes**: 13 Grundformen, Formeln `x(t)`, `y(t)` mit Live-Variablen (`time`, `note`, `lfo1` …, `clock`),
  Text in einer eigenen Strichschrift (auch als Laufschrift), SVG-Import, Freihand-Zeichnen,
  8 eingebaute 3D-Körper und OBJ-Import.
- **Synth**: 8 Stimmen, ADSR, Glide, Unisono, Pitch-Bend, MIDI-Eingang, PC-Tastatur und Klick-Klaviatur.
- **Modulation**: 4 LFOs, 8 Makros, Modulationsmatrix auf jeden Parameter, MIDI-Learn.
- **10 Effekte** je Shape und im Master: Drehen, Wirbel, Welle, Kaleidoskop, Spiegeln/Falten, Raster,
  Sättigung, Zittern, Tiefpass, Echo.
- **Timeline** mit Piano-Roll, Automationsspuren, Loop, Metronom und einer Audiospur zum Anschauen
  oder Mischen von WAV/MP3/FLAC.
- **Projekte** (`.pfproj`) mit Undo/Redo für alles, Autosave und Wiederherstellung nach Absturz.
- **20 Presets** und **3 Demo-Projekte**, Preset-Browser mit Kategorien, Suche und Favoriten.
- **Export** als WAV (16/24/32 Bit float) oder FLAC, offline und schneller als Echtzeit,
  Echtzeit-Aufnahme und **Video-Export** als MP4 über ffmpeg.
- Oberfläche auf **Deutsch und Englisch**.

## Installation

Lade `PhosphorForge-Setup-x.y.z.exe` herunter und starte es. Der Installer legt einen Startmenü-Eintrag
an, auf Wunsch ein Desktop-Symbol, und verknüpft `.pfproj`- und `.pfpreset`-Dateien mit PhosphorForge.
Die Deinstallation läuft über „Apps“ in den Windows-Einstellungen. Deine eigenen Presets und
Einstellungen unter `%APPDATA%\PhosphorForge` bleiben dabei erhalten.

Voraussetzungen: Windows 10 (1809) oder Windows 11, 64 Bit. .NET muss nicht installiert sein.
Für den Video-Export brauchst du [ffmpeg](https://ffmpeg.org/download.html) (Pfad in den Einstellungen).

**Erste Schritte** stehen im [Benutzerhandbuch](docs/USER_GUIDE.md).

## Selbst bauen

Voraussetzungen: [.NET 10 SDK](https://dotnet.microsoft.com/download), PowerShell 7 und für den Installer
[Inno Setup 6](https://jrsoftware.org/isdl.php).

```powershell
.\build\build.ps1          # Restore, Release-Build, Tests
.\build\publish.ps1        # Tests, Single-File-exe (win-x64, ReadyToRun) und Installer nach dist\
.\build\publish.ps1 -SkipInstaller   # nur dist\publish\PhosphorForge.exe
```

Die Versionsnummer steht zentral in `Directory.Build.props`.

Weitere Werkzeuge (C#-Datei-Apps, im Repo-Ordner ausführen):

```powershell
dotnet run build/PresetFactory.cs   # Presets und Demo-Projekte neu erzeugen
dotnet run build/IconFactory.cs     # App-Icon (SVG, ICO, PNG) neu erzeugen
```

## Projektaufbau

```
src/PhosphorForge.Core       Engine, Shapes, Synth, Modulation, Effekte, Timeline, Dateiformate (plattformunabhängig)
src/PhosphorForge.Audio      WASAPI-Ausgabe, MIDI, Audio-Import
src/PhosphorForge.Rendering  Phosphor-Scope, Video-Export
src/PhosphorForge.App        WPF-Oberfläche
tests/PhosphorForge.Tests    Unit-, Golden-, Stress- und Leistungstests
presets/, demos/             mitgelieferte Inhalte
installer/                   Inno-Setup-Skript
docs/                        Handbuch, Architektur, Entscheidungen, Fortschritt
```

Mehr zur inneren Arbeitsweise: [ARCHITECTURE.md](docs/ARCHITECTURE.md). Alle Design-Entscheidungen mit
Begründung: [DECISIONS.md](docs/DECISIONS.md).
