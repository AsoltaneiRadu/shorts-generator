# Arsenal Files Producer

Agent AI care va produce Shorts educative despre echipamente militare, cu fapte citate și imagini cu licență liberă, și le va încărca privat pe YouTube după aprobarea omului.

Echipa 4: Asoltanei Radu, Sandru Petru. **Stare:** faza 0 (schelet). Agentul nu este încă implementat.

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

Cheile nu se pun în repository. Vom folosi `dotnet user-secrets` sau variabile de mediu; `appsettings.example.json` arată doar câmpurile.

## Documente

[Planul](docs/PLAN.md) · [Decizii](docs/DECIZII.md)

## Limitări cunoscute

Doar Core și consola au cod; celelalte proiecte sunt goale.
