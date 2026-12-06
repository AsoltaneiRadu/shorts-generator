# Verificarea automată a setului RAG de test

2026-12-06. Script care caută dovada fiecărei întrebări în articolul ei (revizia salvată). **Nu înlocuiește verificarea umană**: confirmă doar că textul există, nu că întrebarea e clară sau răspunsul complet.

| Rezultat | Întrebări |
|---|---|
| Dovada există în articol | toate 20 |
| Dovada apare de mai multe ori (verificați că nu există altă valoare) | T01, T10, T11, T14, T19 |

## De decis de om

- **T01, Maus:** răspunsul e „188 tonnes”, dar articolul are „188 t” (infobox) și „188 tons” (text). „tons” poate fi altă unitate; precizați răspunsul sau înlocuiți întrebarea.
- **T20, Panzerhaubitze 2000:** fragmentul cu răspunsul este infobox-ul, care conține la „wars” un conflict actual. Filtrul de domeniu scoate doar secțiunile, nu câmpurile din infobox (limită cunoscută).
- **Toate:** au fost propuse cu asistență AI din pasaje ale corpusului, deci pot fi mai ușoare decât întrebările reale. Ghidul cere înlocuirea a cel puțin 5 cu întrebări scrise de om.

Pașii rămân cei din [VERIFICARE_RAG.md](VERIFICARE_RAG.md).
