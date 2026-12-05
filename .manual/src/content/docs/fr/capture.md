---
title: "Enregistrer et générer un mouvement"
description: "Estimez une pose depuis une vidéo, enregistrez VMC, corrigez les appuis et créez des transitions par IA."
---

## Générer un mouvement à partir d’une vidéo

Sélectionnez un modèle Humanoid et placez-vous à l’image d’insertion. Dans le sous-menu d’arrière-plan du menu d’affichage, lancez l’estimation du mouvement à partir d’une vidéo. Choisissez un fichier AVI, MP4 ou MOV où une personne est visible en pied. Les modèles d’estimation sont fournis avec l’application. Elle analyse la vidéo sur le PC et écrit à partir de l’image courante des clés d’os modifiables à 30 i/s.

## Enregistrer un mouvement VMC

1. Chargez le même VRM dans Virtual Motion Capture et AvaAvaDance, sur le même PC. Activez la sortie OSC et indiquez l’adresse `127.0.0.1` et le port `39539`.
2. Sélectionnez l’avatar, ouvrez **Animation → Enregistrer un mouvement VMC…**, puis démarrez et arrêtez l’enregistrement.
3. Confirmez l’image d’insertion et insérez la prise. Les clés de racine, d’os et d’expression sont écrites à 30 i/s et remplacent les clés de base correspondantes sur la plage enregistrée. Une seule annulation rétablit l’état précédent.

## Corriger le glissement des pieds

Sélectionnez au moins deux images. Dans **Animation** ou dans le menu contextuel de la timeline, choisissez **Régler l’IK des pieds sur la plage…**. Vérifiez la plage et la hauteur du sol (Y de la scène, en mètres), puis appliquez. La position et l’orientation de chaque pied en appui sont fixées et les hanches sont ajustées si nécessaire. Le calque de correction est modifiable. Une seule annulation rétablit le calque et les réglages d’IK.

## Relier des poses par IA

Posez des clés séparées d’au moins quatre images sur un modèle VRM ou Humanoid. Ouvrez la génération de transitions par IA dans le menu contextuel de la timeline. Indiquez la plage, puis lancez la génération. Le mouvement arrive dans un calque modifiable. Les clés d’origine sont conservées et l’ensemble de la génération peut être annulé en une fois.

Au premier usage, l’application télécharge NVIDIA MotionBricks-SOMA-RP-v1 (environ 758 Mo en FP32). Windows privilégie un GPU compatible DirectML et utilise le processeur si nécessaire. Le FP16 mixte est disponible sur les GPU compatibles. Après le téléchargement, la génération fonctionne hors ligne. [Modèle MotionBricks et conditions](https://github.com/NVlabs/motionbricks/blob/54fc563aeaaf819a753d72cc9fdc6713989cdd43/docs/soma_model.md)
