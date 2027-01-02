# IBKR Activity Statement instalacija

Ovaj vodič objašnjava kako generisati ispravan CSV izvoz iz Interactive Brokers-a (IBKR) i kako ga povezati sa Rentier-om — bilo kroz ručno otpremanje ili dozvoljavanjem Rentier-u da ga automatski preuzme iz vašeg inbox-a.

---

## Šta Rentier zahteva

Rentier parsira **Activity Statement** CSV format izvezen iz IBKR-a. Traži sledeće sekcije:

| Naziv sekcije (u CSV) | Šta sadrži | Obavezno? |
|---|---|---|
| `Dividends` | Bruto isplate dividendi po akciji, datumu i valuti | Da (ako imate dividende) |
| `Withholding Tax` | Inostrani porez već odbijen od svake dividende | Da (ako je porez odbijen) |
| `Interest` | Pripisana kamata (zarađena) i odbitna kamata (naplaćena) | Da (ako imate prihod od kamate) |
| `Base Currency Exchange Rate` | IBKR-ove sopstvene FX stope za period | Preporučeno kao rezerva |
| `Account Information` | IBKR račun na koji se izvod odnosi | Samo ako ste na uvozniku podesili **Očekivane IBKR račune** |

> **Samo ove sekcije se čitaju.** Iz sekcije `Account Information` Rentier koristi samo oznaku računa, da je uporedi sa računima koje očekujete; ona nikada ne pravi prijavu. IBKR može da sakrije srednje cifre (`U***4567`). U polje **Očekivani IBKR računi** možete uneti punu oznaku ili taj oblik; ako su cifre sakrivene u bilo kojoj od te dve oznake, Rentier poredi samo slova i vidljive poslednje cifre. Provera je potvrđena samo za izvode jednog računa; u konsolidovanom izvodu dodatni račun može da ostane neprimećen. Sve ostale sekcije u Activity Statement-u (trgovine, akcije, stanja gotovine, itd.) su bezbedno ignorisane.

---

## Opcija A — Ručni izvoz (Najjednostavniji)

### Korak 1 — Prijavite se na IBKR Client Portal

