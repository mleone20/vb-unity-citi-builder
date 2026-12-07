# BSCCityBuilder

Sistema di **generazione procedurale di città** per Unity (HDRP). Crea automaticamente layout urbani completi — rete stradale, isolati, zonizzazione e posizionamento edifici — a partire da ScriptableObject di configurazione.

Compatibile con **Unity 6000.4.0f1** e **HDRP**.

---

## Primi passi in 3 mosse

Tutto parte da **Tools → City Builder → City Builder**: una sola finestra con tre schede (Città, Stile, Avanzate).

1. **Crea la città.** Nella scheda *Città*, con la scena senza città, scegli un nome e uno stile
   (*Nuovo stile: Americana (esempio)* crea uno stile completo con prefab segnaposto) e premi **Crea città**.
   Vengono creati l'oggetto della città nella scena, i suoi dati in `Assets/Cities/Data/<Nome>/` e, se serve,
   lo stile in `Assets/Cities/Styles/<Nome>/`.
2. **Disegna o genera le strade.** In *Disegna le strade* clicca un tipo di strada (i colori sono quelli della
   Scene View) e clicca nella Scene View; con Shift tracci una strada continua, *Collega* unisce due punti,
   *Seleziona* sposta e modifica. Con una strada selezionata, cliccare un tipo la converte. In alternativa apri
   *Genera con un plugin procedurale*, scegli il generatore e premi **Genera**.
3. **Costruisci.** Premi **Costruisci città**: incroci → strade → isolati → zone → lotti → edifici → parchi →
   arredo → traffico. Le fasi si possono escludere con i pulsanti sopra (per esempio *Zone*, se le zone le
   dipingi a mano). *Aggiorna strade mentre disegno* rigenera le sole mesh stradali dopo ogni modifica.

### Lo stile della città

Lo **stile** (`CityStyle`) è l'unico asset da preparare: decide l'aspetto e le regole, le strade disegnate o
generate stanno nei dati della città. Ogni stile vive in una cartella con le sue copie di tipi di strada
(`Strade/`), zone (`Zone/`) e set di dettaglio (`Dettagli/`), quindi modificarne uno non tocca gli altri;
prefab, materiali e mesh restano condivisi. La scheda *Stile* mostra tutto in una pagina:

| Sezione | Contenuto |
|---|---|
| **Problemi** | Cosa impedisce di costruire bene (strada senza materiali, zona senza edifici, fasce senza zona…) con il pulsante per correggerlo |
| **Tipi di strada** | Sezione stradale con schema in scala (corsie, sosta, bici, spartitraffico, marciapiedi), segnaletica e materiali; tipo predefinito; quali tipi usano i generatori per autostrade, strade principali, locali e vicoli |
| **Zone** | Colore, altezza tipica ed edifici di ogni zona: prefab, kit modulare o spazio aperto (parco) |
| **Regole delle zone** | Fasce dal centro al bordo, zona delle arterie, quota di parchi, smussatura e conflitti di vicinato. Valgono per le città disegnate (centro = baricentro della rete) e per quelle generate |
| **Arredo, parchi e traffico** | I tre set, modificabili sul posto; *Crea esempio* ne prepara uno con prefab segnaposto |

- **Nuovo preset:** *Duplica* copia lo stile con tutti i suoi asset in una nuova cartella; *Nuovo* parte da un modello.
- **Cambiare stile** a una città (*Stile in uso*) non tocca le strade: ricostruisci per vedere il risultato.
- **Città create prima degli stili:** la scheda *Città* propone **Converti in stile**, che raccoglie palette,
  set del City Manager e regole della configurazione americana in uno stile senza copiare gli asset, così
  strade e isolati esistenti restano collegati.
- Gli isolati **bloccati** (pannello del blocco negli strumenti avanzati) mantengono zona e lotti scelti a mano.

### La tavolozza: i prefab dello stile

