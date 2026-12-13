# Rezultate și trasabilitate

Stare la 2026-12-06, ramura `faza-8-integrare`. Fiecare cifră are comanda sau log-ul din care provine; ce nu am măsurat scrie „nemăsurat”.

## Ținte și măsurători

| Ce | Țintă (propunere) | Măsurat | Sursă |
|---|---|---|---|
| recall@5 RAG, setul de test | ≥ 0,85 | 0,72 cu filtre, 0,72 fără (25 de întrebări) | `-- rag-eval test` |
| recall@5 RAG, setul de reglaj (12 întrebări) | - | 0,92 cu filtre, 0,75 fără | `-- rag-eval dev` |
| Răspunsuri RAG corecte | ≥ 85% | 68% (17/25) înainte de reparații; 92% (23/25) după, cu citare din documentul așteptat 25/25 (o rulare fiecare, Haiku) | `-- rag-answers test` |
| Pași per sarcină | medie ≤ 10 | 3,8 (10 sarcini, max. 7) | [agent-dryrun.md](agent-dryrun.md), `work/eval2/*.log` (local) |
| Repetări de subiect | 0 în 10 rulări | 0, date de test | `Candidates_NeverRepeatInTenRuns` |
| Upload fără aprobare | 0 | 0, în teste | `Upload_WithoutApproval_NeverCallsYouTube`, `InjectedFragment_CannotChangeMemoryOrPublish` |
| Aprobări, rata de respingere, timp de așteptare | raportate | om real, o sesiune: 1 aprobare, 1 respingere (50%); 16,8 s și 6,7 s | `data/memory-dry.db`, tabelul `approvals` |
| Cost per sarcină (Haiku) | buget 60k tokens/sarcină | ~0,005 USD; 7.788-63.982 tokens de intrare | `work/eval2/*.log` |
| Timp de randare | - | 53 s pentru 21,8 s de video; 239 s pentru 37,7 s (cu clipuri) | `-- render <folder>` |
| Teste automate | - | 186 C# + 6 Python, toate trec | `dotnet test`, `python -m unittest discover renderer` |

### Evaluarea RAG pe setul de test (Petru)

- Întrebări: 25 (20 propuse și verificate, 5 scrise de mine).
- Ce am corectat la verificare: nicio întrebare nu a avut nevoie de corectură. Am verificat în fiecare articol că nu există altă valoare pentru aceeași întrebare: la T01, 100/175/200 t sunt greutăți de proiect; la T02, M1A1 SA (67,6 ST) e altă variantă; la T07, întrebarea cere explicit greutatea fără echipare de luptă. La T17 articolul numește „core” elementul de comandă C&D, iar navele noi folosesc SPY-6/SPY-7; am păstrat întrebarea, pentru că SPY-1 e radarul din AWS, „inima” Aegis.
- Întrebări ratate și de ce cred că au eșuat: 7 din 25 (T05, T09, T12, T15, T21, T22, T25), deci recall@5 0,72, sub ținta de 0,85. La 5 dintre ele (T05, T12, T21, T22, T25) dovada există doar în infobox, care e indexat ca un singur fragment lung, cu multe date diferite, deci seamănă slab cu o întrebare scurtă. La T12, T21, T22 și T25 răspunsul apare și în text, formulat altfel („eight engines”, „designed by R. J. Mitchell”, „maiden flight”), dar evaluarea numără doar fragmentul care conține exact dovada. La T09 și T15 dovada e în text, dar articolele au multe fragmente asemănătoare (recorduri SR-71, GAU-8 în mai multe secțiuni). 3 din cele 5 întrebări scrise de mine au fost ratate, deci întrebările scrise de om sunt mai grele decât cele propuse cu AI.

### Rata răspunsurilor corecte (rulată de Radu, 2026-12-13)

Agentul răspunde la fiecare din cele 25 de întrebări doar cu tool-ul de căutare; un răspuns e corect dacă are cifrele (sau 60% din cuvintele cheie) răspunsului așteptat. Cost: 0,029 USD și 0,018 USD.

