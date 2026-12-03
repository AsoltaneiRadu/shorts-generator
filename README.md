# Arsenal Files Producer

Agent AI care va produce Shorts educative despre echipamente militare, cu fapte citate și imagini cu licență liberă, și le va încărca privat pe YouTube după aprobarea omului.

Echipa 4: Asoltanei Radu, Sandru Petru. **Stare:** faza 7. Agent în consolă, cu căutare în corpus (evaluarea RAG nu e încheiată); toate tools-urile sunt legate la agent; upload-ul real pe YouTube nu a fost încă încercat; apelul real e verificat ([rezultate](docs/claude-spike.md)).

## Instalare

Necesare: Git și [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Pentru randare (faza 3): Python 3.12 și FFmpeg în PATH. Repository-ul e privat, deci contul GitHub trebuie să aibă acces.

```bash
git clone https://github.com/AsoltaneiRadu/shorts-generator.git
cd shorts-generator
dotnet build
dotnet test
dotnet run --project src/Arsenal.Cli -- model   # 133 MB, o singură dată
dotnet run --project src/Arsenal.Cli -- index   # câteva minute, local
dotnet run --project src/Arsenal.Cli            # agentul; cere cheia Claude
```

Comenzile se rulează din folderul repository-ului.

După instalarea SDK-ului, deschideți un terminal nou.

## Structură

| Proiect | Rol | Depinde de |
|---|---|---|
| `Arsenal.Core` | tipuri comune | - |
| `Arsenal.Data` | SQLite | Core |
| `Arsenal.Rag` | corpus și căutare | Core |
| `Arsenal.Tools` | tools-urile agentului | Core, Data, Rag |
| `Arsenal.Agent` | agent, buget, aprobare | Tools |
| `Arsenal.Cli` | consolă | Agent |

## Randare

Necesare: Python 3.12, FFmpeg și FFprobe în PATH. O singură dată, pe Windows:

```bash
python -m venv renderer/.venv
renderer/.venv/Scripts/python.exe -m pip install -r renderer/requirements.txt
```

`dotnet run --project src/Arsenal.Cli -- render <folder>` randează un folder cu `job.json` și fișierele media. Rendererul rulează ca proces separat, fără rețea în cod și fără variabilele de mediu cu secrete; citește doar fișiere din folderul jobului. Nu este un sandbox al sistemului de operare. Licențe: [renderer/LICENSES.md](renderer/LICENSES.md).

## Imagini și candidați

`-- media "M1 Abrams"` caută pe Wikimedia Commons și afișează atribuirile; `-- candidates 2026-12-17 7` caută aniversări. Se acceptă doar domeniu public, CC0 și CC BY; CC BY-SA este respins, fiindcă montajul ar trebui publicat sub aceeași licență. Licența vine din metadatele Commons, care pot conține greșeli. Nu avem încă videoclipuri (DVIDS).

## Agentul

`dotnet run --project src/Arsenal.Cli -- --dry-run` rulează agentul fără randare reală (modelul și sursele externe rămân reale, deci consumă credit). Buget per sarcină: 12 iterații, 20 de apeluri de tool, 20 de minute. FactGuard verifică cifrele, unitățile și variantele față de fragmentele citate; nu verifică sensul afirmațiilor fără cifre.

## Publicare și aprobare

Doar `upload_youtube` cere aprobare. Rularea se oprește, consola arată titlul, descrierea completă (cu sursele, atribuirile imaginilor și declarația AI adăugate de cod), durata, SHA-256 și pașii; scrii „aprob” sau motivul respingerii. Motivul ajunge la agent, care poate repropune o dată; aceleași argumente respinse sunt refuzate din cod. Upload-ul e mereu privat, o singură dată per video; o întrerupere lasă starea „necunoscută” și cere verificare manuală. `-- metrics` arată aprobările, respingerile și timpul de așteptare.

Configurare (în afara repo-ului): `Youtube:ClientSecretPath` (fișierul OAuth „Desktop app” din Google Cloud) și `Youtube:ChannelId` (canalul de test), cu `dotnet user-secrets set ... --project src/Arsenal.Cli`. La primul upload se deschide browserul pentru login; token-ul rămâne în `%LOCALAPPDATA%\ArsenalFiles\youtube-token`. În `--dry-run`, upload-ul e simulat și se scrie în `data/memory-dry.db`.

## Memorie

`data/memory.db` (SQLite) păstrează preferințele, istoricul și calendarul. „Uită preferințele” și „Șterge istoricul” șterg datele după o confirmare în consolă; rămân hash-urile video-urilor urcate și registrul aprobărilor. În sesiune, după 6 ture păstrăm ultimele 3 și un rezumat determinist.

## Secrete

Cheia Claude se salvează în afara repository-ului, sub numele `Anthropic:ApiKey`, cu `dotnet user-secrets` (proiectul `src/Arsenal.Cli`). `appsettings.example.json` arată setările fără secrete; se copiază ca `appsettings.json` doar dacă vrei să schimbi valorile implicite.

## Cost

Fiecare apel către model e verificat înainte față de plafonul etapei și cel total, apoi notat în `%LOCALAPPDATA%\ArsenalFiles\cost.jsonl`. Registrul nu vede consumul altor programe cu aceeași cheie.

## Corpus și licențe

65 de articole din Wikipedia în engleză, la revizii fixe, în `corpus/articles/`. Text sub [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/), autori: contribuitorii Wikipedia; fiecare fișier are URL-ul și revizia. Modificări: text extras fără formatare, specificații curățate. Model de embeddings: `BAAI/bge-small-en-v1.5` (MIT), descărcat separat.

## Documente

[Planul](docs/PLAN.md) · [Decizii](docs/DECIZII.md) · [Verificarea setului RAG](docs/VERIFICARE_RAG.md)

## Limitări cunoscute

- Corpusul e în engleză; căutarea merge doar în engleză.
- Pragul de relevanță nu separă subiectele militare apropiate care lipsesc din corpus.
- Upload-ul real nu a fost încercat; proiectele Google neauditate pot încărca doar privat.
- Registrul de cost presupune un singur proces pornit.