Idite na [https://www.ibkr.com/portal](https://www.ibkr.com/portal) i prijavite se.

### Korak 2 — Navigujte do Statements

U meniju, idite na **Performance & Reports → Statements**.

### Korak 3 — Generišite Activity Statement

1. Izaberite **Statement type: Activity**.
2. Postavite **raspon datuma** — obično cela kalendarska godina (1. januar – 31. decembar) da uhvatite sve dohodke.
3. Postavite **Format: CSV**.
4. Pazite da su sledeće sekcije **uključene**:
   - Dividends
   - Withholding Tax
   - Interest
   - Base Currency Exchange Rate (preporučeno)
   - Account Information (potrebno samo ako ste na uvozniku podesili **Očekivane IBKR račune**)
5. Kliknite **Run** ili **Create Statement**.

> Dugme za preuzimanje se pojavljuje nakon što je izjava generisana. Može potrajati i do minut.

### Korak 4 — Otpremite u Rentier

U Rentier-u, idite na **Importers → [vaš importer] → Upload Statement**, izaberite CSV datoteku i kliknite **Process**.

---

## Opcija B — Automatska obrada e-pošte preko prilagođenog izvoda

IBKR može da vam šalje Activity Statement e-poštom svakog dana ili svakog meseca. Rentier prati vaše sanduče i automatski uvozi priloge.

> **Ne koristite Flex Query.** Flex Query je druga vrsta izveštaja sa drugačijim rasporedom CSV datoteke. Rentier čita samo Activity Statement, u kome svaki red počinje nazivom sekcije, na primer `Dividends,Data,...`.

### Korak 1 — Kreirajte prilagođeni izvod (Custom Statement) u IBKR

1. U Client Portal-u, idite na **Performance & Reports → Statements**.
2. U delu **Custom Statements** kliknite **+** da biste kreirali novi izvod.
3. Dajte mu opisni naziv, na primer `Rentier Monthly`.
4. U **Sections**, izaberite najmanje:
   - **Dividends**
   - **Withholding Tax**
   - **Interest**
   - **Base Currency Exchange Rate**
   - **Account Information** (potrebno samo ako ste na uvozniku podesili **Očekivane IBKR račune**)
5. Postavite **Format: CSV** i sačuvajte izvod.
6. Otvorite **podešavanja dostave** izvoda i za ovaj izvod izaberite dostavu **e-poštom sa prilogom**, dnevno ili mesečno.
7. Pokrenite izvod jednom, preuzmite ga i proverite da li odgovara opisu u delu [Razumevanje CSV formata](#razumevanje-csv-formata).

> Nazivi menija u Client Portal-u mogu da se razlikuju. Kada stigne prva poruka, proverite da li dolazi sa `@interactivebrokers.com` adrese i da li je prilog `.csv` datoteka. Ako prilog nije CSV datoteka, proverite format prilagođenog izvoda i podešavanja dostave.

### Korak 2 — Konfigurišite sanduče u Rentier

Videti [Prvi koraci — Korak 5](PRVI-KORACI.md#korak-5--podešavanje-automatske-obrade-e-pošte-opciono) za potpune uputstvo za podešavanje sandučića.

### Korak 3 — Konfigurišite filter Importer-a

Uređujte vaš Importer i postavite sledeća polja filtera da se poklapaju sa e-poštom koju IBKR šalje:

| Polje filtera | Preporučena vrednost | Napomene |
|---|---|---|
| Filter pošiljaoca | `interactivebrokers.com` | Domen ili adresa pošiljaoca, poredi se tačno; poruka mora proći i DKIM/DMARC proveru vašeg dobavljača |
| Filter predmeta | `Activity Statement` | Podudaranje podstringa na predmetu; prekopirajte stalni deo predmeta iz poruke koju ste primili |
| Regex za prilog | `.*\.csv` | Regex upoređen sa nazivom priloga; **obavezan kada je sanduče povezano** |

> **Regex za prilog je obavezan.** Rentier neće sačuvati uvoznik sa sandučetom a bez regex-a za prilog; uvoznik sačuvan ranije bez regex-a za prilog u dnevniku sinhronizacije prijavljuje da ništa nije uvezeno.

### Korak 4 — Pokrenite sinhronizaciju

U Rentier-u, idite na **Sinhronizacija → Pokreni sinhronizaciju**. Nakon prve uspešne sinhronizacije, kasnije sinhronizacije obrađuju samo e-poruke novije od poslednje uvezene poruke.

---

## Razumevanje CSV formata

Ako želite da proverite da je vaša datoteka ispravna pre nego što je uvezte, otvorite je u tekstualnom editoru. Rentier traži redove strukturirane na sledeći način:

### Dividends
```
Dividends,Header,Currency,Date,Description,Amount,...
Dividends,Data,USD,2024-03-15,"AAPL(US0378331005) Cash Dividend",48.50,...
Dividends,Data,USD,2024-06-15,"AAPL(US0378331005) Cash Dividend",52.00,...
Dividends,Total,USD,...
```

### Withholding Tax
```
Withholding Tax,Header,Currency,Date,Description,Amount,...
Withholding Tax,Data,USD,2024-03-15,"AAPL(US0378331005) Cash Dividend",-7.28,...
```

> **Napomena:** U IBKR-ovom CSV-u iznosi poreza po odbitku prikazani su kao **negativne vrednosti**, jer predstavljaju sredstva koja su već zadržana. Rentier ih prepoznaje i automatski pravilno obrađuje. **Pozitivan** red poreza po odbitku je storno (povraćaj) i umanjuje porez po odbitku iste isplate.

> Iznosi se čitaju onako kako ih IBKR piše: opcioni minus na početku, decimalna tačka i separatori hiljada u ćelijama pod navodnicima (`"1,234.56"`). Zagrade za negativne iznose, simboli valuta i eksponencijalni zapis odbijaju se kao nečitljivi redovi.

### Interest
```
Interest,Header,Currency,Date,Description,Amount,...
Interest,Data,USD,2024-01-31,USD Credit Interest for Jan-2024,12.45,...
Interest,Data,USD,2024-01-31,USD Debit Interest for Jan-2024,-3.20,...
```

> Rentier obrađuje samo redove čiji opis sadrži **"Credit Interest"** ili **"Debit Interest"**. Red čiji opis ne sadrži nijednu od te dve fraze prijavljuje se kao greška reda (`INTEREST_TYPE_UNKNOWN`) i ne uvozi se, pa izveštaj dobija status **Delimična greška** (ili **Greška** ako ništa drugo iz njega nije moglo da se prijavi). Proverite taj red (na primer kamata iz programa pozajmljivanja akcija) i ručno ga prijavite ako je oporeziv prihod. Redovi sa ukupnim iznosima (Total) se ignorišu.
>
> Redovi pripisane kamate (Credit Interest) za isti datum i valutu sabiraju se sa svojim predznakom, pa negativan red "Credit Interest" (korekcija ili storno) umanjuje oporezivu kamatu za taj mesec. Odbitna kamata (Debit Interest) uvek se čita kao pozitivan iznos.

### Base Currency Exchange Rate
```
Base Currency Exchange Rate,Header,FromCurrency,Date,...,ToCurrency,Rate,...
Base Currency Exchange Rate,Data,USD,2024-03-15,...,EUR,0.91723,...
```

---

## Šta Rentier kreira a šta ignoriše

| Ulaz | Šta Rentier kreira |
|---|---|
| Red `Dividends,Data` | Moguća prijava sa vrstom dohodka **Dividend** |
| Upoređeni red `Withholding Tax,Data` | WHT kredit primenjuje se na odgovarajuću prijavu dividende |
| Red `Interest,Data` sa "Credit Interest" | Moguća prijava sa vrstom dohodka **Interest** |
| Red `Interest,Data` sa "Debit Interest" | Uvezeno ali nije korišćeno za poreske prijave (debit kamate nisu oporezivi dohodak u Srbiji — proverite sa savetnikom) |
| Red `Interest,Data` sa bilo kojim drugim opisom | Prijavljeno kao greška reda (`INTEREST_TYPE_UNKNOWN`); nije uvezeno — ručno prijavite ako je oporezivo |
| Neupoređeni WHT red (nema odgovarajuće dividende) | Prijavljeno kao greška reda u izveštaju; nije kreirana prijava |
| Redovi dividende ili pripisane kamate čiji je zbir nula (potpuni storno) | Nema prijave; samo zabeleženo u logu |
| Redovi dividende ili pripisane kamate čiji je zbir negativan (samostalan storno) | Prijavljeno kao greška reda; ručno ispravite prvobitnu prijavu |
| Račun iz sekcije `Account Information` | Nema prijave; poredi se sa **Očekivanim IBKR računima** uvoznika, ako su podešeni |
| Bilo koja druga sekcija | Sasvim ignoriše |

---

## Otklanjanje grešaka

### "Ovu datoteku nije moguće pročitati kao IBKR Activity Statement"
Datoteka je oštećena ili ne sadrži nijednu od četiri sekcije sa prihodima i kursevima (`Dividends`, `Withholding Tax`, `Interest`, `Base Currency Exchange Rate`). U dnevniku sinhronizacije isti problem glasi "No recognised IBKR sections found in the CSV" ili "The statement could not be read". To obično znači:
- Izvezli ste pogrešan tip izjave (na primer Trade Confirmation umesto Activity Statement)
- Datoteka je XML izvoz umesto CSV — ponovno izvezite i izaberite **CSV format**

### "Izvod navodi IBKR račun koji nije među očekivanim računima ovog uvoznika ili račun koji Rentier ne može da pročita"
Na uvozniku su podešeni **Očekivani IBKR računi**, a izvod navodi drugi račun, još neki račun pored očekivanih ili račun koji Rentier ne može da pročita. Nijedna prijava nije kreirana. Ako izvod nije vaš, obrišite izveštaj.
- **Račun je vaš i samo nedostaje na listi:** dodajte ga u **Podešavanja → Uvoznici**, obrišite izveštaj i ponovo uvezite datoteku (za izvod koji je stigao e-poštom pokrenite **Ponovi od datuma**).
- **Račun ne može da se pročita:** red sa računom je prazan ili nepotpun, ili sakriva više od srednjih cifara. Dodavanje računa ne pomaže; obrišite izveštaj i ponovo izvezite izvod.

### "Izvod ne navodi IBKR račun koji Rentier može da pročita"
Na uvozniku su podešeni **Očekivani IBKR računi**, ali izvod nema sekciju `Account Information` ili račun u njoj ne može da se pročita. Oznaka sa skrivenim ciframa, kao `U***4567`, je u redu, ali moraju da se vide bar poslednje 4 cifre. Nadimak računa (alias) se ne računa. Nijedna prijava nije kreirana. Ponovo izvezite izvod sa tom sekcijom, obrišite izveštaj i uvezite novu datoteku. Možete i da uklonite očekivane račune u **Podešavanja → Uvoznici**, ali to isključuje proveru za sve kasnije uvoze ovog uvoznika.

### "Nijedan red sa prihodom nije mogao da se obradi"
Izvod je sačuvan sa statusom **Greška** i nije napravio prijave, jer nijedan red sa prihodom nije uspeo. Proverite datoteku. Ako je red ispravka prihoda za koji već postoji prijava, ne unosite ga kao dodatnu prijavu. Ako postojeću prijavu još niste podneli, obrišite je i ručno unesite ispravne iznose; ako ste je već podneli, ispravite je kod Poreske uprave. U suprotnom po potrebi ručno unesite prihod.

### "WHT_UNMATCHED — No dividend found for WHT entry"
Red poreza po odbiku se odnosi na akciju i datum za koji nije pronađena dividenda u istoj datoteci. Mogući uzroci:
- Sekcija `Dividends` nije uključena u izvoz — ponovno izvezite sa omogućenom opcijom
- Raspon datuma je previše uzan i propušta odgovarajuću dividendu

### "WHT_CURRENCY_MISMATCH"
Porez po odbitku je odbijen u drugoj valuti od dividende. Ovo je neuobičajeno ali može se desiti sa viševalutnim računima. Pregledajte raw CSV i konsultujte se sa savetnikom.

### "DIVIDEND_NET_NEGATIVE"
Redovi dividende za jednu akciju, datum i valutu daju negativan zbir — obično IBKR stornira dividendu isplaćenu u ranijem izveštaju. Prijava se ne kreira. Ručno ispravite (ili obrišite) prvobitnu prijavu.

### "INTEREST_NET_NEGATIVE"
Redovi pripisane kamate za jedan datum i valutu daju negativan zbir — obično IBKR stornira kamatu isplaćenu u ranijem izveštaju. Prijava se ne kreira. Ručno ispravite (ili obrišite) prvobitnu prijavu.

### "WHT_WITHOUT_INCOME"
Dividenda ili pripisana kamata je potpuno stornirana, ali je na njoj ostao porez po odbitku. Proverite izveštaj: storno poreza po odbitku može biti u kasnijem izveštaju.

### "WHT_NET_REFUND"
Za jednu isplatu stornirano je više poreza po odbitku nego što je zadržano (npr. povraćaj poreza iz ranijeg izveštaja). Prijava se ne kreira; ručno prilagodite prvobitnu prijavu.

### "INTEREST_TYPE_UNKNOWN"
Red `Interest,Data` čiji opis ne sadrži ni "Credit Interest" ni "Debit Interest" nije uvezen. Izveštaj dobija status Delimična greška (ili Greška ako ništa drugo nije moglo da se prijavi). Proverite taj red izveštaja i, ako je oporeziv prihod, ručno ga prijavite.

### "ROW_TOO_SHORT"
Red ima manje kolona nego što se očekuje. Obično je datoteka oštećena ili ručno menjana; ponovo izvezite izveštaj iz IBKR-a.

### Prazan uvoz nakon sinhronizacije e-pošte
Proverite sledeće redom:
1. Dnevnik sinhronizacije nema liniju "nothing imported" za uvoznik (nedostaje filter pošiljaoca ili regex za prilog)
2. **Filter pošiljaoca** i **Filter predmeta** se poklapaju sa stvarnom e-poštom koju IBKR šalje. Filter pošiljaoca je domen pošiljaoca (`interactivebrokers.com`), a ne deo prikazanog imena
3. Dnevnik sinhronizacije nema upozorenja "skipped" ili "not imported". Ona znače da poruka nije prošla proveru pošiljaoca (videti [Prvi koraci — Polja filtera e-pošte](PRVI-KORACI.md#polja-filtera-e-pošte-opciono--potrebna-samo-za-automatsku-obradu))
4. Pristupni podaci za sandučića su ispravni (prvo pokušajte da se povežete sa standardnim IMAP klijentom)
5. IBKR je zaista poslao izjavu — proverite direktno inbox

---

## Sledeći koraci

- [Prvi koraci](PRVI-KORACI.md) — potpun vodič kroz instalaciju uključujući konfiguraciju sandučića i profila
- [Pregled srpskog PP-OPO poreza](PREGLED-POREZA.md) — razumevanje poreskih pravila koja Rentier primenjuje
