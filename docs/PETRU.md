# Pașii lui Petru: evaluarea RAG (C1)

Rolul tău la prezentare: setul de evaluare RAG și rezultatele lui. Profesorul te va întreba cum ai verificat întrebările și ce înseamnă cifrele, deci fă pașii 2–3 tu, cu atenție, și pregătește-te cu întrebările din [INTREBARI.md](INTREBARI.md), secțiunea Petru.

Durată estimată: 45–60 de minute, plus instalarea. Cost: în jur de 0,06 USD pe cheia ta Claude (pasul 5).

## 1. Instalare (o singură dată)

Urmează secțiunea „Instalare pe un PC nou” din [README](../README.md): clone, `dotnet build`, `dotnet test`, `-- model`, `-- index`. Salvează **cheia ta** Claude cu comanda din README.

## 2. Verifică fiecare întrebare

Fișier: `eval/rag-test.json` (20 de întrebări). Pentru fiecare:

1. Deschide articolul din `corpus/articles/` (documentul e în câmpul `document`). Contextul în care apare dovada e în [rag-test-check.md](rag-test-check.md); pentru T12, T15, T16, T17 și T19, noi, caută singur dovada.
2. Verifică: întrebarea are un singur răspuns clar; `answer` e corect; `evidence` apare în text; `variant` e corect sau `null`.
3. Dacă articolul dă **altă valoare** în alt loc, corectează întrebarea sau scrie în `note`.
4. Doar după aceea: `"verified": true` și `"verifiedBy": "Sandru Petru"`.

De știut:
- **T01** a fost corectată: articolul spune o dată „188 t” și o dată „188 tons”; dovada e acum infobox-ul. Decide dacă ești de acord.
- **T12, T15, T16, T17, T19** sunt înlocuite cu formulări care nu copiază textul articolului. Toate cele 20 au fost propuse cu asistență AI; dacă vrei, scrie tu una-două întrebări noi, pe articole diferite.
- Nu schimba întrebările după ce vezi rezultatul de la pasul 4. Un caz greșit se raportează, nu se ascunde.

## 3. Verifică fișierul

```bash
dotnet run --project src/Arsenal.Cli -- rag-check test
```

Trebuie să vezi `0 fără dovadă în corpus, 20 verificate de om`.

## 4. recall@5 (gratuit, local)

```bash
dotnet run --project src/Arsenal.Cli -- rag-eval test
```

Notează: `recall@5 bază` și `filtre`, plus întrebările cu `NU`.

## 5. Răspunsuri corecte (consumă credit)

```bash
dotnet run --project src/Arsenal.Cli -- rag-answers test
```

Agentul răspunde la fiecare întrebare doar cu tool-ul de căutare; un răspuns e corect dacă are cifrele (sau 60% din cuvintele cheie) din `answer`. Notează rata și câte răspunsuri citează documentul așteptat.

## 6. Scrie rezultatele

În [rezultate.md](rezultate.md), înlocuiește „nemăsurat” pe rândurile:
- `recall@5 RAG, setul de test` cu valoarea cu filtre (și cea fără);
- `Răspunsuri RAG corecte` cu rata de la pasul 5.

Sub tabel, adaugă 2–3 rânduri: ce întrebări au eșuat și de ce crezi că au eșuat.

## 7. Commit și push, de pe contul tău

```bash
git switch -c petru-evaluare-rag
git add eval/rag-test.json docs/rezultate.md
git commit -m "Evaluare RAG: setul de test verificat și rezultatele"
git push -u origin petru-evaluare-rag
```

Spune-i lui Radu când e gata, ca să unească ramura.
