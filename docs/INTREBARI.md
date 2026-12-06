# Întrebări de pregătire

Răspundeți cu cuvintele voastre, folosind codul ca sprijin. Fiecare răspuns ar trebui să spună **cum** merge și **de ce** l-ați ales.

## Radu: agent, C2, C3, C4

1. Cine decide ce tool se apelează și cine îl execută? Unde se vede asta în cod?
2. De ce ReAct și nu Plan-and-Execute sau Reflexion? Dați exemplul Maus.
3. Ce se întâmplă când se atinge limita de 12 iterații? Dar cea de 20 de apeluri de tool?
4. De ce nu ați scris voi bucla ReAct?
5. Ce verifică FactGuard și ce nu poate verifica?
6. De ce escaladarea o hotărăște codul și nu modelul?
7. Ce se reține între sesiuni, când se scrie și când se citește?
8. De ce scoateți blocurile de gândire la reducerea istoricului?
9. Cum împiedicați un fragment Wikipedia să scrie în memorie sau să publice?
10. De ce cere aprobare doar upload-ul?
11. Ce înseamnă că aprobarea e „legată de argumente”? Ce se întâmplă dacă se schimbă titlul după aprobare?
12. Ce vede modelul când respingeți și ce îl oprește să trimită aceeași cerere?
13. Ce înseamnă idempotență aici și de ce nu reîncercați după un timeout la upload?
14. De ce rulează randarea ca proces separat și ce se întâmplă la timeout?
15. Cum controlați costul și ce nu poate vedea registrul de cost?

## Petru: C1 RAG și evaluarea

1. Ce conține corpusul, de unde vine și ce licență are?
2. De ce chunking pe secțiuni, iar specificațiile rămân un fragment întreg?
3. Ce face modelul de embeddings și de ce l-ați ales pe cel în engleză?
4. De ce căutare exactă în memorie, fără bază vectorială separată?
5. Ce este recall@5 și cum îl calculați?
6. Ce înseamnă că un rezultat e „relevant” în evaluarea voastră?
7. De ce setul de reglaj e separat de cel de test?
8. Cum ați verificat cele 20 de întrebări și ce ați schimbat?
9. Ce aduce filtrarea pe echipament și variantă? Dați un exemplu.
10. Ce face reformularea și a îmbunătățit recall-ul?
11. De ce recall-ul cu filtre e o limită superioară?
12. Ce se întâmplă când cineva întreabă de un echipament care nu e în corpus?
13. De ce citează agentul `chunkId`, nu doar articolul?
14. Ce întrebări au eșuat și de ce?
15. Ce ați îmbunătăți la RAG dacă ați avea încă o lună?

## Cum exersăm

Spuneți-i lui Claude „exersăm întrebările lui Radu” sau „ale lui Petru”: primiți câte o întrebare, răspundeți, apoi primiți corectura.
