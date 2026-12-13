# Arsenal Files Producer

Agent AI care face clipuri verticale scurte (Shorts) despre istoria și ingineria echipamentelor militare. Primește o cerere („Fă un clip despre de ce e F-117 greu de detectat”), caută fapte într-un corpus verificat, alege imagini cu licență liberă, scrie scenariul, verifică fiecare cifră, randează video-ul și îl încarcă **privat** pe YouTube numai după aprobarea omului. Când îi lipsesc surse sau imagini, se oprește și explică ce lipsește.

Echipa 4: **Asoltanei Radu** (agent, tools, C2 Reasoning, C3 Memory, C4 HITL, codul C1) · **Sandru Petru** (setul de evaluare RAG și rularea lui). Proiect pentru „Dezvoltarea aplicațiilor bazate pe agenți AI”.

Rezultate măsurate și trasabilitatea cerințelor: [docs/rezultate.md](docs/rezultate.md).

## Cum funcționează

```
utilizator ──► Agent ReAct (Microsoft Agent Framework + Claude)
                 │  decide singur ce tool apelează și când a terminat
                 ├─ citire: get_military_candidates · get_publish_history · search_military_facts · search_military_media
                 ├─ efect:  render_short · save_to_calendar · manage_memory
                 └─ efect:  upload_youtube ──► OPRIRE: omul aprobă sau respinge cu motiv
codul impune: buget (12 iterații, 20 de tools, 20 min) · FactGuard · licențe · idempotență · escaladare
```

| Tool | Ce face | Sistem | Tip |
|---|---|---|---|
| `get_military_candidates` | aniversări potrivite cu corpusul + subiecte nefolosite | Wikimedia „On this day” | citire, extern |
| `get_publish_history` | subiecte publicate și preferințe | SQLite | citire |
| `search_military_facts` | căutare semantică, cu `chunkId` de citat | index vectorial local | citire |
| `search_military_media` | poze cu licență verificată | Wikimedia Commons | citire, extern |
| `render_short` | verifică cifrele (FactGuard) și randează MP4 1080×1920 | Python/FFmpeg, proces separat | efect |
| `upload_youtube` | upload privat, **cere aprobare** | YouTube Data API v3 | efect, extern |
| `save_to_calendar` | intrare în calendarul de conținut | SQLite | efect |
| `manage_memory` | salvează sau șterge preferințe, la cerere | SQLite | efect |

| Proiect | Rol |
|---|---|
| `src/Arsenal.Core` | tipuri comune: `ToolResult`, `TaskOutcome`, `AgentBudget` |
| `src/Arsenal.Data` | SQLite: memorie, aprobări, upload-uri, cache media |
| `src/Arsenal.Rag` | ingestie Wikipedia, chunking, embeddings locale, căutare |
| `src/Arsenal.Tools` | tools-urile, FactGuard, randare, publicare |
| `src/Arsenal.Agent` | agentul ReAct, bugetul de cost, reducerea sesiunii, aprobarea |
| `src/Arsenal.Cli` | consola și comenzile locale |
| `renderer/` | randarea Python/FFmpeg |

## Criteriile alese (nota țintă 9)

| Criteriu | Pe scurt | Unde |
|---|---|---|
| C1 RAG | 65 de articole (3.071 de fragmente), embeddings `bge-small-en-v1.5` locale, căutare exactă, filtre pe echipament și variantă, o reformulare, citări | `src/Arsenal.Rag`, `eval/` |
| C2 Reasoning | ReAct prin function calling-ul MAF; buget de iterații și de tools; la limită rezultat parțial sau escaladare; pași în log | `ExplainerAgent.cs`, `LoggedFunction.cs`, `TaskContext.cs` |
| C3 Memory | fereastră glisantă cu rezumat determinist; preferințe și istoric în SQLite; ștergere la cerere | `SessionReducer.cs`, `MemoryStore.cs`, `MemoryTools.cs` |
| C4 HITL | aprobare nativă MAF doar pe upload, legată de argumente și SHA-256; respingerea cu motiv ajunge la agent; escaladare din cod; metrici | `Publishing.cs`, `ExplainerAgent.cs` |

De ce ReAct: numărul de pași depinde de ce găsește agentul (pentru Maus nu există imagini libere, la M1 cifrele diferă între variante). Plan-and-Execute ar fixa pașii înainte de aceste observații.

## Instalare pe un PC nou (Windows)

Necesare: Git, [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), Python 3.12, FFmpeg și FFprobe în PATH. Repository-ul e privat: contul GitHub trebuie să aibă acces. După instalarea SDK-ului, deschideți un terminal nou. Comenzile se rulează din folderul repository-ului.

```bash
git clone https://github.com/AsoltaneiRadu/shorts-generator.git
cd shorts-generator
dotnet build
dotnet test
python -m venv renderer/.venv
renderer/.venv/Scripts/python.exe -m pip install -r renderer/requirements.txt
dotnet run --project src/Arsenal.Cli -- model
dotnet run --project src/Arsenal.Cli -- index
```

`model` descarcă modelul de embeddings (133 MB, verificat prin SHA-256); `index` calculează vectorii local (câteva minute, o singură dată).

### Cheia Claude

