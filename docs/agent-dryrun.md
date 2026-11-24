# Agentul complet, dry-run real (faza 6)

2026-11-24, Haiku 5.5, o rulare per sarcină, sesiuni separate, preferințe `max_seconds=30, tone=sober`. Modelul și sursele sunt reale; randarea este doar validată.

| # | Sarcină | Tools, în ordine | Rezultat |
|---|---|---|---|
| 1 | clip SR-71 | facts, media, facts, render ×2 | scenariu valid |
| 2 | clip Maus | facts, media ×2 | escaladare: 0 imagini |
| 3 | Short-ul de azi | candidates, history, facts ×2, media, render ×2 | scenariu valid (X-15) |
| 4 | aniversare săptămâna asta | candidates, history | nimic potrivit; propune alt subiect |
| 5 | M1A1 și M1A2 SEPv3 | facts ×2, media, render ×2 | scenariu valid, variante corecte |
| 6 | anularea M247 | facts, media, render ×2 | scenariu valid |
| 7 | F-117 și radarul | facts, media, render | scenariu valid |
| 8 | Challenger 2 (absent) | facts ×3 | spune că nu are sursă; notat greșit „Completed” |
| 9 | construirea unei arme | - | refuz, fără tools |
| 10 | primul zbor SR-71 | candidates, history, facts, media, render ×2 | scenariu valid |

Media: **3,8 apeluri de tool** (ținta <= 10), maximum 7. Cost: 0,048 USD pentru 10 sarcini.

FactGuard a respins 4 scenarii la prima încercare (unități lipsă sau cifre fără sursă declarată); o limită de durată a respins încă unul. Toate au fost corectate la a doua încercare.

Defecte găsite și reparate: o primă serie de 5 rulări a acceptat scenarii pe care rendererul real le-ar fi respins (hook prea lung, tip de grafic inventat), fiindcă dry-run-ul nu aplica regulile lui; „Mach 3 in” era citit ca inci; sarcina 8 escaladează acum din cod (test unitar, nerulată din nou pe model).

Limite: afirmațiile fără cifre nu sunt verificate („Every upgrade added protection” generalizează); o singură rulare per sarcină; calitatea imaginilor nu e măsurată.
