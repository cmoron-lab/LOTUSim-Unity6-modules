# Handoff — état au 2026-08-01 04:00 (session de nuit, autonome)

Successeur du handoff du 2026-07-31. **Le bug « bateau + sillage mal orientés »
est RÉSOLU (diagnostic complet, preuves live à l'appui).** En résumé : le rendu
était innocent sur l'orientation ; deux vrais bugs ailleurs (endpoint ROS-TCP,
sillage en virage) sont corrigés ; le « 90° » de Cyril est de la physique réelle
fidèlement rendue dans des phases que personne n'avait regardées en caméra fixe.

## 1. Orientation du bateau : PAS UN BUG DE RENDU (prouvé)

Sonde `Assets/Scripts/Regatta/PoseChainProbe.cs` (auto-spawn, log toutes les 2 s,
stack live) : la chaîne quaternion gz brut → `GzPoseToUnityPose` → rotation racine
→ `BowAxis` géométrique est **exacte à ≤ 1,5° en permanence**, en ligne droite
COMME en virage (`bow-vs-gz`).

Le « crabe à ~90° » existe bel et bien à l'écran, mais c'est la simulation :
- **Dérive en panne au près** : après une bouée ou au spawn, le bateau reste
  ~30-90 s « in irons » à dériver à 0,2 m/s, proue à 90-120° de sa vitesse
  (`bow-vs-vel` mesuré -95 à -120°). Documenté dans `docs/reference.md` (« the
  boat cannot be stopped ») mais jamais regardé en caméra fixe.
- **Pivots de virement** : à mi-virement la vitesse du centre est ⟂ à la coque
  (physique). Entre les épisodes, `bow-vs-vel` ≈ -11° (dérive réelle au près).
- Sur 20 échantillons de bords établis : 0 au-delà de 30°.

Conséquence : **ne pas « corriger » l'orientation** — elle est juste. Si le
spectacle de la panne au près dérange, c'est un chantier pilote/physique
(coefficients `# ESTIMATED` du modèle xdyn), pas rendu.

## 2. Endpoint ROS-TCP CASSÉ sous rclpy 7.1.x (le vrai bug n°1)

Symptôme : « RegisterSubscriber OK » puis **aucun message** n'arrive à Unity
(bateau jamais spawné), thread principal à ~70 % CPU en spin dans
`MultiThreadedExecutor._wait_for_ready_callbacks`. Prouvé en container :

- nœud ajouté à un executor déjà en spin → jamais servi (le design entier du
  endpoint repose là-dessus) ;
- `Executor.shutdown()` empoisonne le contexte partagé → la boucle
  rebuild-on-change meurt (`RCLError: context is not valid`) ;
- `rclpy.spin_once(node)` route vers l'executor GLOBAL partagé → un seul
  thread peut spinner (« Executor is already spinning »).

**Fix** (prouvé contre le flux 80 Hz live) : un thread + un
`SingleThreadedExecutor` PRIVÉ par nœud. `LOTUSim-regatta/scripts/
patch_endpoint_executor.py` (idempotent), appliqué automatiquement par
`regatta_stack.sh` au démarrage (avant le lancement du endpoint). **Reste à
porter en PR sur le fork `naval-group/LOTUSim-Unity-ros-tcp-endpoint`** — sinon
l'upstream et les autres utilisateurs restent cassés. ⚠️ mesure d'I/O piège :
`/proc/pid/io` ne compte PAS le trafic DDS Cyclone (rchar/wchar figés même quand
ça reçoit) — vérifier le flux côté client (nettop) ou avec une sonde rclpy.

## 3. Sillage : RÉÉCRIT (ancré monde, persistant) — 2026-08-01 matin

Le decal analytique (motif figé repère coque) est **remplacé** : stamps
WaterDecal + shader `LOTUSim/WakeFoamStamp` qui injectent dans le buffer de
mousse persistant de la WaterSurface (atténuation exponentielle) → la
traînée reste dans l'eau, courbe en virage, suit la trajectoire en crabe.
Chorégraphie des bras portée du contrôleur 2023.1 validé en prod.
⚠️ Les `WaterFoamGenerator`/`WaterDeformer` d'HDRP 17 sont des shims
dépréciés dont le matériau de migration ne rend rien dans ce projet — ne
pas les utiliser. Le shader analytique `WakeDecal.shader` reste sur disque,
inutilisé (référence pour un éventuel volet « vagues »).
Calibration au goût : `maxDimmer` / `sternFoamDimmer` / `bowFoamDimmer` sur
le contrôleur (valeurs actuelles vérifiées banc + live).
Le banc WakeTest exclut désormais « World Script » (le connecteur renommé
contaminait le banc quand la stack tournait).