**Tools → City Builder → Tavolozza dello stile** (oppure *Apri la tavolozza* nella scheda *Stile* o
nell'Inspector dello stile) mostra i prefab dello stile come in un visualizzatore di asset:

- **A sinistra le categorie** — *Edifici*, *Arredo*, *Parchi*, *Traffico* — e i loro gruppi: le zone, le regole
  di arredo (Lampioni, Alberi, Semafori…), gli oggetti di ogni tipo di parco (più *Al centro* e *Bordo*),
  i veicoli in marcia, in sosta e gli autobus.
- **A destra le miniature.** Trascina prefab o cartelle dalla finestra Project su un gruppo per aggiungerli, su
  *+ Trascina qui* in fondo per creare un nuovo gruppo (una cartella dà il suo nome alla nuova zona). Trascinati
  su una **categoria** nella barra laterale, i prefab vengono smistati dal nome (lamp → Lampioni, tree → Alberi,
  bus → Autobus; le auto vanno sia in marcia sia in sosta), quelli non riconosciuti finiscono in un nuovo gruppo.
- Trascina una miniatura su un altro gruppo per spostarla (o clic destro → *Sposta in*); × o Canc la toglie
  dal gruppo (il prefab resta nel progetto); doppio clic apre il prefab.
- **Impostazioni** di ogni gruppo: nome, colore e altezza della zona (*Misura* usa l'altezza mediana degli
  edifici), dove e ogni quanti metri va l'arredo, densità dei parchi, quantità e lunghezza dei veicoli;
  *Altre impostazioni…* apre il set completo nell'Inspector.
- Gli **edifici** senza `CityBuilderPrefab` diventano varianti nella cartella dello stile con il componente
  aggiunto (fronte verso −Z); gli originali non cambiano. Quando una zona riceve i primi edifici ne prende
  l'altezza tipica; una zona nuova si aggiunge alle fasce dal centro con *Aggiungi in fondo*.
- I **segnaposto di esempio** del City Builder (cubi, sagome e il kit modulare di esempio) hanno l'etichetta
  *SEGNAPOSTO*. In cima alla categoria, *Togli N segnaposto* li toglie dai gruppi che hanno già prefab veri;
  la scheda *Stile* li elenca tra i problemi.
- Se uno stile non ha ancora arredo, parchi o traffico, *Crea dall'esempio* prepara regole già regolate con
  prefab segnaposto da sostituire. Se un set è fuori dalla cartella dello stile (condiviso con altri stili)
  la tavolozza lo segnala e *Copia nello stile* lo rende indipendente.

### Importare in blocco gli edifici del progetto

*Importa edifici…* (barra della tavolozza, o il pulsante nella categoria *Edifici*) cerca nel progetto, o in una
cartella, i prefab con `CityBuilderPrefab` e apre un'anteprima prima di cambiare qualcosa:

- Gli edifici sono raggruppati per **zona proposta**. Valgono i *Zone Type Tags* del componente, anche più di uno
  per edificio. Il nome del tag si confronta con le zone dello stile, anche tra italiano e inglese
  (Center/Centro/Downtown/CBD, Commercial/Commerciale…). Un tag senza zona propone una **zona nuova** con quel
  nome; un edificio senza tag va nella zona con l'altezza tipica più vicina.
- Per ogni gruppo, dal menu scegli la destinazione: la nuova zona (con il nome modificabile), una zona
  esistente, oppure *Non importare*. Togli la spunta (clic sulla miniatura) a ciò che non vuoi; clic destro →
  *Sposta in* / *Aggiungi anche a* un altro gruppo; doppio clic mostra il prefab nel Project.
- Gli edifici già presenti nella zona sono nascosti (o mostrati come *già nella zona*); i segnaposto di esempio
  del City Builder sono esclusi.
- **Importa** aggiunge gli edifici selezionati: le nuove zone prendono l'altezza mediana dei loro edifici e,
  se attivo, diventano fasce esterne delle regole dal centro. **Annulla** chiude senza modifiche.

Nel menu *Create* resta solo **City Builder → Stile città**; gli altri tipi di asset e le finestre storiche
sono in *City Builder → Avanzate* (menu *Create*) e in **Tools → City Builder → Avanzate**.

---

## Funzionalità principali

- **Rete stradale procedurale** — trama americana ruotabile, densità adattiva, super-isolati, radiali e curve di Bézier
- **Planarizzazione spaziale** — incroci, T-junction e curve con gestione separata dei sovrappassi
- **Rilevamento automatico degli isolati** — half-edge orientati, componenti disconnesse e bordi curvi campionati
- **Zonizzazione** — fasce configurabili perturbate dal tessuto urbano e dalla vicinanza alle arterie
- **Generazione lotti** — frontage, grid-fill o sparse con verifica dell'impronta reale e fallback tra prefab
- **Spawn edifici** — selezione pesata/deterministica di prefab, appiattimento terreno opzionale
- **Mesh stradali** — generazione di mesh Unity da segmenti (quad-strip + giunzioni)
- **Sistema plugin** — 7 categorie di plugin con interfacce swappable
- **Editor integrato** — finestra tabulata con anteprima scene-view, gizmo, statistiche
- **AI tagging** — classificazione automatica prefab via LLM locale (LM Studio / OpenAI-compatibile)

---

## Requisiti

| Dipendenza | Versione |
|---|---|
| Unity Editor | 6000.4.0f1 |
| HDRP | incluso nel progetto padre |
| .NET | Standard 2.1 (Assembly-CSharp) |

> Il modulo fa parte del progetto Unity padre `DevAmbient1`. Non è distribuito come pacchetto UPM autonomo.

---

## Architettura

Il sistema è strutturato in cinque layer sovrapposti:

```
┌─────────────────────────────────┐
│         Editor Tools            │  Window, Scene Handles, Mesh Builder
├─────────────────────────────────┤
│       Generation Pipeline       │  6 step modulari con plugin swappabili
├─────────────────────────────────┤
│         Management              │  CityManager: API programmatica + Undo
├─────────────────────────────────┤
│         Rendering               │  CityRenderer: Gizmos, LOD, frustum culling
├─────────────────────────────────┤
│         Data Model              │  CityData, CityNode, CitySegment, CityBlock, CityLot
└─────────────────────────────────┘
```

---

## Modello dati

Tutti i dati della città risiedono in un `CityData` (ScriptableObject).

| Tipo | Descrizione |
|---|---|
| `CityNode` | Intersezione stradale (posizione Vector3 + ID segmenti connessi) |
| `CitySegment` | Strada tra due nodi (retta o curva di Bézier) |
| `CityBlock` | Isolato urbano (poligono delle mezzerie + area edificabile `buildableVertices` + zona + lista lotti) |
| `CityLot` | Lotto edificabile (impronta rettangolare `vertices` + particella `parcelVertices` + centro + altezza + prefab assegnato) |

---

## Pipeline di generazione

La pipeline è orchestrata da `CityGenerationPipelineHost` e si articola in 6 passi:

| Passo | Plugin interface | Descrizione |
|---|---|---|
| 1. Rete stradale | `IRoadNetworkGenerationPlugin` | Genera nodi e segmenti (griglia + radiali) |
| 2. Planarizzazione | `IRoadPlanarizationPlugin` | Splitta segmenti che si intersecano |
| 3. Rilevamento isolati | `IBlockDetectionPlugin` | Traccia cicli nel grafo → poligoni isolati |
| 4. Zonizzazione | `IZoningAssignmentPlugin` | Assegna `ZoneType` per distanza dal centro |
| 5. Layout lotti | `ILotLayoutPlugin` | Divide isolati in lotti edificabili |
| 6. Selezione prefab | `ILotSelectionPlugin` | Sceglie il prefab per ogni lotto |

Ogni passo è indipendente e può essere sostituito con un'implementazione custom.

La pipeline predefinita non contiene un percorso “Legacy”: planarizza la rete tramite indice
spaziale, ricostruisce le facce con half-edge orientati e valida in modo aggregato il risultato.
I parametri `centerStreetSpacingScale`, `edgeStreetSpacingScale` e `localStreetContinuity`
controllano rispettivamente densità centrale, rarefazione periferica e continuità delle vie locali.
Per applicare le modifiche algoritmiche a una città già salvata è necessario rigenerarla.

---

## Configurazione

### ZoneType
Asset (`Assets/ZoneTypes/`) che definisce un distretto urbano:
- colore di visualizzazione
- altezza base degli edifici (modulata dal modello delle altezze, vedi sotto)
- lista di prefab edificio con pesi
- nome display (es. `"Center"`, `"Residential"`)

### RoadProfile
Asset (`Assets/RoadProfiles/`) che definisce una categoria stradale:
- larghezza carreggiata
- materiali
- raggio di clearance (per evitare sovrapposizioni)
- gerarchia (Autostrada → Via Locale → Vicolo)
- sezione stradale opzionale: corsie, sosta, ciclabile, spartitraffico, marciapiedi e segnaletica
  (vedi *Sezione stradale e marciapiedi*)

### CityConfig

`CityConfig` è la base generica delle configurazioni di città. Il City Builder conserva sul
`CityManager` un riferimento a questa base e non dipende da una sua implementazione concreta.

Le configurazioni incluse sono:

- `AmericanCityConfig`, per rete gerarchica a densità adattiva, highway radiali e zoning multicriterio;
- `RandomScatterCityConfig`, per città distribuite tramite scattering.

Un nuovo tipo di città può derivare da `CityConfig`, sovrascrivere proprietà comuni come
`PlanarizationMergeTolerance` e fornire i propri parametri serializzati.

### Zoning per vicinanza

Lo zoning americano parte dalle fasce attorno al centro (`zoneRings`) e le corregge con:

- **Poli** (`zoningPoles`). Un polo senza zona è un centro di quartiere (stazione, piazza):
  attorno ad esso le fasce valgono come vicino al centro, a partire da `peakPercent`. Un polo con
  zona la impone nel suo raggio (porto, polo industriale, campus), con un bordo irregolare
  deterministico; `strength` indica quanta parte del raggio copre.
- **Zona di arteria** (`arterialZone`): gli isolati affacciati su strade principali o autostrade,
  entro `arterialZoneMaxRadiusPercent`, diventano per esempio commerciali.
- **Smussatura** (`zoningSmoothingIterations`, `zoningSmoothingThreshold`): un isolato prende la
  zona che occupa la maggior parte del perimetro condiviso con i vicini, così spariscono le
  zone "a macchia di leopardo". Poli e arterie non vengono smussati.
- **Regole di conflitto** (`zoneConflictRules`): "se un isolato *zona* confina con *vicino*,
  diventa *sostituta*" (per esempio residenziale accanto a industriale → verde). Senza sostituta
  prende la zona prevalente tra gli altri vicini.

Due isolati sono vicini se hanno un lato in comune. Gli isolati bloccati non cambiano mai zona.
Gli algoritmi sono in `CityZoningUtility`, riusabili da altri plugin di zoning.

### Altezze degli edifici

Ogni lotto riceve un'altezza obiettivo (`CityLot.targetHeight`): l'altezza della zona moltiplicata
per la vicinanza ai centri di densità, la larghezza della strada di affaccio, l'area della
particella e una piccola variazione deterministica. I parametri sono nella sezione *Altezze
edifici* del `CityData`; i centri di densità (`densityCenters`) sono compilati dal plugin di
zoning con il centro città e i centri di quartiere.

L'altezza obiettivo orienta la scelta del prefab (`heightSelectionInfluence`): a parità di peso
vince il prefab di altezza più vicina. L'altezza del prefab è ricavata dai Renderer oppure da
`CityBuilderPrefab.buildingHeightOverride`. `CityLot.buildingHeight` è l'altezza effettiva:
quella del prefab assegnato, se nota, altrimenti quella obiettivo.

### Terreno nella generazione

Con `terrainAwareGeneration` attivo (sezione *Terreno nella generazione* del `CityData`) strade e
lotti leggono i Terrain della scena; senza Terrain non cambia nulla.

- **Strade** (generatore americano): un tratto di strada locale o vicolo più ripido di
  `maxLocalRoadGradeDegrees` non viene costruito, così sui pendii restano le vie lungo le curve di
  livello. Le strade principali restano per la connettività e, oltre `maxMainRoadGradeDegrees`,
  vengono segnalate nel report. Con `useWaterLevel` i tratti sotto `waterLevel` non vengono
  costruiti, tranne le autostrade (ponti).
- **Lotti**: ogni lotto riceve la pendenza del terreno sotto l'impronta
  (`CityLot.groundSlopeDegrees`). Con `steepLotMode = Discard` i lotti oltre
  `maxBuildableSlopeDegrees` o sott'acqua vengono rimossi e l'area resta segnata nel blocco
  (`steep`, `water`); con `Keep` restano e la pendenza è solo annotata.

A runtime o nei test si può fornire un terreno diverso con
`CityTerrain.OverrideSampler = new FunctionTerrainSampler((x, z) => ...)` (rimetterlo a `null`
per tornare ai Terrain della scena).

### Rete a crescita

Con `roadLayout = Growth` nell'`AmericanCityConfig` la rete non è più una griglia ma cresce dal
centro (`CityRoadGrowth`, ispirato a Parish & Müller):

1. le autostrade partono dal centro e deviano leggermente verso le zone più dense;
2. lungo autostrade e strade principali nascono nuove strade principali ogni `majorGridSpacing` metri;
3. dalle strade principali e locali si diramano strade locali a ogni isolato; il lato dell'isolato è
   `localStreetSpacing`, scalato da `centerStreetSpacingScale` / `edgeStreetSpacingScale` secondo la
   densità (centro città e centri di quartiere dei `zoningPoles`);
4. un tratto che incrocia una strada si ferma all'incrocio, un estremo vicino a un nodo o a una strada
   si aggancia, angoli acuti e strade parallele troppo vicine vengono scartati;
5. sui pendii i tratti ruotano verso le curve di livello; sull'acqua passano solo le autostrade
   (vedi *Terreno nella generazione*);
6. alla fine le strade senza uscita vengono potate (le autostrade restano).

Raggio, seme, rotazione e numero di autostrade sono quelli della griglia; le regolazioni fini sono in
`growthTuning`. Abbassando `growthTuning.maxSegments` con l'anteprima dal vivo aperta si vede la città
crescere passo dopo passo. In modalità Growth i vicoli non vengono generati.

L'algoritmo non dipende dall'editor e si può usare anche a runtime:

```csharp
var settings = config.CreateGrowthSettings();
CityRoadGrowthResult result = CityRoadGrowth.Generate(settings, config.BuildDensityCenters(), terrainSampler);
// result.nodes (posizioni) e result.edges (a, b, livello Highway/Major/Local)
```

### Sezione stradale e marciapiedi

Un `RoadProfile` può descrivere la sezione completa della strada:

| Campo | Significato |
|---|---|
| `useCrossSection` | se attivo, `roadWidth` viene calcolata da corsie + sosta + ciclabile + spartitraffico |
| `lanesPerDirection`, `oneWay`, `laneWidth` | corsie (con `oneWay` è il numero totale) |
| `parkingLaneWidth`, `bikeLaneWidth`, `medianWidth` | sosta e ciclabile per lato, spartitraffico centrale (0 = assente) |
| `sidewalkWidth`, `curbHeight`, `curbRadius` | marciapiede per lato, altezza del cordolo, raggio del cordolo agli incroci |
| `sidewalkMaterial`, `curbMaterial` | piano del marciapiede e faccia del cordolo (vuoto = materiale del marciapiede) |
| `markingMaterial`, `centerLineMaterial` | strisce bianche e mezzeria (vuoto = nessuna segnaletica / bianco) |
| `laneMarkings`, `crosswalks`, `crosswalkWidth` | linee di corsia, strisce pedonali |

`roadWidth` resta la carreggiata da cordolo a cordolo; `TotalWidth` include i marciapiedi.
Isolati e lotti arretrano di `BlockSideInset` = marciapiede + `blockInset`, quindi gli edifici
non invadono mai il marciapiede.

Il motore *City Builder Surface Mesher* genera, sotto `RoadDetails`, una mesh per tipo e materiale
(`RoadDetailGeometry`, indipendente dall'editor):

- **marciapiedi** rialzati con cordolo verso la strada; agli incroci gli angoli sono raccordati con
  raggio `curbRadius` (ridotto se il tratto è troppo corto) e la superficie dell'incrocio si allarga
  fino al raccordo; sul lato esterno delle curve un settore circolare chiude il marciapiede; nei vicoli
  ciechi il marciapiede ha la testata;
- **strisce pedonali** sui rami degli incroci con almeno 3 strade, subito dopo il raccordo, e **linea
  di stop** sulle corsie in arrivo (circolazione a destra);
- **segnaletica orizzontale**: mezzeria doppia continua (≥ 2 corsie per senso) o tratteggiata, linee
  di corsia tratteggiate, linee continue a separare sosta e ciclabile, linee dello spartitraffico.

Le rotonde non hanno ancora marciapiedi. I profili senza `sidewalkMaterial` e senza materiali di
segnaletica producono solo la carreggiata, come prima.

**Profili pronti:** *Setup → Road Profile con sezione* crea in `RoadProfiles/CrossSection` i profili
Avenue (2+2 corsie, sosta, marciapiedi 5 m), Street (1+1, sosta, 4 m), Bike Street (ciclabile 1,8 m),
Highway (3+3, spartitraffico, senza marciapiedi) e Alley (4,5 m, senso unico, senza segnaletica), con
materiali base già assegnati. I profili esistenti non vengono toccati.

### Arredo urbano

Uno **Street Furniture Set** (*Create → City Builder → Street Furniture Set*) è una lista di regole che
piazzano prefab lungo i marciapiedi generati dalla sezione stradale. Si assegna al CityManager nella
sezione Strade della finestra del City Builder (**Arredo urbano**): *Genera Arredo Urbano* lo crea sotto
`Generated Street Furniture`, e viene rigenerato anche da *Genera Mesh Strade*.

Ogni regola ha un tipo di posizionamento:

| Posizionamento | Dove | Esempi |
|---|---|---|
| `AlongSidewalk` | ogni `spacing` m lungo i tratti di marciapiede, lontano `endClearance` dagli angoli; lati `Both`, `Staggered` (sfalsati), `Left`, `Right` | lampioni, alberi, panchine, cestini |
| `BlockCorner` | sul raccordo del cordolo di ogni angolo d'isolato | idranti, pali con nome via |
| `JunctionApproach` | sul cordolo alla linea di stop di ogni ramo d'incrocio, lato del traffico in arrivo (o opposto, o entrambi) | semafori, cartelli di stop |

e poi:

- **filtri**: gerarchie stradali (`roadLevels`), profili specifici, marciapiede minimo, numero minimo di
  strade nel nodo;
- **posizione**: distanza laterale dal cordolo, dal centro del marciapiede o dal lato edifici, spostamento
  lungo la strada;
- **orientamento**: verso la strada, verso l'isolato, lungo la strada, verso il traffico in arrivo o casuale,
  più rotazione fissa e casuale; scala casuale;
- **densità e spazio**: probabilità e raggio occupato. Le regole agli incroci vengono piazzate per prime, poi
  quelle lungo i marciapiedi; un oggetto troppo vicino a uno già piazzato viene scartato.

Convenzione dei prefab: pivot al suolo e asse Z verso la carreggiata (per i semafori: verso i veicoli in
arrivo, con il braccio lungo +X sopra la strada). Il piazzamento è deterministico (`seed` del set) e la
parte di calcolo (`StreetFurniturePlanner`) non dipende dall'editor.

*Setup → Arredo urbano di esempio* crea prefab segnaposto (lampione, albero, semaforo, idrante, panchina,
cestino) e un set con regole tipiche, da usare come base per i prefab definitivi.

Se i profili stradali della città non hanno marciapiede (`sidewalkWidth` = 0), *Genera Arredo Urbano*
propone di aggiungerli: 4 m alle strade principali e 3 m a quelle locali. Poi rigenera le mesh delle strade
e l'arredo.

### Traffico

Un **Traffic Set** (*Create → City Builder → Traffic Set*) piazza veicoli statici sulle corsie della rete.
Le corsie sono quelle della sezione stradale dei RoadProfile, la circolazione è a destra. Si assegna al
CityManager nella sezione Strade della finestra del City Builder (**Traffico**). *Genera Traffico* crea i
veicoli sotto `Generated Traffic`, e il traffico viene rigenerato anche da *Genera Mesh Strade*.

Ogni regola ha un tipo:
- **`DrivingLanes`**: veicoli in marcia sulle corsie di marcia, nel verso giusto. Su ogni corsia che arriva
  a un incrocio (3 o più strade) c'è una coda alla linea di stop, con probabilità `queueProbability` e al
  più `maxQueue` veicoli. Il resto è sparso secondo `density` (veicoli ogni 100 m di corsia), con
  `movingGap` di distanza.
- **`ParkingLanes`**: auto in sosta sulle corsie di parcheggio (`parkingLaneWidth` > 0), a posti di
  `vehicleLength + gap` occupati con probabilità `occupancy`, lontano `endClearance` dalle estremità.

I veicoli restano tra le linee di stop dei due estremi di ogni tratto, quindi mai negli incroci o sulle
strisce. Ogni regola filtra per gerarchia stradale (`roadLevels`) e ha piccole variazioni casuali di
posizione e direzione.

Convenzione dei prefab: pivot al suolo al centro del veicolo, +Z verso il muso. Il piazzamento è
deterministico (`seed` del set) e la parte di calcolo (`TrafficPlanner`) non dipende dall'editor.

*Setup → Traffico di esempio* crea veicoli segnaposto (berline di 5 colori, taxi, SUV, furgone, autobus) e
un set con tre regole:
- auto in marcia con code agli incroci;
- autobus sulle strade principali;
- auto in sosta.

### Spazi aperti

Un **Open Space Set** (*Create → City Builder → Open Space Set*) riempie le aree senza edifici: parchi,
cortili, lotti liberi e il suolo attorno agli edifici. Si assegna al CityManager nella sezione Edifici della
finestra del City Builder (**Spazi aperti**). *Genera Spazi Aperti* crea tutto sotto `Generated Open Space`.

Ogni stile si applica alle aree dei blocchi con uno dei suoi `typeIds`. Vince il primo stile della lista
che corrisponde. Tipi di area:

| Tipo | Da dove viene |
|---|---|
| `courtyard`, `vacant` | suddivisione catastale: cortili interni e particelle troppo piccole per un edificio |
| `park` (o altro) | isolati di una zona di spazio aperto (`Open Space Type Id` dello ZoneType) |
| `water`, `steep` | lotti scartati dal terreno |
| `block` | speciale: l'area edificabile di ogni isolato, cioè il suolo attorno agli edifici. Gli oggetti evitano lotti e altre aree |

Uno stile definisce:
- **Suolo**: materiale, quota sopra il terreno, scala della texture.
- **Vialetti**: a croce, in diagonale o entrambi, allineati al lato più lungo dell'area, con larghezza e
  materiale.
- **Centro**: un oggetto (fontana, statua) con una piazza pavimentata attorno.
- **Bordo**: siepi o recinzioni lungo il perimetro, con un varco dove arrivano i vialetti.
- **Oggetti**:
  - lungo i vialetti, rivolti verso il vialetto (panchine, lampioni, cestini);
  - sparsi per densità (oggetti ogni 1000 m²), con distanze minime da bordo, vialetti, edifici e altri
    oggetti.

Convenzione dei prefab: pivot alla base. Per il bordo, larghezza lungo X e +Z verso l'esterno; per gli
oggetti lungo i vialetti, +Z verso il vialetto.

Il suolo viene unito in poche mesh per materiale. La composizione (`OpenSpacePlanner`) è deterministica e
non dipende dall'editor.

**Isolati-parco.** Uno ZoneType con `Open Space Type Id` (es. `park`) non genera lotti: alla rigenerazione,
l'area edificabile dell'isolato diventa un'area di quel tipo. Per spargere parchi nella città americana,
imposta nell'AmericanCityConfig **Park Zone** e **Park Block Share** (quota di isolati, con area minima e
massima). L'estrazione è stabile per isolato.

*Setup → Spazi aperti di esempio* crea:
- siepe, cespuglio, fontana e materiali per prato e vialetti;
- la zona **Parco**;
- un set con stili per parco, cortile, lotto libero e suolo degli isolati.

Riusa alberi, panchine, lampioni e cestini dell'arredo di esempio.

### Edifici modulari

Un **Modular Building Kit** (*Create → City Builder → Avanzate → Modular Building Kit*) compone gli
edifici impilando moduli su una griglia regolare invece di usare prefab interi. Per la città è **un
edificio come gli altri**: nella tavolozza dello stile si trascina tra gli edifici di una zona, accanto ai
prefab (la miniatura ha la fascia *MODULARE*; doppio clic apre il kit nell'Inspector). Kit e prefab hanno ognuno un
**peso** (sotto la miniatura; selezionala per cambiarlo, o clic destro → *Peso*): ogni lotto sceglie tra
gli edifici della zona che ci stanno in proporzione al peso, quindi un kit con peso 10 vale quanto dieci
prefab con peso 1. Se nessun prefab entra nella particella, il lotto usa un kit. Le impostazioni della zona
mostrano la quota di lotti modulari che ne risulta. Nelle impostazioni della zona,
*+ Kit modulare di esempio* ne aggiunge uno con moduli segnaposto. Le zone che usavano il vecchio campo
*Modular Kit* e la vecchia *quota modulare* vengono convertite da sole: il kit diventa una voce della lista
degli edifici, con il peso che dà la stessa quota (al massimo 100: una quota del 100% diventa peso 100).

- **Griglia**: larghezza del modulo (es. 4 m), altezza del piano terra e dell'interpiano.
- **Proporzioni**: `maxSlenderness` (predefinito 7) limita l'altezza a N volte il lato corto
  dell'impronta, così i lotti stretti non diventano torri ad ago; 0 = nessun limite.
- **Lotti**: moduli minimi e massimi sul fronte e in profondità. Una zona con kit e senza Block Layout
  Profile usa la suddivisione catastale con particelle dimensionate sul kit. Ogni lotto è il rettangolo
  più grande, in moduli interi, che entra nella particella. Con un profilo di layout, il kit viene usato
  dall'operazione di suddivisione. Se la zona ha anche prefab interi, la scelta tra kit e prefab
  segue i pesi.
- **Stili**: ognuno ha un intervallo di altezze, un numero minimo e massimo di piani e i suoi pezzi:
  - piano terra (vetrine, lobby) e ingresso, al centro del fronte su strada;
  - facciata: un modulo principale per edificio, più una variazione per colonna;
  - parapetti, coperture e oggetti sul tetto;
  - gradoni (`setbacks`): oltre una quota la sagoma rientra di N moduli e la parte scoperta diventa
    terrazza con parapetti.

I piani sono `1 + round((altezza obiettivo − piano terra) / interpiano)`, quindi gli edifici seguono le
altezze calcolate da *Altezze degli edifici*. Lo stile si sceglie in base all'altezza obiettivo del lotto.

Convenzione dei pezzi:
- facciate, piano terra, ingressi e parapetti: pivot in basso al centro della faccia esterna, +Z verso
  l'esterno, larghezza lungo X;
- coperture: pivot al centro della cella, alla quota del tetto;
- oggetti sul tetto: pivot alla base.

Con `combineMeshes` attivo, lo spawn unisce per materiale i pezzi composti solo da mesh, senza
istanziarli, e aggiunge un BoxCollider con l'ingombro dell'edificio. Il risultato è pochi oggetti per
edificio. I pezzi con altri componenti (LODGroup, luci, script) vengono istanziati come prefab.

La composizione (`ModularBuildingPlanner`) è deterministica per lotto e non dipende dall'editor.

*Setup → Kit di edifici modulari di esempio*, o il pulsante nell'inspector dello ZoneType, crea moduli
segnaposto e un kit con due stili: palazzine in mattoni fino a 30 m e torri per uffici a gradoni.
Dopo aver assegnato o cambiato il kit, **rigenera i lotti** e poi spawna gli edifici.

### Isolati rettangolari e preset Manhattan

La griglia americana accetta spaziature diverse per i due assi locali:

- `majorGridSpacing` / `majorGridSpacingZ`: lato della cella principale in X e in Z (0 = come X);
- `localStreetSpacing` / `localStreetSpacingZ`: distanza tra le strade locali parallele a Z e a X;
- `localAvenueProfile`: profilo delle strade locali parallele a Z (le "avenue"); vuoto = `localStreetProfile`.

Il pulsante **Applica preset Manhattan** (strumenti American City nella finestra del City Builder)
imposta isolati da circa 160 × 107 m (avenue ogni 160 m lungo X, strade trasversali ogni 107 m lungo
Z, celle principali 480 × 535 m), spaziatura uniforme dal centro al bordo, nessun vicolo e nessuna
autostrada radiale (`highwayCount` ora può essere 0), e collega i profili Avenue/Street/Highway/Alley.
Da codice: `config.ResetToManhattanDefaults()` imposta solo i numeri, senza toccare i profili.

---

## Strumenti Editor

Finestra principale: **Tools → City Builder → City Builder** (vedi *Primi passi*). Gli strumenti di dettaglio
sono nella finestra completa: **Tools → City Builder → Avanzate → Strumenti completi**, con queste schede:

| Tab | Funzione |
|---|---|
| **Paths** | Aggiunta/rimozione nodi e segmenti in Scene View |
| **Blocks** | Lancio rilevamento isolati + visualizzazione |
| **Zoning** | Assegnazione zona per isolato |
| **Buildings** | Anteprima prefab e spawn manuale |
| **Procedural Generation** | Pipeline passo per passo, anteprima dal vivo e controlli di qualità |
| **Tools** | Mesh stradale, appiattimento terreno, utility |
| **Statistics** | Metriche città (nodi, segmenti, isolati, lotti) |

### Pipeline e anteprima dal vivo

La scheda **Procedurale** mostra i passi del plugin process attivo (strade, planarizzazione,
isolati, zoning, lotti, controlli). Per ognuno indica:

- lo stato: eseguito (verde), da rifare (giallo: è cambiato un passo precedente o la
  configurazione), saltato (grigio), errore (rosso);
- tempo impiegato e conteggi dopo il passo (nodi, segmenti, isolati, lotti);
- avvisi ed errori, espandibili.

**▶ da qui** riesegue il passo e i successivi, **solo** esegue soltanto quel passo: per esempio si
cambia il profilo di layout e si rifanno solo i lotti, senza toccare strade e isolati. Il primo
passo aggiunge alla rete esistente, quindi chiede conferma se la città non è vuota.

Con **Anteprima dal vivo** attiva, ogni modifica della configurazione rigenera dopo ~0,3 s strade,
isolati e zoning (lotti opzionali) in una città temporanea mai salvata, disegnata nella Scene View al
posto di quella reale. **Applica alla città** sostituisce la rete stradale con quella dell'anteprima
e riesegue i passi da *Rilevamento isolati* in poi, in un'unica operazione annullabile; gli isolati
bloccati nella stessa posizione conservano i loro lotti.

I **controlli di qualità** elencano nodi isolati, segmenti non validi, isolati degeneri, senza
zoning o senza lotti e lotti degeneri. **Mostra** seleziona l'elemento e lo inquadra; clic
successivi passano al seguente.

### Interazione Scene View
L'overlay **Punti strada** nella Scene View espone sempre la modalità corrente e le azioni
disponibili:

- **Seleziona / Sposta**: click su un punto, poi trascina il gizmo; click su una strada per
  selezionarla.
- **Aggiungi**: click sul terreno per creare un punto; `Shift+click` crea e collega punti in
  sequenza.
- **Connetti**: click sul punto iniziale e poi su quello finale.
- `Shift+click` su una strada in modalità Seleziona inserisce un punto nella posizione cliccata,
  preservando la forma delle curve Bézier.
- `Canc` elimina il punto o segmento selezionato dopo una conferma; `Esc` annulla modalità e
  selezione.

Le stesse azioni sono disponibili nell'Inspector della selezione. Eliminare un punto rimuove
anche i segmenti collegati; eliminare un segmento conserva i due punti estremi. Tutte le modifiche
supportano Undo (`Ctrl+Z`).

### Prefab Building
Aggiungere il componente **`CityBuilderPrefab`** a ogni prefab edificio:

| Campo | Descrizione |
|---|---|
| `footprintSize` | Dimensione impronta (X=larghezza, Y=profondità) su piano XZ |
| `frontageOffset` | Offset locale del fronte edificio |
| `frontageDirection` | Normale del fronte (per edifici non ortogonali) |
| `autoComputeFromRenderers` | Calcola automaticamente dalle bounding box dei Renderer |

---

## AI Tagging

Il sistema integra un client LLM locale per classificare automaticamente i prefab edificio.

**Prerequisiti**: un server OpenAI-compatibile (LM Studio, Ollama, …) con un modello vision. L'URL predefinito è `http://localhost:11434`; un server remoto si imposta in **LLM Client Settings** (salvato in EditorPrefs).

**Workflow**:
1. Aprire **Tools → City Builder → Avanzate → LLM Bulk Classifier**
2. Selezionare i prefab da classificare
3. Il sistema cattura uno screenshot del prefab, costruisce un prompt con i `ZoneType` disponibili e invia al modello
4. La risposta JSON (`{ "description": "...", "zoneTypeDisplayNames": [...] }`) viene salvata nei campi `description` e `zoneTypeTags` del componente `CityBuilderPrefab`

**Finestre AI**:
- `LLMClientSettingsWindow` — configura endpoint e modello
- `LLMBulkClassifierWindow` — classifica batch di prefab
- `LLMClientRequestPreviewWindow` — debug request/response

---

## Sistema Plugin

I plugin sono scoperti automaticamente tramite `TypeCache`. Devono avere un costruttore pubblico senza
parametri, implementare il contratto della categoria ed essere decorati con `CityPlugin`:

```csharp
[CityPlugin("acme.roads", "ACME Roads", CityPluginCategory.RoadNetwork,
    "Generatore stradale custom", Version = "1.2.0", Order = 100)]
[CityPluginDependency("bsc.default.planarization", Optional = true)]
public class MyRoadPlugin : IRoadNetworkGenerationPlugin
{
    public CityGenerationReport GenerateRoadNetwork(CityGenerationContext context)
    {
        return new CityGenerationReport();
    }
}
```

`CityGenerationContext` è per-esecuzione: non servono singleton per passare stato tra plugin.
Un process plugin può implementare `ICityPipelineContributor` e restituire una sequenza ordinata di
`ICityPipelineStep`. `CityStandardPipeline.CreateSteps` costruisce i passi standard e accetta
factory per sostituire il generatore stradale o lo zoning (è ciò che fa `AmericanFullProcessPlugin`).
I passi con gli id standard (`roads`, `blocks`, `zoning`, `lots`) abilitano l'anteprima dal vivo;
i plugin senza passi dichiarati vengono mostrati come un passo unico e non hanno anteprima.
`CityPipelineRunner.Run` esegue un intervallo di passi, anche con una lista di passi propria.

### Estensioni dell'editor

- `ICityBuilderToolbarExtension`: comandi nella barra superiore.
- `ICityBuilderPanelExtension`: pannelli aggiuntivi.
- `ICitySceneViewExtension`: handle e overlay nella Scene View.
- `ICityProcessPluginEditorUI`: configurazione del process plugin.
- `ICityConfigEditorTools`: strumenti mostrati nella tab Tools solo quando è attivo il
  `CityConfig` compatibile.

Esempio di strumento specifico:

```csharp
public sealed class MedievalCityTools : ICityConfigEditorTools
{
    public Type ConfigType => typeof(MedievalCityConfig);
    public int Order => 100;
    public string Title => "MEDIEVAL CITY";

    public void DrawTools(CityConfig config, CityManager manager)
    {
        if (GUILayout.Button("Genera mura")) { /* ... */ }
    }
}
```

### Plugin DLL

Le DLL vengono importate normalmente da Unity e accompagnate da un `CityPluginManifest`.
Il loader verifica API, versione semantica, dipendenze, assembly e whitelist delle categorie.
Usare **Tools → City Builder → Refresh External Plugins** dopo una modifica.

### Motori di generazione stradale

La generazione visuale delle strade è separata dai dati della città. Il City Builder converte la rete
in una `RoadNetworkBuildRequest` contenente polilinee campionate, larghezze, profili, materiali e
giunzioni. Un motore esterno deve implementare `IRoadMeshGenerationEngine`:

```csharp
[RoadMeshEngine("acme.external-roads", "External Roads")]
public sealed class ExternalRoadEngine : IRoadMeshGenerationEngine
{
    public RoadMeshBuildResult Build(RoadNetworkBuildRequest request)
    {
        foreach (RoadPathBuildData road in request.paths)
        {
            // Passa road.points, road.width e road.profile all'asset esterno.
        }
        return new RoadMeshBuildResult { succeeded = true };
    }

    public bool Clear(RoadNetworkBuildRequest request)
    {
        // Rimuove solo l'output prodotto da questo motore.
        return true;
    }
}
```

L'engine viene scoperto automaticamente e appare nel menu **Motore strade**. Un'integrazione Editor
può implementare anche `IRoadMeshGenerationEngineEditorUI` per mostrare impostazioni proprie.

Il motore integrato costruisce ribbon con giunti miter limitati, indicizza spazialmente i tratti,
rileva crossing geometrici anche senza nodi condivisi e genera patch di intersezione dedicate.
Incroci con differenza di quota significativa vengono considerati sovrappassi e non vengono uniti.

### Pipeline di layout dei blocchi

Un `BlockLayoutProfile` contiene una sequenza ordinata di asset `BlockLayoutOperation`. Il profilo
può essere assegnato allo `ZoneType` e sostituito sul singolo `CityBlock`. Le operazioni built-in
sono primitive combinabili (`Frontage`, `Grid Fill`, `Centered Reserved Area`, `Scatter`, `Subdivision`): concetti
come un quartiere denso o un parco centrale sono quindi preset di asset e non modalità del core.

Un'integrazione esterna aggiunge operazioni derivando `BlockLayoutOperation`. Il nuovo tipo appare
automaticamente nel menu **+ Operazione** dell'Inspector del profilo:

```csharp
[CreateAssetMenu(menuName = "City Builder/Layout Operations/ACME")]
public sealed class AcmeLayoutOperation : BlockLayoutOperation
{
    public float customParameter = 10f;

    public override void Execute(BlockLayoutOperationContext context)
    {
        if (!CanExecute(context)) return;
        // Aggiungere risultati a context.lots e aree semantiche a
        // context.reservedAreas. Le operazioni successive li vedranno.
    }
}
```

#### Area edificabile e suddivisione in particelle

All'inizio della generazione dei lotti ogni blocco calcola la sua **area edificabile**
(`CityBlock.buildableVertices`, disponibile anche in `BlockLayoutOperationContext.buildableArea`):
il poligono delle mezzerie arretrato, lato per lato, di metà carreggiata della strada reale +
`blockInset` del `RoadProfile` + 0,5 m di margine. Lati della stessa retta serviti da strade
diverse producono un gradino; un lato più corto del suo arretramento sparisce. Se il blocco è
troppo piccolo l'area resta vuota e i layout ricadono sulla verifica per lato. Il renderer la
mostra come contorno interno del blocco (al posto dell'inset approssimato quando è selezionato).

L'operazione **Subdivision** (`SubdivisionBlockLayoutOperation`, menu **+ Operazione** del profilo
o *Create ▸ City Builder ▸ Layout Operations ▸ Subdivision*) taglia l'area edificabile come un
piano di lottizzazione:

1. sceglie come fronte un lato che dà sulla strada (preferendo la stessa strada del pezzo padre);
2. se il pezzo è più profondo di `lotDepth × depthTolerance` stacca una striscia parallela alla strada;
3. altrimenti, se è più largo di `lotWidth × widthTolerance`, lo divide perpendicolarmente;
4. ogni particella affacciata su strada riceve il prefab che ci entra davvero (centrato sul fronte,
   preferendo quelli che ne coprono almeno `minimumFill`); la scelta passa dal plugin di selezione
   e usa il seed del blocco.

I pezzi interni senza accesso alla strada diventano aree `courtyard` e le particelle in cui non
entra nessun prefab aree `vacant` (disattivabili dall'Inspector). Ogni lotto conserva la forma della
sua particella in `CityLot.parcelVertices`, mentre `vertices` resta il rettangolo dell'impronta
`[frontL, frontR, backR, backL]` usato da spawner e renderer. `CityLotSubdivider.Subdivide` è
pubblico: un'operazione esterna può riusare il taglio e scegliere i prefab a modo suo.

### Seed per blocco

Ogni scelta casuale del layout (prefab, gap, offset e rotazioni) usa il seed del blocco,
`CityBlock.GetLayoutSeed(cityData.lotLayoutSeed)`. Il seed dipende dalla posizione del blocco
(baricentro arrotondato al metro) e dalla sua variante (`seedOffset`), mai dall'ordine dei blocchi:
aggiungere o rimuovere un blocco non cambia gli altri. Le operazioni di layout esterne trovano lo
stesso valore in `BlockLayoutOperationContext.seed` e i plugin di selezione in
`CityLotSelectionContext.blockSeed`.

Dal pannello del blocco selezionato (tab Zone / Lotti) si passa a un'altra variante, si rigenera
il singolo blocco o lo si blocca. Un nuovo rilevamento dei blocchi (`CityManager.ReplaceBlocks`)
conserva zoning, override e variante dei blocchi rimasti nella stessa posizione; quelli bloccati
conservano anche i lotti e vengono saltati da zoning e generazione lotti.

Plugin built-in disponibili:

| Plugin | Classe |
|---|---|
| Block detection | `DefaultBlockDetectionPlugin` |
| Lot layout (frontage) | `DefaultLotLayoutPlugin` |
| Lot selection (pesata) | `DefaultLotSelectionPlugin` |
| Lot selection (random) | `RandomLotSelectionPlugin` |
| American city network | pipeline in `AmericanCityConfig` |

---

## Struttura cartelle

```
BSCCityBuilder/
├── Assets/
│   ├── RoadProfiles/       # RoadProfile ScriptableObject
│   ├── Settings/           # CityConfig ScriptableObject
│   └── ZoneTypes/          # ZoneType ScriptableObject
├── Editor/
│   ├── AI/                 # LLM client e finestre AI
│   ├── Inspectors/         # Custom Inspector (ZoneType, CityBlock, CityBuilderPrefab)
│   ├── Plugins/            # CityGenerationPipelineHost, CityExternalPluginLoader
│   ├── Roads/              # Registry, host e motore superfici stradali
│   ├── Tools/              # CityBuildingSpawner, CityRoadPlanarizer, CitySceneHandle
│   └── Windows/            # CityBuilderWindow e tab
└── Scripts/
    ├── Components/         # CityBuilderPrefab (MonoBehaviour)
    ├── Config/             # AmericanCityConfig, CityPluginSettings
    ├── Core/               # CityData, CityNode, CitySegment, CityBlock, CityLot
    ├── Generation/         # Plugin interfaces e implementazioni default
    ├── Management/         # CityManager
    ├── Plugins/            # CityPluginRegistry, CityPluginManifest
    └── Rendering/          # CityRenderer
```

---

## Note di sviluppo

- Le query sui nodi più vicini usano distanza planare **XZ** (non 3D) per correttezza su terreni inclinati.
- Nei namespace `BSCCityBuilder.Editor.*`, usare `UnityEditor.Editor` qualificato per evitare conflitti tipo-vs-namespace.
- I percorsi degli asset sono ricavati dalla posizione del package tramite `CityBuilderAssetPaths`.
- I manifest delle DLL vengono validati da `CityExternalPluginLoader`; Unity resta responsabile
  dell'import e del caricamento dell'assembly.
