---
title: "Bewegung aufnehmen und erzeugen"
description: "Schätze Posen aus Videos, zeichne VMC auf, korrigiere rutschende Füße und erzeuge Übergänge per KI."
---

## Bewegung aus einem Video schätzen

Wähle ein Humanoid-Modell und gehe zum Frame für das Einfügen. Öffne im Anzeigemenü unter Hintergrund den Befehl zur Bewegungsschätzung aus Videos. Wähle ein AVI, MP4 oder MOV, in dem eine Person vollständig zu sehen ist. Die Modelle zur Posenschätzung sind im Installationspaket enthalten. Die App analysiert das Video lokal und schreibt ab dem aktuellen Frame bearbeitbare Knochen-Keyframes mit 30 fps.

## VMC-Bewegung aufnehmen

1. Lade auf demselben PC in Virtual Motion Capture und AvaAvaDance dasselbe VRM. Aktiviere die OSC-Bewegungsausgabe und verwende `127.0.0.1` und Port `39539` als Ziel.
2. Wähle den Avatar, öffne **Animation → VMC-Bewegung aufnehmen…** und starte und stoppe die Aufnahme.
3. Bestätige den Einfügeframe und füge die Aufnahme ein. Root-, Knochen- und Ausdrucks-Keyframes werden mit 30 fps geschrieben und ersetzen die entsprechenden Basis-Keyframes des Aufnahmebereichs. Einmaliges Rückgängigmachen setzt die Einfügung zurück.

## Rutschende Füße korrigieren

Wähle mindestens zwei Frames. Öffne **Fuß-IK für den Bereich einstellen…** aus **Animation** oder im Kontextmenü der Zeitleiste. Prüfe den Bereich und die Bodenhöhe (Szenen-Y in Metern) und wende die Korrektur an. Die App fixiert Position und Ausrichtung jedes aufgesetzten Fußes und passt bei Bedarf die Hüfte an. Die Korrekturebene bleibt bearbeitbar. Einmaliges Rückgängigmachen setzt Ebene und IK-Änderungen zurück.

## KI-Übergänge zwischen Posen erzeugen

Setze in einem VRM- oder Humanoid-Modell Posen-Keyframes mit mindestens vier Frames Abstand. Öffne im Kontextmenü der Zeitleiste die KI-Zwischenbildfunktion, gib den Bereich an und starte die Erzeugung. Die Bewegung wird einer bearbeitbaren Ebene hinzugefügt. Die Original-Keyframes bleiben erhalten und die Erzeugung lässt sich in einem Schritt rückgängig machen.

Beim ersten Einsatz lädt die App NVIDIA MotionBricks-SOMA-RP-v1 herunter (FP32 etwa 758 MB). Windows verwendet bevorzugt eine DirectML-fähige GPU und weicht bei Bedarf auf die CPU aus. Unterstützte GPUs können auch gemischtes FP16 nutzen. Nach dem Download funktioniert die Erzeugung offline. [Modell und Nutzungsbedingungen](https://github.com/NVlabs/motionbricks/blob/54fc563aeaaf819a753d72cc9fdc6713989cdd43/docs/soma_model.md)
