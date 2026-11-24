# Arsenal Files Producer

Agent AI care va produce Shorts educative despre echipamente militare, cu fapte citate și imagini cu licență liberă, și le va încărca privat pe YouTube după aprobarea omului.

Echipa 4: Asoltanei Radu, Sandru Petru. **Stare:** faza 1. Agent minim în consolă, cu un tool pe date fixe; apelul real e verificat ([rezultate](docs/claude-spike.md)).

## Instalare

Necesare: Git și [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Pentru randare (faza 3): Python 3.12 și FFmpeg în PATH. Repository-ul e privat, deci contul GitHub trebuie să aibă acces.

```bash
git clone https://github.com/AsoltaneiRadu/shorts-generator.git
cd shorts-generator
dotnet build
dotnet test
dotnet run --project src/Arsenal.Cli
```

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

## Secrete

Cheia Claude se salvează în afara repository-ului, sub numele `Anthropic:ApiKey`, cu `dotnet user-secrets` (proiectul `src/Arsenal.Cli`). `appsettings.example.json` arată setările fără secrete; se copiază ca `appsettings.json` doar dacă vrei să schimbi valorile implicite.

## Cost

Fiecare apel către model e verificat înainte față de plafonul etapei și cel total, apoi notat în `%LOCALAPPDATA%\ArsenalFiles\cost.jsonl`. Registrul nu vede consumul altor programe cu aceeași cheie.

## Documente

[Planul](docs/PLAN.md) · [Decizii](docs/DECIZII.md)

## Limitări cunoscute

- `Arsenal.Data` și `Arsenal.Rag` sunt goale.
- `get_publish_history` întoarce date fixe.
- Registrul de cost presupune un singur proces pornit.