## 3bis. Gel intermittent de la boucle de jeu en éditeur — NON RÉSOLU

La boucle Play se fige ~3-4 s après le démarrage pendant des minutes, puis
repart (warmup ?). Vu avec et sans stack. À investiguer (profiler).

## 4. État des lieux vérifié cette nuit

- 78/78 tests EditMode verts.
- Endpoint auto-patché E2E : spawn du bateau ~20 s après Play, sans intervention.
- Conversion `common.cs`, prefab (yaw -90° FBX), import FBX : **identiques**
  legacy/Unity 6 — ne pas re-differ.
- Le « frame-2 hang » en play mode éditeur : warmup shaders HDRP (eau) — le
  loop reprend après quelques minutes ; capteurs figés entre-temps, pas un bug.
- PoseChainProbe lit `m_vessel_array_msg` en direct par reflection : `gzYaw`
  figé = bord droit, PAS une donnée périmée (vérifier avant de paniquer).

## Pièges (cumul des sessions)

1. Écritures hors-éditeur : forcer `AssetDatabase.Refresh(ForceSynchronousImport)`
   (MCP `Unity_RunCommand`) ; pour le shader, `LOTUSim/Reimport Wake Shader`.
2. Chase cam alignée sur `BowAxis` → masque le crabe. DiagCam zénithale :
   GameObject + Camera à bateau+8 m, `Euler(90,0,0)`, FOV 45, capture via
   `Unity_Camera_Capture` (id instance). Caméra fixe obligatoire pour juger.
3. `Time.timeScale` piloté par `LotusimConnector` (0,2-0,8) ; 0,5 = défaut de
   `GetInterpolationRatio` quand tout va bien.
4. `Metal: Blending not supported for format 112` : bruit non fatal.
5. `pkill/pgrep -f` depuis `docker exec bash -lc` : le motif match le shell
   appelant lui-même → suicide (exit 143). Filtrer par `/proc/PID/cmdline` ou
   écrire un script dans le container.
6. Le MCP Unity (`Unity_RunCommand`) : pas de `System.Reflection`, pas de
   `UnityEngine.TestTools.TestStatus` (assembly non référencée — comparer en
   string) ; `result.Log` n'interpole PAS les `{0}` (concaténer).
7. PlayerPrefs : domaines éditeur ≠ player.
8. Le endpoint tué met des secondes à mourir (rclpy hang) → `kill -9`, sinon
   « Address already in use » au relancement.

## Protocoles utiles

- Stack : `cd LOTUSim-regatta && UNITY=1 ./scripts/run_regatta.sh 3600 hold`
  (s'auto-patche). Endpoint : `docker exec regatta tail -f /tmp/endpoint.log`.
- Sonde pose : `[PoseChainProbe]` dans `~/Library/Logs/Unity/Editor.log`.
- Vérif wake au banc : menu `LOTUSim/Build Wake Test Scene` (8 s rampe, 20 s
  ligne droite, puis S-turns).

## Chantiers ouverts (hors scope cette nuit)

- PR fork endpoint (voir §2) — outward-facing, attendre feu vert Cyril.
- Panne au près longue après les bouées : chantier pilote (`src/regatta/pilot.py`)
  ou coefficients du modèle xdyn — la majeure partie du « mauvais look » live.
- Consumer-decoupling (files bornées, QoS par topic) : draft existant
  `LOTUSim-regatta/docs/design/2026-07-31-consumer-decoupling.md` + .patch —
  complémentaire du fix executor (les deux sont nécessaires).
- Perfs éditeur : Game view Scale à 2x sur Retina = 3 fps au début ; warmup
  shaders ; régime thermique M2 Air (mesures existantes).
- PoseChainProbe : outil temporaire à garder ou jeter — au choix (spam de logs).