Fiecare membru folosește cheia lui, care nu intră în repository. Copiați cheia din [console.anthropic.com](https://console.anthropic.com/settings/keys), apoi rulați în PowerShell (cheia nu apare pe ecran):

```bash
& { $s = Read-Host 'Cheia Anthropic' -AsSecureString; $k = (New-Object Net.NetworkCredential('', $s)).Password.Trim(); @{ 'Anthropic:ApiKey' = $k } | ConvertTo-Json | dotnet user-secrets set --project src/Arsenal.Cli }
```

## Rulare

```bash
dotnet run --project src/Arsenal.Cli -- --dry-run
```

`--dry-run` folosește Claude și sursele externe reale, validează randarea fără să o facă și simulează upload-ul; memoria e separată (`data/memory-dry.db`). Fără `--dry-run`, randarea e reală (aprox. 1–4 minute) și upload-ul merge pe YouTube.

Exemple de cereri: „De acum, clipuri de max. 30 s, ton sobru.” · „Fă un clip despre de ce e F-117 greu de detectat pe radar.” · „Fă un clip despre tancul Maus.” (escaladează: nu există imagini libere) · „Ce preferințe ai salvate?”

La ecranul `=== APROBARE UPLOAD (privat) ===` scrieți `aprob` sau motivul respingerii.

| Comandă locală (fără cost) | Ce face |
|---|---|
| `-- search "întrebare"` | căutare în corpus |
| `-- rag-check test` / `-- rag-eval test` | verifică / evaluează setul RAG (rulează doar după verificarea umană) |
| `-- rag-answers test` | rata răspunsurilor corecte (consumă credit, doar după verificare) |
| `-- media "M1 Abrams"` | caută imagini și afișează atribuirile |
| `-- candidates 2026-12-17 7` | aniversări din intervalul dat |
| `-- render <folder>` | randează un folder cu `job.json` |
| `-- metrics` | aprobări, respingeri, timp de așteptare |
| `-- upload-reset` | deblochează un upload întrerupt, după verificarea manuală în YouTube Studio |

### Upload real pe YouTube

În afara repo-ului, cu `dotnet user-secrets set <cheie> <valoare> --project src/Arsenal.Cli`: `Youtube:ClientSecretPath` (fișierul OAuth „Desktop app” din Google Cloud) și `Youtube:ChannelId` (canalul de test). La primul upload se deschide browserul pentru login; token-ul rămâne în `%LOCALAPPDATA%\ArsenalFiles\youtube-token`. Upload-ul e mereu privat, fără `publishAt`. Dacă se întrerupe, eroarea completă rămâne în `data/upload.log`, iar o nouă încercare cere `-- upload-reset`, după ce ai verificat și, la nevoie, ai șters clipul blocat din YouTube Studio.

## Siguranță și cost

- **Cifre:** FactGuard verifică, înainte de randare, că fiecare cifră are o sursă citită în sarcină, iar valoarea, unitatea și varianta se regăsesc în fragment. După 3 respingeri decide omul.
- **Aprobare:** doar `upload_youtube`. Aprobarea e legată de titlu, descriere, tags, oră și SHA-256; aceleași argumente respinse sunt refuzate din cod; același video se urcă o singură dată; o întrerupere cere verificare manuală.
- **Memorie:** se scrie doar dacă mesajul curent al utilizatorului o cere; ștergerea cere confirmare în consolă.
- **Surse externe:** doar HTTPS spre domenii Wikimedia, verificate și după redirect, cu limită de mărime. Imagini doar domeniu public, CC0 sau CC BY, fără scheme sau documente clasificate.
- **Randare:** proces separat, fără variabilele de mediu cu secrete, doar fișiere din folderul jobului, timeout cu oprirea întregului arbore de procese. Nu este un sandbox al sistemului de operare.
- **Cost:** fiecare apel e verificat față de un plafon pe etapă și unul total, apoi notat în `%LOCALAPPDATA%\ArsenalFiles\cost.jsonl`. Cu Claude Haiku 5.5, o sarcină costă în jur de 0,005 USD.

## Licențe

- Corpus: 65 de articole Wikipedia în engleză, la revizii fixe (`corpus/articles/`), sub [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/); autori: contribuitorii Wikipedia. Modificări: text extras fără formatare, specificații curățate.
- Imagini: Wikimedia Commons, atribuite automat în descrierea fiecărui video.
- Model de embeddings: `BAAI/bge-small-en-v1.5`, MIT, descărcat separat.
- Fonturi și sunet: [renderer/LICENSES.md](renderer/LICENSES.md).

## Cod existent și asistență AI

Pornim de la prototipul nostru `news-shorts` (Python): de acolo vin ideile de filtrare a imaginilor, extragerea specificațiilor și motorul de randare din `renderer/engine/`. Agentul, tools-urile, RAG-ul, memoria, aprobarea și testele sunt scrise pentru acest proiect, în C#. Codul a fost scris cu asistența Claude (Claude Code); deciziile și verificările sunt notate în [docs/DECIZII.md](docs/DECIZII.md), iar fiecare membru răspunde de partea lui.

## Limitări cunoscute

- RAG: recall@5 pe setul de test e 0,72, sub ținta de 0,85, mai ales la datele din infobox; vezi `docs/rezultate.md`.
- FactGuard verifică cifrele, nu sensul propozițiilor fără cifre.
- Corpusul e în engleză; căutarea merge doar în engleză.
- Pozele late sunt decupate la centru; filtrele de imagini citesc textul, nu imaginea.
- Upload-ul real a fost testat o dată cu succes; proiectele Google neauditate pot încărca doar privat, iar în modul Testing login-ul expiră la aproximativ 7 zile.
- Registrul de cost presupune un singur proces pornit și nu vede alte programe care folosesc aceeași cheie.

## Documente

[Rezultate](docs/rezultate.md) · [Decizii](docs/DECIZII.md) · [Plan](docs/PLAN.md) · [Demo](docs/DEMO.md) · [Prezentare](docs/PREZENTARE.md) · [Întrebări de pregătire](docs/INTREBARI.md) · [Verificarea setului RAG](docs/VERIFICARE_RAG.md) · [Pașii lui Petru](docs/PETRU.md)
