# Pregled srpskog PP-OPO poreza

Ovaj dokument objašnjava pravila srpskog poreza na pasivni dohodak koja Rentier primenjuje. Dat je samo u informativne svrhe.

> **Odricanje od odgovornosti:** Ovo nije poreski savet. Srpsko poresko pravo je predmetno promenama. Uvek proverite svoju obavezu sa licenciranim srpskim poreskim savetnikom ili Poreskom upravom.

---

## Šta je PP-OPO?

**PP-OPO** je poreska prijava koju koriste rezidenti Srbije da sami prijave i plate porez na pasivne prihode ostvarene iz inostranstva. Skraćenica označava „Poreska prijava za porez po odbitku“ — dokument koji podnosi primalac prihoda kada inostrani isplatilac (npr. broker) ne obračunava i ne zadržava srpski porez.

Ova prijava se podnosi u slučajevima kada rezidenti Srbije primaju:
- **Dividende** od inostranih kompanija (na primer putem Interactive Brokers-a)
- **Prihod od kamata** od inostranih finansijskih institucija

Važno je naglasiti da se za svaku pojedinačnu isplatu — bilo dividende, bilo kamata — podnosi posebna PP‑OPO prijava.

---

## Vrste dohotka koje Rentier obrađuje

| Vrsta dohotka       | IBKR CSV sekcija                  | Tretman u srpskom porezu |
|---------------------|-----------------------------------|--------------------------|
| **Dividende**       | `Dividends`                       | Oporezive po stopi od 15%; inostrani WHT umanjuje srpsku obavezu |
| **Pripisana kamata**| `Interest` (Credit Interest redovi)| Oporeziva po stopi od 15%; inostrani WHT može se primeniti |

> **Odbitna kamata** (npr. kamata na marginu koju plaćate IBKR‑u) uvozi se iz izveštaja, ali ne generiše poresku prijavu — ne smatra se oporezivim dohotkom. Potvrdite ovo sa savetnikom.

---

## Poreska stopa

Srpski porez na pasivne prihode od kapitala iznosi **15%** bruto iznosa, preračunatog u dinare (RSD).

```
Srpski porez = bruto dohodak (RSD) × 15%
```

---

## Inostrani porez po odbitku (WHT)

Većina zemalja zadržava **porez na izvoru (WHT)** pre nego što sredstva stignu na vaš račun. Srbija omogućava da se ovaj porez kreditira prema domaćoj obavezi, čime se izbegava dvostruko oporezivanje.

Formula kredita:

```
Srpski porez = max(bruto srpski porez − WHT u RSD, 0)
```


- Kredit ne može biti veći od srpskog poreza.  
- Ako je inostrana stopa ≥ 15%, dodatni porez u Srbiji nije potreban.  
- Ako je niža (npr. 10% na američke dividende prema sporazumu Srbija–SAD), plaća se razlika u Srbiji.  
- WHT se vezuje za isplatu kojoj pripada: WHT na dividendu za tu dividendu, a WHT na pripisanu kamatu za kamatu tog meseca.
- Storno poreza po odbitku (pozitivan WHT red, npr. kada IBKR ponovo knjiži WHT po ispravljenoj stopi) umanjuje kredit. Ako je stornirano više nego što je zadržano, isplata se prijavljuje kao greška umesto da se kreira prijava.

**Primer:**

| Stavka                        | Iznos        |
|-------------------------------|--------------|
| Bruto dividenda               | $100 USD     |
| NBS kurs (USD→RSD)            | 108.50       |
| Bruto dohodak                 | 10,850 RSD   |
| Srpski porez (15%)            | 1,627.50 RSD |
| Inostrani WHT (10%)           | 1,085 RSD    |
| **Srpski porez za uplatu**    | **542.50 RSD** |

---

## Kursni listovi

Svi iznosi se prijavljuju u **RSD**. Rentier koristi **srednji kurs NBS** na datum dohotka.

