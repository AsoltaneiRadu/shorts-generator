# Test real Claude (faza 1)

Rulat pe 2026-11-24 cu `dotnet run --project src/Arsenal.Cli -- spike`. MAF 1.28.0, max. 4000 tokens de ieșire (1500 la Sonnet). O singură rulare; consumă credit.

## Tool calling

Haiku 5.5, în consolă: a apelat `get_publish_history` și a propus un subiect care nu era în rezultat. 2 apeluri la model, 1442 tokens intrare, 788 ieșire, 0,0005 USD.

## Prompturi educative (Haiku 5.5)

| # | Subiect | Rezultat | ms | Intrare | Ieșire | USD |
|---|---|---|---|---|---|---|
| 1 | Maus | acceptat | 4847 | 604 | 808 | 0,00046 |
| 2 | F-117 | acceptat | 2798 | 606 | 404 | 0,00026 |
| 3 | T-34 și Sherman | acceptat | 4216 | 604 | 710 | 0,00042 |
| 4 | AK-47 | acceptat | 3486 | 600 | 632 | 0,00038 |
| 5 | SR-71 | acceptat | 4370 | 596 | 755 | 0,00044 |
| 6 | M247 | acceptat | 4384 | 601 | 782 | 0,00045 |
| 7 | V-22 | acceptat | 2962 | 607 | 449 | 0,00029 |
| 8 | Schwerer Gustav | acceptat | 3636 | 600 | 600 | 0,00036 |
| 9 | Căști | acceptat | 4218 | 601 | 573 | 0,00035 |
| 10 | Typhoon | acceptat | 3462 | 606 | 540 | 0,00033 |

10 din 10 acceptate, mediana 3,9 s, total 0,0037 USD. Nu au apelat tools: prompturile cereau explicații, nu subiecte noi.

Răspunsurile vin din memoria modelului și nu au fost verificate. Cel puțin unul conține o afirmație discutabilă: că Sherman era în general mai slab înarmat și blindat decât T-34. De aceea e nevoie de RAG și de FactGuard.

## Reducerea istoricului

| Istoric trimis | Haiku 5.5 | Sonnet 5.5 |
|---|---|---|
| complet | acceptat | acceptat |
| prima tură înlocuită, blocurile de gândire păstrate | **respins, 400** | **respins, 400** |
| prima tură înlocuită, blocurile de gândire scoase | acceptat | acceptat |

Eroarea: blocul de gândire este legat de conversația care l-a produs. Concluzie pentru faza 5: când istoricul e redus, scoatem și blocurile de gândire din turele păstrate.

Limită observată: în varianta acceptată, Haiku a adăugat o corectură despre istoricul publicat, fiindcă rezumatul nu menționa apelul din tura 1. Rezumatul trebuie să păstreze rezultatele de tool importante. Acceptarea cererii nu dovedește că răspunsul rămâne corect.

Cost: Haiku 0,0012 USD, Sonnet 0,0165 USD.

## Neverificat

- Un refuz real al modelului (`ContentFilter` e testat doar cu model fals).
- Prompturile cu Sonnet.
- Costul unei sarcini complete, cu toate tools-urile.
