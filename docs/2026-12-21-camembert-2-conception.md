# Camembert 2 : conception

Approuvée par l'utilisateur le 2026-12-21.

## Intention
Une application haut de gamme, dans le style d'Entretien PC, qui dit la vérité sur chaque disque. Sur D: (96 % plein),
la 1.3.0 ne voyait pas 509 Go et ne le signalait qu'en bas de fenêtre.

## Approches
- **A. Réorganiser l'application actuelle en pages (choisie).** Moteurs et protections de suppression conservés.
- B. Ajouter des onglets à l'écran actuel : plus rapide, mais il est déjà chargé.
- C. Fusionner avec Entretien PC : tournerait en administrateur, trop risqué pour supprimer des fichiers.

## Contenu, dans l'ordre
1. **D: réparé.** Lecture directe de la MFT refusée : le même processus élevé parcourt les dossiers avec le privilège de
   sauvegarde (lecture seule). S'il manque quelque chose, un bandeau le dit dans Explorer.
2. **Menu latéral et accueil** : disques en anneaux, « À traiter » avec un bouton pour agir. **Arrêt : montrer l'accueil.**
3. **Évolution** : résumé de chaque analyse de disque entier, ce qui a grossi, date estimée de saturation.
4. **Gros fichiers** : une liste pour tout le disque, filtres par âge et par type.
5. **Doublons** : même taille, puis même contenu ; confirmation, Corbeille.

## Règles
- L'interface ne tourne jamais en administrateur. Suppression : toujours confirmée, vers la Corbeille, revérifiée.
- Jamais de suppression automatique. Le moteur réellement utilisé est toujours affiché.
- Palette bleu nuit et cyan d'Entretien PC ; thème clair conservé.

## Choix techniques (les miens)
- Les résumés d'analyse sont enregistrés dès l'étape 2, pour que la page Évolution ait un passé à montrer.
- Fichier `Camembert.historique.jsonl` à côté de l'exécutable, comme les réglages.
- Changer de page n'interrompt pas une analyse en cours.
