---
title: "Grabación y generación de movimiento"
description: "Obtén poses de un vídeo, graba VMC, corrige el deslizamiento y crea transiciones con IA."
---

## Generar movimiento a partir de un vídeo

Selecciona un modelo Humanoid y sitúate en el fotograma de inserción. En el menú de visualización, abre el submenú de fondo y elige la estimación de movimiento a partir de vídeo. Selecciona un AVI, MP4 o MOV en el que se vea de cuerpo entero a una persona. El instalador incluye los modelos de estimación. La aplicación analiza el vídeo en el equipo y registra claves óseas editables a 30 fps desde el fotograma actual.

## Grabar movimiento VMC

1. Abre el mismo VRM en Virtual Motion Capture y AvaAvaDance en el mismo equipo. Activa la salida de movimiento OSC con destino `127.0.0.1` y puerto `39539`.
2. Selecciona el avatar, abre **Animación → Grabar movimiento VMC…** e inicia y detén la grabación.
3. Confirma el fotograma de inserción e inserta la toma. Las claves de raíz, huesos y expresiones se escriben a 30 fps y sustituyen a las claves base correspondientes del tramo. Puedes deshacer la inserción en un paso.

## Corregir el deslizamiento de los pies

Selecciona dos fotogramas como mínimo y abre **Ajustar IK de pies en el intervalo…** desde **Animación** o el menú contextual de la línea de tiempo. Confirma el intervalo y la altura del suelo (Y de la escena, en metros). Se fijan la posición y la orientación de cada pie apoyado y, si hace falta, se ajusta la cadera. Puedes editar la capa de corrección y deshacer en un paso los cambios de capa e IK.

## Conectar poses con IA

Establece claves de pose separadas por cuatro fotogramas como mínimo en un VRM o Humanoid. Abre la interpolación con IA desde el menú contextual de la línea de tiempo, indica el intervalo y genera el movimiento. El resultado aparece en una capa editable. Las claves originales se conservan y una sola acción permite deshacer la generación.

El primer uso descarga NVIDIA MotionBricks-SOMA-RP-v1 (unos 758 MB en FP32). Windows prioriza la GPU compatible con DirectML y recurre a la CPU cuando es necesario. Las GPU compatibles también pueden usar FP16 mixto. Tras la descarga, puedes generar movimiento sin conexión. [Modelo y condiciones de MotionBricks](https://github.com/NVlabs/motionbricks/blob/54fc563aeaaf819a753d72cc9fdc6713989cdd43/docs/soma_model.md)
