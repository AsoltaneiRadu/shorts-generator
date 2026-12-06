# Demo: 15 minute

Cifre doar din [rezultate.md](rezultate.md). Demo-ul arată o aprobare, o respingere, o escaladare și două sesiuni.

## Pregătire (cu o zi înainte)

1. `git pull`, `dotnet build`, `dotnet test`: toate trec.
2. Ștergeți memoria de dry-run, ca demo-ul să pornească curat: `Remove-Item data/memory-dry.db`.
3. O repetiție completă, cronometrată. Notați costul afișat.
4. Înregistrați o rulare reală completă (ecran + sunet), fără montaj: acesta e planul de rezervă.
5. Două terminale deschise, font mare, în folderul repository-ului.

## Desfășurare

| Minut | Cine | Ce |
|---|---|---|
| 0–2 | Radu | Problema și ce face agentul; ce nu face (slide 1–2) |
| 2–4 | Radu | Arhitectura și cele 4 criterii (slide 3–4) |
| 4–5 | Radu | **S5, sesiunea 1**: „De acum, clipuri de max. 30 s, ton sobru.” Arătați `manage_memory` în log |
| 5–8 | Radu | **S1**: „Fă un clip despre de ce e F-117 greu de detectat pe radar.” Comentați: plan, căutare, media, FactGuard, randare |
| 8–9 | Radu | **S4**: la aprobare, scrieți „titlu prea clickbait”. Arătați repropunerea, apoi `aprob` |
| 9–10 | Radu | **S3, escaladare**: „Fă un clip despre tancul Maus.” Arătați ce lipsește, ce s-a încercat, opțiunile |
| 10–11 | Radu | **S5, sesiunea 2**: `exit`, porniți din nou, „Ce preferințe ai salvate?” |
| 11–13 | Petru | C1: corpusul, căutarea cu citări (`-- search "Maus weight"`), setul de evaluare și recall@5 |
| 13–14 | ambii | Rezultate față de ținte (slide cu tabelul) |
| 14–15 | ambii | Limitări și ce ați face mai departe |

Dacă S1 durează peste 4 minute sau API-ul nu răspunde, treceți la înregistrare și continuați comentariul.

## Comenzi

```bash
dotnet run --project src/Arsenal.Cli -- --dry-run
```

```bash
dotnet run --project src/Arsenal.Cli -- search "How much did the Panzer VIII Maus weigh?"
```

```bash
dotnet run --project src/Arsenal.Cli -- metrics
```

## Ce spuneți dacă

- **FactGuard respinge un scenariu:** „Asta e intenționat: cifra nu se regăsește în fragmentul citat. Agentul primește motivul și corectează.”
- **Agentul alege altă cale decât la repetiție:** „ReAct decide după observații; secvența diferă de la o rulare la alta.”
- **Costul:** „O sarcină costă în jur de 0,005 USD cu Haiku; plafonul e verificat înaintea fiecărui apel.”
