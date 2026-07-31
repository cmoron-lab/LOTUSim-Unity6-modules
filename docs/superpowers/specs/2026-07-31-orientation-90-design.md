# Design — chasse au bug d'orientation ~90° (bateau + sillage)

Date : 2026-07-31. Statut : approuvé par Cyril, exécution autonome (session de nuit).

## Contexte

Constat utilisateur (éditeur Play mode + stack live `run_regatta.sh`) : le bateau
Focus V2 est **décalé d'environ 90°** — il navigue en crabe, la proue pointe à côté
de la direction de déplacement — et le sillage est faux en conséquence. La session
précédente n'a jamais reproduit le défaut (voir `HANDOFF.md`).

## Hypothèse structurante

Le déplacement vient des **positions** gz (interpolées), l'orientation du
**quaternion**. Un offset de yaw de 90° sur le quaternion produit exactement le
symptôme : déplacement sur le bon cap, mesh pointant 90° à côté. Comme le sillage
(`NativeFoamWakeController`) et la caméra suivent `ActuatorAnimator.BowAxis`
(dérivé du mesh), tout est faux ensemble de façon cohérente. La chaîne suspecte :

```
quaternion ROS brut → GzPoseToUnityPose (common.cs) → SetPositionAndRotation
(LotusimConnector, interpolation) → rotation racine → géométrie prefab (BowAxis)
```

## Plan

1. **Préambule statique** (sans stack) : diff legacy (`LOTUSim-Unity-modules`,
   Unity 2023, fonctionnel) vs Unity 6 :
   - `Assets/Scripts/lotusim_interface/common.cs` (formule de conversion) ;
   - prefab `focus_v2` (yaw 270° de l'enfant FBX, ancres Hull/BowNose) ;
   - réglages d'import FBX (`bakeAxisConversion` — défaut changé entre 2023 et 6) ;
   - Addressable résolu par la scène Regatta.
2. **Repro live instrumentée** : stack `UNITY=1 ./scripts/run_regatta.sh 900 hold`
   (depuis `LOTUSim-regatta`), Play mode éditeur, scène Regatta. Sonde loggant
   périodiquement les 4 points : quaternion ROS brut → quaternion converti →
   rotation monde racine (euler) → `BowAxis` vs direction de vitesse mesurée
   (delta position). Captures d'écran à **caméra fixe** (la chase masque le crabe —
   piège n°2 du HANDOFF).
3. **Verdict par élimination** : le point où le 90° apparaît désigne le coupable.
4. **Fix minimal + preuve** : repro live après fix (caméra fixe, sillage en V à la
   poupe) ; test EditMode de conversion avec cas yaw connu si la conversion est en
   cause ; les 63 tests existants restent verts.
5. **Honnêteté de verdict** : si non reproduit, ne rien déclarer « fixed » —
   documenter l'état dans HANDOFF.md.

## Critère de succès

En mode `hold` à cap stabilisé : angle entre `BowAxis` et direction de vitesse
faible et constant (la dérive réelle d'un voilier = quelques degrés, pas 90°),
sillage derrière la poupe, tests EditMode verts.

## Pièges rappelés (HANDOFF.md)

- Écritures hors-éditeur sans auto-refresh → passer par les outils MCP Unity /
  `LOTUSim/Reimport Wake Shader` ; incrémenter `WAKE_VERSION` si shader touché.
- `Time.timeScale` piloté par `LotusimConnector` (0,2–0,8) en contexte sim.
- `Metal: Blending not supported for format 112` : bruit non fatal.
- PlayerPrefs : domaines éditeur ≠ player.

## Hors scope (cette session)

Perfs/régime thermique M2 Air, modernisation Unity 6 au sens large, patch endpoint
(consumer-decoupling), backlog visuel (gain/λ, gonflement voiles, détail pont).
