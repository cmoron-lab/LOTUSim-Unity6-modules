# HANDOFF — LOTUSim-Unity6-modules (rendu régate Focus V2)

État au **2026-08-01 après-midi**, après deux sessions (nuit autonome + matinée
avec Cyril). Destiné à un développeur ou un agent qui reprend la suite.
Lire ce fichier en entier avant de toucher quoi que ce soit — les pièges du §7
ont coûté des heures.

## 1. Le système en 30 secondes

- Physique : `xdyn-for-cs` (websocket), orchestrée par Gazebo (`gz`, gravité
  nulle), pilotage par un helmsman ROS 2. Lancement :
  `cd LOTUSim-regatta && UNITY=1 ./scripts/run_regatta.sh 3600 hold`
  (Docker/Rosetta sur ce Mac ; **s'auto-patche**, cf. §3).
- Rendu : ce projet, **Unity 6000.3.21f1 + HDRP 17**, scène
  `Assets/Scenes/Regatta/Regatta.unity`. Chaîne des poses :
  gz `render_plugin` → topics ROS 2 (`/lotusim/renderer_poses`, QoS
  TRANSIENT_LOCAL) → `ros_tcp_endpoint` (TCP :10000) → `ROSConnection` →
  `RosInterface` → `LotusimConnector` → transforms.
- Repères : gz ENU/FLU → Unity via `lotusim_interface/common.cs`
  (`GzPoseToUnityPose` : position `(x,z,y)`, quaternion `(-x,-z,-y,w)`).
  Le prefab `focus_v2` porte un yaw −90° interne → **proue = +X** Unity.

## 2. Verdict du cycle : le rendu était innocent sur l'orientation

Le constat initial de Cyril : « bateau décalé de ~90°, sillage pas dans le bon
sens ». Mesures live (`PoseChainProbe`, voir §6) :

- La chaîne quaternion gz → conversion → rotation racine → axe de proue
  géométrique est **exacte à ≤ 1,6° en permanence**, ligne droite et virage.
- Le « crabe à 90-120° » est de la **physique réelle** : le bateau passe
  30-90 s « in irons » (panne au près) après chaque bouée et dérive à 0,2 m/s
  proue à ~100° de sa vitesse ; à mi-virement, la vitesse du centre est ⟂ à
  la coque. Fidèlement rendu, pas un bug. Si ça dérange : chantier
  pilote/coefficients xdyn (`# ESTIMATED`), pas rendu.

## 3. Bug n°1 : ros_tcp_endpoint muet sous rclpy 7.1.x (FIXÉ, à upstreamer)

Symptôme : « RegisterSubscriber OK » puis **zéro message** chez Unity, thread
principal à ~70 % CPU en spin. Prouvé en conteneur : les nœuds ajoutés à un
executor déjà en spin ne sont jamais servis ; `Executor.shutdown()`
empoisonne le contexte partagé ; `rclpy.spin_once(node)` route vers
l'executor global partagé (un seul thread peut spinner).

**Fix appliqué** : `LOTUSim-regatta/scripts/patch_endpoint_executor.py`
(idempotent) remplace l'executor central par **un thread + un
`SingleThreadedExecutor` privé par nœud**. `regatta_stack.sh` l'applique
automatiquement au démarrage (avant le lancement du endpoint).
**Reste à faire : PR sur le fork `naval-group/LOTUSim-Unity-ros-tcp-endpoint`**
(action outward-facing — feu vert de Cyril requis ; process
opensource-contributor : vérifier issues/PR existantes, tracking issue).

## 4. Bug n°2 : le sillage (RÉÉCRIT — architecture changée)

Avant : un `WaterDecal` analytique (`Assets/Shaders/WakeDecal.shader`) dont le
motif de Kelvin était **figé dans le repère coque** → arcs concentriques
géants en virage, sillage « collé au bateau », aucune persistance.
Exigence de Cyril (juste) : *le bateau génère le sillage, ensuite il vit dans
l'eau*.

Après (commit `5b9e918` + calibration `2b9eb80`) :
`NativeFoamWakeController.cs` pilote des **stamps `WaterDecal`** (shader
`LOTUSim/WakeFoamStamp`) qui injectent de la mousse dans le **buffer persistant
de la `WaterSurface`** (atténuation exponentielle, `Blend One One` + passe
`FoamAttenuation` d'HDRP). Conséquences vérifiées visuellement :
- traînée **ancrée monde** : elle reste dans l'eau, courbe dans les virages,
  suit la trajectoire en crabe (pas la coque) ;
- bras de Kelvin ±19,5°, mousse poupe/étrave, bosse d'étrave — chorégraphie
  portée du contrôleur 2023.1 validé en prod ;
- fenêtre mousse 30×30 m **an obligatoirement** (`decalRegionAnchor` sur un
  nœud lissé, sinon les brosses de 0,2 m sont sous-texel dans la région
  200 m par défaut) ;
- densité : `maxDimmer` 16 / `sternFoamDimmer` 8 / `bowFoamDimmer` 6,
  force adoucie par `sqrt(WakeStrength)` (visible à 0,3 m/s sans effet de
  vitesse), `foamPersistence = 0.22` **possédée par le code** (pas la scène).

⚠️ `WaterFoamGenerator`/`WaterDeformer` (HDRP 17, `WaterDecal/Legacy/`) sont
des shims dépréciés dont le matériau de migration (`Water Decal Sample`
shadergraph) ne rend rien dans ce projet. Ne pas les utiliser.
`WakeDecal.shader` (analytique) reste sur disque, **inutilisé** — référence
si on veut un jour rajouter le train de vagues en déformation (mousse off).

## 5. Bug n°3 : hygiène éditeur (le « gel » qui a fait perdre des heures)

**La boucle Play se figeait ~3 s après le démarrage, pendant des minutes.**
Deux causes cumulées, toutes deux résolues :

1. **Unity throttle l'éditeur quand la fenêtre perd le focus** → la boucle de
   jeu s'arrête (Time figé, Updates jamais appelés) tant que la fenêtre n'est
   pas au premier plan. Toute session pilotée depuis un terminal/outil externe
   est concernée. **Avant toute mesure/vérification : donner le focus à
   Unity** (ou le laisser visible).
2. **« Script changes while playing » = recompile & continue** (défaut) →
   après une édition de script en cours de Play, boucle zombie. Passé à
   **Stop Playing And Recompile** (menu `LOTUSim/Script Changes While
   Playing = Stop And Recompile`, `EditorPrefs["ScriptCompilationDuringPlay"]=2`).

Bonus dans `Assets/Editor/GameViewScale.cs` : menus `LOTUSim/Game View Scale
1x / 0.5x` (réflexion sur `m_ZoomArea.scale`) — sur Retina la Game view à 2x
coûte 4× le raster HDRP (perf sur M2 Air fanless).

## 6. Outils livrés (garder)

- **`PoseChainProbe.cs`** (auto-spawn en Play, log toutes les 2 s dans
  `~/Library/Logs/Unity/Editor.log`) : yaw quaternion gz brut (réflexion sur
  `RosInterface.m_vessel_array_msg`), yaw racine, `BowAxis` géométrique, yaw
  vitesse, `bow-vs-vel` / `bow-vs-gz`. C'est l'instrument qui a prouvé que la
  conversion est juste. ⚠️ `gzYaw` figé = bord droit, PAS une donnée périmée.
- **Banc sillage sans ROS** : menu `LOTUSim/Build Wake Test Scene` (rampe
  8 s, ligne droite 20 s, puis S-turns). Le builder exclut maintenant
  « World Script » — sans ça le connecteur ROS **double-pilote** le banc dès
  que la stack tourne.
- **DiagCam** pour captures zénithales : GameObject + Camera au-dessus du
  bateau, `Euler(90,0,0)`, FOV 45-55, capture via `Unity_Camera_Capture`
  (lent, ~10-30 s). ⚠️ **la désactiver après** (`cam.enabled=false`) : une
  caméra activée vole la Game view. Ne jamais juger l'orientation à la chase
  cam (alignée sur `BowAxis`, elle masque le crabe).
- Endpoint debug : `docker exec regatta tail -f /tmp/endpoint.log` ;
  patch manuel `docker exec regatta python3 /lab/LOTUSim-regatta/scripts/patch_endpoint_executor.py`.

## 7. Pièges (cumul des deux sessions — ne pas retomber dedans)

1. **Tout changement en mode Play est perdu au Stop** (règle Unity). Toute
   valeur qui compte doit vivre dans le code ou un asset, jamais en réglage
   live.
2. **Éditer un fichier de scène/asset sur disque pendant que l'éditeur
   l'ouvre** → modale « scene(s) modified externally » qui **bloque tout**
   (MCP compris). La fermer avant de continuer.
3. Écritures hors-éditeur sans auto-refresh fiable →
   `AssetDatabase.Refresh(ForceSynchronousImport)` (via MCP `Unity_RunCommand`).
4. `Time.timeScale` est piloté par `LotusimConnector` (0,2-0,8 ; 0 si pas de
   flux) et **persiste entre sessions Play** — un bench figé = vérifier
   timeScale en premier.
5. MCP `Unity_RunCommand` : pas de `System.Reflection` ; `result.Log`
   n'interpole pas les `{0}` ; les valeurs `Time.*` lues sont parfois un
   snapshot périmé — se fier aux `Debug.Log` in-game (Editor.log).
6. `/proc/pid/io` ne compte **pas** le trafic DDS Cyclone (rchar/wchar figés
   même en réception) — vérifier le flux côté client (nettop) ou par sonde
   rclpy.
7. `pkill/pgrep -f <motif>` depuis `docker exec bash -lc` : le motif match le
   shell appelant → suicide (exit 143). Filtrer par `/proc/PID/cmdline` ou
   écrire un script dans le conteneur. Et `kill -9` sur l'endpoint (il pend
   à mourir, sinon « Address already in use »).
8. `Metal: Blending not supported for format 112` : bruit non fatal.
9. PlayerPrefs : domaines éditeur ≠ player.

## 8. Vérifications d'usage (à refaire après toute modif)

- Tests : 78/78 EditMode (Test Runner API ; ne passent **pas** en mode Play —
  stopper d'abord).
- Banc : sillage persistant en ligne droite ET courbé en S-turns.
- Live : stack auto-patchée → spawn ~20 s après Play ; `bow-vs-gz` ≤ 2° ;
  traînée dense et courte derrière la poupe en vue chase.

## 9. Chantiers ouverts (par priorité)

1. **PR fork endpoint** (§3) — bloqué sur feu vert Cyril.
2. **Pilote/physique** : les longues pannes au près après les bouées (le
   gros du « mauvais look »). Côté `LOTUSim-regatta/src/regatta/pilot.py`
   ou coefficients du modèle xdyn.
3. **« V mal orienté même en ligne droite »** (remonté par Cyril le 01/08
   matin) : à revoir avec lui sur le nouveau rendu — aucune régression
   d'orientation n'existe dans la chaîne de pose (≤1,6° mesuré) ; s'il
   persiste, capturer son écran exact et comparer à la sonde.
4. Consumer-decoupling endpoint (files bornées, QoS par topic) : draft +
   patch prêts dans `LOTUSim-regatta/docs/design/2026-07-31-consumer-decoupling.*`
   — complémentaire du fix executor (les deux sont nécessaires).
5. Perf/thermique M2 Air : `LOTUSim-regatta/docs/measurements/2026-07-31-macOS-thermal-regime.md`.
   Levier principal côté éditeur : Game view scale (menu §5) + fenêtré.
6. Option esthétique : rajouter le train de vagues (déformation) par-dessus
   la mousse persistante, via `WakeDecal.shader` mousse désactivée.

## 10. État git au 2026-08-01

`main`, non poussé. Série de commits : design doc → fix endpoint
(regatta `ae6b553`, `b60566a`) → analyses → `5b9e918` (réécriture sillage) →
`220f9e9` (handoff intermédiaire) → `2b9eb80` (calibration densité + hygiène
éditeur). Rien de sensible en working tree sauf churn GUI préexistant
(`Packages/`, `ProjectSettings/`).
