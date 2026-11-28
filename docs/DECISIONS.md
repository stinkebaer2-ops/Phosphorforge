# Entscheidungen

Getroffene Entscheidungen mit Begründung, damit sie später nachvollziehbar sind.

## D1 – Zielframeworks: Core/Audio/Rendering `net10.0`, nur App `net10.0-windows`
Die Spezifikation nennt `net10.0-windows`. Die App (WPF) zielt darauf. Die Bibliotheken bleiben
plattformneutral, weil sie nichts Windows-Spezifisches brauchen (NAudio-Teilpakete sind
netstandard2.0, SkiaSharp ist plattformübergreifend). Vorteil: Tests laufen auch auf Linux-CI,
und die Trennung „Core kennt kein UI/Audio-API“ wird vom Compiler erzwungen.

## D2 – `EnableWindowsTargeting=true` zentral
Damit die WPF-App auch auf Nicht-Windows-Rechnern (CI, Cloud) kompiliert. Unter Windows ohne Wirkung.

## D3 – Central Package Management, bewusst gepinnte Versionen
`Directory.Packages.props` hält alle Versionen. Gepinnt auf bewährte Stände (NAudio 2.2.1,
SkiaSharp 3.119.x, xUnit 2.9.3), deren API stabil und gut dokumentiert ist.

## D4 – FluentAssertions 7.2.0 statt 8.x
Ab Version 8 ist FluentAssertions für kommerzielle Nutzung lizenzpflichtig. 7.2.0 ist die letzte
Apache-2.0-Version und deckt alles ab, was wir brauchen.

## D5 – NAudio über Teilpakete
`NAudio.Core`, `NAudio.Wasapi`, `NAudio.Midi` (später `NAudio.Asio`) statt des Meta-Pakets `NAudio`,
das WinForms mitbringt. Schlanker und passt zu D1.

## D6 – Kein Serilog-Enricher-Paket
Thread-IDs u. Ä. sind im Log nicht nötig; jedes zusätzliche Paket kostet Platz (wenig Speicher auf C:).

## D7 – Timeline ein-/ausklappen per Strg+T
Die Spezifikation nennt kein Kürzel dafür; Strg+T ist frei und naheliegend. Wird in der F1-Übersicht gelistet.
