# Verificarea setului RAG (Petru)

Fișier: `eval/rag-test.json`, 20 de întrebări. Au fost propuse cu asistență AI din pasaje ale corpusului și **nu sunt valori de referință până nu le verifici tu**.

Pentru fiecare întrebare:

1. Deschide articolul din `corpus/articles/` (revizia salvată, nu Wikipedia de azi) și găsește răspunsul.
2. Verifică: întrebarea e clară, `answer` e corect, `evidence` apare în text, `variant` e varianta potrivită.
3. Caută dacă articolul dă și **altă** valoare în alt loc. Dacă da, reformulează întrebarea sau scrie în `note`.
4. Dacă e bună, pune `"verified": true` și numele tău la `verifiedBy`. Dacă nu, corecteaz-o întâi. Poți înlocui întrebări.

Înlocuiește cel puțin 5 întrebări cu unele scrise de tine, formulate fără să copiezi cuvintele din articol. Cele propuse pornesc de la pasaje, deci pot fi prea ușoare.

Comenzi:

```bash
dotnet run --project src/Arsenal.Cli -- rag-check test
dotnet run --project src/Arsenal.Cli -- rag-eval test
```

Evaluarea pornește doar după ce toate sunt verificate. După prima rulare nu mai schimbăm pragurile și nici întrebările ca să iasă scorul mai bine; cazurile greșite se raportează.

**recall@5**: la câte întrebări din 20 fragmentul cu răspunsul apare între primele 5. În evaluare, filtrele primesc echipamentul și varianta corecte; în realitate le alege agentul, deci e o limită superioară.
