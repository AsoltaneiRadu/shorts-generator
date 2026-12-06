# Structura prezentării (10 slide-uri)

Doar cifre din [rezultate.md](rezultate.md). Textul de pe slide e scurt; explicațiile se spun.

1. **Arsenal Files Producer.** Echipa 4, rolurile. O frază: agent care face Shorts educative cu fapte citate și le publică doar cu aprobarea omului.
2. **Problema.** Un script fix nu poate refuza un subiect fără imagini libere, nu verifică cifrele pe variante, nu ține cont de o respingere. Ce NU face agentul: conflicte actuale, tactici, publicare fără om.
3. **Arhitectura.** Diagrama din README: agentul, cele 8 tools, punctul de aprobare, ce impune codul.
4. **De ce agent, nu script.** Două rulări reale cu secvențe diferite de tools: F-117 (facts → media → render → upload) și Maus (facts → media → media → escaladare).
5. **C1 RAG.** 65 de articole, 3.071 de fragmente, embeddings locale; filtrare pe variantă (exemplul M1A1 63 ST și M1A2 SEPv3 73,6 ST). recall@5: setul de test, după verificare; setul de reglaj 0,92 cu filtre, 0,75 fără.
6. **C2 Reasoning.** ReAct: de ce nu Plan-and-Execute sau Reflexion. Buget 12/20/20 min; 3,8 pași în medie pe 10 sarcini (max. 7); comportamentul la limită.
7. **C3 Memory.** Ce se reține, când se scrie, când se citește; rezumatul determinist; regula „blocurile de gândire nu se păstrează după reducere” (eroarea 400 găsită în test).
8. **C4 HITL.** Doar upload-ul cere aprobare; legarea de argumente și SHA-256; respingerea cu motiv; escaladarea din cod; metrici: 1 aprobare, 1 respingere, 16,8 s și 6,7 s.
9. **Rezultate și securitate.** Tabelul țintă vs. măsurat; testul de injecție; 0 secrete în istoricul Git; 167 + 6 teste.
10. **Limitări și pașii următori.** FactGuard nu verifică sensul; doar poze, fără filmări; upload real neîncercat; corpus doar în engleză.
