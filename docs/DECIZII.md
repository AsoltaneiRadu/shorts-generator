# Decizii

| Data | Decizie | Motiv |
|---|---|---|
| 2026-11-24 | Domeniul trece de la NASA la echipamente militare | Prototip mai bun pe acest subiect; acordul titularului nu e încă obținut |
| 2026-11-24 | Tool nou, `manage_memory` | S5 cere scrierea și ștergerea preferințelor |
| 2026-11-24 | Pachetele MAF, Claude și SQLite se adaugă în faza care le folosește | Fără dependențe nefolosite |
| 2026-11-24 | `TaskOutcome.Partial` cere mereu o escaladare | C2: la atingerea bugetului, rezultatul e marcat și ajunge la om |
| 2026-11-24 | Claude API în loc de Azure OpenAI, cu chei personale | Avem deja credit; titularul a acceptat (comunicat de Radu) |
| 2026-11-24 | Embeddings locale cu ONNX | Claude nu oferă embeddings; corpusul e mic |
| 2026-11-24 | Formatul devine explainer pe tehnică militară, pornit de la o întrebare | Decizii mai clare ale agentului și evaluare mai ușoară; de comunicat titularului |
| 2026-11-24 | Haiku 5.5 la dezvoltare, Sonnet 5.5 pentru comparație; plafoane de cost în cod | Credit rămas: 3,52 USD |
| 2026-11-24 | `FunctionInvokingChatClient` construit explicit, cu `UseProvidedChatClientAsIs` | Fixăm limita de iterații fără buclă proprie; bugetul vede fiecare apel |
| 2026-11-24 | La reducerea istoricului scoatem blocurile de gândire | Altfel API-ul respinge cererea cu 400, pe Haiku și pe Sonnet |
| 2026-11-24 | Embeddings `bge-small-en-v1.5`, nu un model multilingv | Corpusul e în engleză; 133 MB față de 470 MB |
| 2026-11-24 | Căutare cosinus exactă în memorie | 3.071 fragmente; 11–17 ms pe căutare, măsurat |
| 2026-11-24 | Filtrul de variantă acceptă și mențiunea ca termen întreg | Specificațiile listează toate variantele într-un fragment |
| 2026-11-24 | Petru verifică și rulează evaluarea RAG; Radu răspunde de codul C1 | Împărțire reală a muncii |
| 2026-11-24 | Randarea rămâne în Python/FFmpeg, ca proces separat | Refolosim stilul existent; un blocaj sau o eroare nu oprește agentul |
| 2026-11-24 | Sunetul de tastare e generat din cod | `typewriter.mp3` din prototip nu are sursă și licență cunoscute |
| 2026-11-24 | `render_short` primește doar `mediaId`, niciodată căi sau URL-uri | Modelul nu poate citi fișiere din afara jobului |
| 2026-11-24 | Media: doar domeniu public, CC0 și CC BY | CC BY-SA ar cere aceeași licență pentru montaj; interpretare prudentă, nu sfat juridic |
| 2026-11-24 | Descărcăm în `data/media`, apoi copiem în folderul jobului | Evităm descărcări repetate; rendererul vede doar jobul |
| 2026-11-24 | DVIDS amânat | Opțional în plan; întâi agentul complet |
| 2026-11-24 | Fără PNG și fără documente clasificate sau scheme | O schemă marcată „SECRET”, listată ca domeniu public, a trecut de prima variantă; găsită la control vizual |
| 2026-11-24 | Memoria se scrie doar dacă mesajul curent al utilizatorului o cere, verificat în cod | Textul din surse nu poate schimba memoria |
| 2026-11-24 | Rezumat determinist al sesiunii, fără apel la model | Cost zero și rezultat reproductibil; rezumatul e mai sărac |
| 2026-11-24 | Ștergerea istoricului păstrează hash-urile de upload | Același video nu se poate urca de două ori |
| 2026-11-24 | FactGuard în cod, înainte de randare; după 3 respingeri decide omul | O cifră greșită nu ajunge în video nici dacă modelul insistă |
| 2026-11-24 | „ton” simplu e tratat ca unitate diferită de tona metrică și cea scurtă | „tons” poate însemna trei mase diferite |
| 2026-11-24 | Escaladarea o hotărăște codul, din ultimul rezultat al fiecărui tool | O problemă nerezolvată nu depinde de formularea modelului |
| 2026-11-24 | Test real S5 și istoric redus: reușit pe Haiku, 0,008 USD | 8 ture; intrarea a scăzut de la 10.696 la 4.754 tokens |
| 2026-12-03 | Aprobare nativă MAF (`ApprovalRequiredAIFunction` + `UseApprovalResponseBinding`), plus verificare în `upload_youtube` | Un apel aprobat rulează exact cu argumentele văzute; tool-ul refuză oricum fără aprobare salvată |
| 2026-12-03 | Aprobarea e legată de un hash al titlului, descrierii, tags, orei și SHA-256 al video-ului | Orice schimbare cere altă aprobare |
| 2026-12-03 | Sursele, atribuirile și declarația AI sunt adăugate de cod în descriere | Nu depind de model; omul le vede înainte de aprobare |
| 2026-12-03 | Fără `publishAt`; ora rămâne în calendar | Upload-ul rămâne privat; publicarea o face omul |
| 2026-12-03 | Dry-run cu memorie separată | Un upload simulat nu intră în istoricul real |
| 2026-12-06 | Rezultatul unui upload simulat spune explicit „nothing was uploaded” | În rularea reală, agentul a afirmat că a urcat clipul pe YouTube |
| 2026-12-06 | Setul de test: T01 corectată, 5 întrebări reformulate; verificarea rămâne umană | Verificarea automată confirmă doar că dovada există |
| 2026-12-06 | Rata răspunsurilor corecte se notează programatic (cifre sau 60% din cuvintele cheie) | Reproductibil și gratuit de notat; nu judecă formularea |
| 2026-12-13 | Numele unei variante duce la articolul de bază doar dacă potrivirea e unică | „T-34-85” găsea „nu există surse”; „M1A2” rămâne nerezolvat, fiindcă „M1” e ambiguu |
| 2026-12-13 | Notarea răspunsurilor nu se schimbă după ce am văzut rezultatul (T09 rămâne ratat) | Altfel cifra ar fi ajustată pe setul de test |
| 2026-12-13 | Upload: 10 minute pe cerere, bucăți de 1 MB, eroarea reală în `data/upload.log`, deblocare doar manuală | Primul upload real s-a întrerupt după 6 minute, iar cauza s-a pierdut; clipul a rămas blocat la procesare pe YouTube |