- Ako NBS tog dana nije formirala kursnu listu (vikend, praznik ili bilo koji drugi dan), primenjuje se kurs sa najbližeg ranijeg dana za koji je lista formirana; Rentier za svaki raniji dan proverava kod NBS umesto da pretpostavlja koji dani imaju listu.  
- Taj raniji kurs se nikada ne koristi za datum koji tek može da dobije sopstveni kurs: datum dohotka u budućnosti prijavljuje grešku (ručni unos sa budućim datumom se odbija), a dohodak sa današnjim datumom čeka da NBS objavi današnju kursnu listu — izveštaj se ponovo obrađuje pri sledećoj sinhronizaciji, a ručni unos traži da pokušate ponovo kasnije.  
- Kursevi se čuvaju u lokalnoj SQLite bazi radi optimizacije. Kurs koji nije ispravan pozitivan broj nikada se ne koristi niti čuva.  
- IBKR kursevi (`Base Currency Exchange Rate`) koriste se samo za valute koje NBS uopšte ne objavljuje: kurs iz izveštaja prema osnovnoj valuti računa × NBS kurs te osnovne valute, oba na isti datum — datum NBS kursa koji važi za datum dohotka. Takve prijave su označene kao obračunate unakrsnim kursom. Ako izveštaj nema IBKR kurs za taj datum (izveštaji često sadrže kurseve samo za kraj perioda), Rentier nikada ne pozajmljuje kurs sa drugog datuma: prijava prijavljuje grešku i podnosi se ručno. Valuta koju NBS objavljuje nikada ne prelazi na IBKR kurs — čak ni kada NBS kurs nije pronađen u periodu unazad; ta prijava tada prijavljuje grešku.
- Ako NBS **nije dostupna** (prekid mreže ili servisa) ili se njena kursna lista za taj dan ne može ispravno pročitati, Rentier nikada ne koristi kurs nekog ranijeg dana niti IBKR kurs — NBS kurs za taj dan možda postoji. Umesto toga, ništa iz tog izveštaja se ne čuva, a izveštaj se automatski ponovo obrađuje pri sledećoj sinhronizaciji. Posle 3 neuspela pokušaja označava se kao **Greška**, uz prikazan razlog, kako bi mogao da se pregleda.

---

## Rok prijave

PP‑OPO mora biti podnet u roku od **30 dana** od datuma prihoda. Ako rok pada na neradni dan ili praznik, pomera se na prvi sledeći radni dan.

**Primer:**

| Datum prihoda | Rok (+30) | Prilagođeni rok |
|---------------|-----------|-----------------|
| 2024‑03‑01    | 2024‑03‑31 (nedelja) | 2024‑04‑01 (ponedeljak) |
| 2024‑04‑15    | 2024‑05‑15 (sreda)   | 2024‑05‑15 |
| 2024‑01‑16    | 2024‑02‑15 (četvrtak, praznik) | 2024‑02‑19 (ponedeljak; 16. februar je praznik, zatim vikend) |

---

## Srpski praznici

