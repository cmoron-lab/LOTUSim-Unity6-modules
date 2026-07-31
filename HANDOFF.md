# Handoff — état au 2026-07-31 (fin de session, contexte saturé)

Session précédente interrompue volontairement (suspicion de context poisoning
après ~9 h). Ce document est la passation pour une session fraîche.

## Le bug OUVERT (constat utilisateur, non résolu)

Cyril observe, malgré les correctifs commités : **bateau mal orienté, sillage
mal orienté et mal formé**. La session précédente n'a jamais réussi à
reproduire son constat final — divergence non élucidée entre ce qu'il regarde
et ce que la session validait. **Première action recommandée : regarder le
même écran que lui** (lui demander scène exacte, mode Editor/player, moment)
avant toute hypothèse.

## Faits PROUVÉS (ne pas re-dériver)

- **Proue du prefab = +X** (BoatAxesProbe, menu `LOTUSim/Dump Boat Axes` :
  BowNose +0.495, safran −0.425, coque 1 m le long de X). Convention voulue
  par le chemin sim (gz X-forward → Unity X via `common.cs`).
- **Atlas des water decals : u court LE LONG de la région, v en travers**
  (établi empiriquement sur le banc ; le shader `WakeDecal.shader` mappe en
  conséquence depuis `246f844`).
- Le canal R (déformation) est multiplié par `WaterDecal.amplitude` (~0.06) —
  une sonde de debug à 0.3 rend 1,8 cm : invisible. Toute sonde visuelle doit
  passer par un gain.
- À 0,35 m/s (vitesse de course réelle), λ physique = 8 cm → effacée par le
  band-limiter. `MIN_WAVELENGTH 0.22` (stylisation assumée) la rend lisible.
- Le banc `WakeTest` (menu `LOTUSim/Build Wake Test Scene`) valide le sillage
  hull-relative : V correct à la poupe à 0,35 m/s (vu à l'écran, session du 31/07 16h01).
- 63/63 tests EditMode ; player 136 Mo ; connecteur ROS-TCP épinglé
  (`c27f00c6cf`), lock file tracké.

## Pièges qui ont coûté des heures (ne pas retomber dedans)

1. **Les écritures de fichiers hors-éditeur ne déclenchent PAS l'auto-refresh
   Unity de façon fiable** → on a A/B-testé des shaders périmés. Toujours
   passer par `LOTUSim/Reimport Wake Shader` (log `[WakeReimport] … WAKE_VERSION n`)
   et incrémenter le marqueur de version du fichier.
2. **La caméra chase s'aligne sur l'axe de proue (`BowAxis`)** → un bateau qui
   navigue en crabe paraît droit à l'écran. Juger l'orientation avec la sonde
   ou une caméra fixe, jamais avec la chase.
3. **`Time.timeScale` est piloté par `LotusimConnector` (0,2-0,8) en contexte
   sim** — tout ce qui dépend de dt est ralenti d'autant dans le player.
4. `Metal: Blending not supported for format 112` : bruit non-fatal récurrent,
   tout rend malgré lui. Candidat issue upstream HDRP. Ne pas le poursuivre
   comme cause première sans nouveau symptôme corrélé.
5. PlayerPrefs : player standalone et éditeur n'ont PAS le même domaine.
   Le player se pilote par `defaults write com.Unity-Technologies.com.unity.template.hdrp-blank …`.

## Outils livrés (dans ce repo)

- `Assets/Editor/WakeTestSceneBuilder.cs` — banc visuel sans ROS/Docker
  (rampe 0→0,35 m/s, ligne droite, virages en S).
- `Assets/Editor/WakeShaderReimporter.cs` — réimport forcé + preuve de version.
- `Assets/Editor/BoatAxesProbe.cs` — axes du prefab en nombres.
- `Assets/Editor/SceneJanitor.cs` — purge scripts morts + instances de prefabs manquants.

## E2E contre la vraie stack

`cd ~/src/lotusim-lab/LOTUSim-regatta && UNITY=1 ./scripts/run_regatta.sh 900 hold`
puis ouvrir `Builds/Regatta.app`. RTF live :
`docker exec <c> gz topic -e -t /world/lotusim/stats` (penser LC_ALL=C).
Protocole de mesure perf : `LOTUSim-regatta/docs/measurements/2026-07-31-macOS-thermal-regime.md`.

## Chantiers connexes en attente

- Patch endpoint (files bornées + QoS par topic) : voir
  `LOTUSim-regatta/docs/design/2026-07-31-consumer-decoupling.md` + .patch à côté.
- Backlog visuel : gain/λ au goût, gonflement des voiles, cap FPS inopérant en
  éditeur, détail du pont (Blender), flicker (revérifier après les fixes).