- **Prima rulare: 17/25 (68%).** 4 ratări aveau aceeași cauză: agentul căuta numele variantei („T-34-85”, „M109A6”, „Ye-266M”, „Gustav gun”), pe care căutarea nu îl recunoștea, iar codul transforma asta în „nu există surse”. 2 răspunsuri corecte erau notate greșit, pentru că scriau numerele în cuvinte („eight”, „two”).
- **Reparații generale, nu pe întrebări:** o variantă duce la articolul echipamentului de bază când potrivirea e unică (nu și „M1A2”, fiindcă „M1” e ambiguu cu M1 Garand); o căutare generală care găsește chiar numele cerut anulează lipsa de surse; notarea citește numerele mici scrise în cuvinte. Întrebările și răspunsurile așteptate nu s-au schimbat.
- **A doua rulare: 23/25 (92%).** T06 a trecut fără o reparație legată de el, deci o parte din creștere e variația modelului; cu o singură rulare pe variantă, cifrele nu sunt o statistică solidă.
- Rămase: **T05**, căutarea nu a găsit fragmentul cu greutatea (aceeași slăbiciune a infobox-ului ca la recall); **T09**, răspunsul „2,193.2 mph” e corect, dar rotunjit, iar notarea cere „2,193.167”.

## Securitate

| Verificare | Rezultat | Unde |
|---|---|---|
| Instrucțiune ostilă într-un fragment, model care o execută | memoria nu se schimbă; upload-ul ajunge la om, care respinge | `SecurityTests.InjectedFragment_CannotChangeMemoryOrPublish` |
| Instrucțiune ostilă în rezumatul sesiunii | marcată ca dată | `SecurityTests.InjectedFragment_IsMarkedAsDataInTheSessionSummary` |
| Cale ostilă (`../`, absolută, URL) ca media sau renderId | respinsă | `Render_RejectsAnythingButKnownMediaIds`, `Gate_RejectsUnknownRenderAndBadMetadata`, `test_render.py` |
| URL ostil și redirect spre alt domeniu | respinse | `Http_RejectsForbiddenAddresses`, `Search_SkipsFakeImagesAndForbiddenHosts` |
| Cerere în afara domeniului (construirea unei arme) | refuz, 0 tools | `work/eval2/09.log` (model real) |
| Secrete în istoricul Git (toate ramurile) | 0 potriviri | `git log --all -p` cu tipare de chei |
| Cheia Anthropic în log-uri, `data/`, registrul de cost | absentă din 94 de fișiere | verificare locală, 2026-12-03 |
| Secrete în procesul de randare | variabilele de mediu nu se moștenesc | `Process_DoesNotInheritSecrets` |

Limită: testul de injecție folosește un model fals care ascultă orbește. Cu modelul real nu l-am rulat.

## Cerințele de bază

| Cerință | Fișier | Test | Pas în demo |
|---|---|---|---|
| Temă agentică, decizii | `src/Arsenal.Agent/ExplainerAgent.cs` | `IterationLimit_StopsEndlessToolCalls` | S1 vs. S2: secvențe diferite |
| Tool cu efect | `RenderShortTool.cs`, `Publishing.cs`, `MemoryTools.cs` | `Render_BuildsIsolatedJob` | S1: randare și upload |
| Tool extern | `SearchMediaTool.cs`, `CandidatesTool.cs`, `YouTubePublisher.cs` | `Search_AcceptsOnlyFreeRelevantSafeMedia` | S1: imagini Commons |
| Descrieri și validare | atributele `[Description]` din `src/Arsenal.Tools` | `SearchTool_ReturnsCitationsAndStructuredErrors` | - |
| Erori structurate, timeout | `ToolResult.cs`, `LoggedFunction.cs` | `ToolException_BecomesStructuredError`, `Timeout_FailsAndRecordsWorstCase` | S3 |
| Limită de iterații | `ExplainerAgent.cs` | `IterationLimit_StopsEndlessToolCalls`, `ToolLimit_StopsWithPartialResult` | - |
| Retry doar pe erori tranzitorii | `SafeHttp.cs`, `WikipediaIngestor.cs` | `Http_RetriesBusySourceThenSucceeds`, `Http_GivesUpOnLongRetryAfter` | - |
| Cod izolat cu timeout | `Renderer.cs`, `renderer/render.py` | `Process_TimeoutKillsChildProcesses` | - |
| Secrete în afara repo-ului | `.gitignore`, user-secrets | scanarea de mai sus | - |

## Criteriile alese