Rentier preuzima zvanični spisak državnih praznika u Srbiji za svaku godinu sa interneta ([timeanddate.com](https://www.timeanddate.com/holidays/serbia/)). Spisak sadrži i pokretne praznike pravoslavnog Uskrsa (od Velikog petka do Uskršnjeg ponedeljka) i neradne dane koji zamenjuju praznik koji pada u nedelju (na primer, utorak 4. maj 2027, kada se Praznik rada poklapa sa Uskrsom).

- Pri pokretanju Rentier preuzima tekuću i sledeću godinu. Ako niste povezani na internet, pokušava ponovo pri sledećem pokretanju.
- Kada je za prijavu potrebna godina koja još nije preuzeta (na primer, dividende iz prošle godine), Rentier prvo preuzima tu godinu. To važi za godinu datuma prihoda, godinu roka i godinu do koje seže traženje kursa unazad.
- Ako potrebna godina ne može da se preuzme, Rentier **ne obračunava prijavu**, jer bi praznik koji nedostaje mogao da pomeri rok ili promeni kurs. Izvod se ponovo obrađuje pri svakoj sinhronizaciji dok praznici ne budu preuzeti; to se ne računa u 3 neuspela pokušaja posle kojih se izvod označava kao **Greška**. Ručni unos prikazuje grešku. Proverite internet konekciju i pokušajte ponovo.
- Godina se preuzima samo ako je ceo spisak praznika mogao da se pročita. Ako se sajt promeni pa deo spiska ne može da se pročita, iz te godine se ne preuzima ništa, umesto spiska u kome nedostaje neki praznik.
- Spisak možete da pregledate, i da dodate ili izmenite dane, u **Podešavanja → Praznici**. Preuzimanje nikada ne menja dan koji ste sami dodali ili izmenili.

Standardni praznici:

| Datum        | Praznik             |
|--------------|---------------------|
| 1–2. januar  | Nova godina         |
| 7. januar    | Pravoslavni Božić   |
| 15–16. februar | Dan državnosti    |
| Veliki petak – Uskršnji ponedeljak | Pravoslavni Uskrs (datum se menja svake godine) |
| 1–2. maj     | Praznik rada        |
| 11. novembar | Dan primirja        |

> Ako Nova godina, Dan državnosti, Praznik rada ili Dan primirja padne u nedelju, i prvi sledeći radni dan je neradan.

---

## Životni ciklus prijave

Svaki prihod prolazi kroz sledeće faze:

```
Init → Filed → Paid
```


| Status   | Značenje                                |
|----------|-----------------------------------------|
| **Init** | Rentier je izračunao prijavu; XML spreman za izvoz |
| **Filed**| XML podnet na ePorezi portalu           |
| **Paid** | Porez uplaćen                           |

---

## Podnošenje PP‑OPO

Rentier generiše XML u skladu sa šemom Poreske uprave (`http://pid.purs.gov.rs`). Postupak:

1. Izvezite XML (**Export PP‑OPO XML**).  
2. Prijavite se na [ePorezi](https://www.purs.gov.rs/e-porezi.html).  
3. Izaberite **PP‑OPO → Nova prijava**.  
4. Otpremite XML.  
5. Potvrdite i podnesite.  

Svaka isplata zahteva zasebnu prijavu.

---

## Često postavljena pitanja

- **Moram li podneti PP‑OPO ako je WHT već ≥ 15%?**  
  Da, prijava je obavezna i u informativne svrhe.  

- **Šta ako sam primio dividende u više valuta?**  
  Svaka se konvertuje nezavisno po kursu NBS.  

- **Šta ako NBS nema kurs za valutu?**  
  Ako NBS uopšte ne objavljuje valutu, unakrsni kurs se računa iz IBKR kursa iz izveštaja (vidi Kursni listovi). Ako ni on nije dostupan (ili izveštaj ima IBKR kurs samo za druge datume), ili NBS objavljuje valutu, ali kurs nije pronađen — prijava prijavljuje grešku i unosi se ručno.  

- **Postoji li ugovor Srbija–SAD?**  
  Da, stopa je obično 10% (umesto 30%), što se kreditira u Srbiji.  

- **Šta ako zakasnim sa prijavom?**  
  Rentier ne blokira podnošenje; kazne određuje Poreska uprava.  

- **Šta ako broker ispravi dividendu ili isplatu kamate?**  
  Rentier detektuje korekciju i označava je u logu; prijava se ručno prilagođava. Izmenjen iznos **ili izmenjen porez po odbitku** za istu isplatu označava se kao korekcija. Duplikati se ignorišu. Isto pravilo važi i za ručni unos: dodavanje prijave za istu vrstu prihoda, isplatioca, datum i valutu kao postojeća (bez obzira na velika i mala slova) se odbija — izmenite ili obrišite postojeću prijavu. Unos koji se razlikuje samo u porezu po odbitku odbija se kao korekcija, a ne kao duplikat.  
  U okviru jednog izveštaja, storno i ponovo knjižena isplata na isti datum se sabiraju. Isplata koja se potpuno poništi (zbir nula) ne stvara prijavu. Ovo važi za dividende i za pripisanu kamatu: negativan red pripisane kamate umanjuje oporezivu kamatu za taj mesec. Samostalan storno (negativan zbir, npr. storno dividende ili kamate iz ranijeg izveštaja) prijavljuje se kao greška: ručno ispravite prvobitnu prijavu.  

- **Primam prihod u dve valute istog dana — da li je to jedna prijava ili dve?**  
  Dve. IBKR pripisuje kamatu posebno za svaku valutu (npr. USD i EUR na isti datum na kraju meseca), i svaka valuta je zaseban prihod sa sopstvenom prijavom. Prijave kreirane pre nego što je Rentier počeo da beleži valutu (verzije pre ove izmene) i dalje se poklapaju sa bilo kojom valutom: ako je isplata u drugoj valuti iz tog perioda označena kao korekcija, obrišite staru prijavu i ponovo uvezite izveštaj.  

- **Šta ako red u izveštaju ne može da se pročita?**  
  Ostatak izveštaja se i dalje obrađuje, ali se izveštaj označava kao **Delimična greška** (ili **Greška** ako nijedna prijava nije kreirana), a nečitljiv red se navodi u logu sinhronizacije, tako da nijedan dohodak ne bude prećutno izostavljen iz prijava.

---

## Dodatno čitanje

- [Poreska uprava Srbije — PP-OPO obrazac](https://www.purs.gov.rs) (pretražite "PP-OPO")
- [ePorezi portal](https://www.purs.gov.rs/e-porezi.html)
- [NBS kursni listovi](https://www.nbs.rs/kurs-liste/kursna-lista)
- [Ugovor Srbije i SAD o izbegavanju dvostrukog oporezivanja](https://www.mfin.gov.rs) — pretražite bilateralne ugovore

---

## Videti i

- [Prvi koraci](PRVI-KORACI.md) — instalirajte Rentier i pokrenite prvi uvoz
- [IBKR Activity Statement instalacija](IBKR-INSTALACIJA.md) — generišite ispravan CSV iz Interactive Brokers-a
