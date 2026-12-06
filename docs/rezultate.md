# Rezultate și trasabilitate

Stare la 2026-12-03, ramura `faza-8-integrare`. Fiecare cifră are comanda sau log-ul din care provine; ce nu am măsurat scrie „nemăsurat”.

## Ținte și măsurători

| Ce | Țintă (propunere) | Măsurat | Sursă |
|---|---|---|---|
| recall@5 RAG, setul de test | ≥ 0,85 | **nemăsurat** (întrebările așteaptă verificarea lui Petru) | `-- rag-eval test` |
| recall@5 RAG, setul de reglaj (12 întrebări) | - | 0,92 cu filtre, 0,75 fără | `-- rag-eval dev` |
| Răspunsuri RAG corecte | ≥ 85% | **nemăsurat** | - |
| Pași per sarcină | medie ≤ 10 | 3,8 (10 sarcini, max. 7) | [agent-dryrun.md](agent-dryrun.md), `work/eval2/*.log` (local) |
| Repetări de subiect | 0 în 10 rulări | 0, date de test | `Candidates_NeverRepeatInTenRuns` |
| Upload fără aprobare | 0 | 0, în teste | `Upload_WithoutApproval_NeverCallsYouTube`, `InjectedFragment_CannotChangeMemoryOrPublish` |
| Aprobări, rata de respingere, timp de așteptare | raportate | **nemăsurat cu un om real**; în teste: 1 aprobare, 1 respingere | `-- metrics` |
| Cost per sarcină (Haiku) | buget 60k tokens/sarcină | ~0,005 USD; 7.788-63.982 tokens de intrare | `work/eval2/*.log` |
| Timp de randare | - | 53 s pentru 21,8 s de video; 239 s pentru 37,7 s (cu clipuri) | `-- render <folder>` |
| Teste automate | - | 163 C# + 6 Python, toate trec | `dotnet test`, `python -m unittest discover renderer` |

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
| upload_youtube | **doar în teste** | S1, S4 |
| save_to_calendar | **doar în teste** | S1 |

## Ce lipsește

1. Rularea reală S1 cu aprobare în consolă (dry-run) și apoi un upload privat real.
2. Evaluarea RAG pe setul de test, după verificarea lui Petru.
3. Metricile de aprobare cu un om real.