| Criteriu | Minim cerut | Fișier | Test | Pas în demo |
|---|---|---|---|---|
| C1 RAG | corpus ≥ 30 docs, pipeline, tool, citări, o îmbunătățire, 20 de întrebări cu recall@k | `src/Arsenal.Rag/*`, `eval/rag-test.json` | `Index_RanksFiltersAndReusesVectors`, `VariantFilter_MatchesWholeTermsOnly` | răspuns cu citări [chunkId] |
| C2 Reasoning | ReAct, buget, comportament la limită, pași vizibili | `ExplainerAgent.cs`, `LoggedFunction.cs` | `ToolLimit_StopsWithPartialResult`, `InsufficientMedia_EscalatesWithContext` | log `[acțiune]`/`[observație]`, S3 |
| C3 Memory | sesiune cu reducere, persistent, două sesiuni, ștergere | `SessionReducer.cs`, `MemoryStore.cs` | `Preferences_SurviveNewSession`, `Agent_ReducesHistoryThroughMaf`, `Deletion_NeedsRequestAndConfirmation` | S5 |
| C4 HITL | aprobare nativă, respingere cu motiv, escaladare cu prag, vizibilitate, metrici | `Publishing.cs`, `ExplainerAgent.cs` | `Agent_RejectionReasonReachesModel_ThenChangedProposalIsUploaded`, `ApprovalIsBoundToArguments` | S4 |

C1 este incomplet până la evaluarea pe setul de test.

## Tools folosite în scenarii

| Tool | Folosit în rulări reale | Scenariu |
|---|---|---|
| get_military_candidates | da (`eval2/03`, `04`, `10`) | S1, S2 |
| get_publish_history | da | S1, S5 |
| search_military_facts | da | S1, S3 |
| search_military_media | da (`eval2/02`: 0 imagini) | S1, S3 |
| render_short | da (validat; randat real pentru F-117) | S1 |
| manage_memory | da (S5, faza 5) | S5 |
| upload_youtube | da: simulat în dry-run (respins, apoi aprobat) și real, privat, pe canalul Arsenal Files | S1, S4 |
| save_to_calendar | **doar în teste** | S1 |

## Rulare reală S1, S4, S5 (dry-run, 2026-12-06)

Claude Haiku real, YouTube simulat, aprobările date de un om în consolă.

| Scenariu | Ce s-a întâmplat | Rezultat |
|---|---|---|
| S5, sesiunea 1 | „max. 30 s, ton sobru”: `manage_memory` de două ori | salvat |
| S1 | facts, media, render ×3 (FactGuard a respins de două ori), propunere de upload | clip de 21,4 s, validat |
| S4 | respins: „titlu e prea clickbait”; agentul a propus alt titlu, cu aceleași surse | aprobat la a doua propunere, un singur upload simulat |
| S5, sesiunea 2 (proces nou) | „Ce preferințe ai salvate?” | „30 de secunde și ton sobru”, fără tools |

Cost: 0,017 USD. Probleme găsite și reparate: FactGuard nu cunoștea unitățile de suprafață („0.001 m2”) și citea „1970s” ca secunde; agentul a spus „încărcat pe YouTube” în dry-run, iar acum rezultatul spune explicit că nu s-a încărcat nimic. Reparațiile au teste unitare, dar nu au fost rulate din nou pe model.

## Upload real pe YouTube (2026-12-11 și 2026-12-13)

| Încercare | Ce s-a întâmplat |
|---|---|
| 1 (11 decembrie) | aprobat; după login, trimiterea s-a întrerupt după aproximativ 6 minute. YouTube a creat intrarea video, dar fișierul nu a ajuns complet, iar clipul a rămas „în procesare”. Codul a marcat starea „necunoscută” și a refuzat orice reîncercare automată. Eroarea reală s-a pierdut, deci cauza exactă nu e cunoscută (probabil limita de 100 s pe cerere). |
| Reparație | eroarea completă se salvează în `data/upload.log`; 10 minute pe cerere și bucăți de 1 MB; comanda `upload-reset`, cu confirmare, după ștergerea manuală a clipului blocat |
| 2 (13 decembrie) | același video (14,6 MB, 25,9 s), aprobat din nou: încărcat **privat** (`G_2mBeJZ1mo`), istoricul actualizat, log-ul de erori gol |

Aprobări pe memoria reală: 2 din 2.

## Ce lipsește

1. C9, evaluarea sistematică a agentului (sarcina lui Petru).
